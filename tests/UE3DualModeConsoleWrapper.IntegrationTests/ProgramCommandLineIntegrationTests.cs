// Copyright (C) 2026 Tuomo Kriikkula
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU Affero General Public License as published
// by the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU Affero General Public License for more details.
//
// You should have received a copy of the GNU Affero General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.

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

    [Theory(Timeout = 30_000)]
    [InlineData(true, null)]
    [InlineData(false, "1")]
    public async Task DisablesColorFromOptionOrEnvironment(
        bool optionRequested,
        string? noColorEnvironment)
    {
        _ = TestContext.Current.CancellationToken;
        var metadataPath =
            IntegrationTestHarness.CreateMetadataPath("cli-no-color");
        string[] colorArguments =
            optionRequested ? ["--no-color"] : [];
        string[] wrapperArguments =
        [
            "--executable",
            IntegrationTestHarness.GetTestExecutable("FakeUDK.exe"),
            .. colorArguments,
            "--",
            "--fake-delay-ms",
            "200",
            "make"
        ];
        var result = await IntegrationTestHarness.RunWrapperAsync(
            wrapperArguments,
            new Dictionary<string, string?>
            {
                [IntegrationTestHarness.FakeUDKMetadataPathEnvironmentVariable] =
                    metadataPath,
                [ConsoleColorPolicy.NoColorEnvironmentVariable] =
                    noColorEnvironment
            });

        var metadata =
            await IntegrationTestHarness.ReadCompletedMetadataAsync(
                metadataPath);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["--fake-delay-ms", "200", "make"], metadata.Arguments);
        Assert.False(metadata.ShutdownRequested);
        Assert.Contains(
            "Log: Executing Class UnrealEd.MakeCommandlet",
            result.Output,
            StringComparison.Ordinal);
        Assert.DoesNotContain("`~[~`", result.Output, StringComparison.Ordinal);
    }

    [Theory(Timeout = 30_000)]
    [InlineData(0)]
    [InlineData(7)]
    public async Task PropagatesTargetExitCodes(int exitCode)
    {
        _ = TestContext.Current.CancellationToken;
        var result = await IntegrationTestHarness.RunTargetWrapperAsync(
            "--fake-delay-ms",
            "200",
            "--fake-exit-code",
            exitCode.ToString(),
            "make");

        Assert.Equal(exitCode, result.ExitCode);
        Assert.Contains(
            "Log: Executing Class UnrealEd.MakeCommandlet",
            result.Output,
            StringComparison.Ordinal);
    }

    [Fact(Timeout = 30_000)]
    public async Task MapsRuntimeFailuresToExitCode1()
    {
        _ = TestContext.Current.CancellationToken;
        var missingExecutable = Path.Combine(
            Path.GetTempPath(),
            Guid.NewGuid() + "-missing-FakeUDK.exe");
        var result = await IntegrationTestHarness.RunWrapperAsync(
            ["--executable", missingExecutable, "--"]);

        Assert.Equal(ExitCode.RuntimeError, result.ExitCode);
        Assert.Contains(
            "Failed to start the target process.",
            result.StandardError,
            StringComparison.Ordinal);
    }

    [Fact(Timeout = 30_000)]
    public async Task MapsProtocolFailuresToExitCode1()
    {
        _ = TestContext.Current.CancellationToken;
        var metadataPath =
            IntegrationTestHarness.CreateMetadataPath("cli-protocol-exit");
        var result = await IntegrationTestHarness.RunTargetWrapperAsync(
            "--fake-no-connect",
            "--fake-metadata",
            metadataPath);
        _ = await IntegrationTestHarness.WaitForMetadataAsync(
            metadataPath,
            static value => value.State == "exited-before-pipe");

        Assert.Equal(ExitCode.RuntimeError, result.ExitCode);
        Assert.Contains(
            "target exited without connecting",
            result.StandardError,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact(Timeout = 30_000)]
    public async Task MapsCancellationToExitCode130()
    {
        _ = TestContext.Current.CancellationToken;
        var metadataPath =
            IntegrationTestHarness.CreateMetadataPath("cli-cancel-exit");
        using var wrapper =
            IntegrationTestHarness.StartTargetWrapperProcessGroup(
                "--fake-block",
                "--fake-hold-after-shutdown",
                "--fake-metadata",
                metadataPath);

        try
        {
            _ = await IntegrationTestHarness.WaitForMetadataAsync(
                metadataPath,
                static value => value is
                {
                    EventsOpened: true,
                    PipeConnected: true,
                    State: "blocking-after-connect"
                });

            IntegrationTestHarness.SendCtrlBreakEvent(wrapper);
            _ = await IntegrationTestHarness.WaitForMetadataAsync(
                metadataPath,
                static value => value is
                {
                    ShutdownRequested: true,
                    State: "shutdown-held"
                });

            IntegrationTestHarness.SendCtrlBreakEvent(wrapper);
            await wrapper.WaitForExitAsync(
                TestContext.Current.CancellationToken);

            Assert.Equal(ExitCode.Cancelled, wrapper.ExitCode);
        }
        finally
        {
            if (!wrapper.HasExited)
            {
                wrapper.Kill();
                await wrapper.WaitForExitAsync(
                    TestContext.Current.CancellationToken);
            }
        }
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