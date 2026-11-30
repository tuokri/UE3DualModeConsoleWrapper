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

using System.Text;

namespace UE3DualModeConsoleWrapper.UnitTests;

public enum DualModeFailurePoint
{
    None,
    JobCreation,
    JobConfiguration,
    ProcessStartup,
    JobAssignment,
    ProcessObservation,
    PipeCreation,
    ProtocolEvents,
    Resume,
    Connection,
    Output
}

public enum DualModeCleanupFailurePoint
{
    None,
    SuspendedTermination,
    JobTermination,
    ExitWait
}

internal sealed class FakeDualModeLauncherRuntime : IDualModeLauncherRuntime
{
    internal FakeDualModeLauncherRuntime(
        DualModeFailurePoint failurePoint,
        Exception operationFailure,
        DualModeCleanupFailurePoint cleanupFailurePoint =
            DualModeCleanupFailurePoint.None,
        Exception? cleanupFailure = null)
    {
        FailurePoint = failurePoint;
        OperationFailure = operationFailure;
        CleanupFailurePoint = cleanupFailurePoint;
        CleanupFailure = cleanupFailure;
        Job = new FakeDualModeJobObject(this);
        Target = new FakeDualModeTargetProcess(this);
        Pipe = new FakeDualModeOutputPipe(this);
        ProtocolEvents = new FakeDualModeProtocolEvents();
    }

    internal DualModeFailurePoint FailurePoint { get; }

    internal Exception OperationFailure { get; }

    internal DualModeCleanupFailurePoint CleanupFailurePoint { get; }

    internal Exception? CleanupFailure { get; }

    internal FakeDualModeJobObject Job { get; }

    internal FakeDualModeTargetProcess Target { get; }

    internal FakeDualModeOutputPipe Pipe { get; }

    internal FakeDualModeProtocolEvents ProtocolEvents { get; }

    internal int CreateJobCalls { get; private set; }

    internal int StartCalls { get; private set; }

    internal int CreatePipeCalls { get; private set; }

    internal int CreateProtocolEventsCalls { get; private set; }

    public IDualModeJobObject CreateJobObject()
    {
        CreateJobCalls++;
        ThrowIf(DualModeFailurePoint.JobCreation);
        return Job;
    }

    public IDualModeTargetProcess StartSuspended(
        string applicationPath,
        string workingDirectory,
        string[] arguments)
    {
        StartCalls++;
        ThrowIf(DualModeFailurePoint.ProcessStartup);
        return Target;
    }

    public IDualModeOutputPipe CreateOutputPipe(uint processId)
    {
        CreatePipeCalls++;
        ThrowIf(DualModeFailurePoint.PipeCreation);
        return Pipe;
    }

    public IDualModeProtocolEvents CreateProtocolEvents(uint processId)
    {
        CreateProtocolEventsCalls++;
        ThrowIf(DualModeFailurePoint.ProtocolEvents);
        return ProtocolEvents;
    }

    internal void ThrowIf(DualModeFailurePoint failurePoint)
    {
        if (FailurePoint == failurePoint)
        {
            throw OperationFailure;
        }
    }

    internal void ThrowCleanupIf(DualModeCleanupFailurePoint failurePoint)
    {
        if (CleanupFailurePoint == failurePoint)
        {
            throw CleanupFailure ??
                  new InvalidOperationException("Cleanup failure.");
        }
    }
}

internal sealed class FakeDualModeJobObject(
    FakeDualModeLauncherRuntime runtime) : IDualModeJobObject
{
    internal bool Disposed { get; private set; }

    internal int ConfigureCalls { get; private set; }

    internal int AssignCalls { get; private set; }

    internal int TerminateCalls { get; private set; }

    internal List<int> TerminationExitCodes { get; } = [];

    public void Configure()
    {
        ConfigureCalls++;
        runtime.ThrowIf(DualModeFailurePoint.JobConfiguration);
    }

    public void Assign(IDualModeTargetProcess target)
    {
        AssignCalls++;
        runtime.ThrowIf(DualModeFailurePoint.JobAssignment);
    }

    public void Terminate(int exitCode)
    {
        TerminateCalls++;
        TerminationExitCodes.Add(exitCode);
        runtime.ThrowCleanupIf(
            DualModeCleanupFailurePoint.JobTermination);
        runtime.Target.CompleteExit(exitCode);
    }

    public void Dispose() => Disposed = true;
}

internal sealed class FakeDualModeTargetProcess(
    FakeDualModeLauncherRuntime runtime) : IDualModeTargetProcess
{
    private readonly TaskCompletionSource<int> _exit =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly TaskCompletionSource _resumed =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public uint ProcessId => 1234;

    public bool HasExited => _exit.Task.IsCompleted;

    internal bool Disposed { get; private set; }

    internal int ObserveCalls { get; private set; }

    internal int WaitForExitCalls { get; private set; }

    internal int WaitForTerminationCalls { get; private set; }

    internal int ResumeCalls { get; private set; }

    internal int TerminateCalls { get; private set; }

    internal int QueueMainWindowCloseCalls { get; private set; }

    internal List<int> TerminationExitCodes { get; } = [];

    internal Task Resumed => _resumed.Task;

    public void Observe()
    {
        ObserveCalls++;
        runtime.ThrowIf(DualModeFailurePoint.ProcessObservation);
    }

    public Task<int> WaitForExitAsync(CancellationToken cancellationToken)
    {
        WaitForExitCalls++;
        return _exit.Task.WaitAsync(cancellationToken);
    }

    public async Task WaitForTerminationAsync()
    {
        WaitForTerminationCalls++;
        runtime.ThrowCleanupIf(DualModeCleanupFailurePoint.ExitWait);
        _ = await _exit.Task;
    }

    public void Resume()
    {
        ResumeCalls++;
        runtime.ThrowIf(DualModeFailurePoint.Resume);
        _resumed.TrySetResult();
    }

    public void Terminate(int exitCode)
    {
        TerminateCalls++;
        TerminationExitCodes.Add(exitCode);
        runtime.ThrowCleanupIf(
            DualModeCleanupFailurePoint.SuspendedTermination);
        CompleteExit(exitCode);
    }

    public void QueueMainWindowClose() => QueueMainWindowCloseCalls++;

    internal void CompleteExit(int exitCode) =>
        _exit.TrySetResult(exitCode);

    public void Dispose() => Disposed = true;
}

internal sealed class FakeDualModeOutputPipe(
    FakeDualModeLauncherRuntime runtime) : IDualModeOutputPipe
{
    private readonly MemoryStream _stream = new(
        new UnicodeEncoding(
                bigEndian: false,
                byteOrderMark: false,
                throwOnInvalidBytes: true)
            .GetBytes("output"));

    public bool IsConnected { get; private set; }

    public Stream Stream => _stream;

    internal bool Disposed { get; private set; }

    internal int WaitForConnectionCalls { get; private set; }

    public Task WaitForConnectionAsync(CancellationToken cancellationToken)
    {
        WaitForConnectionCalls++;
        if (runtime.FailurePoint == DualModeFailurePoint.Connection)
        {
            return Task.FromException(runtime.OperationFailure);
        }

        IsConnected = true;
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        Disposed = true;
        await _stream.DisposeAsync();
    }
}

internal sealed class FakeDualModeProtocolEvents : IDualModeProtocolEvents
{
    internal bool Disposed { get; private set; }

    internal int ShutdownSignals { get; private set; }

    public void SignalShutdown() => ShutdownSignals++;

    public void Dispose() => Disposed = true;
}

internal sealed class FakeDualModeOutput : IDualModeOutput
{
    internal Exception? WriteFailure { get; init; }

    internal Action? BeforeWrite { get; init; }

    public bool IsRedirected => false;

    public List<ConsoleColor> ForegroundColors { get; } = [];

    public int ResetCount { get; private set; }

    public int FlushCount { get; private set; }

    public StringBuilder Text { get; } = new();

    public void Write(ReadOnlySpan<char> text)
    {
        BeforeWrite?.Invoke();
        if (WriteFailure is not null)
        {
            throw WriteFailure;
        }

        Text.Append(text);
    }

    public void SetForegroundColor(ConsoleColor color) =>
        ForegroundColors.Add(color);

    public void ResetColor() => ResetCount++;

    public void Flush() => FlushCount++;
}