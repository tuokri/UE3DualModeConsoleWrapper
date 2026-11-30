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

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace UE3DualModeConsoleWrapper;

internal interface IDualModeLauncherRuntime
{
    IDualModeJobObject CreateJobObject();

    IDualModeTargetProcess StartSuspended(
        string applicationPath,
        string workingDirectory,
        string[] arguments);

    IDualModeOutputPipe CreateOutputPipe(uint processId);

    IDualModeProtocolEvents CreateProtocolEvents(uint processId);
}

internal interface IDualModeJobObject : IDisposable
{
    void Configure();

    void Assign(IDualModeTargetProcess target);

    void Terminate(int exitCode);
}

internal interface IDualModeTargetProcess : IDisposable
{
    uint ProcessId { get; }

    bool HasExited { get; }

    void Observe();

    Task<int> WaitForExitAsync(CancellationToken cancellationToken);

    Task WaitForTerminationAsync();

    void Resume();

    void Terminate(int exitCode);

    void QueueMainWindowClose();
}

internal interface IDualModeOutputPipe : IAsyncDisposable
{
    bool IsConnected { get; }

    Stream Stream { get; }

    Task WaitForConnectionAsync(CancellationToken cancellationToken);
}

internal interface IDualModeProtocolEvents : IDisposable
{
    void SignalShutdown();
}

[SupportedOSPlatform("windows")]
internal sealed class WindowsDualModeLauncherRuntime : IDualModeLauncherRuntime
{
    private const uint CreateSuspended = 0x00000004;

    internal static WindowsDualModeLauncherRuntime Instance { get; } = new();

    public IDualModeJobObject CreateJobObject()
    {
        var handle = NativeMethods.CreateJobObject(
            jobAttributes: nint.Zero,
            name: null);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "Failed to create the target Job Object.");
        }

        return new WindowsDualModeJobObject(handle);
    }

    public unsafe IDualModeTargetProcess StartSuspended(
        string applicationPath,
        string workingDirectory,
        string[] arguments)
    {
        var commandLine =
            NativeProcessCommandLine.Build(applicationPath, arguments);
        char[] commandLineBuffer = [.. commandLine, '\0'];
        var startupInfo = new NativeMethods.StartupInfo
        {
            Size = checked((uint)Marshal.SizeOf<NativeMethods.StartupInfo>())
        };
        NativeMethods.ProcessInformation processInformation;

        fixed (char* commandLinePointer = commandLineBuffer)
        {
            var started = NativeMethods.CreateProcess(
                applicationPath,
                commandLinePointer,
                nint.Zero,
                nint.Zero,
                inheritHandles: false,
                CreateSuspended,
                nint.Zero,
                workingDirectory,
                ref startupInfo,
                out processInformation);
            if (!started)
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "Failed to start the target process.");
            }
        }

        return new WindowsDualModeTargetProcess(
            new SafeProcessHandle(processInformation.Process, ownsHandle: true),
            new SafeWaitHandle(processInformation.Thread, ownsHandle: true),
            processInformation.ProcessId);
    }

    public IDualModeOutputPipe CreateOutputPipe(uint processId) =>
        new WindowsDualModeOutputPipe(
            new NamedPipeServerStream(
                processId.ToString(CultureInfo.InvariantCulture) + "cout",
                PipeDirection.In,
                maxNumberOfServerInstances: 1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                inBufferSize: 1024,
                outBufferSize: 1024));

    public IDualModeProtocolEvents CreateProtocolEvents(uint processId) =>
        DualModeProtocolEvents.Create(processId);
}

[SupportedOSPlatform("windows")]
internal sealed class WindowsDualModeJobObject(
    SafeFileHandle handle) : IDualModeJobObject
{
    public void Configure()
    {
        var information = new NativeMethods.JobObjectExtendedLimitInformation
        {
            BasicLimitInformation = new NativeMethods.JobObjectBasicLimitInformation
            {
                LimitFlags = NativeMethods.JobObjectLimitKillOnJobClose
            }
        };
        if (!NativeMethods.SetInformationJobObject(
                handle,
                NativeMethods.JobObjectInfoClassExtendedLimitInformation,
                ref information,
                checked((uint)Marshal.SizeOf<NativeMethods.JobObjectExtendedLimitInformation>())))
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "Failed to configure the target Job Object.");
        }
    }

    public void Assign(IDualModeTargetProcess target)
    {
        if (target is not WindowsDualModeTargetProcess windowsTarget)
        {
            throw new ArgumentException(
                "The target process was not created by the Windows runtime.",
                nameof(target));
        }

        if (!NativeMethods.AssignProcessToJobObject(
                handle,
                windowsTarget.ProcessHandle))
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "Failed to assign the suspended target process to the Job Object.");
        }
    }

    public void Terminate(int exitCode)
    {
        if (!NativeMethods.TerminateJobObject(
                handle,
                checked((uint)exitCode)))
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "Failed to terminate the target Job Object.");
        }
    }

    public void Dispose() => handle.Dispose();
}

[SupportedOSPlatform("windows")]
internal sealed class WindowsDualModeTargetProcess(
    SafeProcessHandle processHandle,
    SafeWaitHandle threadHandle,
    uint processId) : IDualModeTargetProcess
{
    private Process? _process;

    public uint ProcessId { get; } = processId;

    public bool HasExited =>
        NativeMethods.WaitForSingleObject(
            ProcessHandle.DangerousGetHandle(),
            milliseconds: 0) == 0;

    internal SafeProcessHandle ProcessHandle { get; } = processHandle;

    public void Observe()
    {
        _process ??= Process.GetProcessById(checked((int)ProcessId));
    }

    public async Task<int> WaitForExitAsync(
        CancellationToken cancellationToken)
    {
        var process = _process ??
                      throw new InvalidOperationException(
                          "The target process is not being observed.");
        await process.WaitForExitAsync(cancellationToken);
        return process.ExitCode;
    }

    public async Task WaitForTerminationAsync()
    {
        if (_process is not null)
        {
            await _process.WaitForExitAsync();
            return;
        }

        var waitResult = NativeMethods.WaitForSingleObject(
            ProcessHandle.DangerousGetHandle(),
            milliseconds: uint.MaxValue);
        if (waitResult == uint.MaxValue)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "Failed to wait for the target process to exit.");
        }
    }

    public void Resume()
    {
        var previousSuspendCount = NativeMethods.ResumeThread(
            threadHandle.DangerousGetHandle());
        if (previousSuspendCount == uint.MaxValue)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "Failed to resume the target process.");
        }

        threadHandle.Dispose();
    }

    public void Terminate(int exitCode)
    {
        if (!NativeMethods.TerminateProcess(
                ProcessHandle.DangerousGetHandle(),
                checked((uint)exitCode)))
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "Failed to terminate the suspended target process.");
        }
    }

    public void QueueMainWindowClose()
    {
        _ = Task.Run(() =>
        {
            try
            {
                _process?.CloseMainWindow();
            }
            catch (InvalidOperationException)
            {
            }
        });
    }

    public void Dispose()
    {
        _process?.Dispose();
        threadHandle.Dispose();
        ProcessHandle.Dispose();
    }
}

internal sealed class WindowsDualModeOutputPipe(
    NamedPipeServerStream pipe) : IDualModeOutputPipe
{
    public bool IsConnected => pipe.IsConnected;

    public Stream Stream => pipe;

    public Task WaitForConnectionAsync(CancellationToken cancellationToken) =>
        pipe.WaitForConnectionAsync(cancellationToken);

    public ValueTask DisposeAsync() => pipe.DisposeAsync();
}