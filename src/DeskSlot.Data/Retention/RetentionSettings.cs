using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data.Retention;

/// <summary>Outcome of the last run, stored as JSON under the Settings key "retentionStatus". Times in UTC.</summary>
public sealed class RetentionStatus
{
    public DateTime? LastRunUtc { get; set; }
    public bool LastOk { get; set; }
    /// <summary>Who started the last run: the name of the admin, or the key AuditWho.System for the nightly run.</summary>
    public string? LastWho { get; set; }
    public string? LastReason { get; set; }
    public RetentionCounts? LastCounts { get; set; }
    public DateTime? LastSuccessUtc { get; set; }
    /// <summary>When the task was switched on or its time changed: a catch-up only counts planned moments after this.</summary>
    public DateTime? AnchorUtc { get; set; }
}

public record RetentionSaveResult(bool Ok, List<string> Errors, string Changes = "");

/// <summary>Wakes the clean-up task when the settings change, so a new time applies at once.</summary>
public sealed class RetentionSignal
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
/// The block "Bewaartermijn" on the Settings tab: always read fresh from the database, a change applies
/// at once (the task is woken) and gets an audit line with old and new values. No migration: two keys in Settings.
/// </summary>
public sealed class RetentionSettings
{
    internal const string KeyName = "retention";
    internal const string StatusKey = "retentionStatus";
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly RetentionSignal _signal;
    private readonly TimeProvider _time;

    public RetentionSettings(IDbContextFactory<AppDbContext> factory, RetentionSignal signal, TimeProvider time)
    {
        _factory = factory;
        _signal = signal;
        _time = time;
    }

    public async Task<RetentionOptions> GetAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return Read<RetentionOptions>(await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == KeyName)) ?? new RetentionOptions();
    }

    public async Task<RetentionStatus> GetStatusAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return Read<RetentionStatus>(await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == StatusKey)) ?? new RetentionStatus();
    }

    public async Task<RetentionSaveResult> SaveAsync(RetentionOptions input, string who)
    {
        var clean = input.Copy();
        clean.Time = (clean.Time ?? "").Trim();
        var errors = RetentionRules.Validate(clean);
        if (errors.Count > 0) return new RetentionSaveResult(false, errors);

        await using var db = await _factory.CreateDbContextAsync();
        var row = await db.Settings.FindAsync(KeyName);
        var old = Read<RetentionOptions>(row) ?? new RetentionOptions();
        var changes = new AuditChanges()
            .Set(AuditMaintenanceFields.RetentionEnabled, old.Enabled, clean.Enabled)
            .Set(AuditMaintenanceFields.RetentionTime, old.Time, clean.Time)
            .Set(AuditMaintenanceFields.RetentionMonths, old.Months, clean.Months)
            .Set(AuditMaintenanceFields.RetentionAuditMonths, old.AuditMonths, clean.AuditMonths)
            .Set(AuditMaintenanceFields.RetentionCampaignMonths, old.CampaignMonths, clean.CampaignMonths);
        if (changes.Count == 0) return new RetentionSaveResult(true, new List<string>(), RetentionTexts.NoChanges);

        var json = JsonSerializer.Serialize(clean);
        if (row is null) db.Settings.Add(new Setting { Key = KeyName, Value = json });
        else row.Value = json;
        // Switched on, or another time while on: only planned moments from now on count (no catch-up for the past).
        if (clean.Enabled && (!old.Enabled || old.Time != clean.Time))
        {
            var statusRow = await db.Settings.FindAsync(StatusKey);
            var status = Read<RetentionStatus>(statusRow) ?? new RetentionStatus();
            status.AnchorUtc = _time.GetUtcNow().UtcDateTime;
            var statusJson = JsonSerializer.Serialize(status);
            if (statusRow is null) db.Settings.Add(new Setting { Key = StatusKey, Value = statusJson });
            else statusRow.Value = statusJson;
        }
        var e = AuditEvents.RetentionSettingsChanged(changes);
        var details = e.Text;
        Audit.Add(db, who, e);
        await db.SaveChangesAsync();
        _signal.Notify();
        return new RetentionSaveResult(true, new List<string>(), details);
    }

    /// <summary>Stores the status, and in the same transaction the one audit line of this run.</summary>
    internal async Task SaveStatusAsync(Func<RetentionStatus, RetentionStatus> change, Action<AppDbContext> audit)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var row = await db.Settings.FindAsync(StatusKey);
        var status = change(Read<RetentionStatus>(row) ?? new RetentionStatus());
        var json = JsonSerializer.Serialize(status);
        if (row is null) db.Settings.Add(new Setting { Key = StatusKey, Value = json });
        else row.Value = json;
        audit(db);
        await db.SaveChangesAsync();
    }

    private static T? Read<T>(Setting? s) where T : class => s is null ? null : JsonSerializer.Deserialize<T>(s.Value);
}
