using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DeskSlot.Core;
using DeskSlot.Data.Backups;

namespace DeskSlot.Data.Reminders;

/// <summary>An appointment the desk cancelled, as the tab Afspraken shows it (the reason and the state of the mail; no address).</summary>
public sealed record DeskCancellationInfo(Guid Id, DateTime StartUtc, DateTime EndUtc, int ServiceId, string Service, string Name, string Organization, string Reason,
    ReminderState State, DateTime? SentUtc, string? Text);

public sealed record CancellationRetryResult(bool Ok, string? Error = null);

/// <summary>Wakes the cancellation worker when the desk cancels, so the mail goes within seconds.</summary>
public sealed class CancellationSignal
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
/// The mail at a cancellation by the desk (tab Annuleren door de balie on the page Agenda en e-mail): JSON
/// under the Settings key "cancellation", read fresh; a change gets an audit line with the switch and "tekst: gewijzigd".
/// </summary>
public sealed class CancellationSettings(IDbContextFactory<AppDbContext> factory)
{
    internal const string KeyName = "cancellation";

    public async Task<CancellationOptions> GetAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        var row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == KeyName);
        if (row is null) return new CancellationOptions();
        try { return JsonSerializer.Deserialize<CancellationOptions>(row.Value) ?? new CancellationOptions(); }
        catch (JsonException) { return new CancellationOptions(); }
    }

    /// <summary>Errors, or the changes ("geen wijzigingen" when nothing changed: then no audit line).</summary>
    public async Task<(List<string> Errors, string Changes)> SaveAsync(CancellationOptions input, string who)
    {
        var clean = CancellationRules.Clean(input);
        var errors = CancellationRules.Validate(clean);
        if (errors.Count > 0) return (errors, "");
        var old = await GetAsync();
        var changes = new AuditChanges().Set(AuditCancelFields.Enabled, old.Enabled, clean.Enabled);
        if (old.Text != clean.Text) changes.Note(AuditCancelFields.Text);
        if (changes.Count == 0) return (errors, CancellationTexts.NoChanges);
        await using var db = await factory.CreateDbContextAsync();
        var row = await db.Settings.FindAsync(KeyName);
        var json = JsonSerializer.Serialize(clean);
        if (row is null) db.Settings.Add(new Setting { Key = KeyName, Value = json });
        else row.Value = json;
        var e = AuditEvents.DeskCancelSettingsChanged(changes);
        Audit.Add(db, who, e);
        await db.SaveChangesAsync();
        return (errors, e.Text);
    }
}

/// <summary>
/// The mail to the colleague after a cancellation by the desk. BookingService makes the
/// row (Pending, at most one per appointment); the worker sends it from the desk mailbox like "Opnieuw uitnodigen":
/// the same address lookup and allowed domains, the same EWS layer (EwsGate), the retry schedule of the
/// outbox, Failed after 24 hours with a Dutch reason. It does not wait for the switch of the calendar link; it needs
/// only the EWS address and the desk mailbox. Without the web address of the app the sentence with the link is left
/// out. A paused link pauses it too; never at the same time as a backup, a clean-up run or a reminder round
/// (MaintenanceGate). Send As missing makes the mail Failed with the Send As reason; the desk can try again.
/// A separate service instead of a change of the tested invitation code (as the invitations have their own next to the reminders).
/// </summary>
public sealed class CancellationService
{
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly CancellationSettings _settings;
    private readonly ReminderSettings _reminders;
    private readonly ICalendarOptionsProvider _calendar;
    private readonly IAppUrlProvider _appUrl;   // The one source of the web address
    private readonly ISchedulingOptionsProvider _scheduling;
    private readonly IMailService _mail;
    private readonly CalendarOutbox _outbox;
    private readonly MaintenanceGate _gate;
    private readonly TimeProvider _time;
    private readonly CancellationSignal? _signal;
    private readonly IMailFrameProvider? _frame;
    private readonly ILogger _log;
    // One counter per minute for all loose mail of the app (the setting of the block Herinneringen):
    // the app passes the shared one; a test without it gets its own.
    private readonly SendRateLimiter _limiter;

    public CancellationService(IDbContextFactory<AppDbContext> factory, CancellationSettings settings, ReminderSettings reminders, ICalendarOptionsProvider calendar, IAppUrlProvider appUrl,
        ISchedulingOptionsProvider scheduling, IMailService mail, CalendarOutbox outbox, MaintenanceGate gate, TimeProvider time,
        CancellationSignal? signal = null, IMailFrameProvider? frame = null, ILogger<CancellationService>? log = null, SendRateLimiter? limiter = null)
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

    /// <summary>Why no mail goes now: null, Off or MailNotConfigured (CancellationRules.NoMail).</summary>
    public async Task<string?> NoMailAsync() => CancellationRules.NoMail(await _settings.GetAsync(), await _calendar.GetAsync());

    /// <summary>Wakes the worker after a cancellation.</summary>
    public void Notify() => _signal?.Notify();

    /// <summary>The appointments of one local day that the desk cancelled, earliest first; <paramref name="filter"/> empty: all services.</summary>
    public async Task<List<DeskCancellationInfo>> GetForDayAsync(DateOnly date, IReadOnlySet<int>? filter)
    {
        var tz = Zone;
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue), tz);
        var endUtc = TimeZoneInfo.ConvertTimeToUtc(date.AddDays(1).ToDateTime(TimeOnly.MinValue), tz);
        var any = filter is null || filter.Count == 0;
        var ids = filter?.ToList() ?? new List<int>();
        await using var db = await _factory.CreateDbContextAsync();
        var rows = await (
            from c in db.DeskCancellations.AsNoTracking()
            join r in db.Reservations.AsNoTracking() on c.ReservationId equals r.Id
            join s in db.Services.AsNoTracking() on r.ServiceId equals s.Id
            where r.StartUtc >= startUtc && r.StartUtc < endUtc && (any || ids.Contains(r.ServiceId))
            select new { r.Id, r.StartUtc, r.EndUtc, r.ServiceId, s.Name, s.Subtitle, Person = r.Name, r.Organization, c.Reason, c.State, c.SentUtc, c.LastErrorText }
        ).ToListAsync();
        return rows.OrderBy(x => x.StartUtc).ThenBy(x => x.Person, StringComparer.CurrentCulture)
            .Select(x => new DeskCancellationInfo(x.Id, x.StartUtc, x.EndUtc, x.ServiceId, ServiceNaming.Label(x.Name, x.Subtitle), x.Person, x.Organization, x.Reason, x.State, x.SentUtc, x.LastErrorText))
            .ToList();
    }

    /// <summary>"Opnieuw proberen" of a failed mail: Pending again (no second row), with an audit line with only the id.</summary>
    public async Task<CancellationRetryResult> RetryAsync(Guid reservationId, string who)
    {
        if (await NoMailAsync() is { } noMail) return new CancellationRetryResult(false, noMail);
        var now = Now;
        await using var db = await _factory.CreateDbContextAsync();
        var row = await db.DeskCancellations.FindAsync(reservationId);
        if (row is null) return new CancellationRetryResult(false, "NotFound");
        if (row.State != ReminderState.Failed) return new CancellationRetryResult(false, "NotFailed");
        row.State = ReminderState.Pending;
        row.Attempts = 0;
        row.FirstFailureUtc = null;
        row.NextAttemptUtc = now;
        row.LockedUntilUtc = null;
        row.LastErrorCode = null;
        row.LastErrorText = null;
        row.UpdatedUtc = now;
        Audit.Add(db, who, AuditEvents.DeskCancelMailRetried(reservationId));
        await db.SaveChangesAsync();
        _signal?.Notify();
        return new CancellationRetryResult(true);
    }

    /// <summary>One round: send what is due, at most the number per minute of the reminders.</summary>
    public async Task<ReminderRunResult> RunOnceAsync(CancellationToken ct = default)
    {
        var now = Now;
        List<Guid> due;
        await using (var db = await _factory.CreateDbContextAsync(ct))
            due = await db.DeskCancellations.AsNoTracking()
                .Where(x => x.State == ReminderState.Pending && x.NextAttemptUtc <= now && (x.LockedUntilUtc == null || x.LockedUntilUtc < now))
                .OrderBy(x => x.NextAttemptUtc).Select(x => x.ReservationId).Take(CancellationRules.BatchSize).ToListAsync(ct);
        if (due.Count == 0) return new ReminderRunResult(ReminderRunStatus.Done);
        var calendar = await _calendar.GetAsync();
        var options = await _settings.GetAsync();
        var noMail = CancellationRules.NoMail(options, calendar);
        if (noMail is null && _outbox.IsPaused) return new ReminderRunResult(ReminderRunStatus.Paused);
        if (!_gate.TryEnter(MaintenanceTask.Reminders)) return new ReminderRunResult(ReminderRunStatus.Busy);
        try
        {
            var reminders = await _reminders.GetAsync();
            var frame = _frame is null ? MailFrame.Default : await _frame.GetAsync();
            var tally = new int[3];   // sent, failed, skipped
            foreach (var id in due)
            {
                ct.ThrowIfCancellationRequested();
                // Switched off or no longer configured after the cancellation: the mail does not go (no Exchange call).
                if (noMail is not null) { await SkipByIdAsync(id, CancellationTexts.NoMailText(noMail), tally); continue; }
                if (!_limiter.TryTake(Now, reminders.PerMinute)) break;   // the rest in a next round
                if (await ProcessAsync(id, calendar, options, reminders.SubjectPrefix, frame, tally, ct) is { } stop)
                    return new ReminderRunResult(stop, tally[0], tally[1], tally[2]);
            }
            return new ReminderRunResult(ReminderRunStatus.Done, tally[0], tally[1], tally[2]);
        }
        finally { _gate.Release(); }
    }

    private async Task<ReminderRunStatus?> ProcessAsync(Guid id, CalendarOptions calendar, CancellationOptions options, string prefix, MailFrame frame, int[] tally, CancellationToken ct)
    {
        var now = Now;
        DeskCancellation row;
        Reservation? r;
        await using (var db = await _factory.CreateDbContextAsync(ct))
        {
            var claimed = await db.DeskCancellations
                .Where(x => x.ReservationId == id && x.State == ReminderState.Pending && (x.LockedUntilUtc == null || x.LockedUntilUtc < now))
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.LockedUntilUtc, now + CalendarRetry.LockFor), ct);
            if (claimed == 0) return null;
            row = await db.DeskCancellations.AsNoTracking().FirstAsync(x => x.ReservationId == id, ct);
            r = await db.Reservations.AsNoTracking().Include(x => x.Service).FirstOrDefaultAsync(x => x.Id == id, ct);
        }
        if (r?.Service is null || r.Sam.Length == 0) return await SkipAsync(row, CancellationTexts.SkippedNoAddress, tally);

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
            return await SkipAsync(row, address.NoAddress ? CancellationTexts.SkippedNoAddress : CancellationTexts.SkippedDomain, tally);

        var (subject, html) = CancellationMail.Build(r.Name, r.Service, r.StartUtc, _scheduling.Current.TimeZoneId, row.Reason, await _appUrl.GetAppUrlAsync(), options, prefix, frame,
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
                }, AuditEvents.DeskCancelMailSent(id));
                tally[0]++;
                return null;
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

    /// <summary>A Dutch reason without the text of Exchange (that can hold an address).</summary>
    private static string Reason(MailSendResult r) => r.ErrorCode == "ErrorSendAsDenied" ? ReminderTexts.SendAsDenied
        : r.ErrorCode == "NoMailboxAccess" || r.ErrorCode == "ErrorNonExistentMailbox" ? r.ErrorText ?? r.ErrorCode
        : F(CancellationTexts.ExchangeError, r.ErrorCode ?? r.Outcome.ToString());

    private async Task SkipByIdAsync(Guid id, string reason, int[] tally)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var row = await db.DeskCancellations.AsNoTracking().FirstOrDefaultAsync(x => x.ReservationId == id && x.State == ReminderState.Pending);
        if (row is not null) await SkipAsync(row, reason, tally);
    }

    private async Task<ReminderRunStatus?> SkipAsync(DeskCancellation row, string reason, int[] tally)
    {
        if (row.DraftId is { } draft) await TryDeleteDraftAsync(draft);
        await SaveAsync(row.ReservationId, x =>
        {
            x.State = ReminderState.Skipped;
            x.LockedUntilUtc = null;
            x.DraftId = null;
            x.LastErrorCode = null;
            x.LastErrorText = reason;
        }, AuditEvents.DeskCancelMailSkipped(row.ReservationId, reason));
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
        }, AuditEvents.DeskCancelMailFailed(id, code));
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
        }, null);
        if (failed)
        {
            tally[1]++;
            await AuditAsync(AuditEvents.DeskCancelMailFailed(id, code));
        }
    }

    private async Task SaveAsync(Guid id, Action<DeskCancellation> change, AuditEvent? audit = null)
    {
        // Not cancellable: a mail that has been sent must be recorded, also during shutdown.
        await using var db = await _factory.CreateDbContextAsync(CancellationToken.None);
        var x = await db.DeskCancellations.FindAsync(id);
        if (x is null) return;
        change(x);
        x.UpdatedUtc = Now;
        if (audit is not null) Audit.Add(db, AuditWho.System, audit);
        await db.SaveChangesAsync(CancellationToken.None);
    }

    private async Task AuditAsync(AuditEvent e)
    {
        await using var db = await _factory.CreateDbContextAsync(CancellationToken.None);
        Audit.Add(db, AuditWho.System, e);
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

/// <summary>Sends the mails at a cancellation by the desk: a round every minute, and at once after a cancellation.</summary>
public sealed class CancellationWorker : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(30);
    private readonly CancellationService _service;
    private readonly CancellationSignal _signal;
    private readonly ILogger<CancellationWorker> _log;

    public CancellationWorker(CancellationService service, CancellationSignal signal, ILogger<CancellationWorker> log)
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
            catch (Exception e) { _log.LogError(e, "{Message}", CancellationTexts.LogWorkerError); result = new ReminderRunResult(ReminderRunStatus.Done); }
            var wait = result.Status == ReminderRunStatus.Busy ? TimeSpan.FromSeconds(30) : Tick;
            try { await _signal.WaitAsync(wait, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
