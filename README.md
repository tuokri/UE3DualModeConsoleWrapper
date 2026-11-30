# UE3 Dual Mode Console Wrapper

[![CI](https://github.com/tuokri/UE3DualModeConsoleWrapper/actions/workflows/ci.yml/badge.svg?branch=master)](https://github.com/tuokri/UE3DualModeConsoleWrapper/actions/workflows/ci.yml)
[![Coverage](https://tuokri.github.io/UE3DualModeConsoleWrapper/badge_linecoverage.svg)](https://tuokri.github.io/UE3DualModeConsoleWrapper/)

## Development

### Build and test

```powershell
dotnet format
dotnet build
dotnet test
```

### PowerShell tooling

[PSScriptAnalyzer](https://learn.microsoft.com/en-us/powershell/module/psscriptanalyzer/?view=ps-modules)
must be available in PowerShell. Format scripts in place with:

```powershell
pwsh -File scripts/Format-PowerShell.ps1
```

Analyze PowerShell files:

```powershell
pwsh -File scripts/Analyze-PowerShell.ps1
```

See [`docs/testing.md`](docs/testing.md) for CI, coverage, and test isolation
details, and [`docs/releasing.md`](docs/releasing.md) for Pages and release
workflow operation.

## License

```
Copyright (C) 2026 Tuomo Kriikkula

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU Affero General Public License as published
by the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU Affero General Public License for more details.

You should have received a copy of the GNU Affero General Public License
along with this program.  If not, see <https://www.gnu.org/licenses/>.
```
