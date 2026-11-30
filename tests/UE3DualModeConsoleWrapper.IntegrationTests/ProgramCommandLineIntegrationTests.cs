using System.Runtime.Versioning;
using Xunit;

namespace UE3DualModeConsoleWrapper.IntegrationTests;

[SupportedOSPlatform("windows")]
[Trait("Category", "Integration")]
[Trait("Area", "CLI")]
public sealed class ProgramCommandLineIntegrationTests
{
    [Fact(Timeout = 30_000)]
    public async Task RequiresExecutableAndDelimiter()
    {
        _ = TestContext.Current.CancellationToken;
        var fakeUDK =
            IntegrationTestHarness.GetTestExecutable("FakeUDK.exe");

        await AssertParseFailureAsync(
            ["--"],
            "Option '--executable' is required.");
        await AssertParseFailureAsync(
            ["--executable", fakeUDK],
            "Specify '--' before target arguments.");
    }

    [Fact(Timeout = 30_000)]
    public async Task RejectsInvalidWrapperOptionBeforeStartingTarget()
    {
        _ = TestContext.Current.CancellationToken;
        var fakeUDK =
            IntegrationTestHarness.GetTestExecutable("FakeUDK.exe");

        await AssertParseFailureAsync(
            [
                "--executable",
                fakeUDK,
                "--not-a-wrapper-option",
                "--",
                "--help"
            ],
            "Only wrapper options may appear before '--'.");
    }

    [Fact(Timeout = 30_000)]
    public async Task SupportsHelpAndVersionWithoutStartingTarget()
    {
        _ = TestContext.Current.CancellationToken;
        var fakeUDK =
            IntegrationTestHarness.GetTestExecutable("FakeUDK.exe");
        var helpPath =
            IntegrationTestHarness.CreateMetadataPath("cli-help");
        var help = await IntegrationTestHarness.RunWrapperAsync(
            ["--executable", fakeUDK, "--help"],
            CreateMetadataEnvironment(helpPath));

        Assert.Equal(0, help.ExitCode);
        Assert.Contains("Usage:", help.Output, StringComparison.Ordinal);
        Assert.Contains(
            "--executable",
            help.Output,
            StringComparison.Ordinal);
        Assert.False(File.Exists(helpPath));

        var versionPath =
            IntegrationTestHarness.CreateMetadataPath("cli-version");
        var version = await IntegrationTestHarness.RunWrapperAsync(
            ["--version"],
            CreateMetadataEnvironment(versionPath));

        Assert.Equal(0, version.ExitCode);
        Assert.Matches(
            @"^\d+\.\d+\.\d+(?:[-+].*)?$",
            version.StandardOutput.Trim());
        Assert.False(File.Exists(versionPath));
    }

    [Fact(Timeout = 30_000)]
    public async Task PreservesAnEmptyTargetArgumentList()
    {
        _ = TestContext.Current.CancellationToken;
        var metadataPath =
            IntegrationTestHarness.CreateMetadataPath("cli-empty-arguments");
        var result = await IntegrationTestHarness.RunWrapperAsync(
            [
                "--executable",
                IntegrationTestHarness.GetTestExecutable("FakeUDK.exe"),
                "--"
            ],
            CreateMetadataEnvironment(metadataPath));

        var metadata =
            await IntegrationTestHarness.ReadCompletedMetadataAsync(
                metadataPath);

        Assert.Equal(0, result.ExitCode);
        Assert.Empty(metadata.Arguments);
    }

    [Fact(Timeout = 30_000)]
    public async Task PreservesExactTargetArgumentBoundaries()
    {
        _ = TestContext.Current.CancellationToken;
        var metadataPath =
            IntegrationTestHarness.CreateMetadataPath("cli-arguments");
        string[] targetArguments =
        [
            "",
            "-useunpublished",
            "--looks-like-wrapper-option",
            "--",
            "--help",
            "--version",
            "--no-color",
            "two words",
            "embedded\"quote",
            "embedded\ttab",
            "C:\\path ending in\\"
        ];

        var result = await IntegrationTestHarness.RunWrapperAsync(
            [
                "--executable",
                IntegrationTestHarness.GetTestExecutable("FakeUDK.exe"),
                "--",
                .. targetArguments
            ],
            CreateMetadataEnvironment(metadataPath));

        var metadata =
            await IntegrationTestHarness.ReadCompletedMetadataAsync(
                metadataPath);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(targetArguments, metadata.Arguments);
    }

    private static async Task AssertParseFailureAsync(
        IReadOnlyList<string> arguments,
        string expectedDiagnostic)
    {
        var metadataPath =
            IntegrationTestHarness.CreateMetadataPath("cli-parse-failure");
        var result = await IntegrationTestHarness.RunWrapperAsync(
            arguments,
            CreateMetadataEnvironment(metadataPath));

        Assert.Equal(ExitCode.UsageError, result.ExitCode);
        Assert.Contains(
            expectedDiagnostic,
            result.Output,
            StringComparison.Ordinal);
        Assert.False(
            File.Exists(metadataPath),
            $"FakeUDK started for invalid wrapper arguments: {metadataPath}");
    }

    private static IReadOnlyDictionary<string, string?> CreateMetadataEnvironment(
        string metadataPath) =>
        new Dictionary<string, string?>
        {
            [IntegrationTestHarness.FakeUDKMetadataPathEnvironmentVariable] =
                metadataPath
        };
}
