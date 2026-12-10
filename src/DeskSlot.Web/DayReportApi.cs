using System.Globalization;
using System.Security.Claims;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Reminders;
using DeskSlot.Data.Reports;

namespace DeskSlot.Web;

public record DayReportDto(bool? Enabled, List<string>? Recipients, string? SendTime, string? For, string? Subject, string? Text);
public record DayReportPreviewRequest(string? Text, string? Subject, string? For = null, string? SendTime = null);
public record DayReportNowRequest(string? Date, string? Address);

/// <summary>
/// The day report by e-mail. The block Dagrapport on the tab Agenda en e-mail (admins
/// only: settings, status and preview) and "Nu mailen" on the tab Afspraken (desk staff and admins). Every changing
/// request has the CSRF header; the preview and Nu mailen have their own limits.
/// </summary>
public static class DayReportApi
{
    public const string Path = "/calendar/dayreport";

    public static void Map(RouteGroupBuilder admin, WebApplication app)
    {
        admin.MapGet(Path, async (DayReportSettings settings, DayReportService service, ISchedulingOptionsProvider scheduling) =>
        {
            var o = await settings.GetAsync();
            return Results.Ok(new
            {
                enabled = o.Enabled, recipients = o.Recipients, sendTime = o.SendTime, @for = o.For.ToString(), subject = o.Subject, text = o.Text,
                defaultTemplate = DayReportMailTexts.DefaultTemplate, defaultSubject = DayReportMailTexts.DefaultSubject,
                maxRecipients = DayReportMailRules.MaxRecipients,
                status = await Status(service, scheduling)
            });
        });

        admin.MapPut(Path, async (DayReportDto dto, ClaimsPrincipal user, DayReportSettings settings, DayReportService service, ISchedulingOptionsProvider scheduling) =>
        {
            var stored = await settings.GetAsync();
            var target = dto.For is null ? stored.For : Enum.TryParse<DayReportTarget>(dto.For, out var f) && Enum.IsDefined(f) ? f : (DayReportTarget)(-1);
            if (!Enum.IsDefined(target)) return Results.BadRequest(new { errors = new[] { DayReportMailTexts.BadTime } });
            var (errors, changes) = await settings.SaveAsync(new DayReportMailOptions
            {
                Enabled = dto.Enabled ?? stored.Enabled, Recipients = dto.Recipients ?? stored.Recipients, SendTime = dto.SendTime ?? stored.SendTime,
                For = target, Subject = dto.Subject ?? stored.Subject, Text = dto.Text ?? stored.Text
            }, AuditWho.Of(user));
            if (errors.Count > 0) return Results.BadRequest(new { errors });
            return Results.Ok(new { changes, status = await Status(service, scheduling) });
        });

        // The same building block as the real mail, for the day the next report is for (with the target and time of the
        // screen), with the real number of appointments of that day (the count of the real mail, without
        // cancelled ones), shown through the preview of the appointment text (its own page with a strict policy, only for the admin who asked).
        admin.MapPost(Path + "/preview", async (DayReportPreviewRequest req, ClaimsPrincipal user, DayReportSettings settings, CalendarSettings calendar, IAppUrlProvider appUrls,
            IMailFrameProvider frames, DayOverviewStore store, AppointmentPreviews previews, ISchedulingOptionsProvider scheduling, TimeProvider time) =>
        {
            var options = (await settings.GetAsync()).Copy();
            if (req.Text is not null) options.Text = req.Text;
            if (req.Subject is not null) options.Subject = req.Subject;
            if (req.For is not null && Enum.TryParse<DayReportTarget>(req.For, out var target) && Enum.IsDefined(target)) options.For = target;
            if (req.SendTime is not null) options.SendTime = req.SendTime;
            options = DayReportMailRules.Clean(options);
            var cal = await calendar.GetAsync();
            var appUrl = await appUrls.GetAppUrlAsync();
            // Only the subject and the text count for a preview; the recipients do not matter here.
            var check = options.Copy();
            check.Enabled = false;
            check.Recipients = new();
            var errors = DayReportMailRules.Validate(check, cal.AllowedDomains);
            if (errors.Count > 0) return Results.BadRequest(new { errors });
            var date = DayReportPreview.Date(options, scheduling.Current, TimeZoneHelper.Find(scheduling.Current.TimeZoneId), time.GetUtcNow().UtcDateTime,
                store.Today, store.NextWorkday);
            var (day, _) = await store.GetAsync(date, null);
            var (subject, html) = DayReportMail.Build(date, day.Lines.Count, null, options, appUrl, await frames.GetAsync());
            var id = previews.Add(UserSession.AdminKey(user), html);
            return Results.Ok(new
            {
                url = "/api/admin" + AppointmentApi.PreviewPath + "/" + id.ToString("D"),
                subject,
                attachment = DayReportRules.FileName(date),
                day = ReportTexts.LongDate(date),
                count = day.Lines.Count,
                // The fixed rule: on such a day the planned report does not go; the preview says so.
                dayNote = day.Closed ? DayReportMailTexts.PreviewClosed : day.Empty ? DayReportMailTexts.PreviewEmpty : null,
                note = appUrl.Length == 0 ? AppointmentTexts.NoAppUrl : null
            });
        }).Limit(RateLimits.DayReportPreview);

        // "Nu mailen": a deliberate action, for any date and one address within the allowed domains.
        app.MapGroup("/api/desk").RequireAuthorization(AuthPolicies.Desk)
            .MapPost("/day/mail", async (DayReportNowRequest req, ClaimsPrincipal user, DayReportService service, DayOverviewStore store, CancellationToken ct) =>
            {
                var date = string.IsNullOrWhiteSpace(req.Date) ? store.Today
                    : DateOnly.TryParseExact(req.Date.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year is >= 2000 and <= 2100 ? d : (DateOnly?)null;
                if (date is null) return Results.BadRequest(new { error = "BadDate", message = ReportTexts.BadDate });
                var r = await service.SendNowAsync(date.Value, req.Address ?? "", AuditWho.Of(user), ct);
                return r.Ok ? Results.Ok(new { message = r.Message }) : Results.Json(new { error = "DayReportMailFailed", message = r.Message }, statusCode: 422);
            }).Limit(RateLimits.DayReportMail);
    }

    private static async Task<object> Status(DayReportService service, ISchedulingOptionsProvider scheduling)
    {
        var s = await service.GetStatusAsync();
        var zone = TimeZoneHelper.Find(scheduling.Current.TimeZoneId);
        return new
        {
            lastDate = s.LastDate is { } d ? ReportTexts.LongDate(d) : null,
            lastState = s.LastState?.ToString(),
            lastSent = s.LastSentUtc is { } u ? ReportTexts.DateAndTime(u, zone) : null,
            lastReason = s.LastReason,
            lastRecipients = s.LastRecipients,
            next = s.NextUtc is { } n ? ReportTexts.DateAndTime(n, zone) : null,
            nextReport = s.NextReport is { } r ? ReportTexts.LongDate(r) : null,
            notPossible = s.NotPossible
        };
    }
}
