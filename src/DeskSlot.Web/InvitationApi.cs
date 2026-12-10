using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Reminders;

namespace DeskSlot.Web;

public record InvitationDto(string? Text);

/// <summary>Request of an invitation preview; null text: the saved one; null service: the example service.</summary>
public record InvitationPreviewRequest(string? Text, int? ServiceId);

/// <summary>
/// The block "Opnieuw uitnodigen" on the tab Agenda en e-mail: the text of the invitation and its preview.
/// Admins only (the /api/admin group); the request itself is on the tab Afspraken (DeskApi, desk and admins).
/// </summary>
public static class InvitationApi
{
    public const string Path = "/calendar/invitation";

    public static void Map(RouteGroupBuilder admin)
    {
        admin.MapGet(Path, async (InvitationSettings settings, InvitationService service) =>
        {
            var o = await settings.GetAsync();
            var notPossible = await service.NotPossibleAsync();
            return Results.Ok(new
            {
                text = o.Text,
                defaultTemplate = InvitationTexts.DefaultTemplate,
                note = notPossible is null ? null : InvitationTexts.Message(notPossible)
            });
        });

        admin.MapPut(Path, async (InvitationDto dto, ClaimsPrincipal user, InvitationSettings settings) =>
        {
            var (errors, changes) = await settings.SaveAsync(new InvitationOptions { Text = dto.Text ?? "" }, AuditWho.Of(user));
            return errors.Count > 0 ? Results.BadRequest(new { errors }) : Results.Ok(new { changes });
        });

        // The same building block as the real invitation, with test data, shown through the preview of the appointment text.
        admin.MapPost(Path + "/preview", async (InvitationPreviewRequest req, ClaimsPrincipal user, InvitationSettings settings, ReminderSettings reminders,
            IAppUrlProvider appUrls, IMailFrameProvider frames, ISchedulingOptionsProvider scheduling, TimeProvider time, AppointmentPreviews previews,
            IDbContextFactory<AppDbContext> factory) =>
        {
            var options = (await settings.GetAsync()).Copy();
            if (req.Text is not null) options.Text = req.Text;
            options = InvitationRules.Clean(options);
            var errors = InvitationRules.Validate(options);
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
            // A missed appointment: a working day a week ago would be just as good; the date is test data either way.
            var (subject, html) = InvitationMail.Build(AppointmentTexts.PreviewName, service, AppointmentPreview.Start(time.GetUtcNow().UtcDateTime, zoneId),
                zoneId, appUrl, options, (await reminders.GetAsync()).SubjectPrefix, await frames.GetAsync(),
                AppointmentTexts.PreviewGivenName);
            var id = previews.Add(UserSession.AdminKey(user), html);
            return Results.Ok(new
            {
                url = "/api/admin" + AppointmentApi.PreviewPath + "/" + id.ToString("D"),
                subject,
                note = appUrl.Length == 0 ? AppointmentTexts.NoAppUrl : null
            });
        }).Limit(RateLimits.InvitationPreview);
    }
}
