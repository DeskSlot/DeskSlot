using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data.Reports;

/// <summary>A page of the bookings overview, with the total of the whole selection.</summary>
public sealed record BookingPage(int Total, int Page, IReadOnlyList<BookingRow> Rows);

/// <summary>
/// The bookings overview and its export (part): one query over Reservations with the
/// service, the last known e-mail address (People, otherwise the address of the booking) and the optional user name
/// (Users, from Oidc:Claims:Username) as code. Read only; sorted on start time (index on StartUtc). The page is taken
/// in the database (Skip and Take); the export streams row by row. The column "Keer niet verschenen" is
/// the number of NoShow appointments per user, read once per request (one grouped query).
/// </summary>
public sealed class BookingsStore(IDbContextFactory<AppDbContext> factory, ISchedulingOptionsProvider options)
{
    public TimeZoneInfo Zone => TimeZoneHelper.Find(options.Current.TimeZoneId);

    /// <summary>The services to choose from: all, active ones first (also archived ones have old appointments).</summary>
    public async Task<IReadOnlyList<(int Id, string Label)>> ServicesAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        return (await db.Services.AsNoTracking().OrderByDescending(s => s.Active).ThenBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync())
            .Select(s => (s.Id, ServiceNaming.Label(s.Name, s.Subtitle))).ToList();
    }

    public async Task<int> CountAsync(BookingFilter f)
    {
        await using var db = await factory.CreateDbContextAsync();
        if (f.Search is null) return await Query(db, f).CountAsync();
        var count = 0;
        await foreach (var _ in Matches(db, f)) count++;
        return count;
    }

    public async Task<BookingPage> PageAsync(BookingFilter f, int page)
    {
        await using var db = await factory.CreateDbContextAsync();
        var zone = Zone;
        var skip = (page - 1) * BookingRules.PageSize;
        var noShows = await NoShowsAsync(db);
        if (f.Search is null)
        {
            var q = Query(db, f);
            var total = await q.CountAsync();
            var rows = await q.Skip(skip).Take(BookingRules.PageSize).ToListAsync();
            return new BookingPage(total, page, rows.Select(r => ToRow(r, zone, noShows)).ToList());
        }
        // With a search text: every row of the selection passes once, only the rows of this page are kept.
        var found = 0;
        var pageRows = new List<BookingRow>();
        await foreach (var r in Matches(db, f))
        {
            if (found >= skip && pageRows.Count < BookingRules.PageSize) pageRows.Add(ToRow(r, zone, noShows));
            found++;
        }
        return new BookingPage(found, page, pageRows);
    }

    /// <summary>All rows of the selection, one at a time (never the whole list in memory), at most the export limit.</summary>
    public async IAsyncEnumerable<BookingRow> StreamAsync(BookingFilter f, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var zone = Zone;
        var noShows = await NoShowsAsync(db, ct);
        var rows = f.Search is null ? Query(db, f).Take(BookingRules.MaxExportRows).AsAsyncEnumerable() : Matches(db, f, ct);
        var n = 0;
        await foreach (var r in rows.WithCancellation(ct))
        {
            if (++n > BookingRules.MaxExportRows) yield break;
            yield return ToRow(r, zone, noShows);
        }
    }

    /// <summary>
    /// The rows of the selection (period, services, statuses in the database) that contain the search text in name,
    /// e-mail address or code, compared in .NET: not case sensitive also for letters with an accent
    /// (ZOË finds zoë), the same comparison as the search on the tab Gebruikers, and % or _ are never wildcards. An
    /// anonymous row has no name, address or code, so it is never found.
    /// </summary>
    private async IAsyncEnumerable<Raw> Matches(AppDbContext db, BookingFilter f, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var term = f.Search!;
        bool Has(string? field) => !string.IsNullOrEmpty(field) && field.Contains(term, StringComparison.CurrentCultureIgnoreCase);
        await foreach (var r in Query(db, f).AsAsyncEnumerable().WithCancellation(ct))
            if (r.Name.Length > 0 && (Has(r.Name) || Has(r.LastEmail) || Has(r.BookedEmail) || Has(r.Username))) yield return r;
    }

    internal sealed record Raw(Guid Id, DateTime StartUtc, string Service, string Subtitle, string Sam, string Name, string BookedEmail,
        string? LastEmail, string? Username, string Organization, ReservationStatus Status, CancelledBy CancelledBy);

    private IQueryable<Raw> Query(AppDbContext db, BookingFilter f)
    {
        var (fromUtc, toUtc) = BookingRules.UtcRange(f, Zone);
        var q =
            from r in db.Reservations.AsNoTracking()
            join s in db.Services.AsNoTracking() on r.ServiceId equals s.Id
            join u in db.Users.AsNoTracking() on r.Sam equals u.Id into users
            from u in users.DefaultIfEmpty()
            join p in db.People.AsNoTracking() on r.Sam equals p.Sam into people
            from p in people.DefaultIfEmpty()
            select new { r, s, u, p };
        if (fromUtc is { } a) q = q.Where(x => x.r.StartUtc >= a);
        if (toUtc is { } b) q = q.Where(x => x.r.StartUtc < b);
        if (f.Services.Count > 0) { var ids = f.Services.ToList(); q = q.Where(x => ids.Contains(x.r.ServiceId)); }
        if (f.Statuses.Count > 0) { var st = f.Statuses.ToList(); q = q.Where(x => st.Contains(x.r.Status)); }
        // The search text is not part of the query: see Matches.
        return q.OrderBy(x => x.r.StartUtc).ThenBy(x => x.r.Id)
            .Select(x => new Raw(x.r.Id, x.r.StartUtc, x.s.Name, x.s.Subtitle, x.r.Sam, x.r.Name, x.r.Email,
                x.p != null ? x.p.Email : null, x.u != null ? x.u.Username : null, x.r.Organization, x.r.Status, x.r.CancelledBy));
    }

    /// <summary>Per user key the number of appointments with status NoShow (anonymous rows have no key and do not count).</summary>
    private static async Task<Dictionary<string, int>> NoShowsAsync(AppDbContext db, CancellationToken ct = default) =>
        await db.Reservations.AsNoTracking().Where(r => r.Status == ReservationStatus.NoShow && r.Sam != "")
            .GroupBy(r => r.Sam).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);

    private static BookingRow ToRow(Raw r, TimeZoneInfo zone, IReadOnlyDictionary<string, int> noShows)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(r.StartUtc, DateTimeKind.Utc), zone);
        var date = local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        var service = ServiceNaming.Label(r.Service, r.Subtitle);
        var status = ReportTexts.Status(r.Status);
        var by = BookingListTexts.CancelledByText(r.Status, r.CancelledBy);
        // Made anonymous by the clean-up task: no name, address, code or organisation.
        if (r.Name.Length == 0) return new BookingRow(date, time, service, "", ReportTexts.Anonymous, "", "", status, "", by);
        var email = !string.IsNullOrEmpty(r.LastEmail) ? r.LastEmail : r.BookedEmail;
        var count = noShows.TryGetValue(r.Sam, out var n) ? n : 0;
        return new BookingRow(date, time, service, r.Username ?? "", r.Name, email, r.Organization, status, count.ToString(CultureInfo.InvariantCulture), by);
    }
}
