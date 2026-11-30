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

using System.Globalization;

namespace UE3DualModeConsoleWrapper;

internal sealed class DualModeProtocolEvents : IDualModeProtocolEvents
{
    internal const string ShutdownEventName = "ComWrapperShutdown";

    internal const string ShutdownEventNameEnvironmentVariable =
        "UE3_DUALMODE_TEST_SHUTDOWN_EVENT";

    private DualModeProtocolEvents(
        EventWaitHandle outputClosed,
        EventWaitHandle shutdown)
    {
        OutputClosed = outputClosed;
        Shutdown = shutdown;
    }

    internal EventWaitHandle OutputClosed { get; }

    internal EventWaitHandle Shutdown { get; }

    internal static string GetOutputClosedEventName(uint processId) =>
        "dualmode_die_event" +
        processId.ToString(CultureInfo.InvariantCulture);

    internal static string GetShutdownEventName(string? configuredName) =>
        string.IsNullOrWhiteSpace(configuredName)
            ? ShutdownEventName
            : configuredName;

    internal static DualModeProtocolEvents Create(uint processId) =>
        Create(
            GetOutputClosedEventName(processId),
            GetShutdownEventName(
                Environment.GetEnvironmentVariable(
                    ShutdownEventNameEnvironmentVariable)));

    internal static DualModeProtocolEvents Create(
        string outputClosedEventName,
        string shutdownEventName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputClosedEventName);
        ArgumentException.ThrowIfNullOrWhiteSpace(shutdownEventName);

        var outputClosed = new EventWaitHandle(
            initialState: false,
            EventResetMode.ManualReset,
            outputClosedEventName);
        try
        {
            var shutdown = new EventWaitHandle(
                initialState: false,
                EventResetMode.ManualReset,
                shutdownEventName);
            return new DualModeProtocolEvents(outputClosed, shutdown);
        }
        catch
        {
            outputClosed.Dispose();
            throw;
        }
    }

    public void SignalShutdown() => Shutdown.Set();

    public void Dispose()
    {
        OutputClosed.Dispose();
        Shutdown.Dispose();
    }
}