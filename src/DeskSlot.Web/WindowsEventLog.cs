using System.Diagnostics;
using Microsoft.Win32;
using DeskSlot.Core;

namespace DeskSlot.Web;

/// <summary>
/// Writes the fixed events to the Windows event log Application, source "DeskSlot",
/// with System.Diagnostics.EventLog from the ASP.NET Core shared framework (no extra package). The app only writes: the
/// source is made by the deployment script as administrator. Without the source (development PC, tests, a server where
/// the script has not run) or outside Windows nothing is written, with one log line; the app never fails or waits on it.
/// The source is looked up in the registry (readable for every account), never with SourceExists or by writing, so an
/// app that happens to run as administrator never creates the source itself.
/// </summary>
public sealed class WindowsEventLog(ILogger<WindowsEventLog> log) : IOperationalEventLog
{
    private const string SourceKey = @"SYSTEM\CurrentControlSet\Services\EventLog\" + OperationalEvents.LogName + @"\" + OperationalEvents.Source;
    private int _state;   // 0 = not checked yet, 1 = writing, 2 = off

    public void Write(OperationalEvent e, string message)
    {
        // Also in the ordinary log, so the event is visible where the event log is not written.
        log.LogInformation(EventLogTexts.Logged, e.Id, message);
        if (!Available() || !OperatingSystem.IsWindows()) return;
        try
        {
            var type = e.Level switch
            {
                OperationalEventLevel.Error => EventLogEntryType.Error,
                OperationalEventLevel.Warning => EventLogEntryType.Warning,
                _ => EventLogEntryType.Information
            };
            EventLog.WriteEntry(OperationalEvents.Source, message, type, e.Id);
        }
        catch (Exception ex)
        {
            if (Interlocked.Exchange(ref _state, 2) != 2) log.LogWarning(ex, "{Message}", EventLogTexts.WriteFailed);
        }
    }

    private bool Available()
    {
        var state = Volatile.Read(ref _state);
        if (state != 0) return state == 1;
        var exists = false;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Registry.LocalMachine.OpenSubKey(SourceKey);
                exists = key is not null;
            }
        }
        catch (Exception) { exists = false; }
        if (Interlocked.CompareExchange(ref _state, exists ? 1 : 2, 0) == 0 && !exists)
            log.LogInformation("{Message}", OperatingSystem.IsWindows() ? EventLogTexts.NoSource : EventLogTexts.NotWindows);
        return Volatile.Read(ref _state) == 1;
    }
}

/// <summary>Log lines about the event log itself, in one place.</summary>
public static class EventLogTexts
{
    public const string Logged = "Gebeurtenis {Id}: {Message}";
    public const string NoSource = "De gebeurtenisbron DeskSlot bestaat niet in het logboek Toepassing; meldingen voor het Windows-logboek gaan alleen naar dit log. Het uitrolscript maakt de bron aan (zie de handleiding installatie, kopje 6. Installeren).";
    public const string NotWindows = "Dit is geen Windows: meldingen voor het Windows-logboek gaan alleen naar dit log.";
    public const string WriteFailed = "Schrijven naar het Windows-logboek is mislukt; meldingen gaan vanaf nu alleen naar dit log.";
}
