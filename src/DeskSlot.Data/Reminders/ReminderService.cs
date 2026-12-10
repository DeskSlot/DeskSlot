using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DeskSlot.Core;
using DeskSlot.Data.Backups;

namespace DeskSlot.Data.Reminders;

public enum ReminderRunStatus { Disabled, Paused, Busy, Blocked, Done }

/// <summary>What one run did; only numbers (the audit line has only these).</summary>
public sealed record ReminderRunResult(ReminderRunStatus Status, int Sent = 0, int Failed = 0, int Skipped = 0);

public sealed record ReminderFailedRow(Guid ReservationId, DateTime StartUtc, string Service, string Reason);

/// <summary>What the block Herinneringen shows. No names or addresses: only numbers, times, services and reasons.</summary>
public sealed record ReminderStatus(int SentToday, int Waiting, IReadOnlyList<ReminderFailedRow> Failed, string? BlockedReason,
    DateTime? BlockedUntilUtc, DateTime? LastRunUtc, DateTime? NextPlannedUtc);

public sealed record TestMailResult(bool Ok, string Message);

/// <summary>
/// The reminders. Each run: plan (a row in Reminders for every appointment whose
/// moment has come; the key is the reservation, so never twice), then send what is due, at most PerMinute per minute,
/// through the shared EWS layer (at most two calls at the same time, back-off after ErrorServerBusy). Only with the
/// calendar link on and the reminders switched on; a paused link (connection problem) pauses the reminders too.
/// Without Send As (ErrorSendAsDenied) every reminder keeps waiting, the tab and event 1005 say why, and one try is
/// made again every 15 minutes. Never at the same time as a backup or a clean-up run (MaintenanceGate).
/// </summary>
public sealed class ReminderService
{
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly ReminderSettings _settings;
    private readonly ICalendarOptionsProvider _calendar;
    private readonly IAppUrlProvider _appUrl;   // The one source of the web address
    private readonly ISchedulingOptionsProvider _scheduling;
    private readonly IMailService _mail;
    private readonly CalendarOutbox _outbox;
    private readonly MaintenanceGate _gate;
    private readonly TimeProvider _time;
    private readonly ILogger _log;
    private readonly IMailFrameProvider? _frame;
    private readonly ProblemTracker? _problems;
    // One counter per minute for all loose mail of the app (the setting of the block Herinneringen):
    // the app passes the shared one; a test without it gets its own.
    private readonly SendRateLimiter _limiter;

    public ReminderService(IDbContextFactory<AppDbContext> factory, ReminderSettings settings, ICalendarOptionsProvider calendar, IAppUrlProvider appUrl,
        ISchedulingOptionsProvider scheduling, IMailService mail, CalendarOutbox outbox, MaintenanceGate gate, TimeProvider time,
        ILogger<ReminderService>? log = null, IMailFrameProvider? frame = null, ProblemTracker? problems = null, SendRateLimiter? limiter = null)
    {
        _limiter = limiter ?? new SendRateLimiter();
        _factory = factory;
        _settings = settings;
        _calendar = calendar;
        _appUrl = appUrl;
        _scheduling = scheduling;
        _mail = mail;
        _outbox = outbox;
        _gate = gate;
        _time = time;
        _log = log ?? (ILogger)NullLogger.Instance;
        _frame = frame;
        _problems = problems;
    }

    /// <summary>Send As missing: no reminder goes until then (in memory; after a restart one try shows it again).</summary>
    public DateTime? BlockedUntilUtc { get; private set; }
    public string? BlockedReason { get; private set; }
    public DateTime? LastRunUtc { get; private set; }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;
    private TimeZoneInfo Zone => TimeZoneHelper.Find(_scheduling.Current.TimeZoneId);

    public async Task<ReminderRunResult> RunOnceAsync(CancellationToken ct = default)
    {
        var options = await _settings.GetAsync();
        var calendar = await _calendar.GetAsync();
        if (!calendar.Enabled || !options.Enabled) return new ReminderRunResult(ReminderRunStatus.Disabled);
        if (_outbox.IsPaused) return new ReminderRunResult(ReminderRunStatus.Paused);
        if (!_gate.TryEnter(MaintenanceTask.Reminders)) return new ReminderRunResult(ReminderRunStatus.Busy);
        try
        {
            LastRunUtc = Now;
            var tally = new Tally();
            await PlanAsync(options, ct);
            var status = await SendDueAsync(options, calendar, tally, ct);
            if (tally.Sent + tally.Failed + tally.Skipped > 0)
            {
                await using var db = await _factory.CreateDbContextAsync(CancellationToken.None);
                Audit.Add(db, AuditWho.System, AuditEvents.ReminderRun(tally.Sent, tally.Failed, tally.Skipped));
                await db.SaveChangesAsync(CancellationToken.None);
            }
            return new ReminderRunResult(status, tally.Sent, tally.Failed, tally.Skipped);
        }
        finally { _gate.Release(); }
    }

    private sealed record Candidate(Guid Id, DateTime StartUtc, DateTime CreatedUtc, int ReminderDays);

    /// <summary>Future appointments without a reminder row that could get one (Booked, not anonymous, a service with reminders).</summary>
    private static IQueryable<Candidate> Candidates(AppDbContext db, DateTime nowUtc)
    {
        var earliest = nowUtc + ReminderRules.CatchUpMargin;
        // Never more than 14 days (the maximum of ReminderDays) plus the days back for weekends and closed days.
        var latest = nowUtc.AddDays(14 + ReminderRules.MaxDaysBack);
        return db.Reservations.AsNoTracking()
            .Where(r => r.Status == ReservationStatus.Booked && r.Sam != "" && r.StartUtc >= earliest && r.StartUtc <= latest
                && r.Service!.ReminderDays > 0 && !db.Reminders.Any(x => x.ReservationId == r.Id))
            .OrderBy(r => r.StartUtc)
            .Select(r => new Candidate(r.Id, r.StartUtc, r.CreatedUtc, r.Service!.ReminderDays));
    }

    /// <summary>
    /// Makes a Pending row for every appointment whose moment has come (ReminderRules.IsDue), at most BatchSize per run.
    /// The key is the reservation: a second process or a second run cannot make a second row.
    /// </summary>
    private async Task PlanAsync(ReminderOptions options, CancellationToken ct)
    {
        var now = Now;
        var opt = _scheduling.Current;
        var zone = Zone;
        var time = options.GetTime();
        List<Candidate> candidates;
        await using (var db = await _factory.CreateDbContextAsync(ct))
            candidates = await Candidates(db, now).ToListAsync(ct);
        var due = candidates
            .Select(c => (c, Moment: ReminderRules.MomentUtc(c.StartUtc, c.ReminderDays, time, opt, zone)))
            .Where(x => x.Moment is { } m && ReminderRules.IsDue(m, x.c.CreatedUtc, x.c.StartUtc, now))
            .Take(ReminderRules.BatchSize).ToList();
        foreach (var (c, moment) in due)
        {
            await using var db = await _factory.CreateDbContextAsync(ct);
            db.Reminders.Add(new Reminder { ReservationId = c.Id, PlannedUtc = moment!.Value, NextAttemptUtc = now, UpdatedUtc = now });
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { /* made by another run at the same moment: that row counts */ }
        }
    }

    private async Task<ReminderRunStatus> SendDueAsync(ReminderOptions options, CalendarOptions calendar, Tally tally, CancellationToken ct)
    {
        var now = Now;
        if (BlockedUntilUtc > now) return ReminderRunStatus.Blocked;
        List<Guid> due;
        await using (var db = await _factory.CreateDbContextAsync(ct))
            due = await db.Reminders.AsNoTracking()
                .Where(x => x.State == ReminderState.Pending && x.NextAttemptUtc <= now && (x.LockedUntilUtc == null || x.LockedUntilUtc < now))
                .OrderBy(x => x.NextAttemptUtc).Select(x => x.ReservationId).Take(ReminderRules.BatchSize).ToListAsync(ct);
        var frame = _frame is null ? MailFrame.Default : await _frame.GetAsync();
        foreach (var id in due)
        {
            ct.ThrowIfCancellationRequested();
            if (!_limiter.TryTake(Now, options.PerMinute)) break;   // the rest in a next round
            var stop = await ProcessAsync(id, options, calendar, frame, tally, ct);
            if (stop is { } s) return s;
        }
        return ReminderRunStatus.Done;
    }

    /// <summary>One reminder. Returns a status when the round must stop (connection problem, Send As missing).</summary>
    private async Task<ReminderRunStatus?> ProcessAsync(Guid id, ReminderOptions options, CalendarOptions calendar, MailFrame frame, Tally tally, CancellationToken ct)
    {
        var now = Now;
        Reminder row;
        Reservation? r;
        await using (var db = await _factory.CreateDbContextAsync(ct))
        {
            var claimed = await db.Reminders
                .Where(x => x.ReservationId == id && x.State == ReminderState.Pending && (x.LockedUntilUtc == null || x.LockedUntilUtc < now))
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.LockedUntilUtc, now + CalendarRetry.LockFor), ct);
            if (claimed == 0) return null;
            row = await db.Reminders.AsNoTracking().FirstAsync(x => x.ReservationId == id, ct);
            r = await db.Reservations.AsNoTracking().Include(x => x.Service).FirstOrDefaultAsync(x => x.Id == id, ct);
        }

        if (r?.Service is null || r.Status != ReservationStatus.Booked || r.Sam.Length == 0)
            return await SkipAsync(row, ReminderTexts.SkippedCancelled, tally);
        if (!ReminderRules.InTime(r.StartUtc, now))
            return await SkipAsync(row, ReminderTexts.SkippedTooLate, tally);

        var address = await _outbox.ReminderAddressAsync(r, calendar, ct);
        if (address.Stop is { } stop)
        {
            if (stop.Outcome == CalendarOutcome.ConnectionProblem)
            {
                _outbox.Pause(stop);
                await SaveAsync(id, x => x.LockedUntilUtc = null);
                return ReminderRunStatus.Paused;
            }
            await RetryLaterAsync(id, stop.ErrorCode ?? "AddressLookup", tally);
            return null;
        }
        if (address.Email is null)
            return await SkipAsync(row, address.NoAddress ? ReminderTexts.SkippedNoAddress : ReminderTexts.SkippedDomain, tally);

        var (subject, html) = ReminderMail.Build(r.Name, r.Service, r.StartUtc, _scheduling.Current.TimeZoneId, await _appUrl.GetAppUrlAsync(), options, frame,
            await PeopleStore.GivenNameAsync(_factory, r.Sam, ct), BookedAssets.Parse(r.Assets));
        var result = await _mail.SendAsync(new MailData(address.Email, r.Name, subject, html), row.DraftId, ct);
        switch (result.Outcome)
        {
            case CalendarOutcome.Ok:
                await SaveAsync(id, x =>
                {
                    x.State = ReminderState.Sent;
                    x.SentUtc = Now;
                    x.DraftId = null;
                    x.LastErrorCode = null;
                    x.LastErrorText = null;
                });
                tally.Sent++;
                Unblock();
                return null;
            case CalendarOutcome.Permanent when IsSendAsDenied(result):
                // Nothing is lost: the reminder keeps waiting (the draft is kept), all reminders stop until it is solved.
                await SaveAsync(id, x => { x.LockedUntilUtc = null; x.DraftId = result.DraftId ?? x.DraftId; x.LastErrorCode = result.ErrorCode; x.LastErrorText = ReminderTexts.SendAsDenied; });
                await BlockAsync();
                return ReminderRunStatus.Blocked;
            case CalendarOutcome.ConnectionProblem:
                await SaveAsync(id, x => { x.LockedUntilUtc = null; x.DraftId = result.DraftId ?? x.DraftId; });
                _outbox.Pause(new CalendarResult(result.Outcome, null, result.ErrorCode, result.ErrorText));
                return ReminderRunStatus.Paused;
            case CalendarOutcome.Permanent:
                await FailAsync(id, result.ErrorCode, Reason(result), result.DraftId, tally);
                return null;
            default:
                await RetryLaterAsync(id, result.ErrorCode ?? result.Outcome.ToString(), tally, result.DraftId);
                return null;
        }
    }

    private static bool IsSendAsDenied(MailSendResult r) => r.ErrorCode == "ErrorSendAsDenied";

    /// <summary>A Dutch reason without the text of Exchange (that can hold an address).</summary>
    /// <summary>The reason for the admin; Send As, ErrorIrresolvableConflict and a time-out have their own sentence.</summary>
    private static string Reason(MailSendResult r) => MailFailure.Explain(r.ErrorCode) is { } known ? known
        : r.ErrorCode == "NoMailboxAccess" || r.ErrorCode == "ErrorNonExistentMailbox" ? r.ErrorText ?? r.ErrorCode
        : string.Format(CultureInfo.InvariantCulture, ReminderTexts.ExchangeError, r.ErrorCode ?? r.Outcome.ToString());

    private async Task<ReminderRunStatus?> SkipAsync(Reminder row, string reason, Tally tally)
    {
        if (row.DraftId is { } draft) await TryDeleteDraftAsync(draft);
        await SaveAsync(row.ReservationId, x =>
        {
            x.State = ReminderState.Skipped;
            x.LockedUntilUtc = null;
            x.DraftId = null;
            x.LastErrorCode = null;
            x.LastErrorText = reason;
        });
        tally.Skipped++;
        return null;
    }

    private async Task FailAsync(Guid id, string? code, string reason, string? draftId, Tally tally)
    {
        await SaveAsync(id, x =>
        {
            x.State = ReminderState.Failed;
            x.LockedUntilUtc = null;
            x.DraftId = draftId ?? x.DraftId;
            x.LastErrorCode = Trim(code);
            x.LastErrorText = Trim(reason);
        });
        tally.Failed++;
    }

    /// <summary>The retry schedule of the outbox (1, 5, 15 minutes, then every hour); Failed after 24 hours.</summary>
    private async Task RetryLaterAsync(Guid id, string code, Tally tally, string? draftId = null)
    {
        var failed = false;
        await SaveAsync(id, x =>
        {
            var now = Now;
            x.LockedUntilUtc = null;
            x.DraftId = draftId ?? x.DraftId;
            x.Attempts++;
            x.FirstFailureUtc ??= now;
            x.LastErrorCode = Trim(code);
            x.LastErrorText = string.Format(CultureInfo.InvariantCulture, ReminderTexts.Transient, code);
            if (now - x.FirstFailureUtc >= ReminderRules.GiveUpAfter)
            {
                x.State = ReminderState.Failed;
                x.LastErrorText = Trim(string.Format(CultureInfo.InvariantCulture, ReminderTexts.GaveUp, x.LastErrorText));
                failed = true;
            }
            else x.NextAttemptUtc = now + CalendarRetry.Delay(x.Attempts);
        });
        if (failed) tally.Failed++;
    }

    private async Task SaveAsync(Guid id, Action<Reminder> change)
    {
        // Not cancellable: a mail that has been sent must be recorded, also during shutdown.
        await using var db = await _factory.CreateDbContextAsync(CancellationToken.None);
        var x = await db.Reminders.FindAsync(id);
        if (x is null) return;
        change(x);
        x.UpdatedUtc = Now;
        await db.SaveChangesAsync(CancellationToken.None);
    }

    private async Task TryDeleteDraftAsync(string draftId)
    {
        try { await _mail.DeleteDraftAsync(draftId, CancellationToken.None); }
        catch (Exception e) when (e is not OperationCanceledException) { _log.LogDebug(e, "Draft not removed"); }
    }

    private async Task BlockAsync()
    {
        var first = BlockedUntilUtc is null;
        BlockedUntilUtc = Now + ReminderRules.SendAsRetry;
        BlockedReason = ReminderTexts.SendAsDenied;
        if (first) _log.LogWarning("{Message}", string.Format(CultureInfo.InvariantCulture, ReminderTexts.LogSendAs, BlockedUntilUtc));
        int waiting;
        await using (var db = await _factory.CreateDbContextAsync(CancellationToken.None))
            waiting = await db.Reminders.CountAsync(x => x.State == ReminderState.Pending);
        _problems?.Problem(OperationalEvents.ReminderSendAs, waiting);
    }

    private void Unblock()
    {
        BlockedUntilUtc = null;
        BlockedReason = null;
        _problems?.Recovered(OperationalEvents.ReminderSendAs);
    }

    private static string? Trim(string? text) => text is null || text.Length <= 500 ? text : text[..500];

    // ---------- the admin ----------

    public async Task<ReminderStatus> GetStatusAsync()
    {
        var now = Now;
        var zone = Zone;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, zone));
        var startOfToday = BackupSchedule.MomentUtc(today, TimeOnly.MinValue, zone);
        var options = await _settings.GetAsync();
        await using var db = await _factory.CreateDbContextAsync();
        var sentToday = await db.Reminders.CountAsync(x => x.State == ReminderState.Sent && x.SentUtc >= startOfToday);
        var waiting = await db.Reminders.CountAsync(x => x.State == ReminderState.Pending);
        var failed = await db.Reminders.AsNoTracking().Where(x => x.State == ReminderState.Failed)
            .Join(db.Reservations, x => x.ReservationId, r => r.Id, (x, r) => new { x, r })
            .Join(db.Services, y => y.r.ServiceId, v => v.Id, (y, v) => new { y.x, y.r, v })
            .Where(y => y.r.EndUtc > now)
            .OrderBy(y => y.r.StartUtc).Take(200).ToListAsync();
        // The next planned moment of an appointment that has no reminder yet.
        DateTime? next = null;
        var opt = _scheduling.Current;
        foreach (var c in await Candidates(db, now).ToListAsync())
            if (ReminderRules.MomentUtc(c.StartUtc, c.ReminderDays, options.GetTime(), opt, zone) is { } m && m > now && m > c.CreatedUtc && (next is null || m < next))
                next = m;
        return new ReminderStatus(sentToday, waiting,
            failed.Select(y => new ReminderFailedRow(y.r.Id, y.r.StartUtc, ServiceNaming.Label(y.v.Name, y.v.Subtitle), y.x.LastErrorText ?? y.x.LastErrorCode ?? "")).ToList(),
            BlockedUntilUtc > now || BlockedReason != null ? BlockedReason : null, BlockedUntilUtc, LastRunUtc, next);
    }

    /// <summary>"Opnieuw proberen" for a failed reminder: back to Pending, with an audit line (no names or addresses).</summary>
    public async Task<bool> RetryAsync(Guid reservationId, string who)
    {
        var now = Now;
        await using var db = await _factory.CreateDbContextAsync();
        var x = await db.Reminders.FindAsync(reservationId);
        if (x is null || x.State != ReminderState.Failed) return false;
        Audit.Add(db, who, AuditEvents.ReminderRetried(x.LastErrorCode ?? "-"));
        x.State = ReminderState.Pending;
        x.Attempts = 0;
        x.FirstFailureUtc = null;
        x.NextAttemptUtc = now;
        x.LockedUntilUtc = null;
        x.LastErrorCode = null;
        x.LastErrorText = null;
        x.UpdatedUtc = now;
        await db.SaveChangesAsync();
        // A retry by hand also tries Send As again at once.
        BlockedUntilUtc = BlockedUntilUtc is null ? null : now;
        return true;
    }

    /// <summary>
    /// "Testmail versturen": one reminder with test data (Jan Voorbeeld, the chosen service, a working day a week ahead
    /// at 10:00) to an address the admin types, within the allowed domains. Works also with the link and the reminders
    /// off (to test Send As before switching on). The audit line has no address.
    /// </summary>
    public async Task<TestMailResult> SendTestAsync(int serviceId, string address, string who, CancellationToken ct = default)
    {
        var to = (address ?? "").Trim();
        if (!AddressRules.IsLookupAddress(to)) return new TestMailResult(false, ReminderTexts.TestMailNoAddress);
        var calendar = await _calendar.GetAsync();
        if (!CalendarOptionsRules.IsAllowedRecipient(to, calendar.AllowedDomains)) return new TestMailResult(false, ReminderTexts.TestMailDomain);
        if (calendar.ServiceUrl.Length == 0 || calendar.Mailbox.Length == 0) return new TestMailResult(false, ReminderTexts.TestMailNoLink);
        Service? svc;
        await using (var db = await _factory.CreateDbContextAsync(ct))
            svc = await db.Services.AsNoTracking().FirstOrDefaultAsync(s => s.Id == serviceId, ct);
        if (svc is null) return new TestMailResult(false, ReminderTexts.TestMailNoService);

        var options = await _settings.GetAsync();
        var zoneId = _scheduling.Current.TimeZoneId;
        var start = AppointmentPreview.Start(Now, zoneId);
        var frame = _frame is null ? MailFrame.Default : await _frame.GetAsync();
        var (subject, html) = ReminderMail.Build(AppointmentTexts.PreviewName, svc, start, zoneId, await _appUrl.GetAppUrlAsync(), options, frame,
            AppointmentTexts.PreviewGivenName, BookedAssetTexts.Preview);
        var result = await _mail.SendAsync(new MailData(to, AppointmentTexts.PreviewName, subject, html), null, ct);
        if (result.Outcome != CalendarOutcome.Ok && result.DraftId is { } draft) await TryDeleteDraftAsync(draft);

        string message;
        string? reason = null;
        if (result.Outcome == CalendarOutcome.Ok)
        {
            Unblock();
            message = ReminderTexts.TestMailSent;
        }
        else
        {
            if (IsSendAsDenied(result)) await BlockAsync();
            reason = result.Outcome == CalendarOutcome.ConnectionProblem && MailFailure.Explain(result.ErrorCode) is null ? result.ErrorText ?? result.ErrorCode : Reason(result);
            message = string.Format(CultureInfo.InvariantCulture, ReminderTexts.TestMailFailed, reason);
        }
        await using (var db = await _factory.CreateDbContextAsync(CancellationToken.None))
        {
            // Next to the code the same sentence as on the screen (no address or name).
            Audit.Add(db, who, result.Outcome == CalendarOutcome.Ok ? AuditEvents.ReminderTestSent(ServiceNaming.Label(svc.Name, svc.Subtitle))
                : AuditEvents.ReminderTestFailed(ServiceNaming.Label(svc.Name, svc.Subtitle), result.ErrorCode ?? result.Outcome.ToString(), reason));
            await db.SaveChangesAsync(CancellationToken.None);
        }
        return new TestMailResult(result.Outcome == CalendarOutcome.Ok, message);
    }

    private sealed class Tally
    {
        public int Sent, Failed, Skipped;
    }
}

/// <summary>
/// Runs the reminders: after a short wait at startup the first run (which also catches up what was
/// missed, within the margin of an hour), then every minute. A change of the settings wakes it. A run that finds a
/// backup or a clean-up run going waits for the next minute.
/// </summary>
public sealed class ReminderWorker : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);
    /// <summary>After the start: after the outbox has had its first round, before the catch-up of the backup (2 minutes).</summary>
    public static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(60);
    private readonly ReminderService _service;
    private readonly ReminderSignal _signal;
    private readonly ILogger<ReminderWorker> _log;

    public ReminderWorker(ReminderService service, ReminderSignal signal, ILogger<ReminderWorker> log)
    {
        _service = service;
        _signal = signal;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(StartupDelay, stoppingToken); }
        catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await _service.RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception e) { _log.LogError(e, "{Message}", ReminderTexts.LogWorkerError); }
            try { await _signal.WaitAsync(Tick, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
