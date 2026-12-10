using System.Globalization;
using System.Security.Claims;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Web;

/// <summary>Dates as "yyyy-MM-dd", or empty/null for "no date".</summary>
public record AnnouncementDto(bool Enabled, string? Level, string? Text, string? From, string? Until);

/// <summary>
/// The announcement banner. The reading is public (also the choice screen and the refusal pages show the banner, so an outage of signing in can be announced): no
/// session, outside the /api group with its own limit per address, and it gives only level and text, and only while
/// the banner is active today (the server's day in the time zone of the app); otherwise 204. Never cached. The
/// setting itself is in /api/admin (policy Admin, CSRF header on the PUT like every changing request).
/// </summary>
public static class AnnouncementApi
{
    public const string PublicPath = "/api/announcement";

    public static void MapPublic(WebApplication app)
    {
        app.MapGet(PublicPath, async (HttpContext c, AnnouncementSettings s, ISchedulingOptionsProvider scheduling, TimeProvider time) =>
        {
            c.Response.Headers.CacheControl = "no-store";
            var a = await s.GetActiveAsync(AnnouncementRules.Today(time.GetUtcNow(), LocalTime.Zone(scheduling)));
            return a is null ? Results.NoContent() : Results.Ok(new { level = a.Level, text = a.Text });
        }).Limit(RateLimits.Announcement);
    }

    public static void MapAdmin(RouteGroupBuilder admin)
    {
        admin.MapGet("/announcement", async (AnnouncementSettings s, ISchedulingOptionsProvider scheduling, TimeProvider time) =>
            Results.Ok(ToDto(await s.GetAsync(), AnnouncementRules.Today(time.GetUtcNow(), LocalTime.Zone(scheduling)))));

        admin.MapPut("/announcement", async (AnnouncementDto dto, ClaimsPrincipal user, AnnouncementSettings s, ISchedulingOptionsProvider scheduling, TimeProvider time) =>
        {
            var errors = new List<string>();
            var from = ParseDay(dto.From, errors);
            var until = ParseDay(dto.Until, errors);
            if (errors.Count > 0) return Results.BadRequest(new { errors = errors.Distinct().ToList() });
            var result = await s.SaveAsync(new AnnouncementOptions
            {
                Enabled = dto.Enabled, Level = dto.Level ?? "", Text = dto.Text ?? "", From = from, Until = until
            }, AuditWho.Of(user));
            if (!result.Ok) return Results.BadRequest(new { errors = result.Errors });
            var today = AnnouncementRules.Today(time.GetUtcNow(), LocalTime.Zone(scheduling));
            return Results.Ok(new { changes = result.Changes, announcement = ToDto(await s.GetAsync(), today) });
        });
    }

    private static object ToDto(AnnouncementOptions o, DateOnly today) => new
    {
        enabled = o.Enabled,
        level = o.Level,
        text = o.Text,
        from = Day(o.From),
        until = Day(o.Until),
        activeNow = AnnouncementRules.IsActive(o, today),
        today = Day(today),
        maxLength = AnnouncementRules.MaxLength,
        levels = AnnouncementRules.Levels
    };

    private static string? Day(DateOnly? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly? ParseDay(string? s, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (DateOnly.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        errors.Add(AnnouncementTexts.InvalidDate);
        return null;
    }
}
