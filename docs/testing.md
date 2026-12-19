# Testing

## Test traits

All tests have class-level traits for test level and behavior area:

| Trait key  | Values                                                  |
|------------|---------------------------------------------------------|
| `Category` | `Unit`, `Integration`                                   |
| `Area`     | `CLI`, `CommandLine`, `Output`, `Lifecycle`, `Protocol` |
| `Status`   | `TODO` when the test is an unfinished skeleton          |

`Category` describes how broadly the test runs. `Area` describes the subsystem
or behavior under test. The repository is Windows-only, so a `Platform=Windows`
trait would be redundant.

The existing `Status=TODO` trait is independent of category and area. A test
without that trait is expected to pass.

## CI process-leak check

The Windows CI job records `FakeUDK.exe` process IDs immediately before it
starts the integration tests and checks them again after the suite. CI fails if
a new FakeUDK process remains alive. This protects the Job Object, cancellation,
and process-tree cleanup behavior: a test target must not survive its wrapper.

The post-test check runs even when a test fails and uploads the baseline and
post-test process snapshots. It compares process creation identities, so a
pre-existing process on the runner is not reported as an orphan.

## CI workflow

`ci.yml` runs on pull requests, pushes to `master`, manual dispatch, and
`workflow_call`. It uses `windows-latest`, the SDK from `global.json`, locked
NuGet restore, PSScriptAnalyzer 1.25.0, Release warnings-as-errors build, and the
full Release test suite.

After changing a central package version, regenerate the lock files for the
whole solution, including projects that consume the package transitively:

```powershell
dotnet restore UE3DualModeConsoleWrapper.slnx --force-evaluate
dotnet restore UE3DualModeConsoleWrapper.slnx --locked-mode
```

Include all changed `packages.lock.json` files in the update. Use the same
procedure when a Dependabot update leaves a project lock file out of date.

The package vulnerability command reuses the locked restore and reports
advisories in the job log and under **Package audit** in the CI summary:

```powershell
dotnet list UE3DualModeConsoleWrapper.slnx package `
  --vulnerable `
  --include-transitive `
  --no-restore
```

An operational tool or network error from the command still fails CI. Reported
advisories remain informational, including advisory warnings replayed by the
Release build.

CI generates TRX test reports, merged Cobertura/HTML coverage, and a process-leak
snapshot. Coverage is required when its producer succeeds. Test reports and
process snapshots are uploaded when available, including after test failures.
These artifacts use GitHub's repository-default retention period. Raw command
output remains in the GitHub Actions job log, which GitHub retains with the run.

Successful `master` and manual runs deploy the coverage report with GitHub
Actions Pages. Pull-request runs upload coverage artifacts but do not deploy
Pages. Deployment uses the Pages artifact and OpenID Connect identity; the
repository does not publish coverage through a generated `gh-pages` branch.

The CI run also publishes and smoke-tests a self-contained `win-x64` artifact,
with portable symbols, checksums, and structured build metadata. These outputs
are required when packaging succeeds.

## Current class mapping

| Test class                                   | Category      | Area          |
|----------------------------------------------|---------------|---------------|
| `ProgramCommandLineTests`                    | `Unit`        | `CLI`         |
| `ProgramCommandLineIntegrationTests`         | `Integration` | `CLI`         |
| `NativeProcessCommandLineTests`              | `Unit`        | `CommandLine` |
| `DualModeOutputDecoderTests`                 | `Unit`        | `Output`      |
| `DualModeLauncherLifecycleTests`             | `Unit`        | `Lifecycle`   |
| `DualModeProtocolIntegrationTests`           | `Integration` | `Protocol`    |
| `DualModeProductionProtocolIntegrationTests` | `Integration` | `Protocol`    |

Wrapper integration tests normally receive a unique test-only shutdown event
name through `UE3_DUALMODE_TEST_SHUTDOWN_EVENT`, so unrelated wrappers can run
in parallel. One production-protocol smoke collection is serialized and uses
the real `ComWrapperShutdown` name. This keeps plain `dotnet test` concurrent
without allowing test cancellation to signal an unrelated FakeUDK process.

## Common filters

Run all unit tests:

```powershell
dotnet test --configuration Release -- --filter-trait "Category=Unit"
```

Reproduce the complete Release coverage path:

```powershell
dotnet build --configuration Release
pwsh -File scripts/Generate-Coverage.ps1 -SkipBuild
```

Run all integration tests:

```powershell
dotnet test --configuration Release -- --filter-trait "Category=Integration"
```

When filtering a trait present in only one test project, the other project may
report zero matching tests. `dotnet test` treats this as a successful solution
run as long as another project ran matching tests.

Run output tests:

```powershell
dotnet test --configuration Release -- --filter-trait "Area=Output"
```

Run every currently implemented test:

```powershell
dotnet test --configuration Release -- --filter-not-trait "Status=TODO"
```

Run only unfinished test skeletons:

```powershell
dotnet test --configuration Release -- --filter-trait "Status=TODO"
```
