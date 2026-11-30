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

using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace UE3DualModeConsoleWrapper.IntegrationTests;

internal static partial class IntegrationTestHarness
{
    private const uint CreateNewProcessGroup = 0x00000200;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint CtrlBreakEvent = 1;

    internal const string FakeUDKMetadataPathEnvironmentVariable =
        "UE3_FAKEUDK_METADATA_PATH";

    internal const string ShutdownEventNameEnvironmentVariable =
        "UE3_DUALMODE_TEST_SHUTDOWN_EVENT";

    internal static string GetTestExecutable(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, fileName);
        Assert.True(File.Exists(path), $"Expected test executable at '{path}'.");
        return path;
    }

    internal static Process StartProcess(
        string executable,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?>? environment = null)
    {
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (environment is not null)
        {
            foreach (var (name, value) in environment)
            {
                if (value is null)
                {
                    startInfo.Environment.Remove(name);
                }
                else
                {
                    startInfo.Environment[name] = value;
                }
            }
        }

        return Process.Start(startInfo) ??
               throw new InvalidOperationException($"Failed to start {executable}.");
    }

    internal static async Task<TestProcessResult> RunProcessAsync(
        string executable,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?>? environment = null)
    {
        using var process = StartProcess(executable, arguments, environment);
        var outputTask = process.StandardOutput.ReadToEndAsync(
            TestContext.Current.CancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(
            TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return new TestProcessResult(
            process.ExitCode,
            await outputTask,
            await errorTask);
    }

    internal static Process StartWrapper(
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?>? environment = null) =>
        StartProcess(
            GetTestExecutable("UE3DualModeConsoleWrapper.exe"),
            arguments,
            CreateWrapperEnvironment(environment));

    internal static Process StartTargetWrapper(
        params string[] targetArguments) =>
        StartWrapper(
        [
            "--executable",
            GetTestExecutable("FakeUDK.exe"),
            "--",
            .. targetArguments
        ]);

    internal static Process StartTargetWrapperProcessGroup(
        params string[] targetArguments) =>
        StartTargetWrapperProcessGroup(
            isolateShutdownEvent: true,
            targetArguments);

    internal static Process StartTargetWrapperProcessGroupWithProductionEvent(
        params string[] targetArguments) =>
        StartTargetWrapperProcessGroup(
            isolateShutdownEvent: false,
            targetArguments);

    private static Process StartTargetWrapperProcessGroup(
        bool isolateShutdownEvent,
        string[] targetArguments)
    {
        var wrapperPath = GetTestExecutable(
            "UE3DualModeConsoleWrapper.exe");
        var commandLine = NativeProcessCommandLine.Build(
            wrapperPath,
            [
                "--executable",
                GetTestExecutable("FakeUDK.exe"),
                "--",
                .. targetArguments
            ]);
        var commandLineBuffer = (commandLine + '\0').ToCharArray();
        var environmentBuffer =
            CreateEnvironmentBlock(
                    CreateWrapperEnvironment(
                        environment: null,
                        isolateShutdownEvent))
                .ToCharArray();
        var startupInfo = new StartupInfo
        {
            Size = checked((uint)Marshal.SizeOf<StartupInfo>())
        };

        unsafe
        {
            fixed (char* commandLinePointer = commandLineBuffer)
            fixed (char* environmentPointer = environmentBuffer)
            {
                if (!CreateProcess(
                        wrapperPath,
                        commandLinePointer,
                        nint.Zero,
                        nint.Zero,
                        inheritHandles: false,
                        CreateNewProcessGroup | CreateUnicodeEnvironment,
                        (nint)environmentPointer,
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

    internal static void SendCtrlBreakEvent(Process process)
    {
        Assert.True(
            GenerateConsoleCtrlEvent(CtrlBreakEvent, (uint)process.Id),
            $"Failed to send CTRL+BREAK to process group {process.Id}: " +
            Marshal.GetLastPInvokeError());
    }

    internal static Task<TestProcessResult> RunWrapperAsync(
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?>? environment = null) =>
        RunProcessAsync(
            GetTestExecutable("UE3DualModeConsoleWrapper.exe"),
            arguments,
            CreateWrapperEnvironment(environment));

    internal static Task<TestProcessResult> RunTargetWrapperAsync(
        params string[] targetArguments) =>
        RunWrapperAsync(
        [
            "--executable",
            GetTestExecutable("FakeUDK.exe"),
            "--",
            .. targetArguments
        ]);

    internal static Task<TestProcessResult> RunFakeUDKAsync(
        params string[] arguments) =>
        RunProcessAsync(
            GetTestExecutable("FakeUDK.exe"),
            arguments);

    internal static string CreateMetadataPath(string name) =>
        Path.Combine(
            Path.GetTempPath(),
            "UE3DualModeConsoleWrapper",
            Guid.NewGuid() + "-" + name + ".json");

    private static IReadOnlyDictionary<string, string?> CreateWrapperEnvironment(
        IReadOnlyDictionary<string, string?>? environment,
        bool isolateShutdownEvent = true)
    {
        var result = environment is null
            ? new Dictionary<string, string?>(
                StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string?>(
                environment,
                StringComparer.OrdinalIgnoreCase);
        result[ShutdownEventNameEnvironmentVariable] =
            isolateShutdownEvent
                ? "ComWrapperShutdown.Test." + Guid.NewGuid().ToString("N")
                : null;
        return result;
    }

    private static string CreateEnvironmentBlock(
        IReadOnlyDictionary<string, string?> overrides)
    {
        var variables = new Dictionary<string, string>(
            StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry variable in
                 Environment.GetEnvironmentVariables())
        {
            var name = variable.Key.ToString();
            var value = variable.Value?.ToString();
            if (name is not null && value is not null)
            {
                variables[name] = value;
            }
        }

        foreach (var (name, value) in overrides)
        {
            if (value is null)
            {
                variables.Remove(name);
            }
            else
            {
                variables[name] = value;
            }
        }

        var builder = new StringBuilder();
        foreach (var (name, value) in variables
                     .OrderBy(
                         static entry => entry.Key,
                         StringComparer.OrdinalIgnoreCase))
        {
            builder.Append(name);
            builder.Append('=');
            builder.Append(value);
            builder.Append('\0');
        }

        builder.Append('\0');
        return builder.ToString();
    }

    internal static Task<FakeUDKMetadata> ReadCompletedMetadataAsync(
        string path) =>
        WaitForMetadataAsync(
            path,
            static value => value is { State: "completed", PipeClosed: true });

    internal static async Task<FakeUDKMetadata> WaitForMetadataAsync(
        string path,
        Func<FakeUDKMetadata, bool> predicate)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(path))
            {
                try
                {
                    var metadata = JsonSerializer.Deserialize<FakeUDKMetadata>(
                        await File.ReadAllTextAsync(
                            path,
                            TestContext.Current.CancellationToken));
                    if (metadata is not null && predicate(metadata))
                    {
                        return metadata;
                    }
                }
                catch (IOException)
                {
                }
                catch (JsonException)
                {
                }
            }

            await Task.Delay(25, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException(
            $"Metadata condition was not reached for '{path}'.");
    }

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

internal sealed record TestProcessResult(
    int ExitCode,
    string StandardOutput,
    string StandardError)
{
    internal string Output => StandardOutput + StandardError;
}

internal sealed class FakeUDKMetadata
{
    public string[] Arguments { get; init; } = [];

    public int Pid { get; init; }

    public int? ChildPid { get; init; }

    public string? ChildReadyPath { get; init; }

    public bool IsDescendant { get; init; }

    public string Mode { get; init; } = "compact";

    public bool LogRouting { get; init; }

    public bool PipeConnected { get; init; }

    public bool PipeClosed { get; init; }

    public bool UsedConsoleFallback { get; init; }

    public bool EventsOpened { get; init; }

    public bool ShutdownRequested { get; init; }

    public int SelectedDelayMilliseconds { get; init; }

    public int CompletedStages { get; init; }

    public string? CurrentStage { get; init; }

    public string? State { get; init; }

    public int ExitCode { get; init; }

    public string ShutdownEventName { get; init; } = "";
}