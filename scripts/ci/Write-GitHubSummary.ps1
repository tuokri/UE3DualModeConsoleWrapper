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
    [string]$ArtifactsDirectory = 'artifacts',
    [string]$SummaryPath = $env:GITHUB_STEP_SUMMARY
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$testResultsPath = Join-Path -Path $ArtifactsDirectory -ChildPath 'test-results'
$coverageSummaryPath = Join-Path -Path $ArtifactsDirectory `
    -ChildPath 'coverage/report/Summary.txt'
$processSnapshotPath = Join-Path -Path $ArtifactsDirectory `
    -ChildPath 'processes/fakeudk-after.json'
$lines = @(
    '## CI summary',
    '',
    '### Tests'
)
$testReports = @()
if (Test-Path -LiteralPath $testResultsPath -PathType Container)
{
    $testReports = @(Get-ChildItem -LiteralPath $testResultsPath -Filter '*.trx')
}

if ($testReports.Count -eq 0)
{
    $lines += 'No test reports were produced before the workflow stopped.'
}
else
{
    $lines += '| Suite | Total | Passed | Failed | Skipped |'
    $lines += '|---|---:|---:|---:|---:|'
    foreach ($report in $testReports)
    {
        [xml]$reportXml = Get-Content -LiteralPath $report.FullName -Raw
        $counters = $reportXml.TestRun.ResultSummary.Counters
        $total = [int]$counters.total
        $failed = [int]$counters.failed
        $notExecuted = [int]$counters.notExecuted
        $passed = $total - $failed - $notExecuted
        $suite = [IO.Path]::GetFileNameWithoutExtension($report.Name)
        $lines += "| $suite | $total | $passed | $failed | $notExecuted |"
    }
}

$lines += '', '### Coverage'
if (Test-Path -LiteralPath $coverageSummaryPath -PathType Leaf)
{
    $coverageLines = Get-Content -LiteralPath $coverageSummaryPath |
        Where-Object {
            $_ -match '^(  Line coverage|  Branch coverage|  Method coverage)'
        }
    $lines += @($coverageLines | ForEach-Object { "- $($_.Trim())" })
}
else
{
    $lines += 'No merged coverage report was produced.'
}

$lines += '', '### Package audit', ''
$packageAuditPath = Join-Path -Path $ArtifactsDirectory -ChildPath 'package-audit.txt'
$packageAuditReport = if (Test-Path -LiteralPath $packageAuditPath -PathType Leaf)
{
    Get-Content -LiteralPath $packageAuditPath -Raw -Encoding utf8
}

if ([string]::IsNullOrWhiteSpace($packageAuditReport))
{
    $lines += '- No package audit report was produced; see the build log.'
}
else
{
    $lines += @(
        '<details>',
        '<summary>NuGet vulnerability report (informational)</summary>',
        '',
        "<pre>$([System.Net.WebUtility]::HtmlEncode($packageAuditReport))</pre>",
        '',
        '</details>'
    )
}

$lines += '', '### Diagnostics'

if (Test-Path -LiteralPath $processSnapshotPath -PathType Leaf)
{
    $remaining = @(
        Get-Content -LiteralPath $processSnapshotPath -Raw |
            ConvertFrom-Json
    )
    $lines += "- FakeUDK post-test snapshot contains $( $remaining.Count ) process(es)."
}
else
{
    $lines += '- FakeUDK post-test process snapshot was not produced.'
}

$summary = $lines -join [Environment]::NewLine
if ([string]::IsNullOrWhiteSpace($SummaryPath))
{
    Write-Output $summary
    exit 0
}

$summary | Add-Content -LiteralPath $SummaryPath
