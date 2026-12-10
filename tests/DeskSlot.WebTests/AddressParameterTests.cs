using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace DeskSlot.WebTests;

/// <summary>
/// No personal data in the address of a request (the path and the query string end up in the log files
/// of IIS). Every parameter of every endpoint that comes from the address must be in the list below, with the reason
/// it may be there; a search on a name goes in the body. A new parameter fails this test until it is judged here.
/// </summary>
[Collection(WebCollection.Name)]
public class AddressParameterTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public AddressParameterTests(DevelopmentApp app) => _app = app;

    // "route pattern | parameter": why it may be in the address. Development includes /api/dev/login.
    private static readonly Dictionary<string, string> Known = new()
    {
        ["/api/availability|serviceId"] = "id of a service", ["/api/availability|year"] = "date", ["/api/availability|month"] = "date",
        ["/api/availability|replace"] = "id of an appointment",
        ["/api/slots|serviceId"] = "id of a service", ["/api/slots|date"] = "date", ["/api/slots|replace"] = "id of an appointment",
        ["/api/reservations/{id:guid}/cancel|id"] = "id of an appointment",
        // "1" for the link "Mijn apparaat staat er niet bij" (all tiles without the TOPdesk filter).
        ["/api/services|all"] = "a switch, no personal data",
        ["/api/desk/day|date"] = "date", ["/api/desk/day|services"] = "ids of services",
        ["/api/admin/calendar/retry/{id:guid}|id"] = "id of an appointment",
        ["/api/admin/calendar/reminders/retry/{id:guid}|id"] = "id of an appointment (its reminder)",
        ["/api/admin/calendar/preview/{id:guid}|id"] = "random id of a preview of the appointment text, no personal data",
        ["/api/admin/campaigns/{id:int}|id"] = "id of a campaign", ["/api/admin/campaigns/{id:int}/delete|id"] = "id of a campaign",
        ["/api/admin/campaigns/{id:int}/ended/check|id"] = "id of a campaign", ["/api/admin/campaigns/{id:int}/ended/delete|id"] = "id of a campaign",
        ["/api/admin/campaigns/{id:int}/preview|id"] = "id of a campaign",
        ["/api/admin/campaigns/{id:int}/start|id"] = "id of a campaign", ["/api/admin/campaigns/{id:int}/pause|id"] = "id of a campaign",
        ["/api/admin/campaigns/{id:int}/resume|id"] = "id of a campaign", ["/api/admin/campaigns/{id:int}/end|id"] = "id of a campaign",
        ["/api/admin/campaigns/{id:int}/sending|id"] = "id of a campaign", ["/api/admin/campaigns/{id:int}/texts|id"] = "id of a campaign",
        ["/api/admin/campaigns/{id:int}/mailpreview|id"] = "id of a campaign", ["/api/admin/campaigns/{id:int}/testmail|id"] = "id of a campaign",
        ["/api/admin/campaigns/{id:int}/participants|id"] = "id of a campaign", ["/api/admin/campaigns/{id:int}/participants/export|id"] = "id of a campaign",
        ["/api/admin/campaigns/{id:int}/newpeople|id"] = "id of a campaign", ["/api/admin/campaigns/{id:int}/newpeople/add|id"] = "id of a campaign",
        ["/api/admin/services/{id:int}|id"] = "id of a service", ["/api/admin/services/{id:int}/copy|id"] = "id of a service",
        ["/api/admin/services/{id:int}/personal|id"] = "id of a service",
        ["/api/admin/services/{id:int}/delete/check|id"] = "id of a service", ["/api/admin/services/{id:int}/delete|id"] = "id of a service",
        ["/api/admin/services/{id:int}/personal/{pid:int}|id"] = "id of a service", ["/api/admin/services/{id:int}/personal/{pid:int}|pid"] = "id of an exception",
        ["/api/admin/services/{id:int}/personal/{pid:int}/delete|id"] = "id of a service", ["/api/admin/services/{id:int}/personal/{pid:int}/delete|pid"] = "id of an exception",
        ["/api/admin/start-page/restore/{number:int}|number"] = "version number",
        // Recorded in the data inventory (logs): the internal user id is a pseudonymous key, never a name or address.
        ["/api/admin/users/{id}/role|id"] = "internal user id", ["/api/admin/users/{id}/block|id"] = "internal user id",
        ["/api/admin/users/{id}/unblock|id"] = "internal user id",
        // Recorded in the data inventory (logs): Development only, a test name of at most 20 characters.
        ["/api/dev/login|sam"] = "test user (Development)",
        ["/sso/login|returnUrl"] = "local address", ["/sso/refused|reden"] = "short code of the reason"
    };

    private static readonly string[] PersonalNames = { "q", "name", "email", "username", "organization", "organisation", "department", "user" };

    private static bool FromAddress(ParameterInfo p, RouteEndpoint e)
    {
        if (e.RoutePattern.Parameters.Any(r => string.Equals(r.Name, p.Name, StringComparison.OrdinalIgnoreCase))) return true;
        var t = Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType;
        // Query values bind to simple types; services, the body (records), HttpContext and the user do not.
        return t == typeof(string) || t.IsPrimitive || t == typeof(Guid) || t == typeof(DateOnly) || t == typeof(DateTime) || t.IsEnum;
    }

    [Fact]
    public void Every_parameter_in_an_address_is_known_and_none_is_a_name_or_a_search_text()
    {
        var endpoints = _app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/api/admin/users/search");
        var found = new List<string>();
        foreach (var e in endpoints)
        {
            var method = e.Metadata.GetMetadata<MethodInfo>();
            if (method is null) continue;
            foreach (var p in method.GetParameters().Where(p => p.ParameterType != typeof(HttpContext) && p.ParameterType != typeof(ClaimsPrincipal)
                         && p.ParameterType != typeof(CancellationToken) && FromAddress(p, e)))
                found.Add($"{e.RoutePattern.RawText}|{p.Name}");
        }
        var unknown = found.Distinct().Except(Known.Keys).ToList();
        Assert.True(unknown.Count == 0, "Parameter in het adres die niet is beoordeeld (AddressParameterTests.Known, en het gegevensoverzicht): " + string.Join(", ", unknown));
        Assert.DoesNotContain(found, f => PersonalNames.Contains(f.Split('|')[1], StringComparer.OrdinalIgnoreCase));
        // The list holds nothing that no longer exists.
        Assert.Empty(Known.Keys.Except(found));
    }
}
