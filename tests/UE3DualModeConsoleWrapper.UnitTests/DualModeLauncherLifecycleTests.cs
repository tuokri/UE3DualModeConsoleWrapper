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
using System.ComponentModel;
using Xunit;

namespace UE3DualModeConsoleWrapper.UnitTests;

[SupportedOSPlatform("windows")]
[Trait("Category", "Unit")]
[Trait("Area", "Lifecycle")]
public sealed class DualModeLauncherLifecycleTests
{
    [Theory]
    [InlineData(null, "ComWrapperShutdown")]
    [InlineData("", "ComWrapperShutdown")]
    [InlineData(" ", "ComWrapperShutdown")]
    [InlineData("ComWrapperShutdown.Test.abc123", "ComWrapperShutdown.Test.abc123")]
    public void ResolvesShutdownEventName(
        string? configuredName,
        string expected)
    {
        Assert.Equal(
            expected,
            DualModeProtocolEvents.GetShutdownEventName(configuredName));
    }

    [Fact]
    public void CreatesManualResetProtocolEvents()
    {
        const uint processId = 0x12345678;
        Assert.Equal(
            "dualmode_die_event305419896",
            DualModeProtocolEvents.GetOutputClosedEventName(processId));
        Assert.Equal(
            "ComWrapperShutdown",
            DualModeProtocolEvents.ShutdownEventName);

        var suffix = Guid.NewGuid().ToString("N");
        var outputClosedEventName = "dual-mode-output-" + suffix;
        var shutdownEventName = "dual-mode-shutdown-" + suffix;
        using var events = DualModeProtocolEvents.Create(
            outputClosedEventName,
            shutdownEventName);

        AssertManualReset(events.OutputClosed, outputClosedEventName);
        AssertManualReset(events.Shutdown, shutdownEventName);
    }

    [Fact]
    public void FirstSignalUsesCooperativeShutdownAndKeepsDraining()
    {
        var gracefulCount = 0;
        var forcedCount = 0;
        var messages = new List<string>();
        var controller = new ConsoleInterruptController(
            () => gracefulCount++,
            () => forcedCount++,
            messages.Add);

        controller.HandleInterrupt();

        Assert.True(controller.ShutdownRequested);
        Assert.Equal(1, gracefulCount);
        Assert.Equal(0, forcedCount);
        Assert.Equal(
            ["Exiting... Press Ctrl+C again to force exit."],
            messages);
    }

    [Fact]
    public void SecondSignalTerminatesJobIdempotently()
    {
        var gracefulCount = 0;
        var forcedCount = 0;
        var messages = new List<string>();
        var controller = new ConsoleInterruptController(
            () => gracefulCount++,
            () => forcedCount++,
            messages.Add);

        controller.HandleInterrupt();
        controller.HandleInterrupt();
        controller.HandleInterrupt();

        Assert.Equal(1, gracefulCount);
        Assert.Equal(1, forcedCount);
        Assert.Equal(
            [
                "Exiting... Press Ctrl+C again to force exit.",
                "Forcing exit..."
            ],
            messages);
    }

    public static TheoryData<DualModeFailurePoint> SetupFailureCases => new()
    {
        DualModeFailurePoint.JobCreation,
        DualModeFailurePoint.JobConfiguration,
        DualModeFailurePoint.ProcessStartup,
        DualModeFailurePoint.JobAssignment,
        DualModeFailurePoint.ProcessObservation,
        DualModeFailurePoint.PipeCreation,
        DualModeFailurePoint.ProtocolEvents,
        DualModeFailurePoint.Resume
    };

    [Theory]
    [MemberData(nameof(SetupFailureCases))]
    public async Task CleansUpSetupFailures(DualModeFailurePoint failurePoint)
    {
        var operationFailure = new InvalidOperationException(
            $"Injected {failurePoint} failure.");
        var runtime = new FakeDualModeLauncherRuntime(
            failurePoint,
            operationFailure);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(
            runtime,
            cancellationToken:
            TestContext.Current.CancellationToken));

        Assert.Same(operationFailure, failure);
        AssertSetupCleanup(runtime, failurePoint);
    }

    [Fact]
    public async Task TerminatesSuspendedTargetWhenAssignmentRacesCancellation()
    {
        var operationFailure =
            new InvalidOperationException("Injected assignment failure.");
        var runtime = new FakeDualModeLauncherRuntime(
            DualModeFailurePoint.JobAssignment,
            operationFailure);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(
            runtime,
            cancellationToken: cancellation.Token));

        Assert.Same(operationFailure, failure);
        Assert.Equal(0, runtime.Job.TerminateCalls);
        Assert.Equal(1, runtime.Target.TerminateCalls);
        Assert.Equal(
            [ExitCode.Cancelled],
            runtime.Target.TerminationExitCodes);
        Assert.Equal(1, runtime.Target.WaitForTerminationCalls);
        Assert.True(runtime.Job.Disposed);
        Assert.True(runtime.Target.Disposed);
    }

    public static TheoryData<DualModeFailurePoint> RuntimeFailureCases => new()
    {
        DualModeFailurePoint.Connection,
        DualModeFailurePoint.Output
    };

    [Theory]
    [MemberData(nameof(RuntimeFailureCases))]
    public async Task CleansUpRuntimeFailures(
        DualModeFailurePoint failurePoint)
    {
        var operationFailure = new IOException(
            $"Injected {failurePoint} failure.");
        var runtime = new FakeDualModeLauncherRuntime(
            failurePoint,
            operationFailure);
        var output = new FakeDualModeOutput
        {
            WriteFailure = failurePoint == DualModeFailurePoint.Output
                ? operationFailure
                : null
        };

        var failure = await Assert.ThrowsAsync<IOException>(() => RunAsync(
            runtime,
            output,
            TestContext.Current.CancellationToken));

        Assert.Same(operationFailure, failure);
        AssertRuntimeCleanup(runtime);
    }

    public static TheoryData<
        DualModeFailurePoint,
        DualModeCleanupFailurePoint> CleanupFailureCases => new()
    {
        {
            DualModeFailurePoint.JobAssignment,
            DualModeCleanupFailurePoint.SuspendedTermination
        },
        {
            DualModeFailurePoint.Connection,
            DualModeCleanupFailurePoint.JobTermination
        },
        {
            DualModeFailurePoint.Output,
            DualModeCleanupFailurePoint.ExitWait
        }
    };

    [Theory]
    [MemberData(nameof(CleanupFailureCases))]
    public async Task ReportsOperationAndCleanupFailures(
        DualModeFailurePoint failurePoint,
        DualModeCleanupFailurePoint cleanupFailurePoint)
    {
        var operationFailure = new InvalidOperationException(
            $"Injected {failurePoint} failure.");
        var cleanupFailure = new Win32Exception(
            $"Injected {cleanupFailurePoint} failure.");
        var runtime = new FakeDualModeLauncherRuntime(
            failurePoint,
            operationFailure,
            cleanupFailurePoint,
            cleanupFailure);
        var output = new FakeDualModeOutput
        {
            WriteFailure = failurePoint == DualModeFailurePoint.Output
                ? operationFailure
                : null
        };

        var failure = await Assert.ThrowsAsync<AggregateException>(() => RunAsync(
            runtime,
            output,
            TestContext.Current.CancellationToken));

        Assert.Equal(
            [operationFailure, cleanupFailure],
            failure.InnerExceptions);
        Assert.True(runtime.Job.Disposed);
        Assert.True(runtime.Target.Disposed);
        if (runtime.CreatePipeCalls > 0 &&
            failurePoint is not DualModeFailurePoint.PipeCreation)
        {
            Assert.True(runtime.Pipe.Disposed);
        }

        if (runtime.CreateProtocolEventsCalls > 0 &&
            failurePoint is not DualModeFailurePoint.ProtocolEvents)
        {
            Assert.True(runtime.ProtocolEvents.Disposed);
        }
    }

    [Fact]
    public async Task PreservesOutputFailureWhenTargetExitedDuringCleanup()
    {
        var operationFailure = new IOException("Injected output failure.");
        var cleanupFailure =
            new Win32Exception("Injected post-exit termination failure.");
        var runtime = new FakeDualModeLauncherRuntime(
            DualModeFailurePoint.Output,
            operationFailure,
            DualModeCleanupFailurePoint.JobTermination,
            cleanupFailure);
        var output = new FakeDualModeOutput
        {
            BeforeWrite = () => runtime.Target.CompleteExit(0),
            WriteFailure = operationFailure
        };

        var failure = await Assert.ThrowsAsync<IOException>(() => RunAsync(
            runtime,
            output,
            TestContext.Current.CancellationToken));

        Assert.Same(operationFailure, failure);
        Assert.Equal(1, runtime.Job.TerminateCalls);
        Assert.Equal(1, runtime.Target.WaitForTerminationCalls);
        Assert.True(runtime.Job.Disposed);
        Assert.True(runtime.Target.Disposed);
        Assert.True(runtime.Pipe.Disposed);
        Assert.True(runtime.ProtocolEvents.Disposed);
    }

    [Fact]
    public async Task DoesNotRepeatForcedTerminationDuringCancellationCleanup()
    {
        var runtime = new FakeDualModeLauncherRuntime(
            DualModeFailurePoint.None,
            new InvalidOperationException("Unexpected operation failure."));
        using var cancellation = CancellationTokenSource
            .CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var run = RunAsync(
            runtime,
            new FakeDualModeOutput(),
            cancellation.Token);
        await runtime.Target.Resumed;
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        Assert.Equal(1, runtime.Job.TerminateCalls);
        Assert.Equal(
            [ExitCode.Cancelled],
            runtime.Job.TerminationExitCodes);
        Assert.Equal(0, runtime.Target.TerminateCalls);
        Assert.Equal(1, runtime.Target.WaitForTerminationCalls);
        Assert.True(runtime.Job.Disposed);
        Assert.True(runtime.Target.Disposed);
        Assert.True(runtime.Pipe.Disposed);
        Assert.True(runtime.ProtocolEvents.Disposed);
    }

    [Fact(Timeout = 30_000)]
    public async Task ReportsForcedTerminationFailureDuringCancellation()
    {
        var cleanupFailure =
            new Win32Exception("Injected forced termination failure.");
        var runtime = new FakeDualModeLauncherRuntime(
            DualModeFailurePoint.None,
            new InvalidOperationException("Unexpected operation failure."),
            DualModeCleanupFailurePoint.JobTermination,
            cleanupFailure);
        using var cancellation = CancellationTokenSource
            .CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var run = RunAsync(
            runtime,
            new FakeDualModeOutput(),
            cancellation.Token);
        await runtime.Target.Resumed;
        await cancellation.CancelAsync();

        var failure = await Assert.ThrowsAsync<AggregateException>(() => run);
        var innerExceptions = failure.Flatten().InnerExceptions;

        Assert.Contains(
            innerExceptions,
            static exception => exception is OperationCanceledException);
        Assert.Contains(cleanupFailure, innerExceptions);
        Assert.InRange(runtime.Job.TerminateCalls, 1, 2);
        Assert.All(
            runtime.Job.TerminationExitCodes,
            static exitCode => Assert.Equal(ExitCode.Cancelled, exitCode));
        Assert.True(runtime.Job.Disposed);
        Assert.True(runtime.Target.Disposed);
        Assert.True(runtime.Pipe.Disposed);
        Assert.True(runtime.ProtocolEvents.Disposed);
    }

    private static Task<int> RunAsync(
        FakeDualModeLauncherRuntime runtime,
        IDualModeOutput? output = null,
        CancellationToken cancellationToken = default) =>
        DualModeLauncher.RunAsync(
            "fake-target.exe",
            Environment.CurrentDirectory,
            [],
            noColor: true,
            runtime,
            output,
            registerWithConsole: false,
            cancellationToken);

    private static void AssertSetupCleanup(
        FakeDualModeLauncherRuntime runtime,
        DualModeFailurePoint failurePoint)
    {
        Assert.Equal(
            failurePoint == DualModeFailurePoint.JobCreation ? 0 : 1,
            runtime.Job.ConfigureCalls);

        var targetStarted = failurePoint is not (
            DualModeFailurePoint.JobCreation or
            DualModeFailurePoint.JobConfiguration or
            DualModeFailurePoint.ProcessStartup);
        Assert.Equal(targetStarted, runtime.Target.ResumeCalls > 0 ||
                                    runtime.Target.TerminateCalls > 0 ||
                                    runtime.Target.ObserveCalls > 0);

        if (failurePoint == DualModeFailurePoint.JobCreation)
        {
            Assert.False(runtime.Job.Disposed);
        }
        else
        {
            Assert.True(runtime.Job.Disposed);
        }

        if (!targetStarted)
        {
            Assert.Equal(0, runtime.Target.TerminateCalls);
            Assert.Equal(0, runtime.Target.WaitForTerminationCalls);
            return;
        }

        Assert.Equal(1, runtime.Target.TerminateCalls);
        Assert.Equal(
            [ExitCode.RuntimeError],
            runtime.Target.TerminationExitCodes);
        Assert.Equal(1, runtime.Target.WaitForTerminationCalls);
        Assert.Equal(0, runtime.Job.TerminateCalls);
        Assert.True(runtime.Job.Disposed);
        Assert.True(runtime.Target.Disposed);

        var pipeAcquired = failurePoint is
            DualModeFailurePoint.ProtocolEvents or
            DualModeFailurePoint.Resume;
        Assert.Equal(pipeAcquired, runtime.Pipe.Disposed);

        Assert.Equal(
            failurePoint == DualModeFailurePoint.Resume,
            runtime.ProtocolEvents.Disposed);
    }

    private static void AssertRuntimeCleanup(
        FakeDualModeLauncherRuntime runtime)
    {
        Assert.Equal(1, runtime.Target.ResumeCalls);
        Assert.Equal(0, runtime.Target.TerminateCalls);
        Assert.Equal(1, runtime.Job.TerminateCalls);
        Assert.Equal(
            [ExitCode.RuntimeError],
            runtime.Job.TerminationExitCodes);
        Assert.Equal(1, runtime.Target.WaitForTerminationCalls);
        Assert.True(runtime.Job.Disposed);
        Assert.True(runtime.Target.Disposed);
        Assert.True(runtime.Pipe.Disposed);
        Assert.True(runtime.ProtocolEvents.Disposed);
    }

    private static void AssertManualReset(
        EventWaitHandle waitHandle,
        string eventName)
    {
        using var observer = EventWaitHandle.OpenExisting(eventName);
        Assert.False(observer.WaitOne(0));

        waitHandle.Set();
        Assert.True(observer.WaitOne(0));
        Assert.True(observer.WaitOne(0));

        waitHandle.Reset();
        Assert.False(observer.WaitOne(0));
    }
}