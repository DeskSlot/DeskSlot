using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using DeskSlot.Core;

namespace DeskSlot.Data;

public record OpResult(bool Ok, string? Error = null);
public record HoldResult(bool Ok, string? Error = null, Guid HoldId = default, DateTime ExpiresUtc = default);
public record BookResult(bool Ok, string? Error = null, Reservation? Reservation = null, string? Token = null);
public record OverbookedMoment(DateOnly Date, string Time, int Count, int Places);

/// <summary>
/// Can this user book this service now? Open: active and within "visible from/until". Access: the access rules.
/// Error: null when bookable, otherwise the code for the API (ServiceNotFound, NoAccess, AccessIncomplete, AccessUnavailable).
/// </summary>
public sealed record Bookability(bool Open, AccessDecision Access)
{
    public bool Ok => Open && Access.Allowed;
    public string? Error => !Open ? "ServiceNotFound" : Access.Allowed ? null : BookingService.AccessError(Access);
}

/// <summary>One appointment in the impact message: day and time in the time zone of the settings, and the name.</summary>
public sealed record ImpactItem(DateOnly Date, string Time, string Name);

/// <summary>
/// The impact of an access change: Count appointments lose access (Listed: the first ones, at most
/// PersonalAccessLimits.MaxImpactListed); NotAssessed appointments could not be evaluated (no user in Users).
/// </summary>
public sealed record AccessImpact(int Count, List<ImpactItem> Listed, int NotAssessed)
{
    public static readonly AccessImpact None = new(0, new(), 0);
}

/// <summary>A tile on the start page: bookable, or shown without access (with the reason in Access).</summary>
public sealed record ServiceTile(Service Service, AccessDecision Access);

/// <summary>
/// Availability, holds, booking and cancelling. All writes go through one gate so the capacity check and the write
/// cannot be interleaved with a concurrent request. Assumes a single running instance (IIS with one process).
/// </summary>
public partial class BookingService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly ISchedulingOptionsProvider _options;
    private readonly TimeProvider _time;
    private readonly CalendarSignal? _calendarSignal;
    private readonly IUserAttributeSource _attributes;
    /// <summary>An undecided access (missing attribute) gets an audit line at most once per hour per user and service.</summary>
    private readonly OncePerKey _undecidedAudit = new(TimeSpan.FromHours(1), 10000);

    /// <summary>Read on every use, so a time zone change on the Settings tab applies immediately.</summary>
    public TimeZoneInfo Zone => TimeZoneHelper.Find(Opt.TimeZoneId);

    /// <param name="calendarSignal">Wakes the calendar outbox after a change (optional, not needed in tests).</param>
    /// <param name="attributes">Where the attributes for the access rules come from; default the sign-in.</param>
    public BookingService(IDbContextFactory<AppDbContext> factory, ISchedulingOptionsProvider options, TimeProvider time, CalendarSignal? calendarSignal = null,
        IUserAttributeSource? attributes = null)
    {
        _factory = factory;
        _options = options;
        _time = time;
        _calendarSignal = calendarSignal;
        _attributes = attributes ?? new ProfileAttributeSource();
    }

    private SchedulingOptions Opt => _options.Current;

    // ---------- time ----------
    /// <summary>The time has started, or starts within the lead time.</summary>
    public const string SlotTooSoon = "SlotTooSoon";

    public DateTime NowUtc => _time.GetUtcNow().UtcDateTime;
    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_time.GetUtcNow(), Zone).DateTime);
    public (DateOnly From, DateOnly To) Window => BookingWindow.For(Today, Opt);

    public static DateTime ToUtc(DateTime d) =>
        d.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : d.ToUniversalTime();

    public DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(ToUtc(utc), Zone);
    public string Label(TimeSlot s) => $"{Local(s.StartUtc):HH:mm} – {Local(s.EndUtc):HH:mm}";
    private DateTime StartOfDayUtc(DateOnly d) => TimeZoneInfo.ConvertTimeToUtc(d.ToDateTime(TimeOnly.MinValue), Zone);

    /// <summary>Is the service itself open now: active and today within "visible from/until"? Part of IsBookableAsync.</summary>
    public bool IsOpen(Service svc)
    {
        var today = Today;
        return svc.Active && (svc.VisibleFrom == null || svc.VisibleFrom <= today) && (svc.VisibleUntil == null || svc.VisibleUntil >= today);
    }

    /// <summary>
    /// Can this user book this service now (also reschedule to it)? Open (IsOpen) and access by the rules.
    /// The one rule for the tiles, availability, slots, hold, book and rescheduling; cancelling does not ask it.
    /// who = null: a user without attributes (a service with rules is then refused, never allowed by mistake).
    /// </summary>
    public async Task<Bookability> IsBookableAsync(int serviceId, AccessSubject? who)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var svc = await db.Services.AsNoTracking().FirstOrDefaultAsync(s => s.Id == serviceId);
        if (svc is null) return new Bookability(false, AccessDecision.Everyone);
        return new Bookability(IsOpen(svc), (await EvaluateAccessAsync(db, new[] { svc }, who))[svc.Id]);
    }

    /// <summary>The API code for a refused access: an undecided outcome says why (incomplete data or an unreachable source).</summary>
    public static string AccessError(AccessDecision d) =>
        d.Reason != AccessReason.Undecided ? "NoAccess" : d.Unavailable ? "AccessUnavailable" : "AccessIncomplete";

    /// <summary>
    /// The access of these services for one user: rules, personal exceptions of this user, separator and
    /// attributes read once. An active personal exception decides first; the source of the attributes is only
    /// asked for services that still need their rules. A source that fails counts as unavailable (no access, decision
    /// 38). An undecided outcome gets a throttled audit line with only the service and the attribute name.
    /// </summary>
    private async Task<Dictionary<int, AccessDecision>> EvaluateAccessAsync(AppDbContext db, IReadOnlyCollection<Service> services, AccessSubject? who)
    {
        var ids = services.Select(s => s.Id).ToList();
        var subject = who ?? new AccessSubject("", null, null);
        var rules = await db.ServiceAccessRules.AsNoTracking().Include(r => r.Conditions).Where(r => ids.Contains(r.ServiceId)).ToListAsync();
        var personal = subject.UserKey.Length == 0 ? new List<PersonalAccess>()
            : await db.PersonalAccess.AsNoTracking().Where(p => p.UserId == subject.UserKey && ids.Contains(p.ServiceId)).ToListAsync();
        var result = services.ToDictionary(s => s.Id, _ => AccessDecision.Everyone);
        if (rules.Count == 0 && personal.Count == 0) return result;

        var today = Today;
        IReadOnlyDictionary<int, PersonalAccess?> active = services.ToDictionary(s => s.Id, s => PersonalAccessRules.ActiveFor(personal, s.Id, subject.UserKey, today));
        var ruled = rules.Where(r => active[r.ServiceId] is null).ToList();
        var separator = await AccessSettings.ReadSeparatorAsync(db);
        var needed = AccessEvaluator.Needed(ruled);
        IReadOnlyDictionary<string, AttributeValue> values = new Dictionary<string, AttributeValue>();
        if (needed.Count > 0)
        {
            try { values = await _attributes.GetAsync(subject, needed); }
            catch (Exception e) when (e is not OperationCanceledException) { values = needed.ToDictionary(a => a, _ => AttributeValue.Unavailable); }
        }

        // The one decision of the tiles (TileDecision in Core, also used by the invitation campaign).
        result = TileDecision.Access(services, rules, active, values, separator);
        var undecided = services.Select(s => (Service: s, Decision: result[s.Id]))
            .Where(x => x.Decision.Reason == AccessReason.Undecided && _undecidedAudit.ShouldLog($"{subject.UserKey}|{x.Service.Id}", NowUtc)).ToList();
        if (undecided.Count > 0)
        {
            await using var audit = await _factory.CreateDbContextAsync();
            foreach (var (svc, d) in undecided)
                Audit.Add(audit, AuditWho.System, AuditEvents.AccessUndecided(ServiceNaming.Label(svc.Name, svc.Subtitle), d.Unavailable, d.MissingAttributes));
            await audit.SaveChangesAsync();
        }
        return result;
    }

    // ---------- read ----------
    /// <summary>The services this user can book now (open and with access).</summary>
    public async Task<List<Service>> GetServicesAsync(AccessSubject? who = null) =>
        (await GetTilesAsync(who)).Where(t => t.Access.Allowed).Select(t => t.Service).ToList();

    /// <summary>
    /// The tiles of the start page: every open service the user may book, plus the ones without access that are shown
    /// with an explanation: when the service says so (ShowWithoutAccess), and always when the outcome is undecided (an
    /// attribute is missing), so the user learns why.
    /// </summary>
    public async Task<List<ServiceTile>> GetTilesAsync(AccessSubject? who)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var open = (await db.Services.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync()).Where(IsOpen).ToList();
        var access = await EvaluateAccessAsync(db, open, who);
        return open.Select(s => new ServiceTile(s, access[s.Id])).Where(t => TileDecision.IsShown(t.Service, t.Access)).ToList();
    }

    /// <summary>The ids of the services this user can book now (for "another time" on an existing appointment).</summary>
    public async Task<HashSet<int>> GetBookableServiceIdsAsync(AccessSubject? who) =>
        (await GetServicesAsync(who)).Select(s => s.Id).ToHashSet();

    /// <summary>
    /// The impact of a change of the access of a service, before it is saved: the future
    /// appointments of users who have access now and no longer after the change, with the same evaluation and the
    /// attributes kept in Users. Appointments of a user key without a row in Users (test users in Development) are not
    /// evaluated, only counted. One query for the appointments with their users, one each for the rules and exceptions.
    /// rulesAfter or personalAfter null = unchanged. Only information: nothing is cancelled.
    /// </summary>
    public async Task<AccessImpact> GetAccessImpactAsync(int serviceId, IReadOnlyList<ServiceAccessRule>? rulesAfter, IReadOnlyList<PersonalAccess>? personalAfter)
    {
        var now = NowUtc;
        await using var db = await _factory.CreateDbContextAsync();
        var future = await (
            from r in db.Reservations.AsNoTracking()
            where r.ServiceId == serviceId && r.Status == ReservationStatus.Booked && r.StartUtc > now
            join u in db.Users.AsNoTracking() on r.Sam equals u.Id into users
            from u in users.DefaultIfEmpty()
            orderby r.StartUtc
            select new { r.Sam, r.StartUtc, r.EndUtc, r.Name, Known = u != null, Organization = u != null ? u.Organization : "", Department = u != null ? u.Department : "" }
        ).ToListAsync();
        if (future.Count == 0) return AccessImpact.None;

        var rulesBefore = await db.ServiceAccessRules.AsNoTracking().Include(r => r.Conditions).Where(r => r.ServiceId == serviceId).ToListAsync();
        var personalBefore = await db.PersonalAccess.AsNoTracking().Where(p => p.ServiceId == serviceId).ToListAsync();
        var separator = await AccessSettings.ReadSeparatorAsync(db);
        var after = (Rules: rulesAfter ?? rulesBefore, Personal: personalAfter ?? personalBefore);
        var today = Today;
        var lost = new List<ImpactItem>();
        var notAssessed = 0;
        foreach (var r in future)
        {
            if (!r.Known) { notAssessed++; continue; }
            var values = new Dictionary<string, AttributeValue>
            {
                [AccessAttributes.Organization] = AttributeValue.Of(r.Organization),
                [AccessAttributes.Department] = AttributeValue.Of(r.Department)
            };
            bool Allowed(IReadOnlyList<ServiceAccessRule> rules, IEnumerable<PersonalAccess> personal) =>
                AccessEvaluator.Evaluate(rules, PersonalAccessRules.ActiveFor(personal, serviceId, r.Sam, today), values, separator).Allowed;
            if (Allowed(rulesBefore, personalBefore) && !Allowed(after.Rules, after.Personal))
                lost.Add(new ImpactItem(DateOnly.FromDateTime(Local(r.StartUtc)), Label(new TimeSlot(r.StartUtc, r.EndUtc)), r.Name));
        }
        return new AccessImpact(lost.Count, lost.Take(PersonalAccessLimits.MaxImpactListed).ToList(), notAssessed);
    }

    public async Task<List<DateOnly>> GetAvailableDaysAsync(int serviceId, int year, int month, string? sam = null, Guid? replaceReservationId = null, AccessSubject? who = null)
    {
        var first = new DateOnly(year, month, 1);
        return await AvailableDaysAsync(serviceId, first, first.AddMonths(1).AddDays(-1), sam, replaceReservationId, who);
    }

    /// <summary>
    /// The first day with a free time in the whole booking window, or null (the calendar opens on the
    /// month of that day). The same calculation as GetAvailableDaysAsync, over the window instead of one month.
    /// </summary>
    public async Task<DateOnly?> GetFirstAvailableDayAsync(int serviceId, string? sam = null, Guid? replaceReservationId = null, AccessSubject? who = null)
    {
        var (from, to) = Window;
        var days = await AvailableDaysAsync(serviceId, from, to, sam, replaceReservationId, who, firstOnly: true);
        return days.Count > 0 ? days[0] : null;
    }

    // The days from first to last (inclusive) with at least one free time: open service with access, a bookable day
    // (MinDaysAhead, MaxWeeksAhead, closed days), and capacity with margin and overrides. The one place of this rule.
    private async Task<List<DateOnly>> AvailableDaysAsync(int serviceId, DateOnly first, DateOnly last, string? sam, Guid? replaceReservationId, AccessSubject? who, bool firstOnly = false)
    {
        if (!(await IsBookableAsync(serviceId, who)).Ok) return new List<DateOnly>();
        await using var db = await _factory.CreateDbContextAsync();
        var svc = await db.Services.FindAsync(serviceId);
        if (svc is null) return new List<DateOnly>();

        var occupied = await LoadOccupiedAsync(db, StartOfDayUtc(first), StartOfDayUtc(last.AddDays(1)), sam, replaceReservationId);
        var overrides = await LoadOverridesAsync(db);

        var today = Today;
        var now = NowUtc;
        var result = new List<DateOnly>();
        for (var d = first; d <= last; d = d.AddDays(1))
        {
            if (!SlotGenerator.IsBookableDay(d, today, Opt)) continue;
            // A day without a time that can still be booked is not available.
            if (SlotGenerator.Generate(d, svc, Opt, Zone).Any(s => SlotGenerator.StartsInTime(s, now, Opt.LeadTimeMinutes) && Fits(s, occupied, overrides)))
            {
                result.Add(d);
                if (firstOnly) break;
            }
        }
        return result;
    }

    public async Task<List<TimeSlot>> GetAvailableSlotsAsync(int serviceId, DateOnly date, string? sam = null, Guid? replaceReservationId = null, AccessSubject? who = null)
    {
        if (!(await IsBookableAsync(serviceId, who)).Ok) return new List<TimeSlot>();
        await using var db = await _factory.CreateDbContextAsync();
        var svc = await db.Services.FindAsync(serviceId);
        if (svc is null || !SlotGenerator.IsBookableDay(date, Today, Opt)) return new List<TimeSlot>();

        var occupied = await LoadOccupiedAsync(db, StartOfDayUtc(date), StartOfDayUtc(date.AddDays(1)), sam, replaceReservationId);
        var overrides = await LoadOverridesAsync(db);
        var now = NowUtc;
        return SlotGenerator.Generate(date, svc, Opt, Zone)
            .Where(s => SlotGenerator.StartsInTime(s, now, Opt.LeadTimeMinutes))
            .Where(s => Fits(s, occupied, overrides))
            .ToList();
    }

    public async Task<List<Reservation>> GetMyReservationsAsync(string sam)
    {
        var now = NowUtc;
        await using var db = await _factory.CreateDbContextAsync();
        return await db.Reservations.Include(r => r.Service)
            .Where(r => r.Sam == sam && r.Status == ReservationStatus.Booked && r.EndUtc > now)
            .OrderBy(r => r.StartUtc)
            .ToListAsync();
    }

    // ---------- write ----------
    /// <param name="who">The user's attributes for the access rules; rescheduling asks the same access as a new booking.</param>
    public async Task<HoldResult> CreateHoldAsync(string sam, int serviceId, DateTime startUtc, Guid? replaceReservationId = null, AccessSubject? who = null)
    {
        startUtc = ToUtc(startUtc);
        // Access before the gate: a later source of attributes may be slow and must never hold up other bookings.
        if ((await IsBookableAsync(serviceId, who)).Error is { } refused) return new HoldResult(false, refused);
        await Gate.WaitAsync();
        try
        {
            await using var db = await _factory.CreateDbContextAsync();
            var svc = await db.Services.FindAsync(serviceId);
            if (svc is null || !IsOpen(svc)) return new HoldResult(false, "ServiceNotFound");

            if (replaceReservationId is Guid rid)
            {
                var replaceError = await CheckReplaceAsync(db, rid, sam, svc);
                if (replaceError != null) return new HoldResult(false, replaceError);
            }

            var error = await CheckSlotAsync(db, svc, startUtc, sam, replaceReservationId, Opt.LeadTimeMinutes);
            if (error != null) return new HoldResult(false, error);

            var now = NowUtc;
            db.Holds.RemoveRange(db.Holds.Where(h => h.Sam == sam || h.ExpiresUtc <= now));
            var hold = new Hold
            {
                Id = Guid.NewGuid(), Sam = sam, ServiceId = svc.Id,
                StartUtc = startUtc, EndUtc = startUtc.AddMinutes(svc.SlotMinutes),
                ExpiresUtc = now.AddMinutes(Opt.HoldMinutes), ReplaceReservationId = replaceReservationId
            };
            db.Holds.Add(hold);
            await db.SaveChangesAsync();
            return new HoldResult(true, null, hold.Id, hold.ExpiresUtc);
        }
        finally { Gate.Release(); }
    }

    /// <param name="lookup">
    /// The assets of the user in TOPdesk: the assets that make the tile of
    /// this service fit are stored with the appointment (Soort and asset id). Null, or the filter off or not applied: none.
    /// When moving, the new appointment takes over the assets of the old one instead.
    /// </param>
    public async Task<BookResult> BookAsync(Guid holdId, string sam, string name, string email, string organization, AccessSubject? who = null,
        AssetLookup? lookup = null)
    {
        // The rules may have changed since the hold: check access again (before the gate, see CreateHoldAsync).
        int? heldService;
        await using (var pre = await _factory.CreateDbContextAsync())
            heldService = await pre.Holds.AsNoTracking().Where(h => h.Id == holdId && h.Sam == sam).Select(h => (int?)h.ServiceId).FirstOrDefaultAsync();
        if (heldService is int sid && (await IsBookableAsync(sid, who)).Error is { } refused) return new BookResult(false, refused);
        // The same filter as the tiles (outside the gate: no TOPdesk call here, the lookup is already there).
        var assets = heldService is int fid && lookup is not null ? await FittingAssetsAsync(fid, who, lookup) : null;
        await Gate.WaitAsync();
        try
        {
            await using var db = await _factory.CreateDbContextAsync();
            var hold = await db.Holds.FindAsync(holdId);
            if (hold is null || hold.Sam != sam) return new BookResult(false, "HoldNotFound");
            var now = NowUtc;
            if (hold.ExpiresUtc <= now)
            {
                db.Holds.Remove(hold);
                await db.SaveChangesAsync();
                return new BookResult(false, "HoldExpired");
            }

            var svc = await db.Services.FindAsync(hold.ServiceId);
            if (svc is null || !IsOpen(svc)) return new BookResult(false, "ServiceNotFound");

            // One transaction for everything below: an error before the commit undoes it all (also the step below).
            await using var tx = await db.Database.BeginTransactionAsync();
            // An ended appointment of this user and service that is still Booked becomes Unregistered
            // first, so it neither blocks this booking nor collides with the unique index (Status = Booked).
            await MarkEndedAsUnregisteredAsync(db, sam, svc.Id, now);

            Reservation? old = null;
            if (hold.ReplaceReservationId is Guid rid)
            {
                var replaceError = await CheckReplaceAsync(db, rid, sam, svc);
                if (replaceError != null) return new BookResult(false, replaceError);
                old = await db.Reservations.FindAsync(rid);
            }

            // A hold stays valid until it expires, so the lead time is not checked again here; only a
            // time that has started in the meantime is refused.
            var error = await CheckSlotAsync(db, svc, hold.StartUtc, sam, hold.ReplaceReservationId, 0);
            if (error != null) return new BookResult(false, error);

            // Changing: the old row is saved as Cancelled first, so the unique index on active reservations
            // (Sam, ServiceId) never sees two active rows. All or nothing.
            if (old != null)
            {
                old.Status = ReservationStatus.Cancelled;
                old.CancelledBy = CancelledBy.Moved;
                old.ModifiedUtc = now;
                await db.SaveChangesAsync();
            }

            var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
            var reservation = new Reservation
            {
                Id = Guid.NewGuid(), Sam = sam, Name = name, Email = email, Organization = organization,
                ServiceId = svc.Id, Service = svc, StartUtc = hold.StartUtc, EndUtc = hold.EndUtc,
                Status = ReservationStatus.Booked,
                TokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))),
                // Moving keeps the assets of the old appointment; a new booking has those of the tile.
                Assets = old is not null ? old.Assets : assets,
                CreatedUtc = now, ModifiedUtc = now
            };
            db.Reservations.Add(reservation);
            db.Holds.Remove(hold);
            // Calendar outbox in the same transaction: never a booking without a row, never a row without a booking.
            await CalendarOutbox.AddForBookingAsync(db, reservation.Id, old?.Id, now);
            await PeopleStore.RememberAsync(db, sam, email);
            // A participant of a campaign counts as booked (in the same transaction).
            await CampaignTracking.OnBookedAsync(db, reservation, old?.Id, Today, now);
            try
            {
                await db.SaveChangesAsync();
                await tx.CommitAsync();
            }
            catch (DbUpdateException e) when (AppDbContext.IsActivePerServiceViolation(e))
            {
                // Safety net for a booking from another process between the check and the save.
                return new BookResult(false, "AlreadyBooked");
            }
            _calendarSignal?.Notify();
            return new BookResult(true, null, reservation, token);
        }
        finally { Gate.Release(); }
    }

    public async Task<OpResult> CancelAsync(Guid reservationId, string sam)
    {
        await Gate.WaitAsync();
        try
        {
            await using var db = await _factory.CreateDbContextAsync();
            var r = await db.Reservations.Include(x => x.Service).FirstOrDefaultAsync(x => x.Id == reservationId);
            if (r is null || r.Sam != sam || r.Status != ReservationStatus.Booked) return new OpResult(false, "NotYourReservation");
            if (!CanChange(r, r.Service!)) return new OpResult(false, "TooLateToChange");

            r.Status = ReservationStatus.Cancelled;
            r.CancelledBy = CancelledBy.User;
            r.ModifiedUtc = NowUtc;
            await CalendarOutbox.MarkChangedAsync(db, r.Id, r.ModifiedUtc);
            await CampaignTracking.OnCancelledAsync(db, new[] { r.Id }, r.ModifiedUtc);
            await db.SaveChangesAsync();
            _calendarSignal?.Notify();
            return new OpResult(true);
        }
        finally { Gate.Release(); }
    }

    /// <summary>Can the user still change or cancel? Up to ChangeDeadlineHours before the start.</summary>
    public bool CanChange(Reservation r, Service svc) => r.StartUtc - NowUtc >= TimeSpan.FromHours(svc.ChangeDeadlineHours);

    // ---------- capacity and overbooking ----------
    private static async Task<List<CapacityOverride>> LoadOverridesAsync(AppDbContext db) =>
        await db.CapacityOverrides.AsNoTracking().ToListAsync();

    /// <summary>The one capacity rule: the busiest moment of the time, with the places of each moment.</summary>
    private bool Fits(TimeSlot slot, List<Interval> occupied, IReadOnlyList<CapacityOverride> overrides) =>
        PeakOf(slot, occupied, Opt, overrides).Fits;

    private PeakMoment PeakOf(TimeSlot slot, IEnumerable<Interval> occupied, SchedulingOptions o, IReadOnlyList<CapacityOverride> overrides) =>
        Availability.Peak(slot, occupied, o.MarginMinutes, t => CapacityRules.PlacesAt(t, Zone, o.Capacity, overrides),
            CapacityRules.ChangesOn(DateOnly.FromDateTime(Local(slot.StartUtc)), Zone, overrides));

    /// <summary>
    /// Moments with more appointments at once than places. Without arguments: the current situation; with arguments: what
    /// would be overbooked under the new rules (warning before saving). Each appointment is checked with the rule of
    /// booking against the others; the moment is its busiest one, once per moment.
    /// </summary>
    public async Task<List<OverbookedMoment>> GetOverbookedAsync(SchedulingOptions? hypothetical = null, IEnumerable<CapacityOverride>? hypotheticalOverrides = null) =>
        (await OverbookedAsync(hypothetical, hypotheticalOverrides))
            .GroupBy(x => (x.Moment.Date, x.Moment.Time))
            .Select(g => g.OrderByDescending(x => x.Moment.Count).First().Moment)
            .OrderBy(x => x.Date).ThenBy(x => x.Time).ToList();

    /// <summary>
    /// The start (local date, "HH:mm") of every appointment that is part of an overbooked moment: the rapport Conflicten
    /// marks those appointments (the moment itself can lie later than their start).
    /// </summary>
    public async Task<HashSet<(DateOnly Date, string Time)>> GetOverbookedStartsAsync() =>
        (await OverbookedAsync(null, null)).Select(x => x.Start).ToHashSet();

    private async Task<List<((DateOnly Date, string Time) Start, OverbookedMoment Moment)>> OverbookedAsync(SchedulingOptions? hypothetical, IEnumerable<CapacityOverride>? hypotheticalOverrides)
    {
        var o = hypothetical ?? Opt;
        var now = NowUtc;
        await using var db = await _factory.CreateDbContextAsync();
        var overrides = hypotheticalOverrides?.ToList() ?? await LoadOverridesAsync(db);
        var all = (await db.Reservations.AsNoTracking()
            .Where(r => (r.Status == ReservationStatus.Booked || r.Status == ReservationStatus.Attended) && r.EndUtc > now)
            .Select(r => new { r.StartUtc, r.EndUtc })
            .ToListAsync())
            .Select(r => new Interval(ToUtc(r.StartUtc), ToUtc(r.EndUtc))).ToList();

        static string Hm(DateTime local) => local.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var result = new List<((DateOnly, string), OverbookedMoment)>();
        // Per local day (an appointment does not cross midnight); within the day every appointment against the others.
        foreach (var day in all.GroupBy(r => DateOnly.FromDateTime(Local(r.StartUtc))))
        {
            var list = day.ToList();
            for (var i = 0; i < list.Count; i++)
            {
                var r = list[i];
                var peak = PeakOf(new TimeSlot(r.StartUtc, r.EndUtc), list.Where((_, j) => j != i), o, overrides);
                if (peak.Fits) continue;
                var at = Local(peak.Utc);
                result.Add(((day.Key, Hm(Local(r.StartUtc))), new OverbookedMoment(DateOnly.FromDateTime(at), Hm(at), peak.Count, peak.Places)));
            }
        }
        return result;
    }

    /// <summary>
    /// Days that the new rules close and that were open before, with the number of appointments (Booked, not yet over)
    /// on each of them. Days without appointments are left out.
    /// </summary>
    public async Task<List<ClosedDayBookings>> GetBookingsOnNewlyClosedDaysAsync(SchedulingOptions hypothetical)
    {
        var days = ClosedDays.NewlyClosed(Opt, hypothetical);
        if (days.Count == 0) return new List<ClosedDayBookings>();
        var now = NowUtc;
        var from = StartOfDayUtc(days[0]);
        var to = StartOfDayUtc(days[^1].AddDays(1));
        await using var db = await _factory.CreateDbContextAsync();
        var starts = await db.Reservations.AsNoTracking()
            .Where(r => r.Status == ReservationStatus.Booked && r.EndUtc > now && r.StartUtc >= from && r.StartUtc < to)
            .Select(r => r.StartUtc)
            .ToListAsync();
        var set = days.ToHashSet();
        return starts.Select(s => DateOnly.FromDateTime(Local(s)))
            .Where(set.Contains)
            .GroupBy(d => d)
            .Select(g => new ClosedDayBookings(g.Key, g.Count()))
            .OrderBy(x => x.Date)
            .ToList();
    }

    // ---------- helpers ----------
    private async Task<List<Interval>> LoadOccupiedAsync(AppDbContext db, DateTime fromUtc, DateTime toUtc, string? exceptSamHolds, Guid? exceptReservation)
    {
        var now = NowUtc;
        var pad = TimeSpan.FromMinutes(Opt.MarginMinutes);
        var from = fromUtc - pad;
        var to = toUtc + pad;

        var reservations = db.Reservations.Where(r =>
            (r.Status == ReservationStatus.Booked || r.Status == ReservationStatus.Attended)
            && r.StartUtc < to && r.EndUtc > from);
        if (exceptReservation.HasValue)
        {
            var id = exceptReservation.Value;
            reservations = reservations.Where(r => r.Id != id);
        }

        var holds = db.Holds.Where(h => h.ExpiresUtc > now && h.StartUtc < to && h.EndUtc > from);
        if (exceptSamHolds != null) holds = holds.Where(h => h.Sam != exceptSamHolds);

        var result = new List<Interval>();
        foreach (var x in await reservations.Select(r => new { r.StartUtc, r.EndUtc }).ToListAsync())
            result.Add(new Interval(x.StartUtc, x.EndUtc));
        foreach (var x in await holds.Select(h => new { h.StartUtc, h.EndUtc }).ToListAsync())
            result.Add(new Interval(x.StartUtc, x.EndUtc));
        return result;
    }

    /// <summary>Checks day, slot, start (with <paramref name="leadTimeMinutes"/>), capacity and double booking. Returns an error code or null.</summary>
    private async Task<string?> CheckSlotAsync(AppDbContext db, Service svc, DateTime startUtc, string sam, Guid? replaceId, int leadTimeMinutes)
    {
        var date = DateOnly.FromDateTime(Local(startUtc));
        if (!SlotGenerator.IsBookableDay(date, Today, Opt)) return "DayNotBookable";

        var slot = SlotGenerator.Generate(date, svc, Opt, Zone).FirstOrDefault(s => s.StartUtc == startUtc);
        if (slot is null) return "SlotNotAvailable";
        if (!SlotGenerator.StartsInTime(slot, NowUtc, leadTimeMinutes)) return SlotTooSoon;

        var occupied = await LoadOccupiedAsync(db, slot.StartUtc, slot.EndUtc, sam, replaceId);
        var overrides = await LoadOverridesAsync(db);
        if (!Fits(slot, occupied, overrides)) return "SlotNotAvailable";

        // Only an appointment that has not ended blocks; one in progress still does.
        var now = NowUtc;
        var existing = db.Reservations.Where(r => r.Sam == sam && r.ServiceId == svc.Id
            && r.Status == ReservationStatus.Booked && r.EndUtc > now);
        if (replaceId.HasValue)
        {
            var id = replaceId.Value;
            existing = existing.Where(r => r.Id != id);
        }
        return await existing.AnyAsync() ? "AlreadyBooked" : null;
    }

    /// <summary>Every ended appointment of this user and service that is still Booked becomes Unregistered,
    /// with one audit line (only the reservation ids, no names). Saved in the caller's transaction.</summary>
    private static async Task MarkEndedAsUnregisteredAsync(AppDbContext db, string sam, int serviceId, DateTime now)
    {
        var ended = await db.Reservations
            .Where(r => r.Sam == sam && r.ServiceId == serviceId && r.Status == ReservationStatus.Booked && r.EndUtc <= now)
            .ToListAsync();
        if (ended.Count == 0) return;
        foreach (var r in ended)
        {
            r.Status = ReservationStatus.Unregistered;
            r.ModifiedUtc = now;
        }
        Audit.Add(db, AuditWho.System, AuditEvents.BookingUnregistered(ended.Select(r => r.Id)));
        await db.SaveChangesAsync();
    }

    private async Task<string?> CheckReplaceAsync(AppDbContext db, Guid replaceId, string sam, Service svc)
    {
        var old = await db.Reservations.FindAsync(replaceId);
        if (old is null || old.Sam != sam || old.Status != ReservationStatus.Booked || old.ServiceId != svc.Id)
            return "NotYourReservation";
        return CanChange(old, svc) ? null : "TooLateToChange";
    }
}
