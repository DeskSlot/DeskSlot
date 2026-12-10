using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DeskSlot.Core;

namespace DeskSlot.Data;

public enum CalendarRunStatus { Disabled, Paused, Done }

public sealed record CalendarRunResult(CalendarRunStatus Status, int Handled = 0);

public sealed record CalendarProblemRow(Guid ReservationId, DateTime StartUtc, string Service, string Name, string Reason);

/// <summary>What the tab "Agenda en e-mail" shows about the outbox.</summary>
public sealed record CalendarStatus(DateTime? PausedUntilUtc, string? PauseReason, DateTime? LastSuccessUtc, int Pending,
    IReadOnlyList<CalendarProblemRow> Failed, IReadOnlyList<CalendarProblemRow> Warnings);

/// <summary>
/// The last known address of a colleague, before any lookup: the address in People (from the last login
/// or lookup), otherwise the address stored with the reservation; in Development, with an e-mail domain for test users
/// set, user1@that domain. The app looks this address up in the directory before a new item is made.
/// </summary>
public static class AttendeeAddress
{
    public static string For(Reservation r, CalendarOptions o, bool development) => For(r, null, o, development);

    public static string For(Reservation r, string? known, CalendarOptions o, bool development) =>
        // Only for test users: a user who signed in with SSO has an internal id as key and keeps the real address.
        development && o.DevEmailDomain.Length > 0 && TestUsers.IsTestName(r.Sam) ? $"{r.Sam.ToLowerInvariant()}@{o.DevEmailDomain}"
            : (string.IsNullOrWhiteSpace(known) ? r.Email : known).Trim();
}

/// <summary>Wakes the worker right after a booking, so an invitation does not wait for the next round.</summary>
public sealed class CalendarSignal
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
/// The calendar outbox. Booking, rescheduling and cancelling only change rows in the database, in the
/// same transaction as the reservation; this class makes the calendar follow, one row at a time, outside the booking
/// gate. Rows are claimed with a conditional update, and results are saved against DesiredVersion (a concurrency
/// token), so a change that arrives while a call is running is never overwritten.
/// </summary>
public sealed class CalendarOutbox
{
    private const int BatchSize = 50;
    private const int MaxErrorLength = 500;
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly ICalendarService _calendar;
    private readonly ICalendarOptionsProvider _options;
    private readonly IAppUrlProvider _appUrl;   // The one source of the web address
    private readonly ISchedulingOptionsProvider _scheduling;
    private readonly TimeProvider _time;
    private readonly ILogger _log;
    private readonly CalendarSignal? _signal;
    private readonly bool _development;
    private readonly IAddressDirectory? _directory;
    private readonly IMailFrameProvider? _frame;
    private int _pauseLevel;

    /// <param name="development">Only then the e-mail domain for test users applies (AttendeeAddress).</param>
    /// <param name="directory">Looks up the current address before a new item is made; without it, the last known address.</param>
    /// <param name="frame">Organisation name and colours of the text; without it, the neutral default.</param>
    public CalendarOutbox(IDbContextFactory<AppDbContext> factory, ICalendarService calendar, ICalendarOptionsProvider options, IAppUrlProvider appUrl,
        ISchedulingOptionsProvider scheduling, TimeProvider time, ILogger<CalendarOutbox>? log = null, CalendarSignal? signal = null,
        bool development = false, IAddressDirectory? directory = null, IMailFrameProvider? frame = null)
    {
        _frame = frame;
        _factory = factory;
        _calendar = calendar;
        _options = options;
        _appUrl = appUrl;
        _scheduling = scheduling;
        _time = time;
        _log = log ?? (ILogger)NullLogger.Instance;
        _signal = signal;
        _development = development;
        _directory = directory;
    }

    /// <summary>Set after a connection problem: until then no calls at all (TO 7.3).</summary>
    public DateTime? PausedUntilUtc { get; private set; }
    public string? PauseReason { get; private set; }
    public DateTime? LastSuccessUtc { get; private set; }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;
    /// <summary>The clock of the outbox (for the start of a fault in event 1004).</summary>
    public DateTime NowUtc => Now;

    // ---------- called by BookingService, inside its transaction ----------

    /// <summary>A new reservation gets a Pending row. When rescheduling, it takes over the appointment of the old one.</summary>
    internal static async Task AddForBookingAsync(AppDbContext db, Guid reservationId, Guid? replacedId, DateTime now)
    {
        var row = new CalendarSync { ReservationId = reservationId, NextAttemptUtc = now, UpdatedUtc = now };
        if (replacedId is Guid oldId && await db.CalendarSync.FindAsync(oldId) is { } old)
        {
            // Changed first, while the old row still knows its item: it then keeps no unknown outcome and never
            // searches for (and cancels) the item that now belongs to the new reservation.
            Changed(old, now);
            row.ExternalId = old.ExternalId;
            row.ExternalVersion = old.ExternalVersion;
            row.AttendeeEmail = old.AttendeeEmail;
            old.ExternalId = null;
            old.ExternalVersion = null;
            old.AttendeeEmail = null;
        }
        db.CalendarSync.Add(row);
    }

    internal static async Task MarkChangedAsync(AppDbContext db, Guid reservationId, DateTime now)
    {
        if (await db.CalendarSync.FindAsync(reservationId) is { } row) Changed(row, now);
    }

    private static void Changed(CalendarSync s, DateTime now)
    {
        s.DesiredVersion++;
        s.State = CalendarSyncState.Pending;
        // An earlier attempt without a known item may have made one (lost answer): keep one attempt, so the next
        // round searches before it cancels or creates (TO 7.3).
        s.Attempts = s.ExternalId is null && s.Attempts > 0 ? 1 : 0;
        s.FirstFailureUtc = null;
        s.NextAttemptUtc = now;
        s.LastErrorCode = null;
        s.LastErrorText = null;
        s.UpdatedUtc = now;
    }

    // ---------- the worker ----------

    /// <summary>Handles the rows that are due, one at a time. Stops the round at a connection problem.</summary>
    public async Task<CalendarRunResult> RunOnceAsync(CancellationToken ct = default)
    {
        var options = await _options.GetAsync();
        if (!options.Enabled) return new CalendarRunResult(CalendarRunStatus.Disabled);
        var now = Now;
        if (PausedUntilUtc > now) return new CalendarRunResult(CalendarRunStatus.Paused);

        List<Guid> due;
        await using (var db = await _factory.CreateDbContextAsync(ct))
            due = await db.CalendarSync.AsNoTracking()
                .Where(s => s.State == CalendarSyncState.Pending && s.NextAttemptUtc <= now && (s.LockedUntilUtc == null || s.LockedUntilUtc < now))
                .OrderBy(s => s.NextAttemptUtc).Select(s => s.ReservationId).Take(BatchSize).ToListAsync(ct);

        var handled = 0;
        foreach (var id in due)
        {
            ct.ThrowIfCancellationRequested();
            var result = await ProcessAsync(id, options, ct);
            if (result is null) continue;   // claimed by someone else, or changed meanwhile
            handled++;
            if (result.Outcome == CalendarOutcome.ConnectionProblem)
            {
                Pause(result);
                return new CalendarRunResult(CalendarRunStatus.Paused, handled);
            }
        }
        return new CalendarRunResult(CalendarRunStatus.Done, handled);
    }

    private async Task<CalendarResult?> ProcessAsync(Guid id, CalendarOptions options, CancellationToken ct)
    {
        var now = Now;
        CalendarSync row;
        Reservation? r;
        string? known = null;
        bool interrupted;
        await using (var db = await _factory.CreateDbContextAsync(ct))
        {
            var before = await db.CalendarSync.AsNoTracking().FirstOrDefaultAsync(s => s.ReservationId == id, ct);
            if (before is null) return null;
            // An expired lock means an earlier attempt stopped halfway (recycle, crash): it may have made the item.
            interrupted = before.LockedUntilUtc != null;
            var claimed = await db.CalendarSync
                .Where(s => s.ReservationId == id && s.State == CalendarSyncState.Pending && (s.LockedUntilUtc == null || s.LockedUntilUtc < now))
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.LockedUntilUtc, now + CalendarRetry.LockFor), ct);
            if (claimed == 0) return null;
            row = await db.CalendarSync.AsNoTracking().FirstAsync(s => s.ReservationId == id, ct);
            r = await db.Reservations.AsNoTracking().Include(x => x.Service).FirstOrDefaultAsync(x => x.Id == id, ct);
            if (r != null) known = await PeopleStore.KnownAddressAsync(db, r.Sam, ct);
        }

        var oldItem = row.ExternalId is null ? null : new CalendarItemRef(row.ExternalId, row.ExternalVersion);
        var unknownOutcome = row.Attempts > 0 || interrupted;
        var work = new Work(oldItem);
        string? warning = null;
        CalendarResult result;
        var okState = CalendarSyncState.Synced;

        if (r?.Service is null)
        {
            result = CalendarResult.Done();
            okState = CalendarSyncState.NotNeeded;
        }
        else if (r.Status == ReservationStatus.Cancelled)
        {
            var item = oldItem;
            result = CalendarResult.Done();
            if (item is null && unknownOutcome)
            {
                // Never confirmed, but an earlier attempt may have made it: look before deciding there is nothing.
                result = await _calendar.FindByReservationAsync(r.Id, r.StartUtc, ct);
                if (result.Outcome == CalendarOutcome.Ok && result.Item is { } found)
                {
                    item = found;
                    work = new Work(found);
                }
                else if (result.Outcome is CalendarOutcome.Ok or CalendarOutcome.NotFound) result = CalendarResult.Done();
            }
            if (item is null)
            {
                if (result.Outcome == CalendarOutcome.Ok) okState = CalendarSyncState.NotNeeded;   // never sent: nothing to cancel
            }
            else
            {
                // The attendee the item was made with; never looked up again.
                result = await _calendar.CancelAsync(item, ExistingAttendee(row, r, known, options).Attendee != null, ct);
                // Already gone (deleted by hand) counts as cancelled, with a neutral note for the admin.
                if (result.Outcome == CalendarOutcome.NotFound) warning = CalendarTexts.NoteAlreadyGone;
                if (result.Outcome is CalendarOutcome.Ok or CalendarOutcome.NotFound)
                {
                    work.Remove();
                    result = CalendarResult.Done();
                }
            }
        }
        else if (oldItem is null && r.EndUtc <= now)
        {
            result = CalendarResult.Done();   // never send an invitation for an appointment that is over
            okState = CalendarSyncState.NotNeeded;
        }
        else
        {
            // The same text and times as when creating (CalendarAppointment.Build), also when moving an existing item,
            // so the text of an update never names the old date and time.
            // The text as HTML from the template: an existing item gets the current template when it is moved.
            var frame = _frame is null ? MailFrame.Default : await _frame.GetAsync();
            var data = CalendarAppointment.Build(r, r.Service, _scheduling.Current.TimeZoneId, options, await _appUrl.GetAppUrlAsync(), frame,
                await PeopleStore.GivenNameAsync(_factory, r.Sam, ct));
            result = new CalendarResult(CalendarOutcome.NotFound);
            var madeAgain = false;
            if (oldItem != null)
            {
                // Moving keeps the attendee of the item (EWS leaves it as it is): no lookup, the update goes to the
                // address the item was made with (TO 7.4).
                (var attendee, warning) = ExistingAttendee(row, r, known, options);
                result = await _calendar.UpdateAsync(oldItem, data with { Attendee = attendee }, ct);
                if (result.Outcome == CalendarOutcome.Ok) work.Updated(result.Item ?? oldItem);
                else if (result.Outcome == CalendarOutcome.NotFound)
                {
                    work.Remove();   // deleted by hand: make it again, with a note for the admin
                    madeAgain = true;
                }
            }
            if (result.Outcome == CalendarOutcome.NotFound)
            {
                // After an unknown outcome (failed or interrupted attempt), or when the item was deleted by hand, first
                // look whether an earlier attempt made it already.
                if (unknownOutcome || madeAgain)
                {
                    result = await _calendar.FindByReservationAsync(r.Id, data.StartUtc, ct);
                    if (result.Outcome == CalendarOutcome.Ok && result.Item is null) result = new CalendarResult(CalendarOutcome.NotFound);
                    // Found: its attendee is not known, so it counts as made before 10e (the last known address, no lookup).
                    if (result.Outcome == CalendarOutcome.Ok)
                        warning = Join(madeAgain ? CalendarTexts.WarningMadeAgain : null,
                            Check(r.Name, AttendeeAddress.For(r, known, options, _development), options).Warning);
                }
                string? sentTo = null;
                if (result.Outcome == CalendarOutcome.NotFound)
                {
                    // A new item: the current address, looked up just before sending.
                    var choice = await ChooseNewAttendeeAsync(r, known, options, ct);
                    if (choice.Stop is { } stop) result = stop;
                    else
                    {
                        warning = Join(madeAgain ? CalendarTexts.WarningMadeAgain : null, choice.Warning);
                        sentTo = choice.Attendee?.Email ?? "";
                        result = await _calendar.CreateAsync(data with { Attendee = choice.Attendee }, ct);
                    }
                }
                if (result.Outcome == CalendarOutcome.Ok)
                {
                    if (result.Item is null) result = new CalendarResult(CalendarOutcome.Transient, null, "NoItem", null);
                    else work.Created(result.Item, sentTo);
                }
            }
        }

        if (result.Outcome == CalendarOutcome.Ok)
        {
            _pauseLevel = 0;
            PausedUntilUtc = null;
            PauseReason = null;
            LastSuccessUtc = Now;
        }
        await SaveAsync(id, row.DesiredVersion, result, okState, work, warning);
        return result;
    }

    /// <summary>
    /// Only an address in the allowed domains gets an invitation (or an update or cancellation); otherwise none, with a
    /// warning for the admin. The booking itself never fails on this. Also checked for an address found in the directory.
    /// </summary>
    private static (CalendarAttendee? Attendee, string? Warning) Check(string name, string address, CalendarOptions options)
    {
        if (address.Length == 0) return (null, CalendarTexts.WarningNoAddress);
        if (!CalendarOptionsRules.IsAllowedRecipient(address, options.AllowedDomains))
            return (null, string.Format(CultureInfo.InvariantCulture, CalendarTexts.WarningDomain, address));
        return (new CalendarAttendee(name, address), null);
    }

    /// <summary>
    /// The attendee of an existing item, for an update or a cancellation: the address it was made with, never looked up
    /// again (still checked against the allowed domains, which may have changed). The note for the admin stays. Unknown
    /// (made before 10e, or found after a lost answer): as before 10e, the last known address.
    /// </summary>
    private (CalendarAttendee? Attendee, string? Warning) ExistingAttendee(CalendarSync row, Reservation r, string? known, CalendarOptions options)
    {
        if (row.AttendeeEmail is null) return Check(r.Name, AttendeeAddress.For(r, known, options, _development), options);
        if (row.AttendeeEmail.Length == 0) return (null, row.Warning);
        var (attendee, warning) = Check(r.Name, row.AttendeeEmail, options);
        return (attendee, warning ?? row.Warning);
    }

    private sealed record NewAttendee(CalendarAttendee? Attendee, string? Warning, CalendarResult? Stop, string Address = "");

    /// <summary>The address of a reminder, chosen like the attendee of a new item.</summary>
    internal sealed record ReminderAddress(string? Email, bool NoAddress, CalendarResult? Stop);

    /// <summary>
    /// The address for a reminder, with the same lookup as a new invitation (ChooseNewAttendeeAsync: the
    /// last known address, looked up just before sending) and the same check on the allowed domains. Email null: no
    /// mail (NoAddress true when no address is known, otherwise outside the allowed domains). Stop: a temporary error or
    /// a connection problem of the lookup.
    /// </summary>
    internal async Task<ReminderAddress> ReminderAddressAsync(Reservation r, CalendarOptions options, CancellationToken ct)
    {
        string? known;
        await using (var db = await _factory.CreateDbContextAsync(ct))
            known = await PeopleStore.KnownAddressAsync(db, r.Sam, ct);
        var choice = await ChooseNewAttendeeAsync(r, known, options, ct);
        if (choice.Stop is { } stop) return new ReminderAddress(null, false, stop);
        return new ReminderAddress(choice.Attendee?.Email, choice.Address.Length == 0, null);
    }

    /// <summary>The link is paused after a connection problem; the reminders wait too.</summary>
    public bool IsPaused => PausedUntilUtc > Now;

    /// <summary>
    /// The attendee of a new item (TO 7.3): the last known address, looked up in the directory just before
    /// sending. One result: that address (People updated). Not found: the last known address, no warning. Ambiguous or a
    /// lasting error: the last known address with a warning. Temporary error or connection problem: stop this attempt
    /// (retry schedule, or pause). An address that is not a valid e-mail address is never looked up.
    /// </summary>
    private async Task<NewAttendee> ChooseNewAttendeeAsync(Reservation r, string? known, CalendarOptions options, CancellationToken ct)
    {
        var address = AttendeeAddress.For(r, known, options, _development);
        string? note = null;
        if (_directory != null && AddressRules.IsLookupAddress(address))
        {
            var found = await _directory.LookupAsync(address, ct);
            switch (found.Outcome)
            {
                case AddressLookupOutcome.Found when AddressRules.IsLookupAddress(found.Address):
                    await SaveCheckedAsync(r.Sam, found.Address, address);
                    address = found.Address!;
                    break;
                case AddressLookupOutcome.Found:
                    note = AddressTexts.LookupFailed(AddressTexts.NotSmtp);
                    break;
                case AddressLookupOutcome.NotFound:
                    await SaveCheckedAsync(r.Sam, null, address);
                    break;
                case AddressLookupOutcome.Ambiguous:
                    note = AddressTexts.WarningAmbiguous;
                    break;
                case AddressLookupOutcome.Transient:
                    return new NewAttendee(null, null, new CalendarResult(CalendarOutcome.Transient, null, found.ErrorCode ?? "AddressLookup", found.ErrorText));
                case AddressLookupOutcome.ConnectionProblem:
                    return new NewAttendee(null, null, new CalendarResult(CalendarOutcome.ConnectionProblem, null, found.ErrorCode ?? "AddressLookup", found.ErrorText));
                default:
                    note = AddressTexts.LookupFailed(found.ErrorText ?? found.ErrorCode);
                    break;
            }
        }
        var (attendee, warning) = Check(r.Name, address, options);
        return new NewAttendee(attendee, Join(note, warning), null, address);
    }

    private async Task SaveCheckedAsync(string sam, string? foundEmail, string fallbackEmail)
    {
        await using var db = await _factory.CreateDbContextAsync();
        await PeopleStore.CheckedAsync(db, sam, foundEmail, fallbackEmail, Now);
    }

    private static string? Join(string? first, string? second) =>
        first is null ? second : second is null ? first : first + " " + second;

    /// <summary>What happened to the item during one attempt; needed to save correctly when the row changed meanwhile.</summary>
    private sealed class Work
    {
        public Work(CalendarItemRef? old) => Old = old;
        public CalendarItemRef? Old { get; }
        public CalendarItemRef? Item { get; private set; }
        public bool Changed { get; private set; }
        public bool IsNew { get; private set; }
        /// <summary>For a new item: its attendee ("" for none, null when unknown). Kept for updates and cancellations.</summary>
        public string? SentTo { get; private set; }
        public void Remove() { Item = null; Changed = true; IsNew = false; SentTo = null; }
        public void Updated(CalendarItemRef item) { Item = item; Changed = true; }
        public void Created(CalendarItemRef item, string? sentTo = null) { Item = item; Changed = true; IsNew = true; SentTo = sentTo; }
    }

    private async Task SaveAsync(Guid id, int version, CalendarResult result, CalendarSyncState okState, Work work, string? warning)
    {
        // Not cancellable: a call that has been made must be recorded, also during shutdown.
        for (var attempt = 0; ; attempt++)
        {
            await using var db = await _factory.CreateDbContextAsync();
            var s = await db.CalendarSync.FindAsync(id);
            if (s is null) return;
            var now = Now;
            s.LockedUntilUtc = null;
            s.UpdatedUtc = now;
            string? failedLog = null;
            if (s.DesiredVersion == version)
            {
                if (work.Changed)
                {
                    s.ExternalId = work.Item?.Id;
                    s.ExternalVersion = work.Item?.Version;
                    if (work.IsNew || work.Item is null) s.AttendeeEmail = work.SentTo;
                }
                switch (result.Outcome)
                {
                    case CalendarOutcome.Ok:
                        s.State = okState;
                        s.SyncedVersion = version;
                        s.Attempts = 0;
                        s.FirstFailureUtc = null;
                        s.NextAttemptUtc = now;
                        s.LastErrorCode = null;
                        s.LastErrorText = null;
                        s.Warning = warning;
                        break;
                    case CalendarOutcome.ConnectionProblem:
                        break;   // the whole link pauses; this row is not to blame
                    case CalendarOutcome.Permanent:
                        SetError(s, result);
                        s.State = CalendarSyncState.Failed;
                        failedLog = CalendarTexts.FailedPermanently;
                        break;
                    default:
                        SetError(s, result);
                        s.Attempts++;
                        s.FirstFailureUtc ??= now;
                        if (now - s.FirstFailureUtc >= CalendarRetry.GiveUpAfter)
                        {
                            s.State = CalendarSyncState.Failed;
                            failedLog = CalendarTexts.GaveUp;
                        }
                        else s.NextAttemptUtc = now + CalendarRetry.Delay(s.Attempts);
                        break;
                }
            }
            else
            {
                // The reservation changed during the call: keep only what happened to the item; the next round
                // handles the new version.
                if (work.IsNew && s.ExternalId == null) { s.ExternalId = work.Item!.Id; s.ExternalVersion = work.Item.Version; s.AttendeeEmail = work.SentTo; }
                else if (work.Changed && work.Item is null && work.Old != null && s.ExternalId == work.Old.Id) { s.ExternalId = null; s.ExternalVersion = null; s.AttendeeEmail = null; }
                else if (work.Changed && work.Item != null && s.ExternalId == work.Item.Id) s.ExternalVersion = work.Item.Version;
            }
            try
            {
                await db.SaveChangesAsync();
                if (failedLog != null) _log.LogWarning("{Message}", string.Format(failedLog, id, s.LastErrorText ?? s.LastErrorCode));
                return;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 3) { /* a booking changed the row just now: read again */ }
        }
    }

    /// <summary>Lifts the pause after a change of the settings, so the next round tries at once.</summary>
    public void ResetPause()
    {
        _pauseLevel = 0;
        PausedUntilUtc = null;
        PauseReason = null;
        _signal?.Notify();
    }

    /// <summary>"Opnieuw proberen" for a Failed row: back to Pending, with an audit line. False if the row is not Failed.</summary>
    public async Task<bool> RetryAsync(Guid reservationId, string who)
    {
        var now = Now;
        await using var db = await _factory.CreateDbContextAsync();
        var s = await db.CalendarSync.FindAsync(reservationId);
        if (s is null || s.State != CalendarSyncState.Failed) return false;
        Audit.Add(db, who, AuditEvents.CalendarRetried(reservationId, s.LastErrorText ?? s.LastErrorCode ?? "-"));
        s.State = CalendarSyncState.Pending;
        s.Attempts = 0;
        s.FirstFailureUtc = null;
        s.NextAttemptUtc = now;
        s.LockedUntilUtc = null;
        s.LastErrorCode = null;
        s.LastErrorText = null;
        s.UpdatedUtc = now;
        await db.SaveChangesAsync();
        _signal?.Notify();
        return true;
    }

    /// <summary>
    /// For event 1004: is the link down, how long, and how many appointments wait or failed. Only
    /// counts and times, no names. Null when the link is not down (off, nothing waiting, or not long enough).
    /// </summary>
    public async Task<(TimeSpan Down, int Pending, int Failed)?> GetDownAsync(CancellationToken ct = default)
    {
        var enabled = (await _options.GetAsync()).Enabled;
        if (!enabled) return null;
        await using var db = await _factory.CreateDbContextAsync(ct);
        var pending = await db.CalendarSync.CountAsync(s => s.State == CalendarSyncState.Pending, ct);
        if (pending == 0) return null;
        var oldest = await db.CalendarSync.Where(s => s.State == CalendarSyncState.Pending).MinAsync(s => (DateTime?)s.UpdatedUtc, ct);
        var last = await db.CalendarSync.Where(s => s.State == CalendarSyncState.Synced).MaxAsync(s => (DateTime?)s.UpdatedUtc, ct);
        if (CalendarHealthRules.DownFor(enabled, Now, pending, oldest, last) is not { } down) return null;
        var failed = await db.CalendarSync.CountAsync(s => s.State == CalendarSyncState.Failed, ct);
        return (down, pending, failed);
    }

    public async Task<CalendarStatus> GetStatusAsync()
    {
        var now = Now;
        await using var db = await _factory.CreateDbContextAsync();
        var pending = await db.CalendarSync.CountAsync(s => s.State == CalendarSyncState.Pending);
        var last = await db.CalendarSync.Where(s => s.State == CalendarSyncState.Synced).MaxAsync(s => (DateTime?)s.UpdatedUtc);
        var rows = await db.CalendarSync.AsNoTracking()
            .Where(s => s.State == CalendarSyncState.Failed || s.Warning != null)
            .Join(db.Reservations, s => s.ReservationId, r => r.Id, (s, r) => new { s, r })
            .Join(db.Services, x => x.r.ServiceId, v => v.Id, (x, v) => new { x.s, x.r, v })
            .Where(x => x.s.State == CalendarSyncState.Failed || x.r.EndUtc > now)
            .OrderBy(x => x.r.StartUtc).Take(200).ToListAsync();
        CalendarProblemRow Row(Reservation r, Service v, string reason) =>
            new(r.Id, r.StartUtc, ServiceNaming.Label(v.Name, v.Subtitle), r.Name, reason);
        return new CalendarStatus(PausedUntilUtc > now ? PausedUntilUtc : null, PausedUntilUtc > now ? PauseReason : null, last, pending,
            rows.Where(x => x.s.State == CalendarSyncState.Failed).Select(x => Row(x.r, x.v, x.s.LastErrorText ?? x.s.LastErrorCode ?? "")).ToList(),
            rows.Where(x => x.s.State != CalendarSyncState.Failed && x.s.Warning != null).Select(x => Row(x.r, x.v, x.s.Warning!)).ToList());
    }

    private static void SetError(CalendarSync s, CalendarResult result)
    {
        s.LastErrorCode = Trim(result.ErrorCode ?? result.Outcome.ToString());
        s.LastErrorText = Trim(result.ErrorText);
    }

    private static string? Trim(string? text) => text is null || text.Length <= MaxErrorLength ? text : text[..MaxErrorLength];

    /// <summary>A connection problem pauses the whole link: the appointments and the reminders.</summary>
    public void Pause(CalendarResult result)
    {
        _pauseLevel++;
        PausedUntilUtc = Now + CalendarRetry.Delay(_pauseLevel);
        PauseReason = result.ErrorText ?? result.ErrorCode;
        _log.LogWarning("{Message}", string.Format(CalendarTexts.Culture, CalendarTexts.Paused, PausedUntilUtc, PauseReason));
    }
}

/// <summary>Runs the outbox in the app: right after a booking (signal) and otherwise every minute.</summary>
public sealed class CalendarSyncWorker : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
    private readonly CalendarOutbox _outbox;
    private readonly CalendarSignal _signal;
    private readonly ILogger<CalendarSyncWorker> _log;
    private readonly ProblemTracker? _problems;

    public CalendarSyncWorker(CalendarOutbox outbox, CalendarSignal signal, ILogger<CalendarSyncWorker> log, ProblemTracker? problems = null)
    {
        _outbox = outbox;
        _signal = signal;
        _log = log;
        _problems = problems;
    }

    /// <summary>Event 1004 while the link is down (again every 4 hours), 1900 when it works again. Never stops the task.</summary>
    public async Task ReportAsync(CancellationToken ct = default)
    {
        if (_problems is null) return;
        try
        {
            if (await _outbox.GetDownAsync(ct) is { } d)
                _problems.ProblemSince(OperationalEvents.CalendarDown, _outbox.NowUtc - d.Down, (int)d.Down.TotalHours, d.Pending, d.Failed);
            else _problems.Recovered(OperationalEvents.CalendarDown);
        }
        catch (Exception e) when (e is not OperationCanceledException) { _log.LogWarning(e, "{Message}", CalendarTexts.ReportError); }
        catch (OperationCanceledException) { /* stopping */ }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await _outbox.RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception e) { _log.LogError(e, "{Message}", CalendarTexts.WorkerError); }
            await ReportAsync(stoppingToken);
            try { await _signal.WaitAsync(Interval, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
