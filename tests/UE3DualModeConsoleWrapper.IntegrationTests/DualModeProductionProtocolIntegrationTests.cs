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

[CollectionDefinition(
    ProductionProtocolEventCollection.Name,
    DisableParallelization = true)]
public sealed class ProductionProtocolEventCollection
{
    public const string Name = "Production protocol event";
}

[SupportedOSPlatform("windows")]
[Collection(ProductionProtocolEventCollection.Name)]
[Trait("Category", "Integration")]
[Trait("Area", "Protocol")]
public sealed class DualModeProductionProtocolIntegrationTests
{
    [Fact(Timeout = 30_000)]
    public async Task SupportsTwoStageConsoleInterruption()
    {
        _ = TestContext.Current.CancellationToken;
        var resultPath =
            IntegrationTestHarness.CreateMetadataPath("two-stage");
        using var wrapper =
            IntegrationTestHarness
                .StartTargetWrapperProcessGroupWithProductionEvent(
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
            Assert.Equal(
                DualModeProtocolEvents.ShutdownEventName,
                connected.ShutdownEventName);
            var targetPid = connected.Pid;
            Debug.Assert(connected.ChildPid != null);
            var childPid = connected.ChildPid.Value;

            IntegrationTestHarness.SendCtrlBreakEvent(wrapper);
            _ = await IntegrationTestHarness.WaitForMetadataAsync(
                resultPath,
                value => value is
                {
                    ShutdownRequested: true,
                    State: "shutdown-held"
                });

            Assert.False(wrapper.HasExited);
            AssertProcessAlive(targetPid);
            AssertProcessAlive(childPid);

            IntegrationTestHarness.SendCtrlBreakEvent(wrapper);
            await wrapper.WaitForExitAsync(
                TestContext.Current.CancellationToken);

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
        Assert.False(
            process.HasExited,
            $"Process {processId} exited unexpectedly.");
    }
}