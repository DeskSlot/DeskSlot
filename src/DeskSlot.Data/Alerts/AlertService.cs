using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DeskSlot.Core;
using DeskSlot.Data.Reminders;

namespace DeskSlot.Data.Alerts;

/// <summary>
/// The tab Meldingen on the page Agenda en e-mail: JSON under the Settings key "alerts", read fresh. The
/// audit line names only what changed, the recipients as a number, never the addresses (like the day report).
/// </summary>
public sealed class AlertSettings(IDbContextFactory<AppDbContext> factory, ICalendarOptionsProvider calendar)
{
    internal const string KeyName = "alerts";

    public async Task<AlertOptions> GetAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        var row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == KeyName);
        if (row is null) return new AlertOptions();
        try { return JsonSerializer.Deserialize<AlertOptions>(row.Value) ?? new AlertOptions(); }
        catch (JsonException) { return new AlertOptions(); }
    }

    public async Task<(List<string> Errors, string Changes)> SaveAsync(AlertOptions input, string who)
    {
        var clean = AlertRules.Clean(input);
        var errors = AlertRules.Validate(clean, (await calendar.GetAsync()).AllowedDomains);
        if (errors.Count > 0) return (errors, "");
        var changes = AlertRules.Changes(AlertRules.Clean(await GetAsync()), clean);
        if (changes.Count == 0) return (errors, AlertTexts.NoChanges);
        await using var db = await factory.CreateDbContextAsync();
        var row = await db.Settings.FindAsync(KeyName);
        var json = JsonSerializer.Serialize(clean);
        if (row is null) db.Settings.Add(new Setting { Key = KeyName, Value = json });
        else row.Value = json;
        var e = AuditEvents.AlertSettingsChanged(changes);
        Audit.Add(db, who, e);
        await db.SaveChangesAsync();
        return (errors, e.Text);
    }
}

/// <summary>
/// The observer of <see cref="ProblemTracker"/>: it only puts a notice of a known kind in a bounded queue
/// in memory and returns at once. TopdeskHealth.Record runs in a request of a user (the tiles), so it must never wait:
/// when the queue is full the notice is dropped, with one log line until the queue has room again. The event log
/// already has the event; the mail is extra.
/// </summary>
public sealed class AlertQueue : IOperationalEventObserver
{
    /// <summary>Far more than ever needed: one notice per problem per 4 hours, and one at the end.</summary>
    public const int Capacity = 50;
    private readonly Channel<OperationalNotice> _channel;
    private readonly ILogger _log;
    private int _full;

    public AlertQueue(ILogger<AlertQueue>? log = null, int capacity = Capacity)
    {
        _channel = Channel.CreateBounded<OperationalNotice>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = false
        });
        _log = log ?? (ILogger)NullLogger.Instance;
    }

    public ChannelReader<OperationalNotice> Reader => _channel.Reader;

    public void Seen(OperationalNotice notice)
    {
        if (AlertKinds.Find(notice.Event.Id) is null) return;
        // TryWrite never waits (with FullMode Wait it returns false when full).
        if (_channel.Writer.TryWrite(notice)) { Interlocked.Exchange(ref _full, 0); return; }
        if (Interlocked.Exchange(ref _full, 1) == 0) _log.LogWarning("{Message}", AlertTexts.LogQueueFull);
    }
}

/// <summary>The last alert of the app (test or real), for the status on the tab: no addresses.</summary>
public sealed record AlertLast(DateTime AtUtc, int EventId, AlertPhase Phase, bool Test, bool Ok, string? Reason);

/// <summary>
/// Sends the alerts by e-mail: one mail to all recipients together, from the desk mailbox, with
/// SendOnceAsync (no kept draft), the shared SendRateLimiter and, inside EwsClient, the shared EwsGate. A failure is
/// tried again after 1, 5 and 15 minutes (the schedule of the outbox); a newer notice of the same kind makes an older
/// retry void. Then a log line and an audit line, no event number: a failed alert never gives another alert. All in
/// memory: after a restart the tracker starts again.
/// </summary>
public sealed class AlertService
{
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly AlertSettings _settings;
    private readonly AlertQueue _queue;
    private readonly ICalendarOptionsProvider _calendar;
    private readonly IAppUrlProvider _appUrl;
    private readonly ISchedulingOptionsProvider _scheduling;
    private readonly IMailService _mail;
    private readonly ReminderSettings _reminders;
    private readonly SendRateLimiter _limiter;
    private readonly TimeProvider _time;
    private readonly IMailFrameProvider? _frame;
    private readonly ILogger _log;
    private readonly object _lock = new();
    private readonly List<Pending> _pending = new();
    private AlertLast? _last;

    private sealed class Pending(OperationalNotice notice)
    {
        public OperationalNotice Notice { get; } = notice;
        public int Attempts { get; set; }
        public DateTime NextUtc { get; set; } = DateTime.MinValue;
    }

    public AlertService(IDbContextFactory<AppDbContext> factory, AlertSettings settings, AlertQueue queue, ICalendarOptionsProvider calendar, IAppUrlProvider appUrl,
        ISchedulingOptionsProvider scheduling, IMailService mail, ReminderSettings reminders, SendRateLimiter limiter, TimeProvider time,
        IMailFrameProvider? frame = null, ILogger<AlertService>? log = null)
    {
        _factory = factory;
        _settings = settings;
        _queue = queue;
        _calendar = calendar;
        _appUrl = appUrl;
        _scheduling = scheduling;
        _mail = mail;
        _reminders = reminders;
        _limiter = limiter;
        _time = time;
        _frame = frame;
        _log = log ?? (ILogger)NullLogger.Instance;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public AlertLast? Last { get { lock (_lock) return _last; } }

    /// <summary>The number of notices that wait for a (next) try.</summary>
    public int Waiting { get { lock (_lock) return _pending.Count; } }

    /// <summary>The earliest moment a waiting notice should be tried, or null.</summary>
    public DateTime? NextAttemptUtc { get { lock (_lock) return _pending.Count == 0 ? null : _pending.Min(p => p.NextUtc); } }

    /// <summary>
    /// One round: take the new notices from the queue (a newer one of the same kind makes a retry of an older one void,
    /// never a notice that was not tried yet), then send every notice that is due, in the order they came.
    /// </summary>
    public async Task RunOnceAsync(CancellationToken ct = default)
    {
        while (_queue.Reader.TryRead(out var n))
            lock (_lock)
            {
                _pending.RemoveAll(p => p.Notice.Event.Id == n.Event.Id && p.Attempts > 0);
                _pending.Add(new Pending(n));
            }
        List<Pending> due;
        lock (_lock) due = _pending.Where(p => p.NextUtc <= Now).ToList();
        foreach (var p in due)
        {
            ct.ThrowIfCancellationRequested();
            if (await TryAsync(p, ct)) lock (_lock) _pending.Remove(p);
        }
    }

    /// <summary>One try. True when the notice is done (sent, skipped or given up); false when it waits for a retry.</summary>
    private async Task<bool> TryAsync(Pending p, CancellationToken ct)
    {
        var n = p.Notice;
        if (AlertKinds.Find(n.Event.Id) is not { } kind) return true;
        var options = await _settings.GetAsync();
        // Checked when sending: the switch and the kind may change while a notice waits.
        if (!options.Enabled) { Debug(n, AlertTexts.SkippedOff); return true; }
        if (!options.IsOn(n.Event.Id)) { Debug(n, AlertTexts.SkippedKindOff); return true; }
        var calendar = await _calendar.GetAsync();
        if (!AlertRules.CanSend(calendar)) { Remember(new AlertLast(Now, n.Event.Id, n.Phase, false, false, AlertTexts.NotConfigured)); return true; }
        var to = MailRecipients.Usable(options.Recipients, calendar.AllowedDomains, AlertRules.MaxRecipients);
        if (to.Count == 0) { Remember(new AlertLast(Now, n.Event.Id, n.Phase, false, false, AlertTexts.SkippedNoRecipients)); return true; }

        var result = await SendAsync(kind, n, to, test: false, ct);
        if (result.Outcome == CalendarOutcome.Ok)
        {
            Remember(new AlertLast(Now, n.Event.Id, n.Phase, false, true, null));
            await AuditAsync(AuditWho.System, AuditEvents.AlertSent(n.Event.Id, n.Phase, to.Count));
            return true;
        }
        p.Attempts++;
        var code = result.ErrorCode ?? result.Outcome.ToString();
        var reason = Reason(result);
        if (result.Outcome == CalendarOutcome.Permanent || p.Attempts >= AlertRules.MaxAttempts)
        {
            Remember(new AlertLast(Now, n.Event.Id, n.Phase, false, false, reason));
            await AuditAsync(AuditWho.System, AuditEvents.AlertFailed(n.Event.Id, n.Phase, to.Count, code, reason));
            _log.LogWarning(AlertTexts.LogFailed, n.Event.Id, code);
            return true;
        }
        p.NextUtc = Now + CalendarRetry.Delay(p.Attempts);
        return false;
    }

    /// <summary>
    /// "Testmelding versturen": an example of the alert "Storing" to the saved recipients, also with the
    /// switch off; "(test)" in the subject. The same sentences as a failed mail when it does not go.
    /// </summary>
    public async Task<(bool Ok, string Message)> SendTestAsync(string who, CancellationToken ct = default)
    {
        var options = await _settings.GetAsync();
        var calendar = await _calendar.GetAsync();
        if (!AlertRules.CanSend(calendar)) return (false, AlertTexts.NotConfigured);
        var to = MailRecipients.Usable(options.Recipients, calendar.AllowedDomains, AlertRules.MaxRecipients);
        if (to.Count == 0) return (false, AlertTexts.TestNoRecipients);
        var now = Now;
        var kind = AlertKinds.Topdesk;
        var notice = new OperationalNotice(kind.Event, AlertPhase.Started, now.AddMinutes(-10), now, ["timeout"]);
        var result = await SendAsync(kind, notice, to, test: true, ct);
        var ok = result.Outcome == CalendarOutcome.Ok;
        var reason = ok ? null : Reason(result);
        Remember(new AlertLast(now, kind.Event.Id, AlertPhase.Started, true, ok, reason));
        await AuditAsync(who, ok ? AuditEvents.AlertTestSent(to.Count) : AuditEvents.AlertTestFailed(to.Count, result.ErrorCode ?? result.Outcome.ToString(), reason));
        return ok ? (true, AlertTexts.TestSent) : (false, string.Format(AlertTexts.Culture, AlertTexts.TestFailed, reason));
    }

    private async Task<MailSendResult> SendAsync(AlertKind kind, OperationalNotice n, List<string> to, bool test, CancellationToken ct)
    {
        var reminders = await _reminders.GetAsync();
        // One counter per minute for all loose mail (5): wait for a place, at most a minute.
        for (var i = 0; i < 60 && !_limiter.TryTake(Now, reminders.PerMinute); i++) await Task.Delay(TimeSpan.FromSeconds(1), ct);
        var zone = TimeZoneHelper.Find(_scheduling.Current.TimeZoneId);
        var frame = _frame is null ? MailFrame.Default : await _frame.GetAsync();
        int? campaigns = kind == AlertKinds.Topdesk && n.Phase != AlertPhase.Recovered ? await RunningCampaignsAsync(ct) : null;
        var (subject, html) = AlertMail.Build(kind, n.Phase, n.SinceUtc, n.AtUtc, n.Args, zone, await _appUrl.GetAppUrlAsync(), reminders.SubjectPrefix, frame, campaigns, test);
        return await _mail.SendOnceAsync(new MailData(to[0], "", subject, html, to.Skip(1).ToList(), null, AlertRules.DraftMarker), ct);
    }

    private async Task<int?> RunningCampaignsAsync(CancellationToken ct)
    {
        try
        {
            await using var db = await _factory.CreateDbContextAsync(ct);
            return await db.Campaigns.CountAsync(c => c.Status == CampaignStatus.Running, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException) { _log.LogDebug(e, "Campaigns not counted"); return null; }
    }

    /// <summary>The reason for the admin: a known code its own sentence (MailFailure), never a text of Exchange.</summary>
    private static string Reason(MailSendResult r) => MailFailure.Explain(r.ErrorCode) ?? string.Format(AlertTexts.Culture, AlertTexts.ExchangeError, r.ErrorCode ?? r.Outcome.ToString());

    private void Remember(AlertLast last) { lock (_lock) _last = last; }

    private void Debug(OperationalNotice n, string why) => _log.LogDebug("Melding {Event} niet per e-mail: {Why}", n.Event.Id, why);

    private async Task AuditAsync(string who, AuditEvent e)
    {
        // Not cancellable: a mail that went must be recorded, also during shutdown.
        await using var db = await _factory.CreateDbContextAsync(CancellationToken.None);
        Audit.Add(db, who, e);
        await db.SaveChangesAsync(CancellationToken.None);
    }
}

/// <summary>Sends the alerts: wakes up for a new notice in the queue, or for a retry that is due (at most a minute).</summary>
public sealed class AlertWorker : BackgroundService
{
    private readonly AlertService _service;
    private readonly AlertQueue _queue;
    private readonly TimeProvider _time;
    private readonly ILogger<AlertWorker> _log;

    public AlertWorker(AlertService service, AlertQueue queue, TimeProvider time, ILogger<AlertWorker> log)
    {
        _service = service;
        _queue = queue;
        _time = time;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await _service.RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                _log.LogError(e, "{Message}", AlertTexts.LogWorkerError);
                try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); } catch (OperationCanceledException) { return; }
            }

            var wait = TimeSpan.FromMinutes(1);
            if (_service.NextAttemptUtc is { } next)
            {
                var until = next - _time.GetUtcNow().UtcDateTime;
                if (until < wait) wait = until < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : until;
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeout.CancelAfter(wait);
            try { await _queue.Reader.WaitToReadAsync(timeout.Token); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (OperationCanceledException) { /* the wait for a retry is over */ }
        }
    }
}
