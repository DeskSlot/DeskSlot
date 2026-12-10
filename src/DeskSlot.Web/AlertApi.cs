using System.Security.Claims;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Alerts;
using DeskSlot.Data.Topdesk;

namespace DeskSlot.Web;

public record AlertDto(bool? Enabled, List<string>? Recipients, List<int>? On);

/// <summary>
/// The tab Meldingen on the page Agenda en e-mail (admins only): the settings, the status (the last alert
/// and whether TOPdesk is down now; never addresses) and "Testmelding versturen" with its own limit.
/// </summary>
public static class AlertApi
{
    public const string Path = "/calendar/alerts";

    public static void Map(RouteGroupBuilder admin)
    {
        admin.MapGet(Path, async (AlertSettings settings, AlertService service, CalendarSettings calendar, TopdeskHealth health, ISchedulingOptionsProvider scheduling) =>
        {
            var o = await settings.GetAsync();
            return Results.Ok(new
            {
                enabled = o.Enabled, recipients = o.Recipients,
                kinds = AlertKinds.All.Select(k => new { id = k.Event.Id, label = k.Label, on = o.IsOn(k.Event.Id) }),
                maxRecipients = AlertRules.MaxRecipients,
                status = await Status(service, calendar, health, scheduling)
            });
        });

        admin.MapPut(Path, async (AlertDto dto, ClaimsPrincipal user, AlertSettings settings, AlertService service, CalendarSettings calendar, TopdeskHealth health,
            ISchedulingOptionsProvider scheduling) =>
        {
            var stored = await settings.GetAsync();
            // The kinds that are on come from the screen; a kind it does not know about stays as it was.
            var off = dto.On is null ? stored.Off : AlertKinds.All.Select(k => k.Event.Id).Where(id => !dto.On.Contains(id)).ToList();
            var (errors, changes) = await settings.SaveAsync(new AlertOptions
            {
                Enabled = dto.Enabled ?? stored.Enabled, Recipients = dto.Recipients ?? stored.Recipients, Off = off
            }, AuditWho.Of(user));
            if (errors.Count > 0) return Results.BadRequest(new { errors });
            return Results.Ok(new { changes, status = await Status(service, calendar, health, scheduling) });
        });

        admin.MapPost(Path + "/test", async (ClaimsPrincipal user, AlertService service, CalendarSettings calendar, TopdeskHealth health,
            ISchedulingOptionsProvider scheduling, CancellationToken ct) =>
        {
            var (ok, message) = await service.SendTestAsync(AuditWho.Of(user), ct);
            var status = await Status(service, calendar, health, scheduling);
            return ok ? Results.Ok(new { message, status }) : Results.Json(new { error = "AlertTestFailed", message, status }, statusCode: 422);
        }).Limit(RateLimits.AlertTest);
    }

    private static async Task<object> Status(AlertService service, CalendarSettings calendar, TopdeskHealth health, ISchedulingOptionsProvider scheduling)
    {
        var zone = LocalTime.Zone(scheduling);
        var last = service.Last;
        var topdesk = health.State();
        return new
        {
            last = last is null ? null : new
            {
                at = ReportTexts.DateAndTime(last.AtUtc, zone),
                kind = AlertKinds.Find(last.EventId)?.Label ?? last.EventId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                phase = last.Phase.ToString(), test = last.Test, ok = last.Ok, reason = last.Reason
            },
            waiting = service.Waiting,
            topdeskDown = topdesk.Down,
            topdeskSince = topdesk.Down && topdesk.SinceUtc is { } s ? ReportTexts.DateAndTime(s, zone) : null,
            notPossible = AlertRules.CanSend(await calendar.GetAsync()) ? null : AlertTexts.NotConfigured
        };
    }
}
