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

namespace UE3DualModeConsoleWrapper.UnitTests;

[SupportedOSPlatform("windows")]
[Trait("Category", "Unit")]
[Trait("Area", "Lifecycle")]
public sealed class DualModeLauncherLifecycleTests
{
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

    [Fact]
    [Trait("Status", "TODO")]
    public void CleansUpStartupAndRuntimeFailures()
    {
        // TODO: Cover start, job assignment, resume, pipe, and cleanup failures.
        Assert.Fail("TODO: Verify lifecycle failure cleanup.");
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