using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Reports;

namespace DeskSlot.Web;

/// <summary>
/// The tab "Overzicht en export" (part): the bookings over any period with filters, and a CSV export
/// of exactly the same selection. Admins only (group /api/admin, policy Admin): a search over all days on name and
/// address is a wider view than the day overview of the desk. Both are POST, so a search text never stands in an
/// address, and they pass the CSRF check. Read only.
/// </summary>
public static class BookingsApi
{
    /// <param name="Format">"csv" (default) or "xlsx": the same table, another writer.</param>
    public sealed record BookingsRequest(bool All, string? From, string? To, List<int>? Services, List<string>? Statuses, string? Search, int Page = 1, string? Format = null);

    public static void Map(RouteGroupBuilder admin)
    {
        admin.MapPost("/bookings/search", async (BookingsRequest req, BookingsStore store) =>
        {
            var (filter, error) = BookingRules.Parse(req.All, req.From, req.To, req.Services, req.Statuses, req.Search);
            if (filter is null) return Results.BadRequest(new { error = "BadFilter", message = error });
            if (req.Page < 1) return Results.BadRequest(new { error = "BadPage", message = BookingListTexts.BadPage });
            var page = await store.PageAsync(filter, req.Page);
            return Results.Ok(new
            {
                total = page.Total, page = page.Page, pageSize = BookingRules.PageSize,
                pages = Math.Max(1, (page.Total + BookingRules.PageSize - 1) / BookingRules.PageSize),
                maxExportRows = BookingRules.MaxExportRows,
                columns = BookingTable.Columns,
                rows = page.Rows.Select(BookingTable.Values),
                services = (await store.ServicesAsync()).Select(s => new { id = s.Id, label = s.Label }),
                statuses = BookingRules.Statuses.Select(s => new { code = s.ToString(), label = ReportTexts.Status(s) })
            });
        });

        admin.MapPost("/bookings/export", async (BookingsRequest req, ClaimsPrincipal user, HttpContext c, BookingsStore store,
            IDbContextFactory<AppDbContext> factory) =>
        {
            var (filter, error) = BookingRules.Parse(req.All, req.From, req.To, req.Services, req.Statuses, req.Search);
            if (filter is null) return Results.BadRequest(new { error = "BadFilter", message = error });
            var format = string.IsNullOrEmpty(req.Format) ? "csv" : req.Format;
            if (!BookingRules.Formats.Contains(format)) return Results.BadRequest(new { error = "BadFormat", message = BookingListTexts.BadFormat });
            var count = await store.CountAsync(filter);
            if (count > BookingRules.MaxExportRows)
                return Results.Json(new { error = "TooManyRows", message = string.Format(BookingListTexts.Culture, BookingListTexts.TooManyRows, count, BookingRules.MaxExportRows) },
                    statusCode: StatusCodes.Status422UnprocessableEntity);

            // The audit line: who, the period, the names of services and statuses, whether there was a search text, and
            // the number of rows; never names, addresses or codes of clients, not even the search text.
            await using (var db = await factory.CreateDbContextAsync())
            {
                Audit.Add(db, AuditWho.Of(user), await AuditEventAsync(db, filter, count, format));
                await db.SaveChangesAsync();
            }
            c.Response.Headers.CacheControl = "no-store";
            c.Response.Headers.Pragma = "no-cache";
            if (format == "xlsx")
            {
                // The same rows as the CSV, through the same table (BookingTable); a workbook is a zip, so it is made in
                // memory (at most MaxExportRows rows) and then sent; never kept on the server.
                var rows = new List<IReadOnlyList<string>>();
                await foreach (var r in store.StreamAsync(filter, c.RequestAborted)) rows.Add(BookingTable.Values(r));
                var bytes = XlsxWriter.Write(BookingTable.Columns, BookingTable.Kinds, rows, BookingListTexts.SheetName);
                return Results.File(bytes, XlsxWriter.ContentType, BookingRules.FileName(filter, "xlsx"));
            }
            return Results.Stream(async body =>
            {
                await using var w = new StreamWriter(body, new UTF8Encoding(false), bufferSize: 16 * 1024, leaveOpen: true) { NewLine = CsvWriter.NewLine };
                await CsvWriter.WriteAsync(w, BookingTable.Columns, Rows(store.StreamAsync(filter, c.RequestAborted)), c.RequestAborted);
            }, "text/csv; charset=utf-8", BookingRules.FileName(filter));
        }).Limit(RateLimits.BookingsExport);
    }

    private static async IAsyncEnumerable<IReadOnlyList<string>> Rows(IAsyncEnumerable<BookingRow> rows)
    {
        await foreach (var r in rows) yield return BookingTable.Values(r);
    }

    // The export as data (period, the names of the services, the statuses, whether there was a search text), never the text itself.
    private static async Task<AuditEvent> AuditEventAsync(AppDbContext db, BookingFilter f, int count, string format)
    {
        var ids = f.Services.ToList();
        var services = f.Services.Count == 0 ? null
            : (await db.Services.AsNoTracking().Where(s => ids.Contains(s.Id)).OrderBy(s => s.Id).ToListAsync()).Select(s => ServiceNaming.Label(s.Name, s.Subtitle)).ToList();
        var statuses = f.Statuses.Count == 0 ? null : BookingRules.Statuses.Where(f.Statuses.Contains).ToList();
        return AuditEvents.BookingsExported(f.All ? null : f.From, f.All ? null : f.To, services, statuses, f.HasSearch, count, format);
    }
}
