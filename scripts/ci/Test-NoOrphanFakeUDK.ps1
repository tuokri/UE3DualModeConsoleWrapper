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
    [string]$BaselinePath,
    [string]$ResultPath,
    [switch]$CaptureBaseline
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-FakeUDKProcess
{
    return @(
        Get-CimInstance -ClassName Win32_Process -Filter "Name = 'FakeUDK.exe'" |
            Select-Object ProcessId, ParentProcessId, CommandLine, CreationDate
    )
}

function Write-Snapshot
{
    param(
        [Parameter(Mandatory)]
        [string]$Path,
        [Parameter(Mandatory)]
        [AllowEmptyCollection()]
        [object[]]$Processes
    )

    $directory = Split-Path -Parent -Path $Path
    if (-not [string]::IsNullOrWhiteSpace($directory))
    {
        New-Item -ItemType Directory -Force -Path $directory | Out-Null
    }

    ConvertTo-Json -InputObject $Processes -Depth 3 |
        Set-Content -LiteralPath $Path
}

if ($CaptureBaseline)
{
    $baseline = @(Get-FakeUDKProcess)
    Write-Snapshot -Path $BaselinePath -Processes $baseline
    Write-Output "Captured $( $baseline.Count ) pre-existing FakeUDK process(es)."
    exit 0
}

if (-not (Test-Path -LiteralPath $BaselinePath -PathType Leaf))
{
    throw "FakeUDK baseline snapshot was not created: $BaselinePath"
}

$baseline = @(
    Get-Content -LiteralPath $BaselinePath -Raw |
        ConvertFrom-Json
)
$baselineKeys = @(
    $baseline |
        ForEach-Object { "$($_.ProcessId):$($_.CreationDate)" }
)
$remaining = @(Get-FakeUDKProcess)
if (-not [string]::IsNullOrWhiteSpace($ResultPath))
{
    Write-Snapshot -Path $ResultPath -Processes $remaining
}

$orphans = @(
    $remaining |
        Where-Object {
            "$($_.ProcessId):$($_.CreationDate)" -notin $baselineKeys
        }
)
if ($orphans.Count -eq 0)
{
    Write-Output 'No new FakeUDK process remains after integration tests.'
    exit 0
}

$details = $orphans | Format-List ProcessId, ParentProcessId, CommandLine |
    Out-String
throw @"
Integration cleanup regression: $($orphans.Count) new FakeUDK.exe process(es)
remained alive after the tests.

$details
See $ResultPath for the complete post-test process snapshot.
"@
