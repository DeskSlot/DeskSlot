using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DeskSlot.Core;

namespace DeskSlot.Data.Reports;

/// <summary>A page of the audit log, with the total of the whole selection.</summary>
public sealed record AuditPage(int Total, int Page, IReadOnlyList<AuditRow> Rows);

/// <summary>
/// Searching and exporting the audit log. The database filters on the period (index on
/// WhenUtc) and the kinds (the audit keys, or the old lines that have no key) and the fixed "wie"; newest
/// first. Without a text filter the page is taken in the database; with "wie" as text or a search text every line of the
/// selection is shown in .NET once and compared (like the bookings). The columns Gebruiker (user name
/// and short id) and Afspraak (service, date and time; never a name) are looked up per portion with a second context.
/// Read only.
/// </summary>
public sealed class AuditLogStore(IDbContextFactory<AppDbContext> factory, ISchedulingOptionsProvider options, ILogger<AuditLogStore>? log = null)
{
    /// <summary>Lines shown and looked up per portion when every line of the selection passes.</summary>
    public const int Portion = 500;

    private readonly ILogger _log = log ?? (ILogger)NullLogger.Instance;

    public TimeZoneInfo Zone => TimeZoneHelper.Find(options.Current.TimeZoneId);

    public async Task<int> CountAsync(AuditFilter f, CancellationToken ct = default)
    {
        if (!f.InDotNet)
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            return await Query(db, f).CountAsync(ct);
        }
        var n = 0;
        await foreach (var _ in MatchesAsync(f, ct)) n++;
        return n;
    }

    public async Task<AuditPage> PageAsync(AuditFilter f, int page, CancellationToken ct = default)
    {
        var skip = (page - 1) * AuditSearchRules.PageSize;
        var problems = new Problems();
        if (!f.InDotNet)
        {
            List<AuditEntry> lines;
            int total;
            await using (var db = await factory.CreateDbContextAsync(ct))
            {
                var q = Query(db, f);
                total = await q.CountAsync(ct);
                lines = await q.Skip(skip).Take(AuditSearchRules.PageSize).ToListAsync(ct);
            }
            var rows = await RowsAsync(lines, problems, ct);
            problems.Log(_log);
            return new AuditPage(total, page, rows);
        }
        var found = 0;
        var pageRows = new List<AuditRow>();
        await foreach (var r in MatchesAsync(f, ct, problems))
        {
            if (found >= skip && pageRows.Count < AuditSearchRules.PageSize) pageRows.Add(r);
            found++;
        }
        problems.Log(_log);
        return new AuditPage(found, page, pageRows);
    }

    /// <summary>All rows of the selection, newest first, at most the export limit.</summary>
    public async IAsyncEnumerable<AuditRow> StreamAsync(AuditFilter f, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var problems = new Problems();
        var n = 0;
        await foreach (var r in MatchesAsync(f, ct, problems))
        {
            if (++n > AuditSearchRules.MaxExportRows) break;
            yield return r;
        }
        problems.Log(_log);
    }

    /// <summary>Every line of the selection as shown, in portions, that passes the text filters.</summary>
    private async IAsyncEnumerable<AuditRow> MatchesAsync(AuditFilter f, [EnumeratorCancellation] CancellationToken ct, Problems? problems = null)
    {
        problems ??= new Problems();
        await using var db = await factory.CreateDbContextAsync(ct);
        var portion = new List<AuditEntry>(Portion);
        await foreach (var e in Query(db, f).AsAsyncEnumerable().WithCancellation(ct))
        {
            portion.Add(e);
            if (portion.Count < Portion) continue;
            foreach (var r in await RowsAsync(portion, problems, ct)) if (AuditSearchRules.Matches(f, r)) yield return r;
            portion.Clear();
        }
        if (portion.Count > 0)
            foreach (var r in await RowsAsync(portion, problems, ct)) if (AuditSearchRules.Matches(f, r)) yield return r;
    }

    /// <summary>
    /// The lines as the tab shows them, with the columns Gebruiker and Afspraak (one query each for the portion, a
    /// context of its own; the database itself does not change).
    /// </summary>
    private async Task<List<AuditRow>> RowsAsync(IReadOnlyList<AuditEntry> lines, Problems problems, CancellationToken ct)
    {
        var zone = Zone;
        var perLine = lines.Select(AuditSearchRules.ReservationsOf).ToList();
        var userOf = lines.Select(AuditSearchRules.UserOf).ToList();
        var ids = perLine.SelectMany(x => x).Distinct().ToList();
        var userIds = userOf.Where(u => u is not null).Select(u => u!).Distinct().ToList();
        var appointments = new Dictionary<Guid, (string, DateTime)>();
        var users = new Dictionary<string, string>(StringComparer.Ordinal);
        if (ids.Count > 0 || userIds.Count > 0)
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            if (ids.Count > 0)
            {
                var found = await (from r in db.Reservations.AsNoTracking()
                                   join s in db.Services.AsNoTracking() on r.ServiceId equals s.Id
                                   where ids.Contains(r.Id)
                                   select new { r.Id, r.StartUtc, s.Name, s.Subtitle }).ToListAsync(ct);
                foreach (var a in found) appointments[a.Id] = (ServiceNaming.Label(a.Name, a.Subtitle), a.StartUtc);
            }
            if (userIds.Count > 0)
            {
                var found = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
                    .Select(u => new { u.Id, u.Username, u.DisplayName }).ToListAsync(ct);
                foreach (var u in found) users[u.Id] = AuditSearchRules.UserText(u.Username, u.DisplayName, u.Id);
            }
        }
        return lines.Select((e, i) =>
        {
            var v = AuditView.Show(e, out var problem);
            if (problem) problems.Count++;
            var user = userOf[i] is not { } uid ? "" : users.TryGetValue(uid, out var ut) ? ut : AuditListTexts.UserGone;
            var appointment = AuditSearchRules.AppointmentsText(perLine[i], appointments, zone);
            return new AuditRow(LocalTime.Format(e.WhenUtc, zone, LocalTime.Seconds), v.Who, v.Action, v.Details, user, appointment);
        }).ToList();
    }

    private IQueryable<AuditEntry> Query(AppDbContext db, AuditFilter f)
    {
        var (fromUtc, toUtc) = AuditSearchRules.UtcRange(f, Zone);
        var q = db.AuditLog.AsNoTracking();
        if (fromUtc is { } a) q = q.Where(x => x.WhenUtc >= a);
        if (toUtc is { } b) q = q.Where(x => x.WhenUtc < b);
        if (f.KindFiltered)
        {
            var keys = f.Keys.ToList();
            if (f.Old)
            {
                // The lines from before the keys: an action that is none of the known keys.
                var all = AuditKeys.All.ToList();
                q = q.Where(x => keys.Contains(x.Action) || !all.Contains(x.Action));
            }
            else q = q.Where(x => keys.Contains(x.Action));
        }
        if (f.WhoFixed is { } w)
        {
            var stored = AuditSearchRules.StoredWho(w).ToList();
            q = q.Where(x => stored.Contains(x.Who));
        }
        return q.OrderByDescending(x => x.WhenUtc).ThenByDescending(x => x.Id);
    }

    /// <summary>Lines that could not be shown as text: one warning per request.</summary>
    private sealed class Problems
    {
        public int Count;
        public void Log(ILogger log)
        {
            if (Count > 0) log.LogWarning(AuditTexts.LogNotShown, Count);
        }
    }
}
