using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data;

/// <summary>
/// Outcome of saving the calendar settings. NeedsConfirmation: switching the link on would send PendingFuture
/// appointments afterwards; nothing is saved until the admin confirms.
/// </summary>
public record CalendarSaveResult(bool Ok, List<string> Errors, bool NeedsConfirmation = false, int PendingFuture = 0,
    string Changes = "", bool SwitchedOff = false);

/// <summary>
/// Settings of the calendar link (tab "Agenda en e-mail"), as JSON under the Settings key "calendar"; always read
/// fresh, so a change applies at once. Unreadable JSON means: off.
/// </summary>
public sealed class CalendarSettings : ICalendarOptionsProvider
{
    internal const string KeyName = "calendar";
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly TimeProvider _time;

    public CalendarSettings(IDbContextFactory<AppDbContext> factory, TimeProvider time)
    {
        _factory = factory;
        _time = time;
    }

    public async Task<CalendarOptions> GetAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return Read(await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == KeyName));
    }

    /// <summary>Future booked appointments that wait in the outbox: they would be sent once the link is on.</summary>
    public async Task<int> CountPendingFutureAsync()
    {
        var now = _time.GetUtcNow().UtcDateTime;
        await using var db = await _factory.CreateDbContextAsync();
        return await db.CalendarSync
            .Where(s => s.State == CalendarSyncState.Pending)
            .Join(db.Reservations, s => s.ReservationId, r => r.Id, (s, r) => r)
            .CountAsync(r => r.Status == ReservationStatus.Booked && r.StartUtc > now);
    }

    /// <summary>
    /// Cleans, validates and saves, with an audit line of old and new values. A changed URL or mailbox switches the
    /// link off. Switching it on needs <paramref name="confirmEnable"/> once the number of waiting
    /// appointments is known.
    /// </summary>
    public async Task<CalendarSaveResult> SaveAsync(CalendarOptions input, string who, bool confirmEnable)
    {
        var clean = CalendarOptionsRules.Clean(input);
        var errors = CalendarOptionsRules.Validate(clean);
        if (errors.Count > 0) return new CalendarSaveResult(false, errors);

        await using var db = await _factory.CreateDbContextAsync();
        var row = await db.Settings.FindAsync(KeyName);
        var old = Read(row);

        var switchedOff = false;
        if (clean.ServiceUrl != old.ServiceUrl || clean.Mailbox != old.Mailbox)
        {
            switchedOff = old.Enabled || clean.Enabled;
            clean.Enabled = false;
        }

        var pending = 0;
        if (!old.Enabled && clean.Enabled)
        {
            pending = await CountPendingFutureAsync();
            if (!confirmEnable) return new CalendarSaveResult(false, new List<string>(), NeedsConfirmation: true, PendingFuture: pending);
        }

        var changes = Describe(old, clean);
        if (switchedOff) changes.Note(AuditMailFields.CalendarSwitchedOff);
        if (!old.Enabled && clean.Enabled) changes.Note(AuditMailFields.CalendarPending, pending);
        if (changes.Count == 0) return new CalendarSaveResult(true, new List<string>(), Changes: CalendarSettingsTexts.NoChanges);

        var json = JsonSerializer.Serialize(clean);
        if (row is null) db.Settings.Add(new Setting { Key = KeyName, Value = json });
        else row.Value = json;
        var e = AuditEvents.CalendarSettingsChanged(changes);
        var details = e.Text;
        Audit.Add(db, who, e);
        await db.SaveChangesAsync();
        return new CalendarSaveResult(true, new List<string>(), PendingFuture: pending, Changes: details, SwitchedOff: switchedOff);
    }

    private static AuditChanges Describe(CalendarOptions a, CalendarOptions b)
    {
        var c = new AuditChanges()
            .Set(AuditMailFields.CalendarEnabled, a.Enabled, b.Enabled)
            .Set(AuditMailFields.CalendarKind, a.Kind, b.Kind)
            .Set(AuditMailFields.CalendarUrl, a.ServiceUrl, b.ServiceUrl)
            .Set(AuditMailFields.CalendarMailbox, a.Mailbox, b.Mailbox)
            .Set(AuditMailFields.CalendarKerberos, a.KerberosOnly, b.KerberosOnly);
        if (!a.AllowedDomains.SequenceEqual(b.AllowedDomains)) c.Change(AuditMailFields.CalendarDomains, a.AllowedDomains, b.AllowedDomains);
        c.Set(AuditMailFields.CalendarLocation, a.Location, b.Location)
            .Set(AuditMailFields.CalendarCategory, a.Category, b.Category)
            .Set(AuditMailFields.CalendarDevDomain, a.DevEmailDomain, b.DevEmailDomain);
        if (a.AppointmentText != b.AppointmentText) c.Note(AuditMailFields.CalendarAppointmentText);
        return c;
    }

    /// <summary>Development only (DevUserProvider): the e-mail domain for test users, read synchronously; empty if not set.</summary>
    public string DevEmailDomain()
    {
        using var db = _factory.CreateDbContext();
        return Read(db.Settings.AsNoTracking().FirstOrDefault(s => s.Key == KeyName)).DevEmailDomain;
    }

    /// <summary>Records a connection test in the audit log (outcome only, never secrets).</summary>
    public async Task AuditTestAsync(string who, AuditEvent outcome)
    {
        await using var db = await _factory.CreateDbContextAsync();
        Audit.Add(db, who, outcome);
        await db.SaveChangesAsync();
    }

    private static CalendarOptions Read(Setting? row)
    {
        if (row is null) return new CalendarOptions();
        try { return JsonSerializer.Deserialize<CalendarOptions>(row.Value) ?? new CalendarOptions(); }
        catch (JsonException) { return new CalendarOptions(); }
    }

}
