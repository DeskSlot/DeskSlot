using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Reports;

namespace DeskSlot.Web;

/// <summary>
/// The page Auditlog: browsing all lines, newest first, with filters on period, kind, who
/// and a search text, and an export of exactly the same selection (CSV and Excel, like the bookings).
/// Admins only (group /api/admin). Both are POST, so a search text or a name never stands in an address,
/// and they pass the CSRF check. Replaces GET /api/admin/auditlog (the last 100 lines). Read only.
/// </summary>
public static class AuditLogApi
{
    /// <param name="All">No period. Without All and without dates: the last 30 days (the opening of the page).</param>
    /// <param name="Who">A code of AuditSearchRules.WhoFixed (system, commandline, sso, unknown), or empty.</param>
    public sealed record AuditLogRequest(bool All, string? From, string? To, List<string>? Kinds, string? Who, string? WhoText, string? Search,
        int Page = 1, string? Format = null);

    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The filter of the request; without All and without dates the default period up to today.</summary>
    private static (AuditFilter? Filter, string? Error) Parse(AuditLogRequest req, AuditLogStore store, TimeProvider time)
    {
        var (from, to) = (req.From, req.To);
        if (!req.All && string.IsNullOrWhiteSpace(from) && string.IsNullOrWhiteSpace(to))
        {
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), store.Zone).DateTime);
            (from, to) = (D(today.AddDays(-(AuditSearchRules.DefaultDays - 1))), D(today));
        }
        return AuditSearchRules.Parse(req.All, from, to, req.Kinds, req.Who, req.WhoText, req.Search);
    }

    public static void Map(RouteGroupBuilder admin)
    {
        admin.MapPost("/auditlog/search", async (AuditLogRequest req, AuditLogStore store, TimeProvider time, CancellationToken ct) =>
        {
            var (filter, error) = Parse(req, store, time);
            if (filter is null) return Results.BadRequest(new { error = "BadFilter", message = error });
            if (req.Page < 1) return Results.BadRequest(new { error = "BadPage", message = AuditListTexts.BadPage });
            var page = await store.PageAsync(filter, req.Page, ct);
            return Results.Ok(new
            {
                total = page.Total, page = page.Page, pageSize = AuditSearchRules.PageSize,
                pages = Math.Max(1, (page.Total + AuditSearchRules.PageSize - 1) / AuditSearchRules.PageSize),
                maxExportRows = AuditSearchRules.MaxExportRows,
                all = filter.All, from = filter.From is { } f ? D(f) : null, to = filter.To is { } t ? D(t) : null,
                columns = AuditTable.Columns,
                rows = page.Rows.Select(AuditTable.Values),
                groups = AuditSearchRules.Groups.Select(g => new { code = g.Code, label = g.Label, kinds = g.Kinds.Select(k => new { code = k.Code, label = k.Label }) }),
                who = AuditSearchRules.WhoFixed.Select(w => new { code = w.Code, label = w.Label })
            });
        });

        admin.MapPost("/auditlog/export", async (AuditLogRequest req, ClaimsPrincipal user, HttpContext c, AuditLogStore store, TimeProvider time,
            IDbContextFactory<AppDbContext> factory) =>
        {
            var (filter, error) = Parse(req, store, time);
            if (filter is null) return Results.BadRequest(new { error = "BadFilter", message = error });
            var format = string.IsNullOrEmpty(req.Format) ? "csv" : req.Format;
            if (!AuditSearchRules.Formats.Contains(format)) return Results.BadRequest(new { error = "BadFormat", message = AuditListTexts.BadFormat });
            var count = await store.CountAsync(filter, c.RequestAborted);
            if (count > AuditSearchRules.MaxExportRows)
                return Results.Json(new { error = "TooManyRows", message = string.Format(AuditListTexts.Culture, AuditListTexts.TooManyRows, count, AuditSearchRules.MaxExportRows) },
                    statusCode: StatusCodes.Status422UnprocessableEntity);

            // The audit line: who, the period, the names of the kinds, whether there was a filter on "wie" or a search
            // text, the format and the number of rows; never the search text or the name itself.
            await using (var db = await factory.CreateDbContextAsync())
            {
                Audit.Add(db, AuditWho.Of(user), AuditEvents.AuditLogExported(filter.From, filter.To, KindNames(req.Kinds),
                    filter.WhoFixed is not null || filter.WhoText is not null, filter.Search is not null, count, format));
                await db.SaveChangesAsync();
            }
            c.Response.Headers.CacheControl = "no-store";
            c.Response.Headers.Pragma = "no-cache";
            if (format == "xlsx")
            {
                // The same rows as the CSV through the same table; a workbook is made in memory (at most MaxExportRows).
                var rows = new List<IReadOnlyList<string>>();
                await foreach (var r in store.StreamAsync(filter, c.RequestAborted)) rows.Add(AuditTable.Values(r));
                var bytes = XlsxWriter.Write(AuditTable.Columns, AuditTable.Kinds, rows, AuditListTexts.SheetName);
                return Results.File(bytes, XlsxWriter.ContentType, AuditSearchRules.FileName(filter, "xlsx"));
            }
            return Results.Stream(async body =>
            {
                await using var w = new StreamWriter(body, new UTF8Encoding(false), bufferSize: 16 * 1024, leaveOpen: true) { NewLine = CsvWriter.NewLine };
                await CsvWriter.WriteAsync(w, AuditTable.Columns, Rows(store.StreamAsync(filter, c.RequestAborted)), c.RequestAborted);
            }, "text/csv; charset=utf-8", AuditSearchRules.FileName(filter));
        }).Limit(RateLimits.AuditLogExport);
    }

    /// <summary>The Dutch names of the chosen kinds, in the order of the list; null: all kinds.</summary>
    private static List<string>? KindNames(List<string>? codes)
    {
        if (codes is not { Count: > 0 }) return null;
        var set = codes.ToHashSet(StringComparer.Ordinal);
        return AuditSearchRules.Groups.SelectMany(g => g.Kinds).Where(k => set.Contains(k.Code)).Select(k => k.Label).ToList();
    }

    private static async IAsyncEnumerable<IReadOnlyList<string>> Rows(IAsyncEnumerable<AuditRow> rows)
    {
        await foreach (var r in rows) yield return AuditTable.Values(r);
    }
}
