using Microsoft.Extensions.Logging;
using DeskSlot.Core;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>The real writer for the Windows event log, without the source "DeskSlot" (as on a development PC).</summary>
public class WindowsEventLogTests
{
    private sealed class Lines : ILogger<WindowsEventLog>
    {
        public readonly List<string> Written = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Written.Add(formatter(state, exception));
    }

    private static bool SourceExists()
    {
        if (!OperatingSystem.IsWindows()) return false;
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\EventLog\Application\DeskSlot");
        return key is not null;
    }

    [Fact]
    public void Without_the_source_nothing_fails_and_one_line_says_so()
    {
        // On a machine where the source exists (a server) this test would write real events: then it does nothing.
        if (SourceExists()) return;
        var log = new Lines();
        var writer = new WindowsEventLog(log);
        writer.Write(OperationalEvents.Started, OperationalEvents.Message(OperationalEvents.Started, "0.1.0", "abc1234"));
        writer.Write(OperationalEvents.DataUnavailable, OperationalEvents.Message(OperationalEvents.DataUnavailable, HealthTexts.DatabaseUnreadable));
        Assert.Single(log.Written, l => l == EventLogTexts.NoSource || l == EventLogTexts.NotWindows);
        Assert.Equal(2, log.Written.Count(l => l.StartsWith("Gebeurtenis ", StringComparison.Ordinal)));
    }
}
