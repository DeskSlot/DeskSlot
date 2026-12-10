using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Reminders;

namespace DeskSlot.Web;

public record CancellationDto(bool? Enabled, string? Text);

/// <summary>Request of a preview; null text: the saved one; null service: the example service.</summary>
public record CancellationPreviewRequest(string? Text, int? ServiceId);

/// <summary>
/// The tab "Annuleren door de balie" on the page Agenda en e-mail: the switch and the text of the mail to
/// the colleague, and its preview. Admins only (the /api/admin group); cancelling itself is on the page Afspraken
/// (DeskApi, desk and admins).
/// </summary>
public static class CancellationApi
{
    public const string Path = "/calendar/cancellation";

    public static void Map(RouteGroupBuilder admin)
    {
        admin.MapGet(Path, async (CancellationSettings settings, CancellationService service) =>
        {
            var o = await settings.GetAsync();
            var noMail = await service.NoMailAsync();
            return Results.Ok(new
            {
                enabled = o.Enabled,
                text = o.Text,
                defaultTemplate = CancellationTexts.DefaultTemplate,
                maxReason = CancellationRules.MaxReason,
                note = noMail == "MailNotConfigured" ? CancellationTexts.SkippedNotConfigured : null
            });
        });

        admin.MapPut(Path, async (CancellationDto dto, ClaimsPrincipal user, CancellationSettings settings) =>
        {
            var (errors, changes) = await settings.SaveAsync(new CancellationOptions { Enabled = dto.Enabled ?? true, Text = dto.Text ?? "" }, AuditWho.Of(user));
            return errors.Count > 0 ? Results.BadRequest(new { errors }) : Results.Ok(new { changes });
        });

        // The same building block as the real mail, with test data, shown through the preview of the appointment text.
        admin.MapPost(Path + "/preview", async (CancellationPreviewRequest req, ClaimsPrincipal user, CancellationSettings settings, ReminderSettings reminders,
            IAppUrlProvider appUrls, IMailFrameProvider frames, ISchedulingOptionsProvider scheduling, TimeProvider time, AppointmentPreviews previews,
            IDbContextFactory<AppDbContext> factory) =>
        {
            var options = (await settings.GetAsync()).Copy();
            if (req.Text is not null) options.Text = req.Text;
            options = CancellationRules.Clean(options);
            var errors = CancellationRules.Validate(options);
            if (errors.Count > 0) return Results.BadRequest(new { errors });
            Service? service = null;
            if (req.ServiceId is int sid)
            {
                await using var db = await factory.CreateDbContextAsync();
                service = await db.Services.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sid);
            }
            service ??= new Service { Name = AppointmentTexts.PreviewService };
            var appUrl = await appUrls.GetAppUrlAsync();
            var zoneId = scheduling.Current.TimeZoneId;
            var (subject, html) = CancellationMail.Build(AppointmentTexts.PreviewName, service, AppointmentPreview.Start(time.GetUtcNow().UtcDateTime, zoneId),
                zoneId, CancellationTexts.PreviewReason, appUrl, options, (await reminders.GetAsync()).SubjectPrefix, await frames.GetAsync(),
                AppointmentTexts.PreviewGivenName);
            var id = previews.Add(UserSession.AdminKey(user), html);
            return Results.Ok(new
            {
                url = "/api/admin" + AppointmentApi.PreviewPath + "/" + id.ToString("D"),
                subject,
                note = appUrl.Length == 0 ? AppointmentTexts.NoAppUrl : null
            });
        }).Limit(RateLimits.CancellationPreview);
    }
}
