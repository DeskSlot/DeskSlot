using System.Globalization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using DeskSlot.Core;

namespace DeskSlot.Data.Backups;

public enum BackupRunStatus { Ok, Failed, AlreadyRunning }

/// <summary>Why a run failed, for the error code of the API (Backup + the name, for example BackupCannotWrite).</summary>
public enum BackupFailure { None, NoDatabase, CannotWrite, NotEnoughSpace, CopyFailed, CheckFailed, RenameFailed, Unexpected }

/// <param name="Note">After a successful backup: a sentence for the screen when something did not work (the clean-up).</param>
/// <param name="DeleteProblems">After a successful backup: the number of old copies that could not be deleted.</param>
public sealed record BackupRunResult(BackupRunStatus Status, string? File = null, int Deleted = 0, string? Reason = null,
    BackupFailure Failure = BackupFailure.None, string? Note = null, int DeleteProblems = 0);

/// <summary>The list for the tab, and when the folder cannot be read the Dutch reason (then the list is empty).</summary>
public sealed record BackupListing(IReadOnlyList<BackupListItem> Files, string? Problem);

/// <summary>A backup file for the list on the Settings tab: only the name (never a path), the date from the name and the size.</summary>
public sealed record BackupListItem(string Name, BackupKind Kind, DateTime Stamp, long SizeBytes);

/// <summary>
/// The daily backup: a checked copy of the database in the folder backup next to it,
/// then the clean-up of old copies. Never two at the same time (a gate; a second request gets AlreadyRunning). Outside
/// the booking gate: the copy reads the database while the app keeps working. The gate is shared with the clean-up task
/// for the retention period (MaintenanceGate), so a backup and the clean-up never run together. A failure never stops the app. A failed
/// automatic backup (planned or catch-up) is tried again up to three times, an hour apart, before the audit line
/// "back-up mislukt"; a retry goes through the same gate, so it never runs next to another backup.
/// </summary>
public sealed class BackupService
{
    private readonly BackupSettings _settings;
    private readonly IDatabaseBackup _database;
    private readonly IDiskSpace _disk;
    private readonly TimeProvider _time;
    private readonly ISchedulingOptionsProvider _scheduling;
    private readonly ILogger<BackupService> _log;
    private readonly IBackupFolder _folder;
    private readonly MaintenanceGate _gate;
    private readonly ProblemTracker? _problems;

    public BackupService(BackupSettings settings, IDatabaseBackup database, IDiskSpace disk, TimeProvider time,
        ISchedulingOptionsProvider scheduling, ILogger<BackupService> log, IBackupFolder? folder = null, MaintenanceGate? gate = null,
        ProblemTracker? problems = null)
    {
        _problems = problems;
        _settings = settings;
        _database = database;
        _disk = disk;
        _time = time;
        _scheduling = scheduling;
        _log = log;
        _folder = folder ?? new FileSystemBackupFolder();
        _gate = gate ?? new MaintenanceGate();
    }

    /// <summary>The folder backup next to the database (the same one as the copies before a migration).</summary>
    public string Folder => DataFolders.For(_database.DatabasePath).Backup;
    /// <summary>The start of every backup name: the name of the database file without .db (normally "app").</summary>
    public string Prefix => Path.GetFileNameWithoutExtension(_database.DatabasePath);
    public TimeZoneInfo Zone => TimeZoneHelper.Find(_scheduling.Current.TimeZoneId);
    public bool IsRunning => _gate.Holder == MaintenanceTask.Backup;

    private DateTime NowUtc => _time.GetUtcNow().UtcDateTime;
    private DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);

    /// <summary>"Nu back-up maken": no retries of its own (the admin sees the outcome at once); a success ends a waiting retry.</summary>
    public Task<BackupRunResult> RunAsync(string who) => RunCoreAsync(who, attempt: null);

    /// <summary>A planned backup (or the catch-up at startup): the first attempt of a new series.</summary>
    public Task<BackupRunResult> RunPlannedAsync() => RunCoreAsync(AuditWho.System, attempt: 0);

    /// <summary>The waiting retry, when its time has come (and the backup is on); otherwise null.</summary>
    public async Task<BackupRunResult?> RetryIfDueAsync()
    {
        var options = await _settings.GetAsync();
        if (!options.Enabled) return null;
        var status = await _settings.GetStatusAsync();
        if (!BackupSchedule.RetryDue(status.NextRetryUtc, status.LastAttemptUtc, NowUtc, options.GetTime(), Zone)) return null;
        return await RunCoreAsync(AuditWho.System, attempt: status.RetriesDone + 1);
    }

    /// <param name="attempt">Null for "Nu back-up maken"; 0 for a planned backup; 1 to 3 for a retry.</param>
    private async Task<BackupRunResult> RunCoreAsync(string who, int? attempt)
    {
        if (!_gate.TryEnter(MaintenanceTask.Backup))
            return new BackupRunResult(BackupRunStatus.AlreadyRunning,
                Reason: _gate.Holder switch { MaintenanceTask.Retention => BackupTexts.RetentionRunning, MaintenanceTask.Reminders => BackupTexts.RemindersRunning, _ => BackupTexts.AlreadyRunning });
        try
        {
            var options = await _settings.GetAsync();
            var started = NowUtc;
            BackupRunResult result;
            try { result = await Task.Run(() => MakeAndCleanUp(options, started)); }
            catch (Exception e)
            {
                _log.LogError(e, "{Message}", BackupTexts.LogUnexpected);
                result = new BackupRunResult(BackupRunStatus.Failed, Reason: BackupTexts.Unexpected, Failure: BackupFailure.Unexpected);
            }
            await RecordAsync(result, who, started, attempt, options);
            return result;
        }
        finally { _gate.Release(); }
    }

    /// <summary>At startup: one backup when it is on and the last successful one is older than 24 hours or a planned
    /// moment passed. Not when a retry is still waiting: the task then does that retry at its time.</summary>
    public async Task<BackupRunResult?> CatchUpIfNeededAsync()
    {
        var options = await _settings.GetAsync();
        if (!options.Enabled) return null;
        var status = await _settings.GetStatusAsync();
        if (BackupSchedule.RetryPending(status.NextRetryUtc, status.LastAttemptUtc, NowUtc, options.GetTime(), Zone)) return null;
        if (!BackupSchedule.CatchUpNeeded(status.LastSuccessUtc, NowUtc, options.GetTime(), Zone)) return null;
        return await RunPlannedAsync();
    }

    /// <summary>The time of the waiting retry, or null (for the tab).</summary>
    public DateTime? PendingRetryUtc(BackupStatus status, BackupOptions options) =>
        options.Enabled && BackupSchedule.RetryPending(status.NextRetryUtc, status.LastAttemptUtc, NowUtc, options.GetTime(), Zone) ? status.NextRetryUtc : null;

    /// <summary>The planned moment after <paramref name="anchorUtc"/> has come (and the backup is on).</summary>
    public async Task<bool> DueAsync(DateTime anchorUtc)
    {
        var options = await _settings.GetAsync();
        return options.Enabled && BackupSchedule.Due(anchorUtc, NowUtc, options.GetTime(), Zone);
    }

    /// <summary>The newest backups in the folder, for the tab: only files directly in backup whose name matches a pattern.
    /// A folder that cannot be read gives an empty list with the reason; the rest of the block keeps working.</summary>
    public BackupListing List()
    {
        var folder = Folder;
        if (ReadNames(folder) is not { } names) return new BackupListing([], CannotRead(folder));
        return new BackupListing(BackupFiles.Newest(names, Prefix, BackupRules.ListCount)
            .Select(f => new BackupListItem(f.Name, f.Kind, f.Stamp, SizeOf(Path.Combine(folder, f.Name)))).ToList(), null);
    }

    /// <summary>The file names in the folder, or null when it cannot be read (the raw error goes to the log).</summary>
    private IReadOnlyList<string>? ReadNames(string folder)
    {
        try { return _folder.FileNames(folder); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            _log.LogWarning(BackupTexts.LogCannotRead, folder, WriteCheck.CurrentAccount(), e.Message);
            return null;
        }
    }

    private static string CannotRead(string folder) => string.Format(BackupTexts.CannotRead, folder, WriteCheck.CurrentAccount());

    private string CannotWrite(string folder, string rawError)
    {
        var account = WriteCheck.CurrentAccount();
        _log.LogWarning(BackupTexts.LogCannotWrite, folder, account, rawError);
        return string.Format(BackupTexts.CannotWrite, folder, account);
    }

    private static long SizeOf(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private BackupRunResult MakeAndCleanUp(BackupOptions options, DateTime startedUtc)
    {
        var folder = Folder;
        if (!File.Exists(_database.DatabasePath))
            return Failed(BackupFailure.NoDatabase, string.Format(BackupTexts.NoDatabase, _database.DatabasePath));
        if (_folder.WriteProblem(folder) is { } problem)
            return Failed(BackupFailure.CannotWrite, CannotWrite(folder, problem));
        RemoveOwnTemps(folder);

        var required = BackupRules.RequiredFreeBytes(_database.SizeBytes());
        if (_disk.FreeBytes(folder) is { } free && free < required)
            return Failed(BackupFailure.NotEnoughSpace, string.Format(CultureInfo.InvariantCulture, BackupTexts.NotEnoughSpace, folder, free / (1024 * 1024), (required + 1024 * 1024 - 1) / (1024 * 1024)));

        var local = Local(startedUtc);
        var name = BackupFiles.DailyName(Prefix, local);
        // A second backup in the same second (found by the load test): the next free second, so the name
        // keeps the exact pattern of the clean-up and an existing copy is never overwritten.
        for (var s = 1; s <= 60 && File.Exists(Path.Combine(folder, name)); s++) name = BackupFiles.DailyName(Prefix, local.AddSeconds(s));
        var final = Path.Combine(folder, name);
        var temp = Path.Combine(folder, BackupFiles.TempName(name));
        try { _database.CopyTo(temp); }
        catch (Exception e)
        {
            Delete(temp);
            if (e is UnauthorizedAccessException) return Failed(BackupFailure.CannotWrite, CannotWrite(folder, e.Message));
            _log.LogWarning(e, BackupTexts.LogCopyFailed, e.Message);
            return Failed(BackupFailure.CopyFailed, BackupTexts.CopyFailed);
        }
        if (_database.Verify(temp) is { } reason)
        {
            Delete(temp);
            return Failed(BackupFailure.CheckFailed, string.Format(BackupTexts.CheckFailed, reason));
        }
        try { File.Move(temp, final); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Delete(temp);
            _log.LogWarning(BackupTexts.LogRenameFailed, e.Message);
            return Failed(BackupFailure.RenameFailed, BackupTexts.RenameFailed);
        }

        // Clean up only after a successful backup, and only names that match a pattern exactly (files, not folders).
        // A folder that cannot be read: the backup stands, nothing is cleaned up, and the tab says why.
        if (ReadNames(folder) is not { } names)
            return new BackupRunResult(BackupRunStatus.Ok, name, 0, BackupTexts.AuditCleanupSkipped, Note: BackupTexts.CleanupSkipped);
        var deleted = 0;
        var problems = 0;
        foreach (var old in BackupFiles.ToDelete(names, Prefix, Local(NowUtc), options))
        {
            try { File.Delete(Path.Combine(folder, old)); deleted++; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                problems++;
                _log.LogWarning(BackupTexts.LogDeleteFailed, old, e.Message);
            }
        }
        return new BackupRunResult(BackupRunStatus.Ok, name, deleted, problems == 0 ? null
            : Plural.Pick(problems, BackupTexts.AuditDeleteProblemsOne, string.Format(BackupTexts.AuditDeleteProblemsMany, problems)), DeleteProblems: problems);
    }

    /// <summary>A temporary file of our own that a stopped process left behind (it may hold personal data).</summary>
    private void RemoveOwnTemps(string folder)
    {
        foreach (var file in ReadNames(folder) ?? [])
            if (BackupFiles.IsOwnTemp(file, Prefix)) Delete(Path.Combine(folder, file));
    }

    private static void Delete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* reported by the result */ }
    }

    private static BackupRunResult Failed(BackupFailure failure, string reason) => new(BackupRunStatus.Failed, Reason: reason, Failure: failure);

    private async Task RecordAsync(BackupRunResult result, string who, DateTime startedUtc, int? attempt, BackupOptions options)
    {
        var status = await _settings.GetStatusAsync();
        status.LastAttemptUtc = startedUtc;
        status.LastOk = result.Status == BackupRunStatus.Ok;
        status.LastReason = result.Status == BackupRunStatus.Ok ? null : result.Reason;
        Action<AppDbContext>? audit = null;
        if (result.Status == BackupRunStatus.Ok)
        {
            status.LastSuccessUtc = startedUtc;
            status.LastFile = result.File;
            status.LastDeleted = result.Deleted;
            status.RetriesDone = 0;
            status.NextRetryUtc = null;
            var made = AuditEvents.BackupMade(result.File ?? "", result.Deleted, result.Reason == BackupTexts.AuditCleanupSkipped, result.DeleteProblems);
            audit = db => Audit.Add(db, who, made);
            _log.LogInformation(BackupTexts.LogMade, result.File, result.Deleted);
            _problems?.Recovered(OperationalEvents.BackupFailed);
        }
        else
        {
            var reason = result.Reason ?? "";
            int? attempts = null;
            if (attempt is { } done)
            {
                // An automatic attempt: first try again (up to three times, an hour apart, never into the next planned backup).
                var finished = NowUtc;
                status.RetriesDone = done;
                status.NextRetryUtc = BackupSchedule.NextRetryUtc(done, finished, BackupSchedule.NextRunUtc(finished, options.GetTime(), Zone));
                if (done > 0) { reason = string.Format(BackupTexts.AuditFailedAfterRetries, reason, done + 1); attempts = done + 1; }
            }
            if (status.NextRetryUtc is { } retryAt && attempt is not null)
                _log.LogWarning(BackupTexts.LogRetry, attempt + 1, BackupSchedule.MaxRetries + 1, result.Reason, retryAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            else
            {
                _log.LogWarning(BackupTexts.LogFailed, reason);
                // Event 1001: only an automatic backup after its last retry; "Nu back-up maken" does not count.
                if (attempt is not null) _problems?.Problem(OperationalEvents.BackupFailed, result.Failure);
                // At most one audit line "back-up mislukt" per day (in the time zone of the app).
                if (status.LastFailureAuditUtc is not { } last || DateOnly.FromDateTime(Local(last)) != DateOnly.FromDateTime(Local(startedUtc)))
                {
                    status.LastFailureAuditUtc = startedUtc;
                    var failed = AuditEvents.BackupFailed(result.Reason ?? "", attempts);
                    audit = db => Audit.Add(db, who, failed);
                }
            }
        }
        await _settings.SaveStatusAsync(status, audit);
    }
}

/// <summary>
/// Runs the daily backup: after a short wait at startup a catch-up when needed, then every half
/// minute a look whether the planned moment has come, and otherwise whether a retry is due. A change of the settings
/// wakes it, so the new time applies at once. A planned backup that finds another one running (for example "Nu
/// back-up maken") is not skipped but tried at the next look.
/// </summary>
public sealed class BackupWorker : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(30);
    private readonly BackupService _service;
    private readonly BackupSignal _signal;
    private readonly TimeProvider _time;
    private readonly ILogger<BackupWorker> _log;
    private readonly TimeSpan _startupDelay;
    private readonly TimeSpan _tick;

    public BackupWorker(BackupService service, BackupSignal signal, TimeProvider time, ILogger<BackupWorker> log)
        : this(service, signal, time, log, BackupSchedule.StartupDelay, Tick) { }

    /// <summary>For the tests: other waiting times.</summary>
    public BackupWorker(BackupService service, BackupSignal signal, TimeProvider time, ILogger<BackupWorker> log, TimeSpan startupDelay, TimeSpan tick)
    {
        _service = service;
        _signal = signal;
        _time = time;
        _log = log;
        _startupDelay = startupDelay;
        _tick = tick;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(_startupDelay, stoppingToken); }
        catch (OperationCanceledException) { return; }
        var anchor = _time.GetUtcNow().UtcDateTime;
        try { await _service.CatchUpIfNeededAsync(); }
        catch (Exception e) when (e is not OperationCanceledException) { _log.LogError(e, "{Message}", BackupTexts.LogWorkerError); }

        while (!stoppingToken.IsCancellationRequested)
        {
            bool changed;
            try { changed = await _signal.WaitAsync(_tick, stoppingToken); }
            catch (OperationCanceledException) { return; }
            // New settings: count from now (a time set just before now waits for the next day).
            if (changed) { anchor = _time.GetUtcNow().UtcDateTime; continue; }
            try
            {
                if (await _service.DueAsync(anchor))
                {
                    var now = _time.GetUtcNow().UtcDateTime;
                    if ((await _service.RunPlannedAsync()).Status != BackupRunStatus.AlreadyRunning) anchor = now;
                }
                else await _service.RetryIfDueAsync();
            }
            catch (Exception e) when (e is not OperationCanceledException) { _log.LogError(e, "{Message}", BackupTexts.LogWorkerError); }
        }
    }
}
