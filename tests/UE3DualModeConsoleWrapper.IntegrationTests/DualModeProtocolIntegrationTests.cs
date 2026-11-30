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
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace UE3DualModeConsoleWrapper.IntegrationTests;

[SupportedOSPlatform("windows")]
[Trait("Category", "Integration")]
[Trait("Area", "Protocol")]
public sealed partial class DualModeProtocolIntegrationTests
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
        using var wrapper = StartWrapperProcessGroup(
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

            GenerateConsoleCtrlEvent(CtrlBreakEvent, (uint)wrapper.Id);
            _ = await IntegrationTestHarness.WaitForMetadataAsync(
                resultPath,
                value => value is { ShutdownRequested: true, State: "shutdown-held" });

            Assert.False(wrapper.HasExited);
            AssertProcessAlive(targetPid);
            AssertProcessAlive(childPid);

            GenerateConsoleCtrlEvent(CtrlBreakEvent, (uint)wrapper.Id);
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

    private static Process StartWrapperProcessGroup(params string[] targetArguments)
    {
        var wrapperPath =
            IntegrationTestHarness.GetTestExecutable(
                "UE3DualModeConsoleWrapper.exe");
        var commandLine = NativeProcessCommandLine.Build(
            wrapperPath,
            [
                "--executable",
                IntegrationTestHarness.GetTestExecutable("FakeUDK.exe"),
                "--",
                .. targetArguments
            ]);
        var commandLineBuffer = (commandLine + '\0').ToCharArray();
        var startupInfo = new StartupInfo
        {
            Size = checked((uint)Marshal.SizeOf<StartupInfo>())
        };

        unsafe
        {
            fixed (char* commandLinePointer = commandLineBuffer)
            {
                if (!CreateProcess(
                        wrapperPath,
                        commandLinePointer,
                        nint.Zero,
                        nint.Zero,
                        inheritHandles: false,
                        CreateNewProcessGroup,
                        nint.Zero,
                        AppContext.BaseDirectory,
                        ref startupInfo,
                        out var processInformation))
                {
                    throw new Win32Exception(
                        Marshal.GetLastPInvokeError(),
                        "Failed to start wrapper process group.");
                }

                using var threadHandle = new SafeWaitHandle(
                    processInformation.Thread,
                    ownsHandle: true);
                var processHandle = new SafeWaitHandle(
                    processInformation.Process,
                    ownsHandle: true);
                try
                {
                    return Process.GetProcessById(
                        checked((int)processInformation.ProcessId));
                }
                finally
                {
                    processHandle.Dispose();
                }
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

    private const uint CreateNewProcessGroup = 0x00000200;
    private const uint CtrlBreakEvent = 1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public uint Size;
        public nint Reserved;
        public nint Desktop;
        public nint Title;
        public uint X;
        public uint Y;
        public uint XSize;
        public uint YSize;
        public uint XCountChars;
        public uint YCountChars;
        public uint FillAttribute;
        public uint Flags;
        public ushort ShowWindow;
        public ushort Reserved2Size;
        public nint Reserved2;
        public nint StandardInput;
        public nint StandardOutput;
        public nint StandardError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process;
        public nint Thread;
        public uint ProcessId;
        public uint ThreadId;
    }

    [LibraryImport(
        "kernel32.dll",
        EntryPoint = "CreateProcessW",
        StringMarshalling = StringMarshalling.Utf16,
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CreateProcess(
        string applicationName,
        char* commandLine,
        nint processAttributes,
        nint threadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandles,
        uint creationFlags,
        nint environment,
        string currentDirectory,
        ref StartupInfo startupInfo,
        out ProcessInformation processInformation);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GenerateConsoleCtrlEvent(
        uint ctrlEvent,
        uint processGroupId);
}