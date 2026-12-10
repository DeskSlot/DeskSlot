using System.Text;
using Microsoft.Net.Http.Headers;
using DeskSlot.Core;

namespace DeskSlot.Web;

/// <summary>
/// POST /api/csp-report: browsers send CSP violations here (the enforced policy). No login
/// needed. Only directive, blocked source and page name are kept (CspReportParser); each combination is logged at
/// most once per hour as a warning (CspReportLog). Answers: 204, 400 (no valid report), 413 (over 8 KB),
/// 415 (other content type), 429 (limit).
/// </summary>
public static class CspReportApi
{
    public const string Path = ContentSecurity.ReportPath;

    public static void Map(WebApplication app)
    {
        app.MapPost(Path, async (HttpContext c, CspReportLog log, TimeProvider time, ILoggerFactory loggers) =>
        {
            var mediaType = MediaTypeHeaderValue.TryParse(c.Request.ContentType, out var mt) ? mt.MediaType.Value : null;
            if (!CspReportParser.IsAccepted(mediaType))
                return Results.Json(new { error = "UnsupportedMediaType" }, statusCode: StatusCodes.Status415UnsupportedMediaType);
            var body = await ReadLimitedAsync(c.Request, CspReportParser.MaxBytes);
            if (body is null) return Results.Json(new { error = "TooLarge" }, statusCode: StatusCodes.Status413PayloadTooLarge);
            var violations = CspReportParser.Parse(body, mediaType!);
            if (violations is null) return Results.BadRequest(new { error = "BadRequest" });

            var logger = loggers.CreateLogger("DeskSlot.CspReports");
            var now = time.GetUtcNow().UtcDateTime;
            foreach (var v in violations)
            {
                switch (log.Record(v, now))
                {
                    case { Violation: { } x } item: logger.LogWarning(CspTexts.ViolationLog, x.Directive, x.Blocked, x.Page, item.Count); break;
                    case { } overflow: logger.LogWarning(CspTexts.OverflowLog, CspReportLog.MaxDistinct, overflow.Count); break;
                }
            }
            return Results.NoContent();
        }).Limit(RateLimits.CspReport);
    }

    /// <summary>The body as text, or null when it is larger than max bytes (also without Content-Length).</summary>
    private static async Task<string?> ReadLimitedAsync(HttpRequest request, int max)
    {
        if (request.ContentLength > max) return null;
        var buffer = new byte[max + 1];
        var total = 0;
        int read;
        while ((read = await request.Body.ReadAsync(buffer.AsMemory(total, buffer.Length - total))) > 0)
        {
            total += read;
            if (total > max) return null;
        }
        return Encoding.UTF8.GetString(buffer, 0, total);
    }
}
