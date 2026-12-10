using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DeskSlot.Core;
using DeskSlot.Data.Backups;
using DeskSlot.Data.Reports;

namespace DeskSlot.Data.Reminders;

/// <summary>
/// The block Dagrapport on the tab Agenda en e-mail: JSON under the Settings key "dayReport", read fresh.
/// The audit line names only what changed, the recipients as a number, never the addresses.
/// </summary>
public sealed class DayReportSettings(IDbContextFactory<AppDbContext> factory, ICalendarOptionsProvider calendar)
{
    internal const string KeyName = "dayReport";

    public async Task<DayReportMailOptions> GetAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        var row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == KeyName);
        if (row is null) return new DayReportMailOptions();
        try { return JsonSerializer.Deserialize<DayReportMailOptions>(row.Value) ?? new DayReportMailOptions(); }
        catch (JsonException) { return new DayReportMailOptions(); }
    }

    public async Task<(List<string> Errors, string Changes)> SaveAsync(DayReportMailOptions input, string who)
    {
        var clean = DayReportMailRules.Clean(input);
        var errors = DayReportMailRules.Validate(clean, (await calendar.GetAsync()).AllowedDomains);
        if (errors.Count > 0) return (errors, "");
        var old = DayReportMailRules.Clean(await GetAsync());
        var changes = DayReportMailRules.Changes(old, clean);
        if (changes.Count == 0) return (errors, DayReportMailTexts.NoChanges);
        await using var db = await factory.CreateDbContextAsync();
        var row = await db.Settings.FindAsync(KeyName);
        var json = JsonSerializer.Serialize(clean);
        if (row is null) db.Settings.Add(new Setting { Key = KeyName, Value = json });
        else row.Value = json;
        var e = AuditEvents.DayReportSettingsChanged(changes);
        var details = e.Text;
        Audit.Add(db, who, e);
        await db.SaveChangesAsync();
        return (errors, details);
    }
}

/// <summary>The last day report and the next planned one, for the block (no names or addresses).</summary>
public sealed record DayReportStatus(DateOnly? LastDate, ReminderState? LastState, DateTime? LastSentUtc, string? LastReason, int LastRecipients,
    DateTime? NextUtc, DateOnly? NextReport, string? NotPossible);

public sealed record DayReportNowResult(bool Ok, string Message);

/// <summary>
/// The day report by e-mail (FO 10.2). Every round the service looks whether a report
/// is due (DayReportMailRules.Due: a workday, from the set time to the end of that day, so a missed moment is caught up
/// the same day), makes one row per report date (the key: never two mails for one date, also after a restart), sends
/// nothing on a closed day or a day without appointments (a fixed rule), and otherwise makes the PDF "Afspraken per dag"
/// in memory and sends it as an attachment to the recipients through the sending layer of the reminders (IMailService,
/// EwsGate, the desk mailbox, Send As). A failure is tried again (1, 5 and 15 minutes), then Failed with a Dutch reason,
/// an audit line and event 1006 in the Windows event log; Send As missing makes only this report Failed.
/// It does not wait for the calendar link to be on: only the EWS address, the desk mailbox and the web address are needed.
/// </summary>
public sealed class DayReportService
{
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly DayReportSettings _settings;
    private readonly ICalendarOptionsProvider _calendar;
    private readonly IAppUrlProvider _appUrl;   // The one source of the web address
    private readonly ISchedulingOptionsProvider _scheduling;
    private readonly IMailService _mail;
    private readonly DayOverviewStore _store;
    private readonly LogoSettings _logo;
    private readonly ReportColors _colors;
    private readonly MaintenanceGate _gate;
    private readonly TimeProvider _time;
    private readonly IMailFrameProvider? _frame;
    private readonly ProblemTracker? _problems;
    private readonly ILogger _log;

    public DayReportService(IDbContextFactory<AppDbContext> factory, DayReportSettings settings, ICalendarOptionsProvider calendar, IAppUrlProvider appUrl, ISchedulingOptionsProvider scheduling,
        IMailService mail, DayOverviewStore store, LogoSettings logo, ReportColors colors, MaintenanceGate gate, TimeProvider time,
        IMailFrameProvider? frame = null, ProblemTracker? problems = null, ILogger<DayReportService>? log = null)
    {
        _factory = factory;
        _settings = settings;
        _calendar = calendar;
        _appUrl = appUrl;
        _scheduling = scheduling;
        _mail = mail;
        _store = store;
        _logo = logo;
        _colors = colors;
        _gate = gate;
        _time = time;
        _frame = frame;
        _problems = problems;
        _log = log ?? (ILogger)NullLogger.Instance;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;
    private TimeZoneInfo Zone => TimeZoneHelper.Find(_scheduling.Current.TimeZoneId);
    private DateOnly LocalDate(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone));

    /// <summary>Can a day report go at all: the EWS address and the desk mailbox, and the web address (for the link); the same rule as the invitation.</summary>
    public async Task<string?> NotPossibleAsync() => InvitationRules.NotPossible(await _calendar.GetAsync(), await _appUrl.GetAppUrlAsync()) is null ? null : DayReportMailTexts.NotConfigured;

    public async Task<DayReportStatus> GetStatusAsync()
    {
        var options = await _settings.GetAsync();
        DayReportSend? last;
        await using (var db = await _factory.CreateDbContextAsync())
            last = await db.DayReports.AsNoTracking().OrderByDescending(x => x.UpdatedUtc).FirstOrDefaultAsync();
        var next = DayReportMailRules.Next(Now, options, _scheduling.Current, Zone);
        return new DayReportStatus(last?.ReportDate, last?.State, last?.SentUtc, last?.LastErrorText, last?.Recipients ?? 0, next?.AtUtc, next?.Report,
            await NotPossibleAsync());
    }

    /// <summary>One round: plan the report that is due, give up what was not sent the day it was due, send what is waiting.</summary>
    public async Task<ReminderRunStatus> RunOnceAsync(CancellationToken ct = default)
    {
        var calendar = await _calendar.GetAsync();
        if (InvitationRules.NotPossible(calendar, await _appUrl.GetAppUrlAsync()) is not null) return ReminderRunStatus.Disabled;
        var options = await _settings.GetAsync();
        var now = Now;
        var today = LocalDate(now);

        if (DayReportMailRules.Due(now, options, _scheduling.Current, Zone) is { } date)
            await PlanAsync(date, options, calendar, now);

        List<DayReportSend> waiting;
        await using (var db = await _factory.CreateDbContextAsync(ct))
            waiting = await db.DayReports.AsNoTracking().Where(x => x.State == ReminderState.Pending).ToListAsync(ct);
        if (waiting.Count == 0) return ReminderRunStatus.Done;
        if (!_gate.TryEnter(MaintenanceTask.Reminders)) return ReminderRunStatus.Busy;
        try
        {
            foreach (var row in waiting.OrderBy(x => x.ReportDate))
            {
                ct.ThrowIfCancellationRequested();
                // Caught up only on the day it was due: a row of an earlier day is given up.
                if (LocalDate(row.CreatedUtc) < today)
                {
                    await FailAsync(row.ReportDate, "Late", DayReportMailTexts.GaveUp.Replace("{0}", row.LastErrorText ?? "-"), row.DraftId, row.Recipients);
                    continue;
                }
                if (row.NextAttemptUtc > Now) continue;
                await SendAsync(row.ReportDate, options, calendar, ct);
            }
            return ReminderRunStatus.Done;
        }
        finally { _gate.Release(); }
    }

    /// <summary>The row of this date, once: Skipped on a closed day or a day without appointments (the fixed rule), else Pending.</summary>
    private async Task PlanAsync(DateOnly date, DayReportMailOptions options, CalendarOptions calendar, DateTime now)
    {
        await using var db = await _factory.CreateDbContextAsync();
        if (await db.DayReports.AnyAsync(x => x.ReportDate == date)) return;
        var (o, _) = await _store.GetAsync(date, null);
        var recipients = Recipients(options, calendar).Count;
        var row = new DayReportSend { ReportDate = date, Recipients = recipients, CreatedUtc = now, NextAttemptUtc = now, UpdatedUtc = now };
        string? skipped = o.Closed ? DayReportMailTexts.SkippedClosed : o.Empty ? DayReportMailTexts.SkippedEmpty
            : recipients == 0 ? DayReportMailTexts.SkippedNoRecipients : null;
        if (skipped is not null)
        {
            row.State = ReminderState.Skipped;
            row.LastErrorText = skipped;
            Audit.Add(db, AuditWho.System, AuditEvents.DayReportSkipped(date, recipients, skipped));
        }
        db.DayReports.Add(row);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { /* planned at the same moment by another round: that one counts */ }
    }

    private async Task SendAsync(DateOnly date, DayReportMailOptions options, CalendarOptions calendar, CancellationToken ct)
    {
        var now = Now;
        DayReportSend row;
        await using (var db = await _factory.CreateDbContextAsync(ct))
        {
            var claimed = await db.DayReports.Where(x => x.ReportDate == date && x.State == ReminderState.Pending && (x.LockedUntilUtc == null || x.LockedUntilUtc < now))
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.LockedUntilUtc, now + CalendarRetry.LockFor), ct);
            if (claimed == 0) return;
            row = await db.DayReports.AsNoTracking().FirstAsync(x => x.ReportDate == date, ct);
        }
        var to = Recipients(options, calendar);
        if (to.Count == 0) { await SkipAsync(row, DayReportMailTexts.SkippedNoRecipients); return; }
        var made = await MakeAsync(date, options, null);
        if (made is null) { await SkipAsync(row, DayReportMailTexts.SkippedTooMany); return; }

        // A draft is never kept for a next try; a draft of an earlier version of the app is removed first.
        if (row.DraftId is { } old) await TryDeleteDraftAsync(old);
        var mail = new MailData(to[0], "", made.Value.Subject, made.Value.Html, to.Skip(1).ToList(), [made.Value.Pdf], DayReportMailRules.DraftMarker);
        var result = await _mail.SendOnceAsync(mail, ct);
        await DraftsAsync(date, result);
        if (result.Outcome == CalendarOutcome.Ok)
        {
            await SaveAsync(date, x =>
            {
                x.State = ReminderState.Sent;
                x.SentUtc = Now;
                x.Recipients = to.Count;
                x.LockedUntilUtc = null;
                x.DraftId = null;
                x.LastErrorCode = null;
                x.LastErrorText = null;
            }, AuditEvents.DayReportSent(date, to.Count));
            _problems?.Recovered(OperationalEvents.DayReportFailed);
            return;
        }
        // Send As missing (and any other lasting error): Failed at once, with the Send As reason.
        var reason = Reason(result);
        var code = result.ErrorCode ?? result.Outcome.ToString();
        if (result.Outcome == CalendarOutcome.Permanent || row.Attempts + 1 >= DayReportMailRules.MaxAttempts)
        {
            await FailAsync(date, code, result.Outcome == CalendarOutcome.Permanent ? reason : DayReportMailTexts.GaveUp.Replace("{0}", reason), null, to.Count);
            return;
        }
        // The sentence for the admin when the code is known, else the general one with the code.
        var retry = MailFailure.Explain(code, retry: true) ?? string.Format(DayReportMailTexts.Culture, DayReportMailTexts.Transient, code);
        await SaveAsync(date, x =>
        {
            x.Attempts++;
            x.LockedUntilUtc = null;
            x.DraftId = null;
            x.LastErrorCode = Trim(code);
            x.LastErrorText = Trim(retry);
            x.NextAttemptUtc = Now + CalendarRetry.Delay(x.Attempts);
        });
    }

    /// <summary>
    /// After a send: a draft that could not be removed gives an audit line and event 1007 (only the
    /// date and the code); older drafts of the day report that were left behind and are now removed, an audit line with the number.
    /// </summary>
    private async Task DraftsAsync(DateOnly date, MailSendResult result)
    {
        if (!result.DraftLeft && result.Cleaned == 0) return;
        var code = result.ErrorCode ?? result.Outcome.ToString();
        await using (var db = await _factory.CreateDbContextAsync(CancellationToken.None))
        {
            if (result.DraftLeft) Audit.Add(db, AuditWho.System, AuditEvents.DayReportDraftLeft(date, code));
            if (result.Cleaned > 0) Audit.Add(db, AuditWho.System, AuditEvents.DayReportDraftsCleaned(result.Cleaned));
            await db.SaveChangesAsync(CancellationToken.None);
        }
        if (result.DraftLeft)
        {
            _problems?.Note(OperationalEvents.DayReportDraftLeft, D(date), code);
            _log.LogWarning("Concept van het dagrapport voor {Date} niet verwijderd ({Code}).", D(date), code);
        }
    }

    /// <summary>
    /// "Nu mailen" on the tab Afspraken: a deliberate action of a person, so also on a closed day or a day
    /// without appointments (the mail says so in a sentence, the PDF too), to one address within the allowed domains.
    /// Sent at once; no row in the table (the planned report of that date is not touched); an audit line without the address.
    /// </summary>
    public async Task<DayReportNowResult> SendNowAsync(DateOnly date, string address, string who, CancellationToken ct = default)
    {
        var to = (address ?? "").Trim();
        if (!AddressRules.IsLookupAddress(to)) return new(false, DayReportMailTexts.NowBadAddress);
        var calendar = await _calendar.GetAsync();
        if (!CalendarOptionsRules.IsAllowedRecipient(to, calendar.AllowedDomains)) return new(false, DayReportMailTexts.NowOutsideDomains);
        if (InvitationRules.NotPossible(calendar, await _appUrl.GetAppUrlAsync()) is not null) return new(false, DayReportMailTexts.NotConfigured);
        var options = await _settings.GetAsync();
        var (o, _) = await _store.GetAsync(date, null);
        var note = o.OutsideRetention ? ReportTexts.RetentionNote : o.Closed ? ReportTexts.ClosedText(o.ClosedReason) : o.Empty ? ReportTexts.Empty : null;
        var made = await MakeAsync(date, options, note);
        if (made is null) return new(false, string.Format(ReportTexts.Culture, ReportTexts.TooManyAppointments, DayReportRules.MaxAppointments));

        var result = await _mail.SendOnceAsync(new MailData(to, "", made.Value.Subject, made.Value.Html, null, [made.Value.Pdf], DayReportMailRules.DraftMarker), ct);
        await DraftsAsync(date, result);
        var ok = result.Outcome == CalendarOutcome.Ok;
        var reason = ok ? null : Reason(result);
        await using (var db = await _factory.CreateDbContextAsync(CancellationToken.None))
        {
            // The code and the same sentence as on the screen, never an address.
            Audit.Add(db, who, ok ? AuditEvents.DayReportNowSent(date) : AuditEvents.DayReportNowFailed(date, result.ErrorCode ?? result.Outcome.ToString(), reason));
            await db.SaveChangesAsync(CancellationToken.None);
        }
        return ok ? new(true, DayReportMailTexts.NowSent) : new(false, string.Format(DayReportMailTexts.Culture, DayReportMailTexts.NowFailed, reason));
    }

    /// <summary>The mail and the PDF of that date, fresh from the database; null when the report would be too large.</summary>
    private async Task<(string Subject, string Html, MailAttachment Pdf)?> MakeAsync(DateOnly date, DayReportMailOptions options, string? note)
    {
        var (o, _) = await _store.GetAsync(date, null);
        if (o.Lines.Count > DayReportRules.MaxAppointments) return null;
        var pdf = DayReportPdf.Render(o, _store.NowLocal, _colors, await _logo.GetAsync());
        var frame = _frame is null ? MailFrame.Default : await _frame.GetAsync();
        var (subject, html) = DayReportMail.Build(date, o.Lines.Count, note, options, await _appUrl.GetAppUrlAsync(), frame);
        return (subject, html, new MailAttachment(DayReportRules.FileName(date), DayReportMailTexts.Attachment, pdf));
    }

    /// <summary>The recipients of the settings that are (still) within the allowed recipient domains.</summary>
    private static List<string> Recipients(DayReportMailOptions options, CalendarOptions calendar) =>
        MailRecipients.Usable(options.Recipients, calendar.AllowedDomains, DayReportMailRules.MaxRecipients);

    /// <summary>The reason for the admin: a known code (Send As; ErrorIrresolvableConflict; a time-out) its own sentence.</summary>
    private static string Reason(MailSendResult r) => MailFailure.Explain(r.ErrorCode) is { } known ? known
        : r.ErrorCode == "NoMailboxAccess" || r.ErrorCode == "ErrorNonExistentMailbox" ? r.ErrorText ?? r.ErrorCode ?? r.Outcome.ToString()
        : r.Outcome == CalendarOutcome.ConnectionProblem ? r.ErrorText ?? r.ErrorCode ?? r.Outcome.ToString()
        : string.Format(DayReportMailTexts.Culture, DayReportMailTexts.ExchangeError, r.ErrorCode ?? r.Outcome.ToString());

    private async Task SkipAsync(DayReportSend row, string reason)
    {
        if (row.DraftId is { } draft) await TryDeleteDraftAsync(draft);
        await SaveAsync(row.ReportDate, x =>
        {
            x.State = ReminderState.Skipped;
            x.LockedUntilUtc = null;
            x.DraftId = null;
            x.LastErrorText = reason;
        }, AuditEvents.DayReportSkipped(row.ReportDate, row.Recipients, reason));
    }

    private async Task FailAsync(DateOnly date, string code, string reason, string? draftId, int recipients)
    {
        if (draftId is { } draft) await TryDeleteDraftAsync(draft);
        await SaveAsync(date, x =>
        {
            x.State = ReminderState.Failed;
            x.LockedUntilUtc = null;
            x.DraftId = null;
            x.LastErrorCode = Trim(code);
            x.LastErrorText = Trim(reason);
        }, AuditEvents.DayReportFailed(date, recipients, code, reason));
        // Event 1006: only the date and the kind of fault, never an address.
        _problems?.Problem(OperationalEvents.DayReportFailed, D(date), code);
        _log.LogWarning("Dagrapport voor {Date} niet verstuurd ({Code}).", D(date), code);
    }

    private async Task SaveAsync(DateOnly date, Action<DayReportSend> change, AuditEvent? audit = null)
    {
        // Not cancellable: a mail that has been sent must be recorded, also during shutdown.
        await using var db = await _factory.CreateDbContextAsync(CancellationToken.None);
        var x = await db.DayReports.FindAsync(date);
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

    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string? Trim(string? text) => text is null || text.Length <= 500 ? text : text[..500];
}

/// <summary>Plans and sends the day report: a round every minute; the first a minute after the start, which also catches up.</summary>
public sealed class DayReportWorker : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);
    private readonly DayReportService _service;
    private readonly ILogger<DayReportWorker> _log;

    public DayReportWorker(DayReportService service, ILogger<DayReportWorker> log)
    {
        _service = service;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = Tick;
            try { await Task.Delay(wait, stoppingToken); }
            catch (OperationCanceledException) { return; }
            try
            {
                // A backup or reminder round holds the gate: try again soon instead of a whole minute later.
                if (await _service.RunOnceAsync(stoppingToken) == ReminderRunStatus.Busy)
                    await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception e) { _log.LogError(e, "{Message}", DayReportMailTexts.LogWorkerError); }
        }
    }
}
