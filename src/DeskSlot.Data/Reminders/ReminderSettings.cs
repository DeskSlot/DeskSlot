using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data.Reminders;

public record ReminderSaveResult(bool Ok, List<string> Errors, string Changes = "");

/// <summary>Wakes the reminder worker when the settings change, so a new time or switch applies at once.</summary>
public sealed class ReminderSignal
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Notify()
    {
        try { _signal.Release(); }
        catch (SemaphoreFullException) { /* already signalled */ }
    }

    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken ct) => _signal.WaitAsync(timeout, ct);
}

/// <summary>
/// The block "Herinneringen" on the tab Agenda en e-mail: JSON under the Settings key "reminders",
/// always read fresh; a change applies at once and gets an audit line with old and new values (the text only as
/// "gewijzigd"). Unreadable JSON means: off.
/// </summary>
public sealed class ReminderSettings
{
    internal const string KeyName = "reminders";
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly ReminderSignal _signal;

    public ReminderSettings(IDbContextFactory<AppDbContext> factory, ReminderSignal signal)
    {
        _factory = factory;
        _signal = signal;
    }

    public async Task<ReminderOptions> GetAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return Read(await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == KeyName));
    }

    public async Task<ReminderSaveResult> SaveAsync(ReminderOptions input, string who)
    {
        var clean = ReminderRules.Clean(input);
        var errors = ReminderRules.Validate(clean);
        if (errors.Count > 0) return new ReminderSaveResult(false, errors);

        await using var db = await _factory.CreateDbContextAsync();
        var row = await db.Settings.FindAsync(KeyName);
        var old = Read(row);
        var changes = new AuditChanges()
            .Set(AuditMailFields.ReminderEnabled, old.Enabled, clean.Enabled)
            .Set(AuditMailFields.ReminderTime, old.Time, clean.Time)
            .Set(AuditMailFields.ReminderPrefix, old.SubjectPrefix, clean.SubjectPrefix);
        if (old.Text != clean.Text) changes.Note(AuditMailFields.ReminderText);
        // The number per minute holds for all loose mail and has its own audit key.
        var perMinute = old.PerMinute != clean.PerMinute;
        if (changes.Count == 0 && !perMinute) return new ReminderSaveResult(true, new List<string>(), ReminderTexts.NoChanges);

        var json = JsonSerializer.Serialize(clean);
        if (row is null) db.Settings.Add(new Setting { Key = KeyName, Value = json });
        else row.Value = json;
        var details = new List<string>();
        if (perMinute)
        {
            var m = AuditEvents.MailPerMinuteChanged(old.PerMinute, clean.PerMinute);
            details.Add(m.Text);
            Audit.Add(db, who, m);
        }
        if (changes.Count > 0)
        {
            var e = AuditEvents.ReminderSettingsChanged(changes);
            details.Add(e.Text);
            Audit.Add(db, who, e);
        }
        await db.SaveChangesAsync();
        _signal.Notify();
        return new ReminderSaveResult(true, new List<string>(), string.Join("; ", details));
    }

    private static ReminderOptions Read(Setting? row)
    {
        if (row is null) return new ReminderOptions();
        try { return JsonSerializer.Deserialize<ReminderOptions>(row.Value) ?? new ReminderOptions(); }
        catch (JsonException) { return new ReminderOptions(); }
    }

}
