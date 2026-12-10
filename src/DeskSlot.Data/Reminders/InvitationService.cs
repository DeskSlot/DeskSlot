using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DeskSlot.Core;
using DeskSlot.Data.Backups;

namespace DeskSlot.Data.Reminders;

/// <summary>The invitation of one appointment, as the tab Afspraken shows it (no names or addresses).</summary>
public sealed record InvitationInfo(ReminderState State, DateTime? SentUtc, string? Reason);

public sealed record InvitationRequestResult(bool Ok, string? Error = null);

/// <summary>Wakes the invitation worker when the desk asks for an invitation, so it goes within seconds.</summary>
public sealed class InvitationSignal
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
/// The text of the invitation (block Opnieuw uitnodigen on the tab Agenda en e-mail): JSON under the
/// Settings key "invitation", read fresh; a change gets an audit line without the text.
/// </summary>
public sealed class InvitationSettings(IDbContextFactory<AppDbContext> factory)
{
    internal const string KeyName = "invitation";

    public async Task<InvitationOptions> GetAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        var row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == KeyName);
        if (row is null) return new InvitationOptions();
        try { return JsonSerializer.Deserialize<InvitationOptions>(row.Value) ?? new InvitationOptions(); }
        catch (JsonException) { return new InvitationOptions(); }
    }

    /// <summary>Errors, or the changes ("geen wijzigingen" when nothing changed: then no audit line).</summary>
    public async Task<(List<string> Errors, string Changes)> SaveAsync(InvitationOptions input, string who)
    {
        var clean = InvitationRules.Clean(input);
        var errors = InvitationRules.Validate(clean);
        if (errors.Count > 0) return (errors, "");
        var old = await GetAsync();
        if (old.Text == clean.Text) return (errors, InvitationTexts.NoChanges);
        await using var db = await factory.CreateDbContextAsync();
        var row = await db.Settings.FindAsync(KeyName);
        var json = JsonSerializer.Serialize(clean);
        if (row is null) db.Settings.Add(new Setting { Key = KeyName, Value = json });
        else row.Value = json;
        Audit.Add(db, who, AuditEvents.InvitationTextChanged());
        await db.SaveChangesAsync();
        return (errors, AuditTexts.InvitationTextChangedText);
    }
}

/// <summary>
/// "Opnieuw uitnodigen". The desk asks for it (RequestAsync: a Pending row, at most one per
/// appointment); the worker sends it from the desk mailbox like a reminder: the same address lookup and
/// allowed domains, the same EWS layer (EwsGate), the retry schedule of the outbox, Failed after 24 hours with a Dutch
/// reason. Unlike the reminders it does not wait for the switch of the calendar link: it is a deliberate action of a
/// person, like the test mail; it needs only the EWS address and the desk mailbox (and the web address of the app for
/// the link). A paused link (connection problem) pauses it too. Never at the same time as a backup, a clean-up run or
/// a reminder round (MaintenanceGate). Send As missing makes the invitation Failed with the Send As reason;
/// the desk can try again from the row.
/// </summary>
public sealed class InvitationService
{
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly InvitationSettings _settings;
    private readonly ReminderSettings _reminders;
    private readonly ICalendarOptionsProvider _calendar;
    private readonly IAppUrlProvider _appUrl;   // The one source of the web address
    private readonly ISchedulingOptionsProvider _scheduling;
    private readonly IMailService _mail;
    private readonly CalendarOutbox _outbox;
    private readonly MaintenanceGate _gate;
    private readonly TimeProvider _time;
    private readonly InvitationSignal? _signal;
    private readonly IMailFrameProvider? _frame;
    private readonly ILogger _log;
    // One counter per minute for all loose mail of the app (the setting of the block Herinneringen):
    // the app passes the shared one; a test without it gets its own.
    private readonly SendRateLimiter _limiter;

    public InvitationService(IDbContextFactory<AppDbContext> factory, InvitationSettings settings, ReminderSettings reminders, ICalendarOptionsProvider calendar, IAppUrlProvider appUrl,
        ISchedulingOptionsProvider scheduling, IMailService mail, CalendarOutbox outbox, MaintenanceGate gate, TimeProvider time,
        InvitationSignal? signal = null, IMailFrameProvider? frame = null, ILogger<InvitationService>? log = null, SendRateLimiter? limiter = null)
    {
        _limiter = limiter ?? new SendRateLimiter();
        _factory = factory;
        _settings = settings;
        _reminders = reminders;
        _calendar = calendar;
        _appUrl = appUrl;
        _scheduling = scheduling;
        _mail = mail;
        _outbox = outbox;
        _gate = gate;
        _time = time;
        _signal = signal;
        _frame = frame;
        _log = log ?? (ILogger)NullLogger.Instance;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;
    private TimeZoneInfo Zone => TimeZoneHelper.Find(_scheduling.Current.TimeZoneId);
    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(Now, Zone));

    /// <summary>Can an invitation go at all? Null, or MailNotConfigured or NoAppUrl.</summary>
    public async Task<string?> NotPossibleAsync() => InvitationRules.NotPossible(await _calendar.GetAsync(), await _appUrl.GetAppUrlAsync());

    /// <summary>
    /// The desk asks for an invitation: only for an appointment with status NoShow in the day overview, and at most once
    /// (the key of the table). A Failed invitation is tried again instead (no second row). Audit line with only the id.
    /// </summary>
    public async Task<InvitationRequestResult> RequestAsync(Guid reservationId, string who)
    {
        var now = Now;
        await using var db = await _factory.CreateDbContextAsync();
        var r = await db.Reservations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == reservationId);
        if (r is null || r.Status == ReservationStatus.Cancelled
            || !AttendanceRules.Visible(DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(r.StartUtc, DateTimeKind.Utc), Zone)), Today))
            return new InvitationRequestResult(false, "NotFound");
        if (r.Sam.Length == 0 || r.Name.Length == 0) return new InvitationRequestResult(false, "Anonymous");
        if (r.Status != ReservationStatus.NoShow) return new InvitationRequestResult(false, "NotNoShow");
        if (await NotPossibleAsync() is { } notPossible) return new InvitationRequestResult(false, notPossible);

        var row = await db.Invitations.FindAsync(reservationId);
        if (row is not null)
        {
            if (row.State != ReminderState.Failed) return new InvitationRequestResult(false, "AlreadyInvited");
            row.State = ReminderState.Pending;
            row.Attempts = 0;
            row.FirstFailureUtc = null;
            row.NextAttemptUtc = now;
            row.LockedUntilUtc = null;
            row.LastErrorCode = null;
            row.LastErrorText = null;
            row.UpdatedUtc = now;
            Audit.Add(db, who, AuditEvents.InvitationRetried(reservationId));
        }
        else
        {
            db.Invitations.Add(new Invitation { ReservationId = reservationId, RequestedUtc = now, NextAttemptUtc = now, UpdatedUtc = now });
            Audit.Add(db, who, AuditEvents.InvitationRequested(reservationId));
        }
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { return new InvitationRequestResult(false, "AlreadyInvited"); }   // asked twice at the same moment
        _signal?.Notify();
        return new InvitationRequestResult(true);
    }

    /// <summary>The invitations of these appointments, for the rows of the tab Afspraken.</summary>
    public async Task<Dictionary<Guid, InvitationInfo>> GetAsync(IReadOnlyCollection<Guid> reservationIds)
    {
        var ids = reservationIds.ToList();
        await using var db = await _factory.CreateDbContextAsync();
        return await db.Invitations.AsNoTracking().Where(x => ids.Contains(x.ReservationId))
            .ToDictionaryAsync(x => x.ReservationId, x => new InvitationInfo(x.State, x.SentUtc, x.LastErrorText));
    }

    /// <summary>One round: send what is due, at most the number per minute of the reminders.</summary>
    public async Task<ReminderRunResult> RunOnceAsync(CancellationToken ct = default)
    {
        var calendar = await _calendar.GetAsync();
        if (InvitationRules.NotPossible(calendar, await _appUrl.GetAppUrlAsync()) is not null) return new ReminderRunResult(ReminderRunStatus.Disabled);
        if (_outbox.IsPaused) return new ReminderRunResult(ReminderRunStatus.Paused);
        var now = Now;
        List<Guid> due;
        await using (var db = await _factory.CreateDbContextAsync(ct))
            due = await db.Invitations.AsNoTracking()
                .Where(x => x.State == ReminderState.Pending && x.NextAttemptUtc <= now && (x.LockedUntilUtc == null || x.LockedUntilUtc < now))
                .OrderBy(x => x.NextAttemptUtc).Select(x => x.ReservationId).Take(InvitationRules.BatchSize).ToListAsync(ct);
        if (due.Count == 0) return new ReminderRunResult(ReminderRunStatus.Done);
        if (!_gate.TryEnter(MaintenanceTask.Reminders)) return new ReminderRunResult(ReminderRunStatus.Busy);
        try
        {
            var reminders = await _reminders.GetAsync();
            var options = await _settings.GetAsync();
            var frame = _frame is null ? MailFrame.Default : await _frame.GetAsync();
            var tally = new int[3];   // sent, failed, skipped
            foreach (var id in due)
            {
                ct.ThrowIfCancellationRequested();
                if (!_limiter.TryTake(Now, reminders.PerMinute)) break;   // the rest in a next round
                if (await ProcessAsync(id, calendar, options, reminders.SubjectPrefix, frame, tally, ct) is { } stop)
                    return new ReminderRunResult(stop, tally[0], tally[1], tally[2]);
            }
            return new ReminderRunResult(ReminderRunStatus.Done, tally[0], tally[1], tally[2]);
        }
        finally { _gate.Release(); }
    }

    private async Task<ReminderRunStatus?> ProcessAsync(Guid id, CalendarOptions calendar, InvitationOptions options, string prefix, MailFrame frame, int[] tally, CancellationToken ct)
    {
        var now = Now;
        Invitation row;
        Reservation? r;
        await using (var db = await _factory.CreateDbContextAsync(ct))
        {
            var claimed = await db.Invitations
                .Where(x => x.ReservationId == id && x.State == ReminderState.Pending && (x.LockedUntilUtc == null || x.LockedUntilUtc < now))
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.LockedUntilUtc, now + CalendarRetry.LockFor), ct);
            if (claimed == 0) return null;
            row = await db.Invitations.AsNoTracking().FirstAsync(x => x.ReservationId == id, ct);
            r = await db.Reservations.AsNoTracking().Include(x => x.Service).FirstOrDefaultAsync(x => x.Id == id, ct);
        }

        // Cleared or set to Attended after the request: the invitation goes away.
        if (r?.Service is null || r.Status != ReservationStatus.NoShow || r.Sam.Length == 0)
            return await SkipAsync(row, InvitationTexts.SkippedNotNoShow, tally);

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
            return await SkipAsync(row, address.NoAddress ? InvitationTexts.SkippedNoAddress : InvitationTexts.SkippedDomain, tally);

        var (subject, html) = InvitationMail.Build(r.Name, r.Service, r.StartUtc, _scheduling.Current.TimeZoneId, await _appUrl.GetAppUrlAsync(), options, prefix, frame,
            await PeopleStore.GivenNameAsync(_factory, r.Sam, ct));
        var result = await _mail.SendAsync(new MailData(address.Email, r.Name, subject, html), row.DraftId, ct);
        switch (result.Outcome)
        {
            case CalendarOutcome.Ok:
                await SaveAsync(id, x =>
                {
                    x.State = ReminderState.Sent;
                    x.SentUtc = Now;
                    x.LockedUntilUtc = null;
                    x.DraftId = null;
                    x.LastErrorCode = null;
                    x.LastErrorText = null;
                }, AuditEvents.InvitationSent(id));
                tally[0]++;
                return null;
            case CalendarOutcome.ConnectionProblem:
                await SaveAsync(id, x => { x.LockedUntilUtc = null; x.DraftId = result.DraftId ?? x.DraftId; });
                _outbox.Pause(new CalendarResult(result.Outcome, null, result.ErrorCode, result.ErrorText));
                return ReminderRunStatus.Paused;
            case CalendarOutcome.Permanent:
                // Send As missing included: the Send As reason; the desk tries again from the row once it is solved.
                await FailAsync(id, result.ErrorCode, Reason(result), result.DraftId, tally);
                return null;
            default:
                await RetryLaterAsync(id, result.ErrorCode ?? result.Outcome.ToString(), tally, result.DraftId);
                return null;
        }
    }

    /// <summary>A Dutch reason without the text of Exchange (that can hold an address).</summary>
    private static string Reason(MailSendResult r) => r.ErrorCode == "ErrorSendAsDenied" ? ReminderTexts.SendAsDenied
        : r.ErrorCode == "NoMailboxAccess" || r.ErrorCode == "ErrorNonExistentMailbox" ? r.ErrorText ?? r.ErrorCode
        : F(InvitationTexts.ExchangeError, r.ErrorCode ?? r.Outcome.ToString());

    private async Task<ReminderRunStatus?> SkipAsync(Invitation row, string reason, int[] tally)
    {
        if (row.DraftId is { } draft) await TryDeleteDraftAsync(draft);
        await SaveAsync(row.ReservationId, x =>
        {
            x.State = ReminderState.Skipped;
            x.LockedUntilUtc = null;
            x.DraftId = null;
            x.LastErrorCode = null;
            x.LastErrorText = reason;
        }, AuditEvents.InvitationSkipped(row.ReservationId, reason));
        tally[2]++;
        return null;
    }

    private async Task FailAsync(Guid id, string? code, string reason, string? draftId, int[] tally)
    {
        await SaveAsync(id, x =>
        {
            x.State = ReminderState.Failed;
            x.LockedUntilUtc = null;
            x.DraftId = draftId ?? x.DraftId;
            x.LastErrorCode = Trim(code);
            x.LastErrorText = Trim(reason);
        }, AuditEvents.InvitationFailed(id, code));
        tally[1]++;
    }

    /// <summary>The retry schedule of the outbox (1, 5, 15 minutes, then every hour); Failed after 24 hours.</summary>
    private async Task RetryLaterAsync(Guid id, string code, int[] tally, string? draftId = null)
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
            x.LastErrorText = F(ReminderTexts.Transient, code);
            if (now - x.FirstFailureUtc >= ReminderRules.GiveUpAfter)
            {
                x.State = ReminderState.Failed;
                x.LastErrorText = Trim(F(ReminderTexts.GaveUp, x.LastErrorText));
                failed = true;
            }
            else x.NextAttemptUtc = now + CalendarRetry.Delay(x.Attempts);
        });
        if (failed) tally[1]++;
    }

    private async Task SaveAsync(Guid id, Action<Invitation> change, AuditEvent? audit = null)
    {
        // Not cancellable: a mail that has been sent must be recorded, also during shutdown.
        await using var db = await _factory.CreateDbContextAsync(CancellationToken.None);
        var x = await db.Invitations.FindAsync(id);
        if (x is null) return;
        change(x);
        x.UpdatedUtc = Now;
        if (audit is not null) Audit.Add(db, AuditWho.System, audit);
        await db.SaveChangesAsync(CancellationToken.None);
    }

    private async Task TryDeleteDraftAsync(string draftId)
    {
        try { await _mail.DeleteDraftAsync(draftId, CancellationToken.None); }
        catch (Exception e) when (e is not OperationCanceledException) { _log.LogDebug(e, "Draft not removed"); }
    }

    private static string? Trim(string? text) => text is null || text.Length <= 500 ? text : text[..500];
    private static string F(string format, params object?[] args) => string.Format(CultureInfo.InvariantCulture, format, args);
}

/// <summary>Sends the invitations: a round every minute, and at once when the desk asks for one.</summary>
public sealed class InvitationWorker : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(30);
    private readonly InvitationService _service;
    private readonly InvitationSignal _signal;
    private readonly ILogger<InvitationWorker> _log;

    public InvitationWorker(InvitationService service, InvitationSignal signal, ILogger<InvitationWorker> log)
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
            ReminderRunResult result;
            try { result = await _service.RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception e) { _log.LogError(e, "{Message}", InvitationTexts.LogWorkerError); result = new ReminderRunResult(ReminderRunStatus.Done); }
            // A backup or reminder round holds the gate: try again soon instead of a whole minute later.
            var wait = result.Status == ReminderRunStatus.Busy ? TimeSpan.FromSeconds(30) : Tick;
            try { await _signal.WaitAsync(wait, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
