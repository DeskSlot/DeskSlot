using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data.Backups;

/// <summary>Outcome of the last runs, stored as JSON under the Settings key "backupStatus" (so the catch-up after a
/// restart knows when the last successful backup was). Times in UTC.</summary>
public sealed class BackupStatus
{
    public DateTime? LastAttemptUtc { get; set; }
    public bool LastOk { get; set; }
    public string? LastReason { get; set; }
    public DateTime? LastSuccessUtc { get; set; }
    public string? LastFile { get; set; }
    public int LastDeleted { get; set; }
    /// <summary>Retries done after the first failed automatic attempt of the current series (0 to BackupSchedule.MaxRetries).</summary>
    public int RetriesDone { get; set; }
    /// <summary>When the next retry is planned; null when none is waiting.</summary>
    public DateTime? NextRetryUtc { get; set; }
    /// <summary>When the last audit line "back-up mislukt" was written: at most one per day.</summary>
    public DateTime? LastFailureAuditUtc { get; set; }
}

public record BackupSaveResult(bool Ok, List<string> Errors, string Changes = "");

/// <summary>Wakes the backup task when the settings change, so a new time applies at once.</summary>
public sealed class BackupSignal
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
/// The backup block on the Settings tab: always read fresh from the database, a change applies at once (the task is
/// woken) and gets an audit line with old and new values. No migration: two keys in the Settings table.
/// </summary>
public sealed class BackupSettings
{
    internal const string KeyName = "backup";
    internal const string StatusKey = "backupStatus";
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly BackupSignal _signal;
    private readonly BackupOptions _initial;

    /// <param name="initial">Value until an admin saves (on outside Development, off in Development).</param>
    public BackupSettings(IDbContextFactory<AppDbContext> factory, BackupSignal signal, BackupOptions initial)
    {
        _factory = factory;
        _signal = signal;
        _initial = initial;
    }

    public static BackupOptions InitialFor(bool development) => new() { Enabled = !development };

    public async Task<BackupOptions> GetAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return Read<BackupOptions>(await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == KeyName)) ?? _initial.Copy();
    }

    public async Task<BackupStatus> GetStatusAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return Read<BackupStatus>(await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == StatusKey)) ?? new BackupStatus();
    }

    public async Task<BackupSaveResult> SaveAsync(BackupOptions input, string who)
    {
        var clean = input.Copy();
        clean.Time = (clean.Time ?? "").Trim();
        var errors = BackupRules.Validate(clean);
        if (errors.Count > 0) return new BackupSaveResult(false, errors);

        await using var db = await _factory.CreateDbContextAsync();
        var row = await db.Settings.FindAsync(KeyName);
        var old = Read<BackupOptions>(row) ?? _initial.Copy();
        var changes = new AuditChanges()
            .Set(AuditMaintenanceFields.BackupEnabled, old.Enabled, clean.Enabled)
            .Set(AuditMaintenanceFields.BackupTime, old.Time, clean.Time)
            .Set(AuditMaintenanceFields.BackupDaily, old.DailyRetentionDays, clean.DailyRetentionDays)
            .Set(AuditMaintenanceFields.BackupCopies, old.CopyRetentionDays, clean.CopyRetentionDays);
        // Also store an unchanged initial value once, so the environment no longer decides after an admin saved.
        if (changes.Count == 0 && row is not null) return new BackupSaveResult(true, new List<string>(), BackupTexts.NoChanges);

        var json = JsonSerializer.Serialize(clean);
        if (row is null) db.Settings.Add(new Setting { Key = KeyName, Value = json });
        else row.Value = json;
        var e = AuditEvents.BackupSettingsChanged(changes);
        var details = changes.Count == 0 ? BackupTexts.NoChanges : e.Text;
        if (changes.Count > 0) Audit.Add(db, who, e);
        await db.SaveChangesAsync();
        _signal.Notify();
        return new BackupSaveResult(true, new List<string>(), details);
    }

    /// <summary>Stores the status, and in the same transaction the audit lines of this run.</summary>
    internal async Task SaveStatusAsync(BackupStatus status, Action<AppDbContext>? audit)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var row = await db.Settings.FindAsync(StatusKey);
        var json = JsonSerializer.Serialize(status);
        if (row is null) db.Settings.Add(new Setting { Key = StatusKey, Value = json });
        else row.Value = json;
        audit?.Invoke(db);
        await db.SaveChangesAsync();
    }

    private static T? Read<T>(Setting? s) where T : class => s is null ? null : JsonSerializer.Deserialize<T>(s.Value);
}
