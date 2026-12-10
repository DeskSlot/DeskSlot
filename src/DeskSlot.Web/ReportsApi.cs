using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Reports;

namespace DeskSlot.Web;

/// <summary>
/// The tab "Rapporten" (FO 8.3): four extra PDF reports for desk staff and admins (policy Desk), made
/// fresh from the database at every click, in memory, sent with Cache-Control: no-store and never kept. Every report is
/// a POST with the CSRF header, one shared limit per desk user or admin, an audit line without names of clients, and a
/// maximum number of rows. The logo of the organisation is on every page when there is one.
/// </summary>
public static class ReportsApi
{
    public sealed record WeekRequest(string? Date);
    public sealed record PeriodRequest(string? From, string? To);

    public static void Map(WebApplication app)
    {
        var desk = app.MapGroup("/api/desk").RequireAuthorization(AuthPolicies.Desk);

        // The defaults of the screen: this week, the progress from the first to the last appointment, the no-shows of the last 30 days.
        desk.MapGet("/reports", async (PeriodReportStore store) =>
        {
            var today = store.Today;
            var (first, last) = await store.RangeAsync();
            var from = first ?? today;
            var to = last is { } l && l > today ? l : today;
            return Results.Ok(new
            {
                today = D(today),
                week = D(PeriodReportRules.MondayOf(today)),
                weekLabel = PeriodReportTexts.WeekLabel(PeriodReportRules.MondayOf(today)),
                progressFrom = D(from < to ? from : to),
                progressTo = D(to),
                noShowFrom = D(today.AddDays(-PeriodReportRules.NoShowDefaultDays)),
                noShowTo = D(today),
                maxRows = PeriodReportRules.MaxRows,
                maxEntries = PeriodReportRules.MaxEntries
            });
        });

        desk.MapPost("/reports/week", async (WeekRequest req, ClaimsPrincipal user, HttpContext c, PeriodReportStore store, ReportStyle style, LogoSettings logo,
            IDbContextFactory<AppDbContext> factory) =>
        {
            var d = string.IsNullOrWhiteSpace(req.Date) ? store.Today : Parse(req.Date);
            if (d is null) return Results.BadRequest(new { error = "BadDate", message = ReportTexts.BadDate });
            var read = await store.WeekAsync(d.Value);
            if (read.Report is not { } r) return TooMany(PeriodReportTexts.TooManyEntries, read.Rows, PeriodReportRules.MaxEntries);
            var pdf = PeriodReportPdf.Week(r, store.NowLocal, style.Colors, await logo.GetAsync());
            return await Send(c, factory, user, pdf, AuditReports.Week, r.Monday, r.Friday, r.Days.Count,
                PeriodReportRules.FileName(PeriodReportTexts.KindWeek, r.Monday, r.Friday));
        }).Limit(RateLimits.Reports);

        desk.MapPost("/reports/progress", async (PeriodRequest req, ClaimsPrincipal user, HttpContext c, PeriodReportStore store, ReportStyle style, LogoSettings logo,
            IDbContextFactory<AppDbContext> factory) =>
        {
            if (Period(req) is not { } p) return BadPeriod(req);
            var read = await store.ProgressAsync(p.From, p.To);
            if (read.Report is not { } r) return TooMany(PeriodReportTexts.TooManyEntries, read.Rows, PeriodReportRules.MaxEntries);
            var pdf = PeriodReportPdf.Progress(r, store.NowLocal, style.Colors, await logo.GetAsync());
            return await Send(c, factory, user, pdf, AuditReports.Progress, p.From, p.To, read.Rows,
                PeriodReportRules.FileName(PeriodReportTexts.KindProgress, p.From, p.To));
        }).Limit(RateLimits.Reports);

        desk.MapPost("/reports/noshow", async (PeriodRequest req, ClaimsPrincipal user, HttpContext c, PeriodReportStore store, ReportStyle style, LogoSettings logo,
            IDbContextFactory<AppDbContext> factory) =>
        {
            if (Period(req) is not { } p) return BadPeriod(req);
            var read = await store.NoShowsAsync(p.From, p.To);
            if (read.Report is not { } r) return TooMany(PeriodReportTexts.TooManyRows, read.Rows, PeriodReportRules.MaxRows);
            var pdf = PeriodReportPdf.NoShows(r, store.NowLocal, style.Colors, await logo.GetAsync());
            return await Send(c, factory, user, pdf, AuditReports.NoShow, p.From, p.To, read.Rows,
                PeriodReportRules.FileName(PeriodReportTexts.KindNoShow, p.From, p.To));
        }).Limit(RateLimits.Reports);

        // No period: every Booked appointment that is still to come.
        desk.MapPost("/reports/conflicts", async (ClaimsPrincipal user, HttpContext c, PeriodReportStore store, ReportStyle style, LogoSettings logo,
            IDbContextFactory<AppDbContext> factory) =>
        {
            var read = await store.ConflictsAsync();
            if (read.Report is not { } r)
                return read.Entries ? TooMany(PeriodReportTexts.TooManyConflictEntries, read.Rows, PeriodReportRules.MaxEntries)
                    : TooMany(PeriodReportTexts.TooManyConflicts, read.Rows, PeriodReportRules.MaxRows);
            var pdf = PeriodReportPdf.Conflicts(r, store.NowLocal, style.Colors, await logo.GetAsync());
            var last = r.Lines.Count > 0 ? r.Lines[^1].Date : r.From;
            return await Send(c, factory, user, pdf, AuditReports.Conflicts, r.From, last, read.Rows,
                PeriodReportRules.FileName(PeriodReportTexts.KindConflicts, r.From));
        }).Limit(RateLimits.Reports);
    }

    /// <summary>FO 8.3: an audit line with who, which report, which period and the number of rows; never names of clients.</summary>
    private static async Task<IResult> Send(HttpContext c, IDbContextFactory<AppDbContext> factory, ClaimsPrincipal user, byte[] pdf,
        string name, DateOnly from, DateOnly to, int rows, string file)
    {
        await using (var db = await factory.CreateDbContextAsync())
        {
            Audit.Add(db, AuditWho.Of(user), AuditEvents.ReportPeriod(name, from, to, rows));
            await db.SaveChangesAsync();
        }
        c.Response.Headers.CacheControl = "no-store";
        c.Response.Headers.Pragma = "no-cache";
        return Results.File(pdf, "application/pdf", file);
    }

    /// <summary>A "tot en met" before the "van" gets its own sentence in plain language.</summary>
    private static IResult BadPeriod(PeriodRequest req) => Results.BadRequest(new
    {
        error = "BadPeriod",
        message = Parse(req.From) is { } f && Parse(req.To) is { } t && t < f ? PeriodReportTexts.PeriodReversed : PeriodReportTexts.BadPeriod
    });

    /// <summary>Only when the limit is really reached, with the real number and the real limit.</summary>
    private static IResult TooMany(string text, int actual, int max) =>
        Results.Json(new { error = "TooManyRows", message = PeriodReportTexts.Limit(text, actual, max) }, statusCode: StatusCodes.Status422UnprocessableEntity);

    private static (DateOnly From, DateOnly To)? Period(PeriodRequest req) =>
        Parse(req.From) is { } f && Parse(req.To) is { } t && PeriodReportRules.ValidPeriod(f, t) ? (f, t) : null;

    private static DateOnly? Parse(string? s) =>
        DateOnly.TryParseExact((s ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year is >= 2000 and <= 2100 ? d : null;

    private static string D(DateOnly d) => PeriodReportRules.D(d);
}

/// <summary>
/// The logo of the PDFs, block Logo on the tab Instellingen, admins only. The file comes as base64 in the
/// JSON body (with the CSRF header like every changing request); the type is checked on the content.
/// </summary>
public static class LogoApi
{
    public sealed record LogoUpload(string? Data);

    /// <summary>The body may hold the base64 of the largest file plus a little; ASP.NET refuses larger bodies itself.</summary>
    public const long MaxBody = (LogoRules.MaxBytes / 3 + 1) * 4 + 4096;

    public static void Map(WebApplication app)
    {
        var admin = app.MapGroup("/api/admin").RequireAuthorization(AuthPolicies.Admin);

        admin.MapGet("/logo", async (LogoSettings logo) => Results.Ok(Info(await logo.InfoAsync())));

        // The picture itself, only for the preview in the block (same origin, admins only, not cached).
        admin.MapGet("/logo/image", async (HttpContext c, LogoSettings logo) =>
        {
            if (await logo.GetOptionsAsync() is not { } o) return Results.NotFound();
            c.Response.Headers.CacheControl = "no-store";
            c.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(Convert.FromBase64String(o.Data), o.Type == LogoType.Png ? "image/png" : "image/jpeg");
        });

        admin.MapPost("/logo", async (HttpContext c, ClaimsPrincipal user, LogoSettings logo) =>
        {
            if (c.Request.ContentLength is > MaxBody)
                return Results.BadRequest(new { error = "TooLarge", message = string.Format(LogoTexts.Culture, LogoTexts.TooLarge, LogoRules.MaxBytes / 1024) });
            LogoUpload? body;
            try { body = await c.Request.ReadFromJsonAsync<LogoUpload>(); }
            catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException) { body = null; }
            byte[] data;
            try { data = Convert.FromBase64String(body?.Data ?? ""); }
            catch (FormatException) { return Results.BadRequest(new { error = "BadFile", message = LogoTexts.NotBase64 }); }
            if (await logo.SaveAsync(data, AuditWho.Of(user)) is { } error) return Results.BadRequest(new { error = "BadFile", message = error });
            return Results.Ok(Info(await logo.InfoAsync()));
        }).Limit(RateLimits.Logo);

        admin.MapPost("/logo/remove", async (ClaimsPrincipal user, LogoSettings logo) =>
        {
            await logo.RemoveAsync(AuditWho.Of(user));
            return Results.Ok(Info(null));
        }).Limit(RateLimits.Logo);
    }

    private static object Info(LogoInfo? i) => i is null
        ? new { present = false, type = (string?)null, size = 0, width = 0, height = 0, maxKb = LogoRules.MaxBytes / 1024 }
        : new { present = true, type = (string?)LogoTexts.TypeName(i.Type), size = i.Size, width = i.Width, height = i.Height, maxKb = LogoRules.MaxBytes / 1024 };
}
