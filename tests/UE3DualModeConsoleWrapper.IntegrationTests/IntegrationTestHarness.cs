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
using System.Text.Json;
using Xunit;

namespace UE3DualModeConsoleWrapper.IntegrationTests;

internal static class IntegrationTestHarness
{
    internal const string FakeUDKMetadataPathEnvironmentVariable =
        "UE3_FAKEUDK_METADATA_PATH";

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
            environment);

    internal static Process StartTargetWrapper(
        params string[] targetArguments) =>
        StartWrapper(
        [
            "--executable",
            GetTestExecutable("FakeUDK.exe"),
            "--",
            .. targetArguments
        ]);

    internal static Task<TestProcessResult> RunWrapperAsync(
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?>? environment = null) =>
        RunProcessAsync(
            GetTestExecutable("UE3DualModeConsoleWrapper.exe"),
            arguments,
            environment);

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
}