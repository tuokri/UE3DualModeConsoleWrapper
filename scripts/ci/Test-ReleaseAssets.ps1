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
    [Parameter(Mandatory)]
    [string]$Tag,
    [Parameter(Mandatory)]
    [string]$AssetsPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($Tag -notmatch '^v(?<version>\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?)$')
{
    throw "Tag '$Tag' is not a supported SemVer tag."
}

$expectedVersion = $Matches.version
$metadataPath = Join-Path -Path $AssetsPath -ChildPath 'build-metadata.json'
$checksumPath = Join-Path -Path $AssetsPath -ChildPath 'SHA256SUMS.txt'
foreach ($requiredPath in @($metadataPath, $checksumPath))
{
    if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf))
    {
        throw "Required release artifact is missing: $requiredPath"
    }
}

$metadata = Get-Content -LiteralPath $metadataPath -Raw |
    ConvertFrom-Json
if ($metadata.Version -ne $expectedVersion)
{
    throw "Tag version '$expectedVersion' does not match build version '$($metadata.Version)'."
}

$runtimeArchive = @(
    Get-ChildItem -LiteralPath $AssetsPath -Filter '*-win-x64.zip'
)
if ($runtimeArchive.Count -ne 1)
{
    throw "Expected one runtime ZIP in $AssetsPath; found $($runtimeArchive.Count)."
}

$symbolsArchive = @(
    Get-ChildItem -LiteralPath $AssetsPath -Filter '*-symbols.zip'
)
if ($symbolsArchive.Count -ne 1)
{
    throw "Expected one symbols ZIP in $AssetsPath; found $($symbolsArchive.Count)."
}

$verificationPath = Join-Path -Path $AssetsPath -ChildPath 'verification'
Remove-Item -LiteralPath $verificationPath -Recurse -Force -ErrorAction SilentlyContinue
$runtimePath = Join-Path -Path $verificationPath -ChildPath 'runtime'
$symbolsPath = Join-Path -Path $verificationPath -ChildPath 'symbols'
New-Item -ItemType Directory -Force -Path $runtimePath | Out-Null
New-Item -ItemType Directory -Force -Path $symbolsPath | Out-Null
Expand-Archive -LiteralPath $runtimeArchive[0].FullName `
    -DestinationPath $runtimePath
Expand-Archive -LiteralPath $symbolsArchive[0].FullName `
    -DestinationPath $symbolsPath

$runtimeExecutable = Join-Path -Path $runtimePath `
    -ChildPath 'UE3DualModeConsoleWrapper.exe'
$symbolsFile = Join-Path -Path $symbolsPath `
    -ChildPath 'UE3DualModeConsoleWrapper.pdb'
foreach ($file in @($runtimeExecutable, $symbolsFile))
{
    if (-not (Test-Path -LiteralPath $file -PathType Leaf))
    {
        throw "Expected file is missing from the release archive: $file"
    }
}

if (Test-Path -LiteralPath (Join-Path -Path $runtimePath `
            -ChildPath 'UE3DualModeConsoleWrapper.pdb') -PathType Leaf)
{
    throw 'The runtime archive must not contain a PDB.'
}

$checksumLookup = @{}
foreach ($line in Get-Content -LiteralPath $checksumPath)
{
    if ($line -notmatch '^(?<hash>[0-9a-f]{64})  (?<path>.+)$')
    {
        throw "Invalid checksum line: $line"
    }

    $checksumLookup[$Matches.path] = $Matches.hash
}

$archiveFiles = [ordered]@{
    $runtimeArchive[0].Name = $runtimeArchive[0].FullName
    $symbolsArchive[0].Name = $symbolsArchive[0].FullName
}
foreach ($relativePath in $archiveFiles.Keys)
{
    if (-not $checksumLookup.ContainsKey($relativePath))
    {
        throw "No checksum was recorded for $relativePath."
    }

    $actualHash = (
        Get-FileHash -LiteralPath $archiveFiles[$relativePath] `
            -Algorithm SHA256
    ).Hash.ToLowerInvariant()
    if ($actualHash -ne $checksumLookup[$relativePath])
    {
        throw "Checksum mismatch for $relativePath."
    }
}

$symbolPair = $metadata.Symbols[0]
$binaryHash = (
    Get-FileHash -LiteralPath $runtimeExecutable -Algorithm SHA256
).Hash.ToLowerInvariant()
if ($binaryHash -ne $symbolPair.BinarySha256)
{
    throw 'The extracted executable does not match build metadata.'
}

$pdbHash = (
    Get-FileHash -LiteralPath $symbolsFile -Algorithm SHA256
).Hash.ToLowerInvariant()
if ($pdbHash -ne $symbolPair.PdbSha256)
{
    throw 'The extracted PDB does not match build metadata.'
}

& $runtimeExecutable --help | Out-Null
if ($LASTEXITCODE -ne 0)
{
    throw "Published --help smoke test failed with exit code $LASTEXITCODE."
}

$publishedVersion = & $runtimeExecutable --version
if ($LASTEXITCODE -ne 0)
{
    throw "Published --version smoke test failed with exit code $LASTEXITCODE."
}

if ($publishedVersion -ne $expectedVersion)
{
    throw "Executable version '$publishedVersion' does not match tag '$Tag'."
}

Write-Output "Validated release $Tag with $( $archiveFiles.Count ) checksummed archives."
