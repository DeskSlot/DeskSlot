using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data.Reports;

/// <summary>
/// The outcome of reading a report: the report, or a refusal because it would be too large. Rows: the rows of the
/// report, or when too large the real number that hit the limit; Entries: the limit of the counted appointments was hit
/// (PeriodReportRules.MaxEntries), not the one of the rows (the message names the real number and limit).
/// </summary>
public sealed record ReportRead<T>(T? Report, bool TooLarge, int Rows, bool Entries = false);

/// <summary>
/// Reads the extra reports (FO 8.3) fresh from the database on every call, like DayOverviewStore; the
/// builders in Core decide the content. Only name and organisation per client (FO 8.2).
/// </summary>
public sealed class PeriodReportStore(IDbContextFactory<AppDbContext> factory, ISchedulingOptionsProvider options, BookingService booking, TimeProvider time)
{
    public TimeZoneInfo Zone => TimeZoneHelper.Find(options.Current.TimeZoneId);
    public DateTime NowUtc => time.GetUtcNow().UtcDateTime;
    public DateTime NowLocal => TimeZoneInfo.ConvertTime(time.GetUtcNow(), Zone).DateTime;
    public DateOnly Today => DateOnly.FromDateTime(NowLocal);

    private DateTime StartUtc(DateOnly d) => TimeZoneInfo.ConvertTimeToUtc(d.ToDateTime(TimeOnly.MinValue), Zone);

    /// <summary>The first and last day with an appointment (any status), for the default period of the progress report.</summary>
    public async Task<(DateOnly? First, DateOnly? Last)> RangeAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        if (!await db.Reservations.AnyAsync()) return (null, null);
        var first = await db.Reservations.MinAsync(r => r.StartUtc);
        var last = await db.Reservations.MaxAsync(r => r.StartUtc);
        DateOnly L(DateTime u) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(u, DateTimeKind.Utc), Zone));
        return (L(first), L(last));
    }

    private static IQueryable<ReportEntry> Entries(IQueryable<Reservation> q) => q
        .Select(r => new ReportEntry(r.Id, r.StartUtc, r.EndUtc, r.ServiceId, r.Status, r.Name, r.Organization, r.Sam, r.CreatedUtc, r.CancelledBy));

    private static async Task<List<DayService>> ServicesAsync(AppDbContext db, ICollection<int> used) =>
        (await db.Services.AsNoTracking().Where(s => s.Active || used.Contains(s.Id)).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync())
        .Select(s => new DayService(s.Id, ServiceNaming.Label(s.Name, s.Subtitle), s.SlotMinutes)).ToList();

    public async Task<ReportRead<WeekReport>> WeekAsync(DateOnly anyDay)
    {
        var monday = PeriodReportRules.MondayOf(anyDay);
        var from = StartUtc(monday);
        var to = StartUtc(monday.AddDays(5));
        await using var db = await factory.CreateDbContextAsync();
        var q = Entries(db.Reservations.AsNoTracking().Where(e => e.Status != ReservationStatus.Cancelled && e.StartUtc >= from && e.StartUtc < to));
        var count = await q.CountAsync();
        if (count > PeriodReportRules.MaxEntries) return new(null, true, count, true);
        var entries = await q.ToListAsync();
        var services = await ServicesAsync(db, entries.Select(e => e.ServiceId).Distinct().ToList());
        var overrides = await db.CapacityOverrides.AsNoTracking().ToListAsync();
        var r = PeriodReportBuilder.Week(monday, services, entries, options.Current, Zone, overrides);
        return new(r, false, r.Days.Count);
    }

    public async Task<ReportRead<ProgressReport>> ProgressAsync(DateOnly from, DateOnly to)
    {
        await using var db = await factory.CreateDbContextAsync();
        var a = StartUtc(from);
        var b = StartUtc(to.AddDays(1));
        var q = Entries(db.Reservations.AsNoTracking().Where(e => e.StartUtc >= a && e.StartUtc < b));
        var count = await q.CountAsync();
        if (count > PeriodReportRules.MaxEntries) return new(null, true, count, true);
        var entries = await q.ToListAsync();
        var services = await ServicesAsync(db, entries.Select(e => e.ServiceId).Distinct().ToList());
        var r = PeriodReportBuilder.Progress(from, to, services, entries, NowUtc);
        return new(r, false, r.Rows.Count + 1);
    }

    public async Task<ReportRead<NoShowReport>> NoShowsAsync(DateOnly from, DateOnly to)
    {
        await using var db = await factory.CreateDbContextAsync();
        var a = StartUtc(from);
        var b = StartUtc(to.AddDays(1));
        var q = Entries(db.Reservations.AsNoTracking().Where(e => e.Status == ReservationStatus.NoShow && e.StartUtc >= a && e.StartUtc < b));
        var count = await q.CountAsync();
        if (count > PeriodReportRules.MaxRows) return new(null, true, count);
        var noShows = await q.ToListAsync();
        var sams = noShows.Where(e => !e.Anonymous).Select(e => e.Sam).Distinct().ToList();
        // How often each person did not show up (all that the retention period keeps), like the column of the export.
        var perPerson = await db.Reservations.AsNoTracking().Where(r => r.Status == ReservationStatus.NoShow && sams.Contains(r.Sam))
            .GroupBy(r => r.Sam).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        var later = (await db.Reservations.AsNoTracking().Where(r => r.Status != ReservationStatus.Cancelled && sams.Contains(r.Sam))
                .Select(r => new { r.Sam, r.ServiceId, r.CreatedUtc }).ToListAsync())
            .GroupBy(x => x.Sam).ToDictionary(g => g.Key, g => g.Select(x => (x.ServiceId, x.CreatedUtc)).ToList());
        var ids = noShows.Select(e => e.Id).ToList();
        var invites = await db.Invitations.AsNoTracking().Where(i => ids.Contains(i.ReservationId))
            .ToDictionaryAsync(i => i.ReservationId, i => new InvitationState(i.State, i.SentUtc));
        var used = noShows.Select(e => e.ServiceId).Distinct().ToList();
        var labels = (await db.Services.AsNoTracking().Where(s => used.Contains(s.Id)).ToListAsync())
            .ToDictionary(s => s.Id, s => ServiceNaming.Label(s.Name, s.Subtitle));
        var r = PeriodReportBuilder.NoShows(from, to, noShows, labels, perPerson, invites, later, Zone);
        return new(r, false, r.Lines.Count);
    }

    public async Task<ReportRead<ConflictReport>> ConflictsAsync()
    {
        var now = NowUtc;
        await using var db = await factory.CreateDbContextAsync();
        var q = Entries(db.Reservations.AsNoTracking().Where(e => e.Status == ReservationStatus.Booked && e.EndUtc > now));
        var count = await q.CountAsync();
        if (count > PeriodReportRules.MaxEntries) return new(null, true, count, true);
        var booked = await q.ToListAsync();
        var used = booked.Select(e => e.ServiceId).Distinct().ToList();
        var services = await db.Services.AsNoTracking().Where(s => used.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
        var overrides = await db.CapacityOverrides.AsNoTracking().ToListAsync();
        // The appointments in an overbooked moment of the warning on the tab Regels en capaciteit, with the
        // same rule as booking: marked at their own start.
        var overbooked = await booking.GetOverbookedStartsAsync();
        var r = PeriodReportBuilder.Conflicts(Today, booked, services, overbooked, options.Current, Zone, overrides);
        if (r.Lines.Count > PeriodReportRules.MaxRows) return new(null, true, r.Lines.Count);
        return new(r, false, r.Lines.Count);
    }
}
