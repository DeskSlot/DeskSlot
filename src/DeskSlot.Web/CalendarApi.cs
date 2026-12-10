using System.Globalization;
using System.Security.Claims;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Ews;

namespace DeskSlot.Web;

public record CalendarDto(bool Enabled, string? Kind, string? ServiceUrl, string? Mailbox, bool KerberosOnly,
    List<string>? AllowedDomains, string? Location, string? Category, bool ConfirmEnable, string? DevEmailDomain = null,
    string? AppointmentText = null);

/// <summary>
/// Tab "Agenda en e-mail": settings and the connection test. Admins only (the /api/admin group);
/// changing requests need the CSRF header like all others; the test has its own limit per admin. There is no
/// password field: the link always uses the credentials of the process. The web address of the app is
/// not part of these settings (it is on the page Instellingen): a field appUrl in a PUT is ignored, and the GET
/// only reports the current value for the sentence on the tab Verbinding.
/// </summary>
public static class CalendarApi
{
    public static void Map(RouteGroupBuilder admin)
    {
        admin.MapGet("/calendar", async (CalendarSettings s, IWebHostEnvironment env, EwsClient ews, IAppUrlProvider appUrl) =>
            Results.Ok(ToDto(await s.GetAsync(), await s.CountPendingFutureAsync(), env.IsDevelopment(), ews, await appUrl.GetAppUrlAsync())));

        admin.MapPut("/calendar", async (CalendarDto dto, ClaimsPrincipal user, CalendarSettings s, IWebHostEnvironment env, EwsClient ews, CalendarOutbox outbox, IAppUrlProvider appUrl) =>
        {
            if (!Enum.TryParse<CalendarKind>(dto.Kind ?? nameof(CalendarKind.ExchangeOnPremises), out var kind) || !Enum.IsDefined(kind))
                return Results.BadRequest(new { errors = new[] { CalendarSettingsTexts.KindUnknown } });
            var stored = await s.GetAsync();
            var input = new CalendarOptions
            {
                Enabled = dto.Enabled, Kind = kind, ServiceUrl = dto.ServiceUrl ?? "", Mailbox = dto.Mailbox ?? "",
                KerberosOnly = dto.KerberosOnly, AllowedDomains = dto.AllowedDomains ?? new List<string>(),
                Location = dto.Location ?? "", Category = dto.Category ?? "",
                // Only in Development; elsewhere the stored value stays as it is (and is ignored).
                DevEmailDomain = env.IsDevelopment() ? dto.DevEmailDomain ?? "" : stored.DevEmailDomain,
                // Not sent (an older screen or script): the stored value stays.
                AppointmentText = dto.AppointmentText ?? stored.AppointmentText
            };
            var r = await s.SaveAsync(input, AuditWho.Of(user), dto.ConfirmEnable);
            if (r.NeedsConfirmation) return Results.Json(new { error = "ConfirmEnable", pendingFuture = r.PendingFuture }, statusCode: 409);
            if (!r.Ok) return Results.BadRequest(new { errors = r.Errors });
            outbox.ResetPause();   // new settings: try again at once instead of waiting for the pause to end
            return Results.Ok(new
            {
                changes = r.Changes, switchedOff = r.SwitchedOff,
                settings = ToDto(await s.GetAsync(), await s.CountPendingFutureAsync(), env.IsDevelopment(), ews, await appUrl.GetAppUrlAsync())
            });
        });

        admin.MapPost("/calendar/test", async (ClaimsPrincipal user, CalendarSettings s, CalendarConnectionTest test, CancellationToken ct) =>
        {
            var result = await test.RunAsync(await s.GetAsync(), ct);
            await s.AuditTestAsync(AuditWho.Of(user), result.Audit);
            return Results.Ok(new
            {
                ok = result.Ok,
                steps = result.Steps.Select(x => new { name = x.Name, status = x.Status.ToString(), text = x.Text }),
                sendAsNote = result.SendAsNote
            });
        }).Limit(RateLimits.CalendarTest);

        admin.MapGet("/calendar/status", async (CalendarOutbox outbox, ISchedulingOptionsProvider scheduling) =>
        {
            var st = await outbox.GetStatusAsync();
            var zone = TimeZoneHelper.Find(scheduling.Current.TimeZoneId);
            string Local(DateTime utc) => LocalTime.Format(utc, zone);
            object Row(CalendarProblemRow x) => new { id = x.ReservationId, start = Local(x.StartUtc), service = x.Service, name = x.Name, reason = x.Reason };
            return Results.Ok(new
            {
                pausedUntil = st.PausedUntilUtc is { } p ? Local(p) : null,
                pauseReason = st.PauseReason,
                lastSuccess = st.LastSuccessUtc is { } l ? Local(l) : null,
                pending = st.Pending,
                failed = st.Failed.Select(Row),
                warnings = st.Warnings.Select(Row)
            });
        });

        admin.MapPost("/calendar/retry/{id:guid}", async (Guid id, ClaimsPrincipal user, CalendarOutbox outbox) =>
            await outbox.RetryAsync(id, AuditWho.Of(user)) ? Results.Ok() : Results.NotFound(new { error = "NotFailed" }))
            .Limit(RateLimits.CalendarRetry);
    }

    private static object ToDto(CalendarOptions o, int pendingFuture, bool development, EwsClient ews, string appUrl) => new
    {
        enabled = o.Enabled,
        kind = o.Kind.ToString(),
        kinds = new[] { new { id = nameof(CalendarKind.ExchangeOnPremises), name = CalendarSettingsTexts.KindLabel } },
        serviceUrl = o.ServiceUrl,
        urlExample = CalendarSettingsTexts.UrlExample,
        mailbox = o.Mailbox,
        kerberosOnly = o.KerberosOnly,
        allowedDomains = o.AllowedDomains,
        location = o.Location,
        category = o.Category,
        pendingFuture,
        maxDomains = CalendarOptionsRules.MaxDomains,
        development,
        devEmailDomain = development ? o.DevEmailDomain : null,
        // Development only: where the SOAP trace goes (outside the repository)
        traceFolder = development ? ews.Trace?.Folder : null,
        appointmentText = o.AppointmentText,
        defaultTemplate = AppointmentTexts.DefaultTemplate,
        placeholders = AppointmentHtml.Placeholders,
        // Read only, for the sentence on the tab Verbinding; changed on the page Instellingen.
        appUrl
    };
}
