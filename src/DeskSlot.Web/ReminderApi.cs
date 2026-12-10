using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Reminders;

namespace DeskSlot.Web;

public record ReminderDto(bool Enabled, string? Time, int PerMinute, string? SubjectPrefix, string? Text);

/// <summary>Request of a reminder preview; null fields: the saved value (text, web address) or the example service.</summary>
public record ReminderPreviewRequest(string? Text, string? SubjectPrefix, int? ServiceId);

public record ReminderTestRequest(int ServiceId, string? Address);

/// <summary>
/// The block "Herinneringen" on the tab Agenda en e-mail: settings, status, preview,
/// test mail and "Opnieuw proberen". Admins only (the /api/admin group); changing requests need the CSRF header like
/// all others. No names or addresses in the answers of the status; the test mail is not in the audit log with its address.
/// </summary>
public static class ReminderApi
{
    public const string Path = "/calendar/reminders";

    public static void Map(RouteGroupBuilder admin)
    {
        admin.MapGet(Path, async (ReminderSettings settings, ReminderService service, ISchedulingOptionsProvider scheduling, IDbContextFactory<AppDbContext> factory) =>
        {
            var o = await settings.GetAsync();
            await using var db = await factory.CreateDbContextAsync();
            var services = await db.Services.AsNoTracking().Where(s => s.Active).OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
                .Select(s => new { s.Id, s.Name, s.Subtitle, s.ReminderDays }).ToListAsync();
            return Results.Ok(new
            {
                enabled = o.Enabled, time = o.Time, perMinute = o.PerMinute, subjectPrefix = o.SubjectPrefix, text = o.Text,
                defaultTemplate = ReminderTexts.DefaultTemplate,
                defaultPrefix = ReminderRules.DefaultPrefix,
                minPerMinute = ReminderRules.MinPerMinute, maxPerMinute = ReminderRules.MaxPerMinute, maxPrefix = ReminderRules.MaxPrefixLength,
                services = services.Select(s => new { id = s.Id, name = ServiceNaming.Label(s.Name, s.Subtitle), reminderDays = s.ReminderDays }),
                status = await Status(service, scheduling)
            });
        });

        admin.MapPut(Path, async (ReminderDto dto, ClaimsPrincipal user, ReminderSettings settings, ReminderService service, ISchedulingOptionsProvider scheduling) =>
        {
            var stored = await settings.GetAsync();
            var r = await settings.SaveAsync(new ReminderOptions
            {
                Enabled = dto.Enabled, Time = dto.Time ?? "", PerMinute = dto.PerMinute,
                SubjectPrefix = dto.SubjectPrefix ?? stored.SubjectPrefix, Text = dto.Text ?? stored.Text
            }, AuditWho.Of(user));
            if (!r.Ok) return Results.BadRequest(new { errors = r.Errors });
            return Results.Ok(new { changes = r.Changes, status = await Status(service, scheduling) });
        });

        // The same building block as the real reminder, with test data; shown through the preview of the appointment text (same
        // page with its own strict policy, same store, only for the admin who asked).
        admin.MapPost(Path + "/preview", async (ReminderPreviewRequest req, ClaimsPrincipal user, ReminderSettings settings, IAppUrlProvider appUrls,
            IMailFrameProvider frames, ISchedulingOptionsProvider scheduling, TimeProvider time, AppointmentPreviews previews, IDbContextFactory<AppDbContext> factory) =>
        {
            var options = (await settings.GetAsync()).Copy();
            if (req.Text is not null) options.Text = RichText.Clean(req.Text);
            if (req.SubjectPrefix is not null) options.SubjectPrefix = req.SubjectPrefix;
            var errors = ReminderRules.Validate(ReminderRules.Clean(options));
            if (errors.Count > 0) return Results.BadRequest(new { errors });
            Service? service = null;
            if (req.ServiceId is int sid)
            {
                await using var db = await factory.CreateDbContextAsync();
                service = await db.Services.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sid);
            }
            service ??= new Service { Name = AppointmentTexts.PreviewService, Instructions = AppointmentTexts.PreviewInstructions };
            var appUrl = await appUrls.GetAppUrlAsync();
            var zoneId = scheduling.Current.TimeZoneId;
            var (subject, html) = ReminderMail.Build(AppointmentTexts.PreviewName, service, AppointmentPreview.Start(time.GetUtcNow().UtcDateTime, zoneId),
                zoneId, appUrl, ReminderRules.Clean(options), await frames.GetAsync(), AppointmentTexts.PreviewGivenName, BookedAssetTexts.Preview);
            var id = previews.Add(UserSession.AdminKey(user), html);
            return Results.Ok(new
            {
                url = "/api/admin" + AppointmentApi.PreviewPath + "/" + id.ToString("D"),
                subject,
                note = appUrl.Length == 0 ? AppointmentTexts.NoAppUrl : null
            });
        }).Limit(RateLimits.ReminderPreview);

        admin.MapPost(Path + "/test", async (ReminderTestRequest req, ClaimsPrincipal user, ReminderService service, CancellationToken ct) =>
        {
            var r = await service.SendTestAsync(req.ServiceId, req.Address ?? "", AuditWho.Of(user), ct);
            return r.Ok ? Results.Ok(new { message = r.Message }) : Results.Json(new { error = "TestMailFailed", message = r.Message }, statusCode: 422);
        }).Limit(RateLimits.ReminderTest);

        admin.MapPost(Path + "/retry/{id:guid}", async (Guid id, ClaimsPrincipal user, ReminderService service) =>
            await service.RetryAsync(id, AuditWho.Of(user)) ? Results.Ok() : Results.NotFound(new { error = "NotFailed" }))
            .Limit(RateLimits.ReminderRetry);
    }

    private static async Task<object> Status(ReminderService service, ISchedulingOptionsProvider scheduling)
    {
        var s = await service.GetStatusAsync();
        var zone = TimeZoneHelper.Find(scheduling.Current.TimeZoneId);
        string? Local(DateTime? utc) => utc is { } u ? LocalTime.Format(u, zone) : null;
        return new
        {
            sentToday = s.SentToday,
            waiting = s.Waiting,
            failed = s.Failed.Select(x => new { id = x.ReservationId, start = LocalTime.Format(x.StartUtc, zone), service = x.Service, reason = x.Reason }),
            blocked = s.BlockedReason,
            blockedUntil = Local(s.BlockedUntilUtc),
            lastRun = Local(s.LastRunUtc),
            nextPlanned = Local(s.NextPlannedUtc)
        };
    }
}
