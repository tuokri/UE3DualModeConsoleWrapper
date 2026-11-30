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

using System.Diagnostics;
using System.Runtime.Versioning;
using Xunit;

namespace UE3DualModeConsoleWrapper.IntegrationTests;

[SupportedOSPlatform("windows")]
[Trait("Category", "Integration")]
[Trait("Area", "Protocol")]
public sealed class DualModeProtocolIntegrationTests
{
    [Fact(Timeout = 30_000)]
    public async Task ForwardsArgumentsOutputAndExitCode()
    {
        _ = TestContext.Current.CancellationToken;
        var resultPath =
            IntegrationTestHarness.CreateMetadataPath("forwarding");
        var targetArguments = new[]
        {
            "--fake-metadata", resultPath,
            "--fake-delay-ms", "200",
            "--fake-close-delay-ms", "150",
            "--fake-exit-code", "7",
            "make",
            "-useunpublished"
        };

        var result =
            await IntegrationTestHarness.RunTargetWrapperAsync(targetArguments);
        var metadata =
            await IntegrationTestHarness.ReadCompletedMetadataAsync(resultPath);

        Assert.Equal(7, result.ExitCode);
        Assert.Contains("Log: Executing Class UnrealEd.MakeCommandlet", result.Output);
        Assert.Equal(targetArguments, metadata.Arguments);
        Assert.True(metadata.PipeConnected);
        Assert.True(metadata.PipeClosed);
        Assert.Equal(4, metadata.CompletedStages);
        Assert.Equal(200, metadata.SelectedDelayMilliseconds);
    }

    [Fact(Timeout = 30_000)]
    public async Task HandlesExitBeforePipeConnection()
    {
        _ = TestContext.Current.CancellationToken;
        var zeroResultPath =
            IntegrationTestHarness.CreateMetadataPath("no-connect-zero");
        var zero = await IntegrationTestHarness.RunTargetWrapperAsync(
            "--fake-no-connect",
            "--fake-metadata",
            zeroResultPath);

        var sevenResultPath =
            IntegrationTestHarness.CreateMetadataPath("no-connect-seven");
        var seven = await IntegrationTestHarness.RunTargetWrapperAsync(
            "--fake-no-connect",
            "--fake-exit-code",
            "7",
            "--fake-metadata",
            sevenResultPath);

        Assert.Equal(1, zero.ExitCode);
        Assert.Contains(
            "target exited without connecting",
            zero.Output,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(7, seven.ExitCode);
        Assert.Empty(seven.Output);
    }

    [Fact(Timeout = 30_000)]
    public async Task FakeUDKFallsBackToConsoleWhenPipeIsAbsent()
    {
        _ = TestContext.Current.CancellationToken;
        var resultPath =
            IntegrationTestHarness.CreateMetadataPath("standalone-fallback");
        var result = await IntegrationTestHarness.RunFakeUDKAsync(
            "--fake-delay-ms",
            "200",
            "--fake-metadata",
            resultPath,
            "make");
        var metadata =
            await IntegrationTestHarness.ReadCompletedMetadataAsync(resultPath);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains(
            "Log: Executing Class UnrealEd.MakeCommandlet",
            result.Output);
        Assert.True(metadata.UsedConsoleFallback);
        Assert.False(metadata.PipeConnected);
    }

    [Fact(Timeout = 30_000)]
    public async Task SupportsTwoStageConsoleInterruption()
    {
        _ = TestContext.Current.CancellationToken;
        var resultPath =
            IntegrationTestHarness.CreateMetadataPath("two-stage");
        using var wrapper =
            IntegrationTestHarness.StartTargetWrapperProcessGroup(
                "--fake-block",
                "--fake-descendant",
                "--fake-hold-after-shutdown",
                "--fake-metadata",
                resultPath);

        try
        {
            var connected = await IntegrationTestHarness.WaitForMetadataAsync(
                resultPath,
                value => value is
                {
                    EventsOpened: true,
                    PipeConnected: true,
                    ChildPid: not null,
                    ChildReadyPath: not null
                } &&
                         File.Exists(value.ChildReadyPath));
            var targetPid = connected.Pid;
            Debug.Assert(connected.ChildPid != null);
            var childPid = connected.ChildPid.Value;

            IntegrationTestHarness.SendCtrlBreakEvent(wrapper);
            _ = await IntegrationTestHarness.WaitForMetadataAsync(
                resultPath,
                value => value is { ShutdownRequested: true, State: "shutdown-held" });

            Assert.False(wrapper.HasExited);
            AssertProcessAlive(targetPid);
            AssertProcessAlive(childPid);

            IntegrationTestHarness.SendCtrlBreakEvent(wrapper);
            await wrapper.WaitForExitAsync(TestContext.Current.CancellationToken);

            Assert.Equal(ExitCode.Cancelled, wrapper.ExitCode);
            AssertProcessGone(targetPid);
            AssertProcessGone(childPid);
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

    [Fact(Timeout = 30_000)]
    public async Task SupportsForcedCancellationWhileConnecting()
    {
        _ = TestContext.Current.CancellationToken;
        var resultPath =
            IntegrationTestHarness.CreateMetadataPath(
                "forced-cancel-connecting");
        using var wrapper =
            IntegrationTestHarness.StartTargetWrapperProcessGroup(
                "--fake-connect-delay-ms",
                "10000",
                "--fake-metadata",
                resultPath);

        try
        {
            var metadata =
                await IntegrationTestHarness.WaitForMetadataAsync(
                    resultPath,
                    static value =>
                        value.State == "delaying-connection");
            Assert.Equal(
                "delaying-connection",
                metadata.State);

            IntegrationTestHarness.SendCtrlBreakEvent(wrapper);
            IntegrationTestHarness.SendCtrlBreakEvent(wrapper);
            await wrapper.WaitForExitAsync(
                TestContext.Current.CancellationToken);

            Assert.Equal(ExitCode.Cancelled, wrapper.ExitCode);
            AssertProcessGone(metadata.Pid);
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

    [Fact(Timeout = 30_000)]
    public async Task TerminatesStartedDescendants()
    {
        _ = TestContext.Current.CancellationToken;
        await VerifyAbruptJobCleanupAsync();
    }

    private static async Task VerifyAbruptJobCleanupAsync()
    {
        var resultPath =
            IntegrationTestHarness.CreateMetadataPath("abrupt-job-close");
        var wrapper = IntegrationTestHarness.StartTargetWrapper(
            "--fake-descendant",
            "--fake-block",
            "--fake-metadata",
            resultPath);

        try
        {
            var metadata =
                await IntegrationTestHarness.WaitForMetadataAsync(
                    resultPath,
                    value => value.ChildPid.HasValue);
            var parentPid = metadata.Pid;
            Debug.Assert(metadata.ChildPid != null);
            var childPid = metadata.ChildPid.Value;

            wrapper.Kill();
            await wrapper.WaitForExitAsync(TestContext.Current.CancellationToken);
            await Task.Delay(250, TestContext.Current.CancellationToken);

            AssertProcessGone(parentPid);
            AssertProcessGone(childPid);
        }
        finally
        {
            if (!wrapper.HasExited)
            {
                wrapper.Kill();
                await wrapper.WaitForExitAsync(TestContext.Current.CancellationToken);
            }
        }
    }

    private static void AssertProcessGone(int processId)
    {
        Process? process = null;
        try
        {
            process = Process.GetProcessById(processId);
        }
        catch (ArgumentException)
        {
        }

        Assert.True(
            process is null || process.HasExited,
            $"Process {processId} is still running.");
        process?.Dispose();
    }

    private static void AssertProcessAlive(int processId)
    {
        using var process = Process.GetProcessById(processId);
        Assert.False(process.HasExited, $"Process {processId} exited unexpectedly.");
    }
}