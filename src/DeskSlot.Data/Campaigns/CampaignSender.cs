using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DeskSlot.Core;
using DeskSlot.Data.Backups;
using DeskSlot.Data.Topdesk;

namespace DeskSlot.Data.Campaigns;

public enum CampaignRunStatus { Done, Disabled, Paused, Busy, Limited }

public sealed record CampaignRunResult(CampaignRunStatus Status, int Sent = 0, int Failed = 0, int Dropped = 0);

/// <summary>What the tab Verzending shows: only numbers and fixed texts, never a name or an address.</summary>
public sealed record CampaignSendStatus(int Waiting, int Invited, int Booked, int BookedLate, int Dropped, int Failed,
    int InvitationsSent, int RemindersSent, int SentToday, int NoResponse, IReadOnlyList<(string Text, int Count)> DropReasons,
    NextSending? Next, string? Notice);

public sealed record CampaignTestResult(bool Ok, string Message);

/// <summary>Wakes the campaign worker after Starten or Hervatten, so the first mails go within seconds.</summary>
public sealed class CampaignSignal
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
/// Sends the mails of the campaigns, through the existing mail layer: the desk
/// mailbox (Send As), EwsGate, the one counter per minute of all loose mail (the setting of the block Herinneringen),
/// the retry schedule of the outbox, the pause of the calendar link and the MaintenanceGate. Per campaign only on a
/// send day that is an open day, within the window, spread evenly (CampaignSendRules.AllowedByNow), longest waiting
/// first, invitations and reminders together; never more than one mail per person per day (also over campaigns), and
/// never more than the daily ceiling of the app. Just before every mail the person and his assets are read again from
/// TOPdesk and the same decision as the tiles is made for him (CampaignSelection): no longer fitting = dropped with the
/// reason; TOPdesk not answering = the mail waits (never a mail without that check). Without Send As the campaign
/// pauses by itself (event 1009); a limit of Exchange stops it for the day; another permanent error makes that one
/// person failed. 30 days after the deadline a campaign ends by itself.
/// </summary>
public sealed class CampaignSender
{
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly BookingService _booking;
    private readonly TopdeskSettings _topdesk;
    private readonly ICalendarOptionsProvider _calendar;
    private readonly IAppUrlProvider _appUrl;
    private readonly IMailService _mail;
    private readonly CalendarOutbox _outbox;
    private readonly MaintenanceGate _gate;
    private readonly TimeProvider _time;
    private readonly SendRateLimiter _limiter;
    private readonly Reminders.ReminderSettings _reminders;
    private readonly IPopulationSource _population;
    private readonly IMailFrameProvider? _frame;
    private readonly ProblemTracker? _problems;
    private readonly ILogger _log;

    public CampaignSender(IDbContextFactory<AppDbContext> factory, BookingService booking, TopdeskSettings topdesk, ICalendarOptionsProvider calendar,
        IAppUrlProvider appUrl, IMailService mail, CalendarOutbox outbox, MaintenanceGate gate, TimeProvider time, SendRateLimiter limiter,
        Reminders.ReminderSettings reminders, IPopulationSource population, IMailFrameProvider? frame = null, ProblemTracker? problems = null,
        ILogger<CampaignSender>? log = null)
    {
        _factory = factory;
        _booking = booking;
        _topdesk = topdesk;
        _calendar = calendar;
        _appUrl = appUrl;
        _mail = mail;
        _outbox = outbox;
        _gate = gate;
        _time = time;
        _limiter = limiter;
        _reminders = reminders;
        _population = population;
        _frame = frame;
        _problems = problems;
        _log = log ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>Exchange reported a sending limit on this day: nothing more that day (in memory; after a restart one try).</summary>
    public DateOnly? LimitDay { get; private set; }
    /// <summary>The daily ceiling of the app was reached on this day.</summary>
    public DateOnly? CapDay { get; private set; }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;
    private TimeZoneInfo Zone => _booking.Zone;
    private DateOnly Today => _booking.Today;
    private TimeOnly LocalTime => TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(Now, Zone));
    private DateTime DayStartUtc(DateOnly day) => TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue), Zone);

    /// <summary>Stopped: the campaign is no longer running (paused; ended or deleted during the round).</summary>
    private enum Outcome { Sent, Failed, Dropped, Skipped, TopdeskWait, SendAs, Limited, Connection, Stopped }

    /// <summary>One round of the worker.</summary>
    public async Task<CampaignRunResult> RunOnceAsync(CancellationToken ct = default)
    {
        var today = Today;
        List<Campaign> live;
        await using (var db = await _factory.CreateDbContextAsync(ct))
            live = await db.Campaigns.AsNoTracking().Include(c => c.Services)
                .Where(c => c.Status == CampaignStatus.Running || c.Status == CampaignStatus.Paused).ToListAsync(ct);
        foreach (var c in live.Where(c => CampaignSendRules.EndsBySelf(c, today)).ToList())
        {
            await EndBySelfAsync(c.Id);
            live.Remove(c);
        }
        await ReportDaysAsync(live, today);

        var running = live.Where(c => c.Status == CampaignStatus.Running).ToList();
        if (running.Count == 0) return new CampaignRunResult(CampaignRunStatus.Done);
        var calendar = await _calendar.GetAsync();
        var appUrl = await _appUrl.GetAppUrlAsync();
        if (InvitationRules.NotPossible(calendar, appUrl) is not null) return new CampaignRunResult(CampaignRunStatus.Disabled);
        if (_outbox.IsPaused) return new CampaignRunResult(CampaignRunStatus.Paused);
        if (LimitDay == today || CapDay == today) return new CampaignRunResult(CampaignRunStatus.Limited);
        var closed = _booking.ClosedDates;
        var time = LocalTime;
        var active = running.Where(c => CampaignSendRules.AllowedByNow(c, today, time, closed) > 0).ToList();
        if (active.Count == 0) return new CampaignRunResult(CampaignRunStatus.Done);
        if (!_gate.TryEnter(MaintenanceTask.Reminders)) return new CampaignRunResult(CampaignRunStatus.Busy);
        try
        {
            var round = new Round(calendar, appUrl, (await _reminders.GetAsync()).PerMinute, _frame is null ? MailFrame.Default : await _frame.GetAsync(),
                await _topdesk.GetFilterAsync(), await _population.GetAsync(), DayStartUtc(today), await CountAppMailsAsync(DayStartUtc(today), ct));
            foreach (var c in active)
                if (await RunCampaignAsync(c, round, ct) is { } stop) return round.Result(stop);
            return round.Result(CampaignRunStatus.Done);
        }
        finally { _gate.Release(); }
    }

    private sealed class Round(CalendarOptions calendar, string appUrl, int perMinute, MailFrame frame, TopdeskFilterOptions filter, IAssetPopulation source,
        DateTime dayStartUtc, int appSent)
    {
        public CalendarOptions Calendar { get; } = calendar;
        public string AppUrl { get; } = appUrl;
        public int PerMinute { get; } = perMinute;
        public MailFrame Frame { get; } = frame;
        public TopdeskFilterOptions Filter { get; } = filter;
        public IAssetPopulation Source { get; } = source;
        public DateTime DayStartUtc { get; } = dayStartUtc;
        public int AppSent { get; set; } = appSent;
        public int Sent, Failed, Dropped;
        public CampaignRunResult Result(CampaignRunStatus s) => new(s, Sent, Failed, Dropped);
    }

    /// <summary>Null: go on with the next campaign; otherwise stop the round with this status.</summary>
    private async Task<CampaignRunStatus?> RunCampaignAsync(Campaign c, Round round, CancellationToken ct)
    {
        var now = Now;
        var today = Today;
        var allowed = CampaignSendRules.AllowedByNow(c, today, LocalTime, _booking.ClosedDates);
        List<CampaignPerson> people;
        Dictionary<int, CampaignMail> open;
        MailedToday mailed;
        int used;
        await using (var db = await _factory.CreateDbContextAsync(ct))
        {
            // The number of the day counts only real mails (sent, failed, or waiting to go), never a dropped person.
            // A mail that waits for a retry is never held back by that number (it
            // counts in that number itself, so it would block itself after a pause or a smaller window).
            used = await UsedTodayAsync(db, c.Id, round.DayStartUtc, ct);
            people = await db.CampaignPeople.AsNoTracking()
                .Where(p => p.CampaignId == c.Id && (p.State == CampaignPersonState.Waiting || p.State == CampaignPersonState.Invited)).ToListAsync(ct);
            open = (await db.CampaignMails.AsNoTracking().Where(m => m.CampaignId == c.Id && m.State == ReminderState.Pending).ToListAsync(ct))
                .GroupBy(m => m.PersonId).ToDictionary(g => g.Key, g => g.First());
            mailed = await MailedTodayAsync(db, round.DayStartUtc, ct);
        }
        var quota = allowed - used;
        var byId = people.ToDictionary(p => p.Id);
        // First the mails that wait for a retry (they already count for their day), then the longest waiting.
        var retries = open.Values.Where(m => m.NextAttemptUtc <= now && (m.LockedUntilUtc == null || m.LockedUntilUtc < now) && byId.ContainsKey(m.PersonId))
            .OrderBy(m => m.NextAttemptUtc).Select(m => (Person: byId[m.PersonId], Mail: (CampaignMail?)m));
        var fresh = CampaignSendRules.DueNow(c, people, today, Zone, open.Keys.ToHashSet(), mailed)
            .Select(p => (Person: p, Mail: (CampaignMail?)null));
        SelectionContext? context = null;
        foreach (var (person, mail) in retries.Concat(fresh).Take(CampaignSendRules.BatchSize))
        {
            if (mail is null && (quota <= 0 || mailed.Blocks(person))) continue;
            if (round.AppSent >= CampaignSendRules.DailyCap)
            {
                CapDay = today;
                _log.LogWarning("Het dagplafond van {Cap} mails van de app is bereikt; de campagnes gaan morgen verder.", CampaignSendRules.DailyCap);
                return CampaignRunStatus.Limited;
            }
            if (!_limiter.TryTake(Now, round.PerMinute)) return CampaignRunStatus.Done;   // the rest in a next round
            ct.ThrowIfCancellationRequested();
            context ??= await _booking.GetSelectionContextAsync(c.Services.Select(s => s.ServiceId).ToHashSet(), round.Filter, round.Calendar.AllowedDomains);
            var outcome = await ProcessAsync(c, person, mail, context, round, ct);
            if (mail is null && outcome is not (Outcome.Skipped or Outcome.Dropped or Outcome.Stopped))
            {
                quota--;
                mailed.Add(person);
            }
            switch (outcome)
            {
                case Outcome.Sent: round.Sent++; round.AppSent++; break;
                case Outcome.Failed: round.Failed++; break;
                case Outcome.Dropped: round.Dropped++; break;
                case Outcome.TopdeskWait: return null;   // TOPdesk did not answer: this campaign waits (the mail is not sent)
                case Outcome.Stopped: return null;       // paused, ended or deleted meanwhile: nothing more of it this round
                case Outcome.SendAs: return null;        // this campaign paused; another may still go
                case Outcome.Limited: return CampaignRunStatus.Limited;
                case Outcome.Connection: return CampaignRunStatus.Paused;
            }
        }
        return null;
    }

    private async Task<Outcome> ProcessAsync(Campaign c, CampaignPerson person, CampaignMail? existing, SelectionContext context, Round round, CancellationToken ct)
    {
        var now = Now;
        int mailId;
        var created = false;
        await using (var db = await _factory.CreateDbContextAsync(ct))
        {
            // Pauzeren, Beëindigen or Verwijderen during the round stops the campaign before the next mail.
            if (!await IsRunningAsync(db, c.Id, ct)) return Outcome.Stopped;
            if (existing is null)
            {
                var kind = person.State == CampaignPersonState.Waiting ? CampaignMailKind.Invitation : CampaignMailKind.Reminder;
                var row = new CampaignMail
                {
                    PersonId = person.Id, CampaignId = c.Id, Kind = kind, Number = kind == CampaignMailKind.Invitation ? 0 : person.RemindersSent + 1,
                    CreatedUtc = now, NextAttemptUtc = now, LockedUntilUtc = now + CalendarRetry.LockFor, UpdatedUtc = now
                };
                db.CampaignMails.Add(row);
                try { await db.SaveChangesAsync(ct); }
                catch (DbUpdateException) { return Outcome.Skipped; }   // that mail exists already (a second process, or sent before)
                existing = row;
                created = true;
            }
            else
            {
                var claimed = await db.CampaignMails.Where(m => m.Id == existing.Id && m.State == ReminderState.Pending && (m.LockedUntilUtc == null || m.LockedUntilUtc < now))
                    .ExecuteUpdateAsync(u => u.SetProperty(m => m.LockedUntilUtc, now + CalendarRetry.LockFor), ct);
                if (claimed == 0) return Outcome.Skipped;
            }
            mailId = existing.Id;
        }

        // The check just before the mail: the person and his assets again from TOPdesk, the same decision as the tiles.
        var templates = context.Types.Select(t => t.TemplateId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var read = await round.Source.ReadPersonAsync(person.Username,
            new PopulationQuery(templates, round.Filter.DateField, round.Filter.OrganizationField, round.Filter.DepartmentField), ct);
        if (!read.Ok)
        {
            await SaveMailAsync(mailId, m => { m.LockedUntilUtc = null; m.NextAttemptUtc = Now + CampaignSendRules.TopdeskWait; m.LastErrorCode = CampaignSendRules.TopdeskWaitCode; });
            return Outcome.TopdeskWait;
        }
        var candidate = CampaignSelection.Select(context, read.Persons, read.Assets).Candidates
            .FirstOrDefault(x => string.Equals(x.PersonId, person.TopdeskId, StringComparison.OrdinalIgnoreCase));
        if (candidate is null) return await DropAsync(person, mailId, existing.DraftId, CampaignSendTexts.NotInTopdesk);
        if (candidate.Reason == CampaignReason.RunningAppointment && await LinkRunningAsync(c, person, mailId, existing.DraftId)) return Outcome.Skipped;
        if (candidate.Reason != CampaignReason.Invited || candidate.ServiceId is not int serviceId || !c.Services.Any(s => s.ServiceId == serviceId))
            return await DropAsync(person, mailId, existing.DraftId, candidate.Reason.ToString());

        var svc = context.OpenServices.First(s => s.Id == serviceId);
        var service = ServiceNaming.Label(svc.Name, svc.Subtitle);
        var assets = candidate.Assets.Select(a => new BookedAsset(a.TemplateName, a.Name)).ToList();
        var given = read.Persons.FirstOrDefault(p => string.Equals(p.Id, person.TopdeskId, StringComparison.OrdinalIgnoreCase))?.FirstName;
        var (subject, html) = CampaignMailBuilder.Build(existing.Kind, c, candidate.Name, given, service, serviceId, assets, round.AppUrl, round.Frame);
        var email = candidate.Email.Trim().ToLowerInvariant();
        // The status again just before Exchange, after reading TOPdesk (that can take up to 5 seconds).
        // Not running any more: nothing goes out, nobody drops out, no attempt counts and nothing counts for the day.
        if (await ReleaseIfStoppedAsync(c.Id, mailId, created, ct)) return Outcome.Stopped;
        var result = await _mail.SendAsync(new MailData(email, candidate.Name, subject, html), existing.DraftId, ct);
        switch (result.Outcome)
        {
            case CalendarOutcome.Ok:
                var kind = existing.Kind;
                await SaveMailAsync(mailId, m =>
                {
                    m.State = ReminderState.Sent;
                    m.SentUtc = Now;
                    m.LockedUntilUtc = null;
                    m.DraftId = null;
                    m.LastErrorCode = null;
                    m.LastErrorText = null;
                }, p =>
                {
                    p.State = CampaignPersonState.Invited;
                    p.LastMailUtc = Now;
                    if (kind == CampaignMailKind.Reminder) p.RemindersSent++;
                    p.Email = email;
                    p.DisplayName = candidate.Name;
                    p.ServiceId = serviceId;
                    p.Assets = BookedAssets.Serialize(assets);
                    p.Reason = null;
                }, person.Id);
                _problems?.Recovered(OperationalEvents.CampaignSendAs);
                return Outcome.Sent;
            case CalendarOutcome.ConnectionProblem:
                await SaveMailAsync(mailId, m => { m.LockedUntilUtc = null; m.DraftId = result.DraftId ?? m.DraftId; });
                _outbox.Pause(new CalendarResult(result.Outcome, null, result.ErrorCode, result.ErrorText));
                return Outcome.Connection;
            case CalendarOutcome.Permanent when result.ErrorCode == "ErrorSendAsDenied":
                // Nothing is lost: the mail waits (no attempt counts) and the campaign pauses until an admin resumes it.
                await SaveMailAsync(mailId, m => { m.LockedUntilUtc = null; m.DraftId = result.DraftId ?? m.DraftId; m.LastErrorCode = result.ErrorCode; m.LastErrorText = ReminderTexts.SendAsDenied; });
                await PauseForSendAsAsync(c.Id);
                return Outcome.SendAs;
            case CalendarOutcome.Permanent when result.ErrorCode is { } code && CampaignSendRules.LimitCodes.Contains(code):
                LimitDay = Today;
                await SaveMailAsync(mailId, m => { m.LockedUntilUtc = null; m.DraftId = result.DraftId ?? m.DraftId; m.NextAttemptUtc = DayStartUtc(Today.AddDays(1)); });
                _log.LogWarning("Exchange meldde een verzendlimiet ({Code}); de campagnes versturen vandaag niets meer.", code);
                return Outcome.Limited;
            case CalendarOutcome.Permanent:
                await FailAsync(mailId, person.Id, result.ErrorCode, Reason(result), result.DraftId);
                return Outcome.Failed;
            default:
                return await RetryLaterAsync(mailId, person.Id, result.ErrorCode ?? result.Outcome.ToString(), result.DraftId) ? Outcome.Failed : Outcome.Skipped;
        }
    }

    private static Task<bool> IsRunningAsync(AppDbContext db, int campaignId, CancellationToken ct) =>
        db.Campaigns.AnyAsync(x => x.Id == campaignId && x.Status == CampaignStatus.Running, ct);

    /// <summary>
    /// True when the campaign no longer runs (or no longer exists); the claim of the mail is then
    /// released. A mail made in this round is removed again (the person keeps waiting and the mail is made again
    /// after Hervatten, so it does not count for the number of the day); a mail that waited for a retry stays waiting,
    /// with its draft, without an attempt. A deleted campaign took its mails along: then there is nothing to release.
    /// </summary>
    private async Task<bool> ReleaseIfStoppedAsync(int campaignId, int mailId, bool created, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        if (await IsRunningAsync(db, campaignId, ct)) return false;
        if (created) await db.CampaignMails.Where(m => m.Id == mailId && m.State == ReminderState.Pending).ExecuteDeleteAsync(ct);
        else await db.CampaignMails.Where(m => m.Id == mailId).ExecuteUpdateAsync(u => u.SetProperty(m => m.LockedUntilUtc, (DateTime?)null), ct);
        return true;
    }

    /// <summary>A Dutch reason without the text of Exchange (that can hold an address).</summary>
    private static string Reason(MailSendResult r) => MailFailure.Explain(r.ErrorCode)
        ?? string.Format(CultureInfo.InvariantCulture, InvitationTexts.ExchangeError, r.ErrorCode ?? r.Outcome.ToString());

    /// <summary>
    /// The person has an appointment for the service of the invitation in the meantime: it counts as booked (linked to
    /// that reservation, so a cancellation brings the reminders back). False: an appointment for another service.
    /// </summary>
    private async Task<bool> LinkRunningAsync(Campaign c, CampaignPerson person, int mailId, string? draftId)
    {
        var now = Now;
        Guid? reservation;
        await using (var db = await _factory.CreateDbContextAsync())
        {
            var userIds = await db.Users.AsNoTracking().Where(u => u.Username != null && u.Username.ToLower() == person.UsernameKey).Select(u => u.Id).ToListAsync();
            var services = c.Services.Select(s => s.ServiceId).ToList();
            reservation = await db.Reservations.AsNoTracking()
                .Where(r => userIds.Contains(r.Sam) && r.Status == ReservationStatus.Booked && r.EndUtc > now && services.Contains(r.ServiceId))
                .OrderBy(r => r.StartUtc).Select(r => (Guid?)r.Id).FirstOrDefaultAsync();
        }
        if (reservation is null) return false;
        if (draftId is { } d) await TryDeleteDraftAsync(d);
        var state = CampaignSendRules.BookedState(c, Today);
        await SaveMailAsync(mailId, m => { m.State = ReminderState.Skipped; m.LockedUntilUtc = null; m.DraftId = null; m.LastErrorText = CampaignSendTexts.State(state); },
            p => { p.State = state; p.ReservationId = reservation; p.Reason = null; }, person.Id);
        return true;
    }

    private async Task<Outcome> DropAsync(CampaignPerson person, int mailId, string? draftId, string reason)
    {
        if (draftId is { } d) await TryDeleteDraftAsync(d);
        await SaveMailAsync(mailId, m =>
        {
            m.State = ReminderState.Skipped;
            m.LockedUntilUtc = null;
            m.DraftId = null;
            m.LastErrorText = CampaignSendTexts.Reason(reason);
        }, p => { p.State = CampaignPersonState.Dropped; p.Reason = reason; }, person.Id);
        return Outcome.Dropped;
    }

    private async Task FailAsync(int mailId, int personId, string? code, string reason, string? draftId)
    {
        await SaveMailAsync(mailId, m =>
        {
            m.State = ReminderState.Failed;
            m.LockedUntilUtc = null;
            m.DraftId = draftId ?? m.DraftId;
            m.LastErrorCode = Trim(code);
            m.LastErrorText = Trim(reason);
        }, p => { p.State = CampaignPersonState.Failed; p.Reason = CampaignSendTexts.MailFailed; }, personId);
    }

    /// <summary>The retry schedule of the outbox (1, 5, 15 minutes, then every hour); Failed after 24 hours. True: failed now.</summary>
    private async Task<bool> RetryLaterAsync(int mailId, int personId, string code, string? draftId)
    {
        var failed = false;
        await SaveMailAsync(mailId, m =>
        {
            var now = Now;
            m.LockedUntilUtc = null;
            m.DraftId = draftId ?? m.DraftId;
            m.Attempts++;
            m.FirstFailureUtc ??= now;
            m.LastErrorCode = Trim(code);
            m.LastErrorText = string.Format(CultureInfo.InvariantCulture, ReminderTexts.Transient, code);
            if (now - m.FirstFailureUtc >= ReminderRules.GiveUpAfter)
            {
                m.State = ReminderState.Failed;
                m.LastErrorText = Trim(string.Format(CultureInfo.InvariantCulture, ReminderTexts.GaveUp, m.LastErrorText));
                failed = true;
            }
            else m.NextAttemptUtc = now + CalendarRetry.Delay(m.Attempts);
        });
        if (failed) await SaveMailAsync(mailId, _ => { }, p => { p.State = CampaignPersonState.Failed; p.Reason = CampaignSendTexts.MailFailed; }, personId);
        return failed;
    }

    private async Task SaveMailAsync(int mailId, Action<CampaignMail> change, Action<CampaignPerson>? person = null, int personId = 0)
    {
        // Not cancellable: a mail that has been sent must be recorded, also during shutdown.
        await using var db = await _factory.CreateDbContextAsync(CancellationToken.None);
        var m = await db.CampaignMails.FindAsync(mailId);
        if (m is null) return;
        change(m);
        m.UpdatedUtc = Now;
        if (person is not null && await db.CampaignPeople.FindAsync(personId) is { } p)
        {
            person(p);
            p.UpdatedUtc = Now;
        }
        await db.SaveChangesAsync(CancellationToken.None);
    }

    private async Task PauseForSendAsAsync(int campaignId)
    {
        await using (var db = await _factory.CreateDbContextAsync(CancellationToken.None))
        {
            var c = await db.Campaigns.FindAsync(campaignId);
            if (c is null || c.Status != CampaignStatus.Running) return;
            c.Status = CampaignStatus.Paused;
            c.PausedUtc = Now;
            c.PauseReason = CampaignPauseReasons.SendAs;
            c.ModifiedUtc = Now;
            Audit.Add(db, AuditWho.System, AuditEvents.CampaignPausedSendAs(c.Name));
            await db.SaveChangesAsync(CancellationToken.None);
        }
        int paused;
        await using (var db = await _factory.CreateDbContextAsync(CancellationToken.None))
            paused = await db.Campaigns.CountAsync(x => x.Status == CampaignStatus.Paused && x.PauseReason == CampaignPauseReasons.SendAs);
        _log.LogWarning("{Message}", CampaignSendTexts.PausedSendAs);
        _problems?.Problem(OperationalEvents.CampaignSendAs, paused);
    }

    private async Task EndBySelfAsync(int campaignId)
    {
        await using var db = await _factory.CreateDbContextAsync(CancellationToken.None);
        var c = await db.Campaigns.FindAsync(campaignId);
        if (c is null || c.Status is CampaignStatus.Ended or CampaignStatus.Concept) return;
        c.Status = CampaignStatus.Ended;
        c.EndedUtc = Now;
        c.PauseReason = null;
        c.ModifiedUtc = Now;
        Audit.Add(db, AuditWho.System, AuditEvents.CampaignEnded(c.Name, true));
        await db.SaveChangesAsync(CancellationToken.None);
    }

    /// <summary>One audit line per campaign per send day, with only numbers, once the window of that day is over.</summary>
    private async Task ReportDaysAsync(List<Campaign> campaigns, DateOnly today)
    {
        var time = LocalTime;
        foreach (var c in campaigns)
        {
            if (c.ReportedDate == today || CampaignRules.ParseTime(c.SendUntil) is not { } until || time < until) continue;
            var from = DayStartUtc(today);
            await using var db = await _factory.CreateDbContextAsync(CancellationToken.None);
            var mails = await db.CampaignMails.AsNoTracking().Where(m => m.CampaignId == c.Id && m.CreatedUtc >= from).Select(m => new { m.Kind, m.State }).ToListAsync();
            var row = await db.Campaigns.FindAsync(c.Id);
            if (row is null) continue;
            row.ReportedDate = today;
            if (mails.Count > 0)
                Audit.Add(db, AuditWho.System, AuditEvents.CampaignDaySent(c.Name, today,
                    mails.Count(m => m.Kind == CampaignMailKind.Invitation && m.State == ReminderState.Sent),
                    mails.Count(m => m.Kind == CampaignMailKind.Reminder && m.State == ReminderState.Sent),
                    mails.Count(m => m.State == ReminderState.Failed), mails.Count(m => m.State == ReminderState.Skipped)));
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// The mails of a campaign that count for the number of today: made today and not skipped (sent, failed or still
    /// waiting), plus a mail of an earlier day that went today or still waits (it goes today). A dropped person never counts.
    /// </summary>
    private static Task<int> UsedTodayAsync(AppDbContext db, int campaignId, DateTime dayStartUtc, CancellationToken ct) =>
        db.CampaignMails.CountAsync(m => m.CampaignId == campaignId && m.State != ReminderState.Skipped &&
            (m.CreatedUtc >= dayStartUtc || m.State == ReminderState.Pending || m.SentUtc >= dayStartUtc), ct);

    /// <summary>Never more than one mail per person per day, also over campaigns (user name, otherwise address): who had one today.</summary>
    private static async Task<MailedToday> MailedTodayAsync(AppDbContext db, DateTime dayStartUtc, CancellationToken ct)
    {
        var rows = await (from m in db.CampaignMails
                          join p in db.CampaignPeople on m.PersonId equals p.Id
                          where m.CreatedUtc >= dayStartUtc
                          select new { p.Id, p.UsernameKey, p.Email }).ToListAsync(ct);
        return new MailedToday(rows.Select(x => (x.Id, x.UsernameKey, x.Email)));
    }

    /// <summary>All mails of the app that went today (for the daily ceiling).</summary>
    private async Task<int> CountAppMailsAsync(DateTime fromUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.CampaignMails.CountAsync(m => m.SentUtc >= fromUtc, ct)
            + await db.Reminders.CountAsync(m => m.SentUtc >= fromUtc, ct)
            + await db.Invitations.CountAsync(m => m.SentUtc >= fromUtc, ct)
            + await db.DeskCancellations.CountAsync(m => m.SentUtc >= fromUtc, ct);
    }

    private async Task TryDeleteDraftAsync(string draftId)
    {
        try { await _mail.DeleteDraftAsync(draftId, CancellationToken.None); }
        catch (Exception e) when (e is not OperationCanceledException) { _log.LogDebug(e, "Draft not removed"); }
    }

    private static string? Trim(string? text) => text is null || text.Length <= 500 ? text : text[..500];

    // ---------- the tab Verzending ----------

    public async Task<CampaignSendStatus> GetStatusAsync(Campaign c)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var people = await db.CampaignPeople.AsNoTracking().Where(p => p.CampaignId == c.Id).ToListAsync();
        var from = DayStartUtc(Today);
        var mails = await db.CampaignMails.AsNoTracking().Where(m => m.CampaignId == c.Id && m.State == ReminderState.Sent)
            .Select(m => new { m.Kind, m.SentUtc }).ToListAsync();
        int Count(CampaignPersonState s) => people.Count(p => p.State == s);
        var reasons = people.Where(p => p.State is CampaignPersonState.Dropped or CampaignPersonState.Failed).GroupBy(p => CampaignSendTexts.Reason(p.Reason))
            .Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).ToList();
        // The same rule as the filter Niet gereageerd on the tab Deelnemers.
        var noResponse = people.Count(p => CampaignFollowUp.NoResponse(c, p, Today, Zone));
        var pending = await db.CampaignMails.AsNoTracking().Where(m => m.CampaignId == c.Id && m.State == ReminderState.Pending)
            .Select(m => new { m.PersonId, m.NextAttemptUtc, m.LastErrorCode }).ToListAsync();
        NextSending? next = null;
        if (c.Status == CampaignStatus.Running)
        {
            var today = Today;
            var withPending = pending.Select(m => m.PersonId).ToHashSet();
            // The same rule as the sender: one mail per person per day over all campaigns, and the daily ceiling.
            var mailed = await MailedTodayAsync(db, from, CancellationToken.None);
            var open = people.Where(p => !withPending.Contains(p.Id)).Select(p => CampaignSendRules.DueDate(c, p, Zone)).ToList();
            var used = await UsedTodayAsync(db, c.Id, from, CancellationToken.None);
            var dueToday = CampaignSendRules.DueNow(c, people.Where(p => p.State is CampaignPersonState.Waiting or CampaignPersonState.Invited), today, Zone, withPending, mailed).Count;
            var stopped = LimitDay == today || CapDay == today || CampaignSendRules.CapReached(await CountAppMailsAsync(from, CancellationToken.None));
            TimeOnly? retryFrom = pending.Count == 0 ? null
                : TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(pending.Min(m => m.NextAttemptUtc), DateTimeKind.Utc), Zone));
            if (pending.Count > 0 && CampaignSendRules.LocalDay(pending.Min(m => m.NextAttemptUtc), Zone) < today) retryFrom = null;
            next = CampaignSendRules.Next(c, today, LocalTime, _booking.ClosedDates, used, dueToday,
                day => open.Count(d => d is { } x && x <= day), pending.Count, retryFrom, stopped);
        }
        // TOPdesk did not answer at the check before a mail: say so, with the next attempt.
        var topdeskWait = pending.Where(m => m.LastErrorCode == CampaignSendRules.TopdeskWaitCode && m.NextAttemptUtc > Now).Select(m => (DateTime?)m.NextAttemptUtc).Min();
        string? notice = c.Status == CampaignStatus.Paused && c.PauseReason == CampaignPauseReasons.SendAs ? CampaignSendTexts.PausedSendAs
            : c.Status == CampaignStatus.Running && topdeskWait is { } tw ? string.Format(ReportTexts.Culture, CampaignSendTexts.TopdeskWaiting,
                TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(tw, DateTimeKind.Utc), Zone).ToString("HH:mm", ReportTexts.Culture))
            : LimitDay == Today ? CampaignSendTexts.LimitToday
            : CapDay == Today ? string.Format(ReportTexts.Culture, CampaignSendTexts.CapToday, CampaignSendRules.DailyCap) : null;
        return new CampaignSendStatus(Count(CampaignPersonState.Waiting), Count(CampaignPersonState.Invited), Count(CampaignPersonState.Booked),
            Count(CampaignPersonState.BookedLate), Count(CampaignPersonState.Dropped), Count(CampaignPersonState.Failed),
            mails.Count(m => m.Kind == CampaignMailKind.Invitation), mails.Count(m => m.Kind == CampaignMailKind.Reminder),
            mails.Count(m => m.SentUtc >= from), noResponse, reasons, next, notice);
    }

    /// <summary>
    /// "Testmail versturen": the invitation or the reminder with the saved texts and test data (Jan Voorbeeld, Laptop
    /// W22001 and Smartphone G21001, the first service of the campaign) to an address within the allowed domains. Never
    /// with the data of a real participant; the audit line has no address.
    /// </summary>
    public async Task<CampaignTestResult> SendTestAsync(Campaign c, CampaignMailKind kind, string address, string serviceLabel, string who, CancellationToken ct = default)
    {
        var to = (address ?? "").Trim();
        if (!AddressRules.IsLookupAddress(to)) return new CampaignTestResult(false, CampaignSendTexts.TestNoAddress);
        var calendar = await _calendar.GetAsync();
        if (!CalendarOptionsRules.IsAllowedRecipient(to, calendar.AllowedDomains)) return new CampaignTestResult(false, CampaignSendTexts.TestDomain);
        if (calendar.ServiceUrl.Length == 0 || calendar.Mailbox.Length == 0) return new CampaignTestResult(false, CampaignSendTexts.StartMailNotConfigured);
        var serviceId = c.Services.Select(s => s.ServiceId).OrderBy(x => x).FirstOrDefault();
        var frame = _frame is null ? MailFrame.Default : await _frame.GetAsync();
        var (subject, html) = CampaignMailBuilder.Build(kind, c, AppointmentTexts.PreviewName, AppointmentTexts.PreviewGivenName, serviceLabel, serviceId,
            BookedAssetTexts.Preview, await _appUrl.GetAppUrlAsync(), frame);
        var result = await _mail.SendAsync(new MailData(to, AppointmentTexts.PreviewName, subject, html), null, ct);
        if (result.Outcome != CalendarOutcome.Ok && result.DraftId is { } draft) await TryDeleteDraftAsync(draft);
        string? reason = null;
        if (result.Outcome != CalendarOutcome.Ok)
            reason = result.Outcome == CalendarOutcome.ConnectionProblem && MailFailure.Explain(result.ErrorCode) is null ? result.ErrorText ?? result.ErrorCode : Reason(result);
        await using (var db = await _factory.CreateDbContextAsync(CancellationToken.None))
        {
            Audit.Add(db, who, result.Outcome == CalendarOutcome.Ok ? AuditEvents.CampaignTestSent(c.Name, kind)
                : AuditEvents.CampaignTestFailed(c.Name, kind, result.ErrorCode ?? result.Outcome.ToString(), reason));
            await db.SaveChangesAsync(CancellationToken.None);
        }
        return result.Outcome == CalendarOutcome.Ok ? new CampaignTestResult(true, CampaignSendTexts.TestSent)
            : new CampaignTestResult(false, string.Format(CultureInfo.InvariantCulture, CampaignSendTexts.TestFailed, reason));
    }
}

/// <summary>Sends the mails of the campaigns: a round every minute, and at once after Starten or Hervatten.</summary>
public sealed class CampaignWorker : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(45);
    private readonly CampaignSender _sender;
    private readonly CampaignSignal _signal;
    private readonly ILogger<CampaignWorker> _log;

    public CampaignWorker(CampaignSender sender, CampaignSignal signal, ILogger<CampaignWorker> log)
    {
        _sender = sender;
        _signal = signal;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(StartupDelay, stoppingToken); }
        catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            CampaignRunResult result;
            try { result = await _sender.RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception e) { _log.LogError(e, "{Message}", CampaignSendTexts.LogWorkerError); result = new CampaignRunResult(CampaignRunStatus.Done); }
            var wait = result.Status == CampaignRunStatus.Busy ? TimeSpan.FromSeconds(30) : Tick;
            try { await _signal.WaitAsync(wait, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
