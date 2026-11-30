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
using System.Runtime.ExceptionServices;
using System.Runtime.Versioning;

namespace UE3DualModeConsoleWrapper;

[SupportedOSPlatform("windows")]
internal static class DualModeLauncher
{
    public static Task<int> RunAsync(
        string applicationPath,
        string workingDirectory,
        string[] arguments,
        bool noColor,
        CancellationToken cancellationToken) =>
        RunAsync(
            applicationPath,
            workingDirectory,
            arguments,
            noColor,
            WindowsDualModeLauncherRuntime.Instance,
            outputSink: null,
            registerWithConsole: true,
            cancellationToken);

    internal static async Task<int> RunAsync(
        string applicationPath,
        string workingDirectory,
        string[] arguments,
        bool noColor,
        IDualModeLauncherRuntime runtime,
        IDualModeOutput? outputSink = null,
        bool registerWithConsole = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(runtime);

        using var job = runtime.CreateJobObject();
        job.Configure();
        using var target = runtime.StartSuspended(
            applicationPath,
            workingDirectory,
            arguments);

        Task? pipeConnection = null;
        CancellationTokenSource? connectionCancellation = null;
        var targetAssigned = false;
        var resumed = false;
        var forceTerminationStarted = 0;
        var forceTerminationCompletion =
            new TaskCompletionSource<Exception?>(
                TaskCreationOptions.RunContinuationsAsynchronously);
        var result = ExitCode.RuntimeError;
        Exception? failure = null;

        try
        {
            job.Assign(target);
            targetAssigned = true;
            target.Observe();
            await using var pipe =
                runtime.CreateOutputPipe(target.ProcessId);
            using var protocolEvents =
                runtime.CreateProtocolEvents(target.ProcessId);
            connectionCancellation =
                CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            using var interruptController = new ConsoleInterruptController(
                () =>
                {
                    protocolEvents.SignalShutdown();
                    target.QueueMainWindowClose();
                },
                () =>
                    ForceTerminateJob(
                        job,
                        connectionCancellation,
                        ref forceTerminationStarted,
                        forceTerminationCompletion),
                registerWithConsole: registerWithConsole);
            await using var cancellationRegistration = cancellationToken.Register(() =>
                ForceTerminateJob(
                    job,
                    connectionCancellation,
                    ref forceTerminationStarted,
                    forceTerminationCompletion));

            pipeConnection =
                pipe.WaitForConnectionAsync(connectionCancellation.Token);
            var processExit = target.WaitForExitAsync(cancellationToken);

            target.Resume();
            resumed = true;

            var firstCompleted = await Task.WhenAny(pipeConnection, processExit);
            if (firstCompleted == processExit && !pipe.IsConnected && !pipeConnection.IsCompleted)
            {
                await connectionCancellation.CancelAsync();
                try
                {
                    await pipeConnection;
                }
                catch (OperationCanceledException) when (connectionCancellation.IsCancellationRequested)
                {
                }

                var exitCode = await processExit;
                if (exitCode == ExitCode.Success)
                {
                    throw new InvalidOperationException(
                        "The target exited without connecting to its dual-mode output pipe.");
                }

                result = interruptController.ShutdownRequested
                    ? ExitCode.Cancelled
                    : exitCode;
            }
            else
            {
                await pipeConnection;
                var output = ForwardOutputAsync(
                    pipe.Stream,
                    noColor,
                    outputSink,
                    connectionCancellation.Token);
                var targetExitCode = await WaitForOutputAndExitAsync(
                    output,
                    processExit,
                    forceTerminationCompletion.Task,
                    () =>
                        Volatile.Read(ref forceTerminationStarted) != 0);
                result = interruptController.ShutdownRequested
                    ? ExitCode.Cancelled
                    : targetExitCode;
            }
        }
        catch (Exception operationError)
        {
            Exception? cleanupError = null;
            try
            {
                if (connectionCancellation is not null)
                {
                    await connectionCancellation.CancelAsync();
                }
            }
            catch (Exception cancellationError)
            {
                cleanupError = cancellationError;
            }

            try
            {
                await ObservePendingConnectionAsync(pipeConnection);
            }
            catch (Exception connectionError)
            {
                cleanupError = CombineErrors(cleanupError, connectionError);
            }

            var forceTerminationActive =
                Volatile.Read(ref forceTerminationStarted) != 0;
            try
            {
                await StopProcessAsync(
                    target,
                    job,
                    targetAssigned,
                    resumed,
                    forceTerminationActive,
                    forceTerminationCompletion.Task,
                    cancellationToken.IsCancellationRequested);
            }
            catch (Exception processCleanupError)
            {
                cleanupError =
                    CombineErrors(cleanupError, processCleanupError);
            }

            if (operationError is OperationCanceledException &&
                forceTerminationActive &&
                cleanupError is null &&
                !cancellationToken.IsCancellationRequested)
            {
                result = ExitCode.Cancelled;
            }
            else
            {
                failure = CombineErrors(operationError, cleanupError);
            }
        }
        finally
        {
            if (Volatile.Read(ref forceTerminationStarted) != 0)
            {
                var forceTerminationError =
                    await forceTerminationCompletion.Task;
                if (forceTerminationError is not null)
                {
                    failure = CombineErrors(
                        failure,
                        forceTerminationError);
                }
            }

            connectionCancellation?.Dispose();
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }

        return result;
    }

    private static void ForceTerminateJob(
        IDualModeJobObject job,
        CancellationTokenSource cancellation,
        ref int forceTerminationStarted,
        TaskCompletionSource<Exception?> forceTerminationCompletion)
    {
        if (Interlocked.CompareExchange(ref forceTerminationStarted, 1, 0) != 0)
        {
            return;
        }

        Exception? terminationError = null;
        try
        {
            job.Terminate(ExitCode.Cancelled);
        }
        catch (Exception exception)
        {
            terminationError = exception;
            Volatile.Write(ref forceTerminationStarted, 2);
        }
        finally
        {
            try
            {
                cancellation.Cancel();
            }
            catch (Exception exception)
            {
                terminationError =
                    CombineErrors(terminationError, exception);
                Volatile.Write(ref forceTerminationStarted, 2);
            }
            finally
            {
                forceTerminationCompletion.TrySetResult(terminationError);
            }
        }
    }

    private static async Task<int> WaitForOutputAndExitAsync(
        Task output,
        Task<int> processExit,
        Task<Exception?> forceTerminationCompletion,
        Func<bool> forceTerminationStarted)
    {
        Task? forceToObserve = forceTerminationCompletion;
        var outputCompleted = false;
        var processExited = false;
        var targetExitCode = ExitCode.RuntimeError;
        var forcedCancellation = false;
        while (true)
        {
            if (outputCompleted && processExited)
            {
                if (forceTerminationStarted() &&
                    forceToObserve is not null)
                {
                    var lateForceError =
                        await forceTerminationCompletion;
                    if (lateForceError is not null)
                    {
                        throw lateForceError;
                    }
                }

                return targetExitCode;
            }

            var pendingTasks = new List<Task>(3);
            if (!outputCompleted)
            {
                pendingTasks.Add(output);
            }

            if (!processExited)
            {
                pendingTasks.Add(processExit);
            }

            if (forceToObserve is not null)
            {
                pendingTasks.Add(forceToObserve);
            }

            var completed = await Task.WhenAny(pendingTasks);
            if (completed == forceToObserve)
            {
                var error = await forceTerminationCompletion;
                if (error is not null)
                {
                    throw error;
                }

                forcedCancellation = true;
                forceToObserve = null;
                continue;
            }

            if (completed == processExit)
            {
                targetExitCode = await processExit;
                processExited = true;
                continue;
            }

            try
            {
                await output;
            }
            catch (OperationCanceledException) when (
                forcedCancellation)
            {
            }

            outputCompleted = true;
        }
    }

    private static async Task ForwardOutputAsync(
        Stream pipe,
        bool noColor,
        IDualModeOutput? output,
        CancellationToken cancellationToken)
    {
        var decoder = new DualModeOutputDecoder(!noColor, output);
        await decoder.DecodeAsync(pipe, cancellationToken);
    }

    private static async Task ObservePendingConnectionAsync(Task? connection)
    {
        if (connection is null)
        {
            return;
        }

        try
        {
            await connection;
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static async Task StopProcessAsync(
        IDualModeTargetProcess target,
        IDualModeJobObject job,
        bool targetAssigned,
        bool resumed,
        bool forceTerminationActive,
        Task<Exception?> forceTerminationCompletion,
        bool cancellationRequested)
    {
        Exception? forceTerminationError = null;
        var terminationAlreadySucceeded = false;
        if (forceTerminationActive)
        {
            forceTerminationError =
                await forceTerminationCompletion;
            terminationAlreadySucceeded =
                forceTerminationError is null;
        }

        try
        {
            if (!terminationAlreadySucceeded)
            {
                if (targetAssigned && resumed)
                {
                    job.Terminate(
                        cancellationRequested
                            ? ExitCode.Cancelled
                            : ExitCode.RuntimeError);
                }
                else
                {
                    target.Terminate(
                        cancellationRequested
                            ? ExitCode.Cancelled
                            : ExitCode.RuntimeError);
                }
            }
        }
        catch (Exception cleanupError) when (
            forceTerminationError is not null &&
            !target.HasExited)
        {
            throw new AggregateException(
                "Forced termination and its cleanup retry both failed.",
                forceTerminationError,
                cleanupError);
        }
        catch (InvalidOperationException) when (target.HasExited)
        {
        }
        catch (Win32Exception) when (target.HasExited)
        {
        }

        Exception? waitError = null;
        try
        {
            await target.WaitForTerminationAsync();
        }
        catch (Exception exception)
        {
            waitError = exception;
        }

        var combinedCleanupError = CombineErrorsOptional(
            forceTerminationError,
            waitError);
        if (combinedCleanupError is not null)
        {
            throw combinedCleanupError;
        }
    }

    private static Exception CombineErrors(
        Exception? first,
        Exception? second)
    {
        if (first is null)
        {
            return second ??
                   throw new ArgumentNullException(nameof(second));
        }

        if (second is null || ContainsError(first, second))
        {
            return first;
        }

        if (ContainsError(second, first))
        {
            return second;
        }

        return new AggregateException(
            "The launcher operation and cleanup both failed.",
            first,
            second);
    }

    private static bool ContainsError(
        Exception root,
        Exception candidate)
    {
        if (ReferenceEquals(root, candidate))
        {
            return true;
        }

        return root is AggregateException aggregate &&
               aggregate.Flatten().InnerExceptions.Any(exception => ReferenceEquals(exception, candidate));
    }

    private static Exception? CombineErrorsOptional(
        Exception? first,
        Exception? second)
    {
        if (first is null)
        {
            return second;
        }

        return second is null
            ? first
            : CombineErrors(first, second);
    }
}