using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data.Reports;

/// <summary>
/// Reads the day overview of the desk (part) fresh from the database on every call: no cache, so a
/// new or cancelled appointment shows at once, on the screen and in a PDF made again.
/// </summary>
public sealed class DayOverviewStore(IDbContextFactory<AppDbContext> factory, ISchedulingOptionsProvider options, TimeProvider time)
{
    public TimeZoneInfo Zone => TimeZoneHelper.Find(options.Current.TimeZoneId);
    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), Zone).DateTime);
    public DateTime NowLocal => TimeZoneInfo.ConvertTime(time.GetUtcNow(), Zone).DateTime;
    public DateTime NowUtc => time.GetUtcNow().UtcDateTime;
    public DateOnly NextWorkday => DayReportRules.NextWorkday(Today, options.Current);

    /// <param name="filter">The chosen services, or null or empty: all.</param>
    public async Task<(DayOverview Overview, IReadOnlyList<DayService> Choices)> GetAsync(DateOnly date, IReadOnlySet<int>? filter)
    {
        var opt = options.Current;
        var tz = TimeZoneHelper.Find(opt.TimeZoneId);
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue), tz);
        var endUtc = TimeZoneInfo.ConvertTimeToUtc(date.AddDays(1).ToDateTime(TimeOnly.MinValue), tz);
        await using var db = await factory.CreateDbContextAsync();
        // One query for the appointments with their state in the calendar outbox (left join: older rows may have none).
        var rows = await (
            from r in db.Reservations.AsNoTracking()
            where r.Status != ReservationStatus.Cancelled && r.StartUtc >= startUtc && r.StartUtc < endUtc
            join c in db.CalendarSync.AsNoTracking() on r.Id equals c.ReservationId into sync
            from c in sync.DefaultIfEmpty()
            select new { r.Id, r.StartUtc, r.EndUtc, r.Name, r.Sam, r.Organization, r.ServiceId, r.Status, r.Assets, State = c == null ? (CalendarSyncState?)null : c.State }
        ).ToListAsync();
        var used = rows.Select(r => r.ServiceId).Distinct().ToList();
        var services = (await db.Services.AsNoTracking().Where(s => s.Active || used.Contains(s.Id)).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync())
            .Select(s => new DayService(s.Id, ServiceNaming.Label(s.Name, s.Subtitle), s.SlotMinutes)).ToList();
        var overrides = await db.CapacityOverrides.AsNoTracking().ToListAsync();
        // An appointment made anonymous by the clean-up task keeps its place in the counts, without a name.
        var entries = rows.Select(r => new DayEntry(r.Id, r.StartUtc, r.EndUtc, r.Name.Length == 0 ? ReportTexts.Anonymous : r.Name, r.Organization, r.ServiceId, r.Status,
            r.State switch { CalendarSyncState.Pending => CalendarMark.Waiting, CalendarSyncState.Failed => CalendarMark.Failed, _ => CalendarMark.None },
            r.Name.Length == 0 || r.Sam.Length == 0, BookedAssets.List(BookedAssets.Parse(r.Assets)))).ToList();
        var known = filter?.Where(id => services.Any(s => s.Id == id)).ToHashSet();
        return (DayOverviewBuilder.Build(date, Today, services, entries, known, opt, tz, overrides), services);
    }

    /// <summary>
    /// Earlier days with appointments without a registration (FO 8.1): Booked or Unregistered, not
    /// anonymous, before today and within the year of the day overview; per day the number, newest day first.
    /// </summary>
    public async Task<IReadOnlyList<(DateOnly Date, int Count)>> UnrecordedDaysAsync()
    {
        var tz = Zone;
        var today = Today;
        var fromUtc = TimeZoneInfo.ConvertTimeToUtc(today.AddYears(-1).ToDateTime(TimeOnly.MinValue), tz);
        var toUtc = TimeZoneInfo.ConvertTimeToUtc(today.ToDateTime(TimeOnly.MinValue), tz);
        await using var db = await factory.CreateDbContextAsync();
        var starts = await db.Reservations.AsNoTracking()
            .Where(r => (r.Status == ReservationStatus.Booked || r.Status == ReservationStatus.Unregistered) && r.Name != "" && r.Sam != ""
                && r.StartUtc >= fromUtc && r.StartUtc < toUtc)
            .Select(r => r.StartUtc).ToListAsync();
        return starts.GroupBy(u => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(u, DateTimeKind.Utc), tz)))
            .Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Key).ToList();
    }
}
