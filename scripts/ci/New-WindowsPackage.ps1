# Copyright (C) 2026 Tuomo Kriikkula
#
# This program is free software: you can redistribute it and/or modify
# it under the terms of the GNU Affero General Public License as published
# by the Free Software Foundation, either version 3 of the License, or
# (at your option) any later version.
#
# This program is distributed in the hope that it will be useful,
# but WITHOUT ANY WARRANTY; without even the implied warranty of
# MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
# GNU Affero General Public License for more details.
#
# You should have received a copy of the GNU Affero General Public License
# along with this program.  If not, see <https://www.gnu.org/licenses/>.

[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$ArtifactsDirectory = 'artifacts'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function New-DeterministicZip
{
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory)]
        [string]$SourcePath,
        [Parameter(Mandatory)]
        [string]$DestinationPath,
        [Parameter(Mandatory)]
        [DateTimeOffset]$LastWriteTime
    )

    if (-not $PSCmdlet.ShouldProcess(
            $DestinationPath,
            'Create deterministic ZIP archive'))
    {
        return
    }

    if (Test-Path -LiteralPath $DestinationPath)
    {
        Remove-Item -LiteralPath $DestinationPath -Force
    }

    $zip = [IO.Compression.ZipFile]::Open(
        $DestinationPath,
        [IO.Compression.ZipArchiveMode]::Create)
    try
    {
        $files = Get-ChildItem -LiteralPath $SourcePath -File |
            Sort-Object -Property Name
        foreach ($file in $files)
        {
            $entry = $zip.CreateEntry(
                $file.Name,
                [IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime = $LastWriteTime
            $source = $file.OpenRead()
            try
            {
                $destination = $entry.Open()
                try
                {
                    $source.CopyTo($destination)
                }
                finally
                {
                    $destination.Dispose()
                }
            }
            finally
            {
                $source.Dispose()
            }
        }
    }
    finally
    {
        $zip.Dispose()
    }
}

$repositoryRoot = (Resolve-Path -Path (Join-Path -Path $PSScriptRoot -ChildPath '../..')).Path
$projectPath = Join-Path -Path $repositoryRoot `
    -ChildPath 'src/UE3DualModeConsoleWrapper/UE3DualModeConsoleWrapper.csproj'
$publishPath = Join-Path -Path $repositoryRoot `
    -ChildPath "$ArtifactsDirectory/publish/win-x64"
$packagePath = Join-Path -Path $repositoryRoot `
    -ChildPath "$ArtifactsDirectory/package"
$runtimePath = Join-Path -Path $packagePath -ChildPath 'runtime'
$symbolsPath = Join-Path -Path $packagePath -ChildPath 'symbols'

Remove-Item -LiteralPath $publishPath -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $packagePath -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $publishPath | Out-Null
New-Item -ItemType Directory -Force -Path $runtimePath | Out-Null
New-Item -ItemType Directory -Force -Path $symbolsPath | Out-Null

& dotnet publish $projectPath `
    --configuration $Configuration `
    --runtime win-x64 `
    --self-contained true `
    --no-restore `
    -p:PublishSingleFile=true `
    -p:DebugSymbols=true `
    -p:DebugType=portable `
    --output $publishPath
if ($LASTEXITCODE -ne 0)
{
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$executableName = 'UE3DualModeConsoleWrapper.exe'
$symbolName = 'UE3DualModeConsoleWrapper.pdb'
$publishedExecutable = Join-Path -Path $publishPath -ChildPath $executableName
$publishedSymbol = Join-Path -Path $publishPath -ChildPath $symbolName
foreach ($publishedFile in @($publishedExecutable, $publishedSymbol))
{
    if (-not (Test-Path -LiteralPath $publishedFile -PathType Leaf))
    {
        throw "Expected publish output was not created: $publishedFile"
    }
}

Copy-Item -LiteralPath $publishedExecutable -Destination $runtimePath
Copy-Item -LiteralPath $publishedSymbol -Destination $symbolsPath
Copy-Item -LiteralPath (Join-Path -Path $repositoryRoot -ChildPath 'README.md') `
    -Destination $runtimePath
Copy-Item -LiteralPath (Join-Path -Path $repositoryRoot -ChildPath 'LICENSE') `
    -Destination $runtimePath

$thirdPartyNotices = Join-Path -Path $repositoryRoot `
    -ChildPath 'THIRD_PARTY_NOTICES'
if (Test-Path -LiteralPath $thirdPartyNotices -PathType Leaf)
{
    Copy-Item -LiteralPath $thirdPartyNotices -Destination $runtimePath
}

$runtimeExecutablePath = Join-Path -Path $runtimePath `
    -ChildPath $executableName
& $runtimeExecutablePath --help
if ($LASTEXITCODE -ne 0)
{
    throw "Published --help failed with exit code $LASTEXITCODE."
}

$versionOutput = & $runtimeExecutablePath --version
if ($LASTEXITCODE -ne 0)
{
    throw "Published --version failed with exit code $LASTEXITCODE."
}

$versionOutput | Write-Output
$version = $versionOutput | Where-Object {
    -not [string]::IsNullOrWhiteSpace($_)
} | Select-Object -Last 1
if ([string]::IsNullOrWhiteSpace($version))
{
    throw 'Published --version output was empty.'
}

$buildPropertiesJson = & dotnet msbuild $projectPath `
    -nologo `
    -target:Build `
    -property:Configuration=$Configuration `
    -getProperty:Version `
    -getProperty:PackageVersion `
    -getProperty:InformationalVersion `
    -getProperty:AssemblyVersion `
    -getProperty:FileVersion `
    -getProperty:TargetFramework `
    -verbosity:quiet
if ($LASTEXITCODE -ne 0)
{
    throw "Failed to query build version properties with exit code $LASTEXITCODE."
}

$buildProperties = (
    $buildPropertiesJson |
        ConvertFrom-Json
).Properties
if ($buildProperties.InformationalVersion -ne $version)
{
    throw "Published version '$version' does not match MinVer '$($buildProperties.InformationalVersion)'."
}

$archiveBaseName = "UE3DualModeConsoleWrapper-$version-win-x64"
$runtimeArchive = Join-Path -Path $packagePath `
    -ChildPath "$archiveBaseName.zip"
$symbolsArchive = Join-Path -Path $packagePath `
    -ChildPath "$archiveBaseName-symbols.zip"
$sourceTimestamp = & git show -s --format=%ct HEAD
if ($LASTEXITCODE -ne 0)
{
    throw "git show failed with exit code $LASTEXITCODE."
}

$zipTimestamp = [DateTimeOffset]::FromUnixTimeSeconds(
    [long]$sourceTimestamp)
if ($zipTimestamp.Year -lt 1980)
{
    $zipTimestamp = [DateTimeOffset]::new(1980, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
}

New-DeterministicZip `
    -SourcePath $runtimePath `
    -DestinationPath $runtimeArchive `
    -LastWriteTime $zipTimestamp
New-DeterministicZip `
    -SourcePath $symbolsPath `
    -DestinationPath $symbolsArchive `
    -LastWriteTime $zipTimestamp

$runtimeExecutable = Join-Path -Path $runtimePath -ChildPath $executableName
$symbolsFile = Join-Path -Path $symbolsPath -ChildPath $symbolName
$checksumFiles = @(
    $runtimeExecutable,
    $symbolsFile,
    $runtimeArchive,
    $symbolsArchive
)
$checksums = @(
    foreach ($file in $checksumFiles)
    {
        [ordered]@{
            Path   = [IO.Path]::GetRelativePath($packagePath, $file).Replace('\', '/')
            Sha256 = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    }
)
$checksumPath = Join-Path -Path $packagePath -ChildPath 'SHA256SUMS.txt'
$checksumLines = @(
    $checksums |
        Where-Object { $_.Path.EndsWith('.zip') } |
        ForEach-Object {
            "$($_.Sha256)  $($_.Path)"
        }
)
$checksumLines | Set-Content -LiteralPath $checksumPath

$gitCommit = if (-not [string]::IsNullOrWhiteSpace($env:GITHUB_SHA))
{
    $env:GITHUB_SHA
}
else
{
    & git rev-parse HEAD
    if ($LASTEXITCODE -ne 0)
    {
        throw "git rev-parse HEAD failed with exit code $LASTEXITCODE."
    }
}
$gitRef = if (-not [string]::IsNullOrWhiteSpace($env:GITHUB_REF))
{
    $env:GITHUB_REF
}
else
{
    & git symbolic-ref --quiet --short HEAD
    if ($LASTEXITCODE -ne 0)
    {
        'detached'
    }
}
$repository = if (-not [string]::IsNullOrWhiteSpace($env:GITHUB_REPOSITORY))
{
    $env:GITHUB_REPOSITORY
}
else
{
    'tuokri/UE3DualModeConsoleWrapper'
}
$serverUrl = if (-not [string]::IsNullOrWhiteSpace($env:GITHUB_SERVER_URL))
{
    $env:GITHUB_SERVER_URL
}
else
{
    'https://github.com'
}
$runUrl = if (
    -not [string]::IsNullOrWhiteSpace($env:GITHUB_RUN_ID) -and
    -not [string]::IsNullOrWhiteSpace($env:GITHUB_SERVER_URL))
{
    "$serverUrl/$repository/actions/runs/$env:GITHUB_RUN_ID"
}
else
{
    $null
}
$metadata = [ordered]@{
    SchemaVersion        = 1
    BuildTimestampUtc    = [DateTime]::UtcNow.ToString('O')
    Configuration        = $Configuration
    TargetRid            = 'win-x64'
    Version              = $version
    SdkVersion           = & dotnet --version
    TargetFramework      = $buildProperties.TargetFramework
    PackageVersion       = $buildProperties.PackageVersion
    InformationalVersion = $buildProperties.InformationalVersion
    AssemblyVersion      = $buildProperties.AssemblyVersion
    FileVersion          = $buildProperties.FileVersion
    Git                  = [ordered]@{
        Commit          = $gitCommit
        Ref             = $gitRef
        RefName         = $env:GITHUB_REF_NAME
        Repository      = $repository
        SourceCommitUrl = "$serverUrl/$repository/commit/$gitCommit"
    }
    GitHub               = [ordered]@{
        EventName     = $env:GITHUB_EVENT_NAME
        Workflow      = $env:GITHUB_WORKFLOW
        RunId         = $env:GITHUB_RUN_ID
        RunNumber     = $env:GITHUB_RUN_NUMBER
        RunAttempt    = $env:GITHUB_RUN_ATTEMPT
        Actor         = $env:GITHUB_ACTOR
        ActionsRunUrl = $runUrl
        HeadRef       = $env:GITHUB_HEAD_REF
        BaseRef       = $env:GITHUB_BASE_REF
    }
    Runner               = [ordered]@{
        OS           = $env:RUNNER_OS
        Architecture = $env:RUNNER_ARCH
        ImageOS      = $env:ImageOS
    }
    Artifacts            = [ordered]@{
        Runtime   = [IO.Path]::GetFileName($runtimeArchive)
        Symbols   = [IO.Path]::GetFileName($symbolsArchive)
        Checksums = [IO.Path]::GetFileName($checksumPath)
    }
    Files                = $checksums
    Symbols              = @(
        [ordered]@{
            Binary       = [IO.Path]::GetRelativePath($packagePath, $runtimeExecutable).Replace('\', '/')
            Pdb          = [IO.Path]::GetRelativePath($packagePath, $symbolsFile).Replace('\', '/')
            BinarySha256 = ($checksums | Where-Object {
                    $_.Path -eq [IO.Path]::GetRelativePath($packagePath, $runtimeExecutable).Replace('\', '/')
                }).Sha256
            PdbSha256    = ($checksums | Where-Object {
                    $_.Path -eq [IO.Path]::GetRelativePath($packagePath, $symbolsFile).Replace('\', '/')
                }).Sha256
        }
    )
}
$metadataPath = Join-Path -Path $packagePath -ChildPath 'build-metadata.json'
$metadata |
    ConvertTo-Json -Depth 8 |
    Set-Content -LiteralPath $metadataPath

Write-Output "Created $runtimeArchive"
Write-Output "Created $symbolsArchive"
Write-Output "Created $metadataPath"
Write-Output "Created $checksumPath"
