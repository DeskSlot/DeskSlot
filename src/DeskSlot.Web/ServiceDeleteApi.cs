using System.Globalization;
using System.Security.Claims;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Web;

public record ServiceDeleteRequest(string? Name);

/// <summary>
/// Deleting a service, admins only, both POST with the CSRF header and their own limit:
/// first what would disappear (numbers only, nothing changes), then the deletion with the typed name, which the server
/// checks again under the booking gate in one transaction. 404 for an unknown (or just deleted) service, 409 when it is
/// active or has future reservations (with the reason and the number), 400 when the typed name does not match.
/// </summary>
public static class ServiceDeleteApi
{
    public static void Map(RouteGroupBuilder admin)
    {
        admin.MapPost("/services/{id:int}/delete/check", async (int id, BookingService b) =>
        {
            var i = await b.PreviewServiceDeleteAsync(id);
            if (!i.Found) return NotFound();
            return Results.Ok(new
            {
                label = i.Label,
                allowed = i.Refusal is null,
                refusal = i.Refusal?.ToString(),
                message = i.Refusal is { } r ? ServiceDeletion.Message(r, i.Future) : null,
                future = i.Future,
                counts = Counts(i.Counts)
            });
        }).Limit(RateLimits.ServiceDeleteCheck);

        admin.MapPost("/services/{id:int}/delete", async (int id, ServiceDeleteRequest req, ClaimsPrincipal user, BookingService b) =>
        {
            var i = await b.DeleteServiceAsync(id, req.Name, AuditWho.Of(user));
            if (!i.Found) return NotFound();
            if (i.Refusal is { } r)
                return Results.Json(new { error = "ServiceDeleteRefused", refusal = r.ToString(), future = i.Future, message = ServiceDeletion.Message(r, i.Future) },
                    statusCode: StatusCodes.Status409Conflict);
            if (i.NameMismatch) return Results.BadRequest(new { error = "NameMismatch", message = ServiceTexts.DeleteNameMismatch });
            return Results.Ok(new { message = string.Format(CultureInfo.InvariantCulture, ServiceTexts.Deleted, i.Label), counts = Counts(i.Counts) });
        }).Limit(RateLimits.ServiceDelete);
    }

    private static IResult NotFound() => Results.NotFound(new { error = "NotFound", message = ServiceTexts.DeleteNotFound });

    private static object Counts(ServiceDeleteCounts c) => new
    {
        reservations = c.Reservations, cancelled = c.Cancelled, attended = c.Attended, noShow = c.NoShow, unregistered = c.Unregistered,
        pastBooked = c.PastBooked, calendarRows = c.CalendarRows, calendarPending = c.CalendarPending, reminders = c.Reminders,
        invitations = c.Invitations, holds = c.Holds, accessRules = c.AccessRules, personalExceptions = c.PersonalExceptions
    };
}
