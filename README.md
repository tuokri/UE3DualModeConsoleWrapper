# UE3 Dual Mode Console Wrapper

[![CI](https://github.com/tuokri/UE3DualModeConsoleWrapper/actions/workflows/ci.yml/badge.svg?branch=master)](https://github.com/tuokri/UE3DualModeConsoleWrapper/actions/workflows/ci.yml)
[![Coverage](https://tuokri.github.io/UE3DualModeConsoleWrapper/badge_linecoverage.svg)](https://tuokri.github.io/UE3DualModeConsoleWrapper/)

---

UE3 Dual Mode Console Wrapper implements the launcher side of UE3’s dual-mode console
protocol. It allows you to run commandlets, tools, etc. via game/editor executables
while waiting for the result synchronously. E.g., by default when one runs `game.exe make`
to compile scripts, control is returned to the caller instantly, and a background process
that opens a new console window is started. This makes using automation scripts and CI
more difficult.

The `UE3DualModeConsoleWrapper` program mirrors the functionality of the `UDK.com`
wrapper tool shipped with UDK, with some additional fixes. The project motivation
is to maintain a reusable and easily available tool, built with modern C#,
that should work with most UDK/UE3 era games/editors.

## Quickstart

1. Download the latest `win-x64` ZIP from the
   [Releases page](https://github.com/tuokri/UE3DualModeConsoleWrapper/releases).
   The `win-x64-symbols` ZIP is not needed for normal use.
2. Extract it to a directory such as `C:\Tools\UE3DualModeConsoleWrapper` or
   simply place it in the same directory as the editor executable for your game.
3. Run the wrapper with your UE3 executable and put all target arguments after `--`:

```pwsh
.\UE3DualModeConsoleWrapper.exe `
  --executable "C:\Games\MyGame\Binaries\Win64\Game.exe" `
  -- make -full
```

Use `--working-directory` when the game or editor needs a different working
directory:

```pwsh
.\UE3DualModeConsoleWrapper.exe `
  --executable "C:\Games\UDK\Binaries\Win64\UDK.exe" `
  --working-directory "C:\Games\UDK" `
  -- Help
```

The wrapper waits for the target to finish and returns its exit code.

## Examples

### Run VNEditor.exe UnrealScript compiler via the wrapper

Compile Rising Storm 2: Vietnam SDK mod scripts. This example
assumes `UE3DualModeConsoleWrapper.exe` and `VNEditor.exe`
are in the same directory.

```pwsh
UE3DualModeConsoleWrapper.exe --executable VNEditor.exe -- make -useunpublished
```

### Run VNEditor.exe BrewContent commandlet

Run Rising Storm 2: Vietnam SDK `BrewContent` commandlet, with
the full path to the editor executable, brewing an example mod package.

```pwsh
UE3DualModeConsoleWrapper.exe `
  --executable "O:\SteamLibrary\steamapps\common\Rising Storm 2\Binaries\Win64\VNEditor.exe" `
  -- BrewContent AircraftMod.u
```

### Run a custom VNEditor.exe commandlet

```pwsh
UE3DualModeConsoleWrapper.exe `
  --executable "C:\Program Files (x86)\Steam\steamapps\common\Rising Storm 2\Binaries\Win64\VNEditor.exe" `
  -- Run MyMod.MyModExampleCommandlet -useunpublished -unattended -FORCELOGFLUSH
```

### Run UDK.exe help commandlet

Run `UE3DualModeConsoleWrapper`, use `UDK.exe` as the target
executable and run the `Help` commandlet.

```pwsh
UE3DualModeConsoleWrapper.exe --executable UDK.exe -- Help
```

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

### Testing technical details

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
