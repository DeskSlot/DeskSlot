using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using DeskSlot.Core;
using DeskSlot.Data.Backups;

namespace DeskSlot.Data.Retention;

public enum RetentionRunStatus { Ok, Failed, AlreadyRunning, BackupRunning }

/// <param name="Counts">What was done; after a failure what was done before it (those batches stay done).</param>
public sealed record RetentionRunResult(RetentionRunStatus Status, RetentionCounts Counts, string? Reason = null);

/// <summary>
/// What the clean-up task touches, as queries. The preview counts these queries and the run works
/// through the same ones in batches, so what the admin sees is what happens. No query depends on what an earlier
/// step of the run did (for example People does not look at whether a reservation is already anonymous, but at its
/// date), so the counts of the preview are the numbers of the run on an unchanged database.
/// </summary>
internal sealed class RetentionSelection
{
    private readonly AppDbContext _db;
    private readonly DateTime _now, _cutoff, _auditCutoff, _campaignCutoff;

    public RetentionSelection(AppDbContext db, DateTime nowUtc, RetentionOptions o)
    {
        _db = db;
        _now = nowUtc;
        _cutoff = RetentionRules.Cutoff(nowUtc, o.Months);
        _auditCutoff = RetentionRules.Cutoff(nowUtc, o.AuditMonths);
        _campaignCutoff = RetentionRules.Cutoff(nowUtc, RetentionRules.CampaignPeriod(o));
    }

    /// <summary>Ended longer than the period ago and still holding personal data (or still Booked). An anonymous row
    /// has every personal field empty, so a second run does not pick it again.</summary>
    public IQueryable<Reservation> Reservations
    {
        get
        {
            var cutoff = _cutoff;
            return _db.Reservations.Where(r => r.EndUtc < cutoff
                && (r.Sam != "" || r.Name != "" || r.Email != "" || r.Organization != "" || r.Assets != null || r.Status == ReservationStatus.Booked));
        }
    }

    /// <summary>Every hold that has expired (the same rule as booking: expired at the moment itself).</summary>
    public IQueryable<Hold> Holds
    {
        get
        {
            var now = _now;
            return _db.Holds.Where(h => h.ExpiresUtc <= now);
        }
    }

    /// <summary>Outbox rows of reservations that ended longer than the period ago and are done: sent (Synced), failed
    /// for good (Failed) or not needed. Pending rows stay (see CalendarPending).</summary>
    public IQueryable<CalendarSync> CalendarDone => CalendarOfOld.Where(s => s.State != CalendarSyncState.Pending);

    /// <summary>Waiting outbox rows of such reservations: never removed, only counted.</summary>
    public IQueryable<CalendarSync> CalendarPending => CalendarOfOld.Where(s => s.State == CalendarSyncState.Pending);

    private IQueryable<CalendarSync> CalendarOfOld
    {
        get
        {
            var cutoff = _cutoff;
            return _db.CalendarSync.Where(s => _db.Reservations.Any(r => r.Id == s.ReservationId && r.EndUtc < cutoff));
        }
    }

    /// <summary>The address cache, not used for longer than the period: no reservation with this key that ended within
    /// the period (or lies ahead), no sign-in of this user within the period, and no lookup within the period. It is
    /// filled again at the next sign-in or booking.</summary>
    public IQueryable<Person> People
    {
        get
        {
            var cutoff = _cutoff;
            return _db.People.Where(p => (p.CheckedUtc == null || p.CheckedUtc < cutoff)
                && !_db.Reservations.Any(r => r.Sam == p.Sam && r.EndUtc >= cutoff)
                && !_db.Users.Any(u => u.Id == p.Sam && (u.LastLoginUtc >= cutoff || u.FirstLoginUtc >= cutoff)));
        }
    }

    /// <summary>Users (SSO) who meet every condition: role User (never Desk or Admin), not blocked, no personal
    /// exception, no appointment that is not yet made anonymous (any status that ended within the period or lies
    /// ahead: the same boundary as Reservations and People), and the last sign-in (else the first)
    /// longer than the period ago. Local accounts are another table and never touched. Such a user is made again at
    /// the next sign-in.</summary>
    public IQueryable<AppUser> Users
    {
        get
        {
            var cutoff = _cutoff;
            return _db.Users.Where(u => u.Role == Roles.User && !u.Blocked
                && u.LastLoginUtc < cutoff && u.FirstLoginUtc < cutoff
                && !_db.PersonalAccess.Any(p => p.UserId == u.Id || p.PersonKey == "user:" + u.Id)
                && !_db.Reservations.Any(r => r.Sam == u.Id && r.EndUtc >= cutoff));
        }
    }

    /// <summary>
    /// Participants of campaigns that ended longer than their period ago (default 3 months, never
    /// longer than the general period). The campaign itself stays (it holds no personal data).
    /// </summary>
    public IQueryable<CampaignPerson> CampaignPeople
    {
        get
        {
            var cutoff = _campaignCutoff;
            return _db.CampaignPeople.Where(p => _db.Campaigns.Any(c => c.Id == p.CampaignId && c.Status == CampaignStatus.Ended && c.EndedUtc < cutoff));
        }
    }

    public IQueryable<AuditEntry> AuditLines
    {
        get
        {
            var cutoff = _auditCutoff;
            return _db.AuditLog.Where(a => a.WhenUtc < cutoff);
        }
    }
}

/// <summary>
/// The clean-up task for the retention period. Reservations are made anonymous, not
/// removed (the counts per service and day stay, FO 12.3); expired holds, done outbox rows, the unused address cache,
/// old users without a role and old audit lines are removed. Personal exceptions and local accounts are never touched,
/// and neither are the backups. Small batches, each in its own transaction, so booking goes on during a run. Never at
/// the same time as a backup (the shared MaintenanceGate): whoever finds it taken tries again later.
/// </summary>
public sealed class RetentionService
{
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly RetentionSettings _settings;
    private readonly MaintenanceGate _gate;
    private readonly TimeProvider _time;
    private readonly ISchedulingOptionsProvider _scheduling;
    private readonly ILogger<RetentionService> _log;
    private readonly ProblemTracker? _problems;

    public RetentionService(IDbContextFactory<AppDbContext> factory, RetentionSettings settings, MaintenanceGate gate, TimeProvider time,
        ISchedulingOptionsProvider scheduling, ILogger<RetentionService> log, ProblemTracker? problems = null)
    {
        _problems = problems;
        _factory = factory;
        _settings = settings;
        _gate = gate;
        _time = time;
        _scheduling = scheduling;
        _log = log;
    }

    /// <summary>Rows per transaction (the tests use a small number).</summary>
    public int BatchSize { get; set; } = RetentionRules.BatchSize;
    /// <summary>For the tests: runs after each batch (for example to book in between).</summary>
    public Func<Task>? AfterBatch { get; set; }

    public TimeZoneInfo Zone => TimeZoneHelper.Find(_scheduling.Current.TimeZoneId);
    public bool IsRunning => _gate.Holder == MaintenanceTask.Retention;
    private DateTime NowUtc => _time.GetUtcNow().UtcDateTime;

    /// <summary>"Voorbeeld": what a run would do now with the saved periods; changes nothing.</summary>
    public async Task<RetentionCounts> PreviewAsync()
    {
        var options = await _settings.GetAsync();
        await using var db = await _factory.CreateDbContextAsync();
        var s = new RetentionSelection(db, NowUtc, options);
        return new RetentionCounts
        {
            Reservations = await s.Reservations.CountAsync(),
            MarkedUnregistered = await s.Reservations.CountAsync(r => r.Status == ReservationStatus.Booked),
            Holds = await s.Holds.CountAsync(),
            CalendarRows = await s.CalendarDone.CountAsync(),
            CalendarPending = await s.CalendarPending.CountAsync(),
            People = await s.People.CountAsync(),
            Users = await s.Users.CountAsync(),
            AuditLines = await s.AuditLines.CountAsync(),
            CampaignPeople = await s.CampaignPeople.CountAsync()
        };
    }

    /// <summary>"Nu uitvoeren" by an admin.</summary>
    public Task<RetentionRunResult> RunAsync(string who) => RunCoreAsync(who, automatic: false);

    /// <summary>The nightly run (or the catch-up at startup).</summary>
    public Task<RetentionRunResult> RunPlannedAsync() => RunCoreAsync(AuditWho.System, automatic: true);

    private async Task<RetentionRunResult> RunCoreAsync(string who, bool automatic)
    {
        if (!_gate.TryEnter(MaintenanceTask.Retention))
            return _gate.Holder switch
            {
                MaintenanceTask.Backup => new RetentionRunResult(RetentionRunStatus.BackupRunning, new RetentionCounts(), RetentionTexts.BackupRunning),
                // The reminders: a short run; tried again at the next look, like a backup.
                MaintenanceTask.Reminders => new RetentionRunResult(RetentionRunStatus.BackupRunning, new RetentionCounts(), RetentionTexts.RemindersRunning),
                _ => new RetentionRunResult(RetentionRunStatus.AlreadyRunning, new RetentionCounts(), RetentionTexts.AlreadyRunning)
            };
        try
        {
            var options = await _settings.GetAsync();
            var started = NowUtc;
            var tally = new Tally();
            RetentionRunResult result;
            try
            {
                await CleanAsync(options, started, tally);
                result = new RetentionRunResult(RetentionRunStatus.Ok, tally.ToCounts());
                _problems?.Recovered(OperationalEvents.RetentionFailed);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // The cause goes to the log only; the screen and the audit log get a Dutch sentence without system text.
                _log.LogError(e, "{Message}", RetentionTexts.LogFailed);
                result = new RetentionRunResult(RetentionRunStatus.Failed, tally.ToCounts(), RetentionTexts.Failed);
                // Event 1002: only the automatic run; "Nu uitvoeren" shows its outcome on the screen. Only the
                // type of the exception, never its text (that can hold paths or data; it is in the log above).
                if (automatic) _problems?.Problem(OperationalEvents.RetentionFailed, e.GetType().Name);
            }
            await RecordAsync(result, who, started, options);
            return result;
        }
        finally { _gate.Release(); }
    }

    private async Task CleanAsync(RetentionOptions options, DateTime now, Tally tally)
    {
        await AnonymiseReservationsAsync(options, now, tally);
        tally.CalendarRows += await DeleteInBatchesAsync(options, now, s => s.CalendarDone.OrderBy(x => x.ReservationId).Select(x => x.ReservationId),
            (s, ids) => s.CalendarDone.Where(x => ids.Contains(x.ReservationId)));
        tally.Holds += await DeleteInBatchesAsync(options, now, s => s.Holds.OrderBy(h => h.Id).Select(h => h.Id),
            (s, ids) => s.Holds.Where(h => ids.Contains(h.Id)));
        await DeleteUsersAsync(options, now, tally);
        tally.People += await DeleteInBatchesAsync(options, now, s => s.People.OrderBy(p => p.Sam).Select(p => p.Sam),
            (s, ids) => s.People.Where(p => ids.Contains(p.Sam)));
        await DeleteCampaignPeopleAsync(options, now, tally);
        tally.AuditLines += await DeleteInBatchesAsync(options, now, s => s.AuditLines.OrderBy(a => a.Id).Select(a => a.Id),
            (s, ids) => s.AuditLines.Where(a => ids.Contains(a.Id)));
        await using var db = await _factory.CreateDbContextAsync();
        tally.CalendarPending = await new RetentionSelection(db, now, options).CalendarPending.CountAsync();
    }

    /// <summary>
    /// Per batch, in one transaction: first every ended appointment that is still Booked becomes Unregistered
    /// so the unique index on (Sam, ServiceId) for Booked never sees two rows with the same empty key;
    /// then every personal field is emptied and the change token gets a random value (unique, and nobody knows a token
    /// for it). Service, date, time and status stay, for the counts (FO 12.3).
    /// </summary>
    private async Task AnonymiseReservationsAsync(RetentionOptions options, DateTime now, Tally tally)
    {
        while (true)
        {
            await using (var db = await _factory.CreateDbContextAsync())
            {
                await using var tx = await db.Database.BeginTransactionAsync();
                var batch = await new RetentionSelection(db, now, options).Reservations
                    .OrderBy(r => r.EndUtc).ThenBy(r => r.Id).Take(BatchSize).ToListAsync();
                if (batch.Count == 0) return;
                var booked = batch.Where(r => r.Status == ReservationStatus.Booked).ToList();
                foreach (var r in booked)
                {
                    r.Status = ReservationStatus.Unregistered;
                    r.ModifiedUtc = now;
                }
                if (booked.Count > 0) await db.SaveChangesAsync();
                // The reason of a cancellation by the desk (possibly a personal detail) goes with the anonymisation.
                var batchIds = batch.Select(r => r.Id).ToList();
                await db.DeskCancellations.Where(c => batchIds.Contains(c.ReservationId)).ExecuteDeleteAsync();
                foreach (var r in batch)
                {
                    r.Sam = "";
                    r.Name = "";
                    r.Email = "";
                    r.Organization = "";
                    // The assets (Soort and asset id) go with the name.
                    r.Assets = null;
                    r.TokenHash = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                    r.ModifiedUtc = now;
                }
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                tally.Reservations += batch.Count;
                tally.MarkedUnregistered += booked.Count;
            }
            if (AfterBatch != null) await AfterBatch();
        }
    }

    /// <summary>Removes in batches of BatchSize: the ids of a batch, then a delete that applies the same selection
    /// again (in the same transaction), so a row that changed in between is left alone.</summary>
    private async Task<int> DeleteInBatchesAsync<TEntity, TKey>(RetentionOptions options, DateTime now,
        Func<RetentionSelection, IQueryable<TKey>> keys, Func<RetentionSelection, List<TKey>, IQueryable<TEntity>> rows) where TEntity : class
    {
        var total = 0;
        while (true)
        {
            await using (var db = await _factory.CreateDbContextAsync())
            {
                await using var tx = await db.Database.BeginTransactionAsync();
                var s = new RetentionSelection(db, now, options);
                var ids = await keys(s).Take(BatchSize).ToListAsync();
                if (ids.Count == 0) return total;
                total += await rows(s, ids).ExecuteDeleteAsync();
                await tx.CommitAsync();
            }
            if (AfterBatch != null) await AfterBatch();
        }
    }

    /// <summary>Participants of campaigns and their mails, together in one transaction (the mails first: foreign key).</summary>
    private async Task DeleteCampaignPeopleAsync(RetentionOptions options, DateTime now, Tally tally)
    {
        while (true)
        {
            await using (var db = await _factory.CreateDbContextAsync())
            {
                await using var tx = await db.Database.BeginTransactionAsync();
                var ids = await new RetentionSelection(db, now, options).CampaignPeople.OrderBy(p => p.Id).Select(p => p.Id).Take(BatchSize).ToListAsync();
                if (ids.Count == 0) return;
                await db.CampaignMails.Where(m => ids.Contains(m.PersonId)).ExecuteDeleteAsync();
                tally.CampaignPeople += await db.CampaignPeople.Where(p => ids.Contains(p.Id)).ExecuteDeleteAsync();
                await tx.CommitAsync();
            }
            if (AfterBatch != null) await AfterBatch();
        }
    }

    /// <summary>A user and the external identities, together in one transaction (the identities first: foreign key).</summary>
    private async Task DeleteUsersAsync(RetentionOptions options, DateTime now, Tally tally)
    {
        while (true)
        {
            await using (var db = await _factory.CreateDbContextAsync())
            {
                await using var tx = await db.Database.BeginTransactionAsync();
                var ids = await new RetentionSelection(db, now, options).Users.OrderBy(u => u.Id).Select(u => u.Id).Take(BatchSize).ToListAsync();
                if (ids.Count == 0) return;
                await db.UserIdentities.Where(i => ids.Contains(i.UserId)).ExecuteDeleteAsync();
                tally.Users += await db.Users.Where(u => ids.Contains(u.Id)).ExecuteDeleteAsync();
                await tx.CommitAsync();
            }
            if (AfterBatch != null) await AfterBatch();
        }
    }

    private async Task RecordAsync(RetentionRunResult result, string who, DateTime startedUtc, RetentionOptions options)
    {
        var ok = result.Status == RetentionRunStatus.Ok;
        var details = AuditEvents.RetentionRun(ok, result.Counts, options).Text;
        if (ok) _log.LogInformation(RetentionTexts.LogDone, details);
        await _settings.SaveStatusAsync(status =>
        {
            status.LastRunUtc = startedUtc;
            status.LastOk = ok;
            status.LastWho = who;
            status.LastReason = ok ? null : result.Reason;
            status.LastCounts = result.Counts;
            if (ok) status.LastSuccessUtc = startedUtc;
            return status;
        }, db => Audit.Add(db, who, AuditEvents.RetentionRun(ok, result.Counts, options)));
    }

    /// <summary>At startup: one run when the task is on and a planned moment was missed since the last run (or since
    /// it was switched on).</summary>
    public async Task<RetentionRunResult?> CatchUpIfNeededAsync()
    {
        var options = await _settings.GetAsync();
        if (!options.Enabled) return null;
        var status = await _settings.GetStatusAsync();
        if (!RetentionRules.CatchUpNeeded(status.LastRunUtc, status.AnchorUtc, NowUtc, options.GetTime(), Zone)) return null;
        return await RunPlannedAsync();
    }

    /// <summary>The planned moment after <paramref name="anchorUtc"/> has come (and the task is on).</summary>
    public async Task<bool> DueAsync(DateTime anchorUtc)
    {
        var options = await _settings.GetAsync();
        return options.Enabled && BackupSchedule.Due(anchorUtc, NowUtc, options.GetTime(), Zone);
    }

    private sealed class Tally
    {
        public int Reservations, MarkedUnregistered, Holds, CalendarRows, CalendarPending, People, Users, AuditLines, CampaignPeople;
        public RetentionCounts ToCounts() => new()
        {
            Reservations = Reservations, MarkedUnregistered = MarkedUnregistered, Holds = Holds, CalendarRows = CalendarRows,
            CalendarPending = CalendarPending, People = People, Users = Users, AuditLines = AuditLines, CampaignPeople = CampaignPeople
        };
    }
}

/// <summary>
/// Runs the clean-up task: after a short wait at startup a catch-up when a run was missed, then every
/// half minute a look whether the planned moment has come. A change of the settings wakes it, so a new time applies at
/// once. A planned run that finds a backup (or another run) going is not skipped but tried at the next look.
/// </summary>
public sealed class RetentionWorker : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(30);
    private readonly RetentionService _service;
    private readonly RetentionSignal _signal;
    private readonly TimeProvider _time;
    private readonly ILogger<RetentionWorker> _log;
    private readonly TimeSpan _startupDelay;
    private readonly TimeSpan _tick;

    public RetentionWorker(RetentionService service, RetentionSignal signal, TimeProvider time, ILogger<RetentionWorker> log)
        : this(service, signal, time, log, RetentionRules.StartupDelay, Tick) { }

    /// <summary>For the tests: other waiting times.</summary>
    public RetentionWorker(RetentionService service, RetentionSignal signal, TimeProvider time, ILogger<RetentionWorker> log, TimeSpan startupDelay, TimeSpan tick)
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
        var catchUpPending = true;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (catchUpPending)
                {
                    // A catch-up that finds a backup going waits for the next look.
                    var r = await _service.CatchUpIfNeededAsync();
                    catchUpPending = r is { Status: RetentionRunStatus.BackupRunning or RetentionRunStatus.AlreadyRunning };
                }
                else if (await _service.DueAsync(anchor))
                {
                    var now = _time.GetUtcNow().UtcDateTime;
                    var r = await _service.RunPlannedAsync();
                    if (r.Status is not (RetentionRunStatus.BackupRunning or RetentionRunStatus.AlreadyRunning)) anchor = now;
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                catchUpPending = false;
                _log.LogError(e, "{Message}", RetentionTexts.LogWorkerError);
            }

            bool changed;
            try { changed = await _signal.WaitAsync(_tick, stoppingToken); }
            catch (OperationCanceledException) { return; }
            // New settings: count from now (a time set just before now waits for the next day). A waiting catch-up
            // stays: it reads the moment of switching on from the saved status, which the change has updated.
            if (changed) anchor = _time.GetUtcNow().UtcDateTime;
        }
    }
}
