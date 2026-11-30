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
