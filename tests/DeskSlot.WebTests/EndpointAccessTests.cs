using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>
/// Every endpoint of the app with an explicit choice of who may use it (point "rollen per eindpunt").
/// The list of endpoints comes from the routing of the app itself; a new endpoint that is not in the table below makes
/// the test fail, so its access is always a deliberate choice. The test then checks the choice against the code
/// (authorization metadata) and against the behaviour (without a session), and that every changing request needs the
/// CSRF header.
/// </summary>
[Collection(WebCollection.Name)]
public class EndpointAccessTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public EndpointAccessTests(DevelopmentApp app) => _app = app;

    /// <summary>
    /// Public: no session needed (sign-in, sign-out, health, CSP reports, the organisation name). User: a user of the
    /// booking screens (SSO session or test user), checked in the endpoint itself, 401 without. Session: any admin or
    /// desk session (policy-less RequireAuthorization). Desk: desk staff or admin. Admin: admins only.
    /// DevOnly marks an endpoint that exists only in Development.
    /// </summary>
    public enum Audience { Public, User, Session, Desk, Admin }

    internal static readonly Dictionary<string, (Audience Audience, bool DevOnly)> Table = new()
    {
        // Public: sign-in and sign-out, health, CSP reports, the name of the organisation (also on the login page).
        ["GET /health"] = (Audience.Public, false),
        ["GET /sso/login"] = (Audience.Public, false),
        ["GET /sso/refused"] = (Audience.Public, false),
        ["GET /api/organization"] = (Audience.Public, false),
        ["GET /api/sign-in-options"] = (Audience.Public, false),
        ["GET /api/announcement"] = (Audience.Public, false),
        ["GET /favicon.svg"] = (Audience.Public, false),
        ["POST /api/auth/login"] = (Audience.Public, false),
        ["POST /api/auth/logout"] = (Audience.Public, false),
        ["POST /api/sso/logout"] = (Audience.Public, false),
        ["POST /api/csp-report"] = (Audience.Public, false),
        // Development only: the test user and the claims page (that one reads its own cookie sp_sso).
        ["GET /api/dev/login"] = (Audience.Public, true),
        ["GET /dev/claims"] = (Audience.Public, true),
        // The booking screens: the endpoint itself asks IUserProvider and answers 401 without a user.
        ["GET /api/me"] = (Audience.User, false),
        ["GET /api/services"] = (Audience.User, false),
        ["GET /api/start-page"] = (Audience.User, false),
        ["GET /api/availability"] = (Audience.User, false),
        ["GET /api/slots"] = (Audience.User, false),
        ["GET /api/my-reservations"] = (Audience.User, false),
        ["POST /api/hold"] = (Audience.User, false),
        ["POST /api/book"] = (Audience.User, false),
        ["POST /api/reservations/{id:guid}/cancel"] = (Audience.User, false),
        // Any admin or desk session: who am I, and changing the own password.
        ["GET /api/auth/me"] = (Audience.Session, false),
        ["POST /api/auth/password"] = (Audience.Session, false),
        // The tab Afspraken: desk staff and admins.
        ["GET /api/desk/day"] = (Audience.Desk, false),
        ["POST /api/desk/day/pdf"] = (Audience.Desk, false),
        ["POST /api/desk/attendance"] = (Audience.Desk, false),
        ["POST /api/desk/attendance/all"] = (Audience.Desk, false),
        ["POST /api/desk/invite"] = (Audience.Desk, false),
        ["POST /api/desk/cancel"] = (Audience.Desk, false),
        ["POST /api/desk/cancel/all"] = (Audience.Desk, false),
        ["POST /api/desk/cancel/retry"] = (Audience.Desk, false),
        ["POST /api/desk/day/mail"] = (Audience.Desk, false),
        ["GET /api/desk/reports"] = (Audience.Desk, false),
        ["POST /api/desk/reports/week"] = (Audience.Desk, false),
        ["POST /api/desk/reports/progress"] = (Audience.Desk, false),
        ["POST /api/desk/reports/noshow"] = (Audience.Desk, false),
        ["POST /api/desk/reports/conflicts"] = (Audience.Desk, false),
        // Everything under /api/admin: admins only.
        ["GET /api/admin/access"] = (Audience.Admin, false),
        ["GET /api/admin/announcement"] = (Audience.Admin, false),
        ["PUT /api/admin/announcement"] = (Audience.Admin, false),
        ["GET /api/admin/access/values"] = (Audience.Admin, false),
        ["GET /api/admin/backup"] = (Audience.Admin, false),
        ["GET /api/admin/calendar"] = (Audience.Admin, false),
        ["GET /api/admin/calendar/preview/{id:guid}"] = (Audience.Admin, false),
        ["GET /api/admin/calendar/reminders"] = (Audience.Admin, false),
        ["GET /api/admin/calendar/invitation"] = (Audience.Admin, false),
        ["GET /api/admin/calendar/cancellation"] = (Audience.Admin, false),
        ["GET /api/admin/calendar/dayreport"] = (Audience.Admin, false),
        ["GET /api/admin/calendar/alerts"] = (Audience.Admin, false),
        ["GET /api/admin/logo"] = (Audience.Admin, false),
        ["GET /api/admin/logo/image"] = (Audience.Admin, false),
        ["GET /api/admin/calendar/status"] = (Audience.Admin, false),
        ["GET /api/admin/overbooked"] = (Audience.Admin, false),
        ["GET /api/admin/privacy"] = (Audience.Admin, false),
        ["GET /api/admin/retention"] = (Audience.Admin, false),
        ["GET /api/admin/retention/preview"] = (Audience.Admin, false),
        ["GET /api/admin/rules"] = (Audience.Admin, false),
        ["GET /api/admin/services"] = (Audience.Admin, false),
        ["GET /api/admin/services/{id:int}/copy"] = (Audience.Admin, false),
        ["GET /api/admin/services/{id:int}/personal"] = (Audience.Admin, false),
        ["GET /api/admin/settings"] = (Audience.Admin, false),
        ["GET /api/admin/sso"] = (Audience.Admin, false),
        ["GET /api/admin/topdesk"] = (Audience.Admin, false),
        ["GET /api/admin/topdesk/templates"] = (Audience.Admin, false),
        ["GET /api/admin/campaigns"] = (Audience.Admin, false),
        ["GET /api/admin/campaigns/{id:int}"] = (Audience.Admin, false),
        ["GET /api/admin/campaigns/{id:int}/preview"] = (Audience.Admin, false),
        ["GET /api/admin/campaigns/{id:int}/sending"] = (Audience.Admin, false),
        ["GET /api/admin/start-page"] = (Audience.Admin, false),
        ["POST /api/admin/access/check"] = (Audience.Admin, false),
        ["POST /api/admin/access/people/search"] = (Audience.Admin, false),
        ["POST /api/admin/backup/run"] = (Audience.Admin, false),
        ["POST /api/admin/auditlog/export"] = (Audience.Admin, false),
        ["POST /api/admin/auditlog/search"] = (Audience.Admin, false),
        ["POST /api/admin/bookings/export"] = (Audience.Admin, false),
        ["POST /api/admin/bookings/search"] = (Audience.Admin, false),
        ["POST /api/admin/calendar/preview"] = (Audience.Admin, false),
        ["POST /api/admin/calendar/reminders/preview"] = (Audience.Admin, false),
        ["POST /api/admin/calendar/invitation/preview"] = (Audience.Admin, false),
        ["POST /api/admin/calendar/cancellation/preview"] = (Audience.Admin, false),
        ["POST /api/admin/calendar/dayreport/preview"] = (Audience.Admin, false),
        ["POST /api/admin/calendar/alerts/test"] = (Audience.Admin, false),
        ["POST /api/admin/logo"] = (Audience.Admin, false),
        ["POST /api/admin/logo/remove"] = (Audience.Admin, false),
        ["POST /api/admin/services/{id:int}/delete/check"] = (Audience.Admin, false),
        ["POST /api/admin/services/{id:int}/delete"] = (Audience.Admin, false),
        ["POST /api/admin/calendar/reminders/retry/{id:guid}"] = (Audience.Admin, false),
        ["POST /api/admin/calendar/reminders/test"] = (Audience.Admin, false),
        ["POST /api/admin/calendar/retry/{id:guid}"] = (Audience.Admin, false),
        ["POST /api/admin/calendar/test"] = (Audience.Admin, false),
        ["POST /api/admin/retention/run"] = (Audience.Admin, false),
        ["POST /api/admin/rules/check"] = (Audience.Admin, false),
        ["POST /api/admin/services"] = (Audience.Admin, false),
        ["POST /api/admin/services/{id:int}/personal"] = (Audience.Admin, false),
        ["POST /api/admin/services/{id:int}/personal/{pid:int}/delete"] = (Audience.Admin, false),
        ["POST /api/admin/services/order"] = (Audience.Admin, false),
        ["POST /api/admin/sso/secret/clear"] = (Audience.Admin, false),
        ["POST /api/admin/sso/test"] = (Audience.Admin, false),
        ["POST /api/admin/topdesk/password/clear"] = (Audience.Admin, false),
        ["POST /api/admin/topdesk/test"] = (Audience.Admin, false),
        ["POST /api/admin/topdesk/usertest"] = (Audience.Admin, false),
        ["POST /api/admin/campaigns"] = (Audience.Admin, false),
        ["POST /api/admin/campaigns/{id:int}/delete"] = (Audience.Admin, false),
        ["POST /api/admin/campaigns/{id:int}/ended/check"] = (Audience.Admin, false),
        ["POST /api/admin/campaigns/{id:int}/ended/delete"] = (Audience.Admin, false),
        ["POST /api/admin/campaigns/{id:int}/preview"] = (Audience.Admin, false),
        ["POST /api/admin/campaigns/{id:int}/start"] = (Audience.Admin, false),
        ["POST /api/admin/campaigns/{id:int}/pause"] = (Audience.Admin, false),
        ["POST /api/admin/campaigns/{id:int}/resume"] = (Audience.Admin, false),
        ["POST /api/admin/campaigns/{id:int}/end"] = (Audience.Admin, false),
        ["POST /api/admin/campaigns/{id:int}/mailpreview"] = (Audience.Admin, false),
        ["POST /api/admin/campaigns/{id:int}/testmail"] = (Audience.Admin, false),
        ["POST /api/admin/campaigns/{id:int}/participants"] = (Audience.Admin, false),
        ["POST /api/admin/campaigns/{id:int}/participants/export"] = (Audience.Admin, false),
        ["POST /api/admin/campaigns/{id:int}/newpeople"] = (Audience.Admin, false),
        ["POST /api/admin/campaigns/{id:int}/newpeople/add"] = (Audience.Admin, false),
        ["POST /api/admin/start-page/default"] = (Audience.Admin, false),
        ["POST /api/admin/start-page/preview"] = (Audience.Admin, false),
        ["POST /api/admin/start-page/restore/{number:int}"] = (Audience.Admin, false),
        ["POST /api/admin/users/{id}/block"] = (Audience.Admin, false),
        ["POST /api/admin/users/{id}/unblock"] = (Audience.Admin, false),
        ["POST /api/admin/users/search"] = (Audience.Admin, false),
        ["PUT /api/admin/access"] = (Audience.Admin, false),
        ["PUT /api/admin/access/separator"] = (Audience.Admin, false),
        ["PUT /api/admin/backup"] = (Audience.Admin, false),
        ["PUT /api/admin/calendar"] = (Audience.Admin, false),
        ["PUT /api/admin/calendar/reminders"] = (Audience.Admin, false),
        ["PUT /api/admin/calendar/invitation"] = (Audience.Admin, false),
        ["PUT /api/admin/calendar/cancellation"] = (Audience.Admin, false),
        ["PUT /api/admin/calendar/dayreport"] = (Audience.Admin, false),
        ["PUT /api/admin/calendar/alerts"] = (Audience.Admin, false),
        ["PUT /api/admin/retention"] = (Audience.Admin, false),
        ["PUT /api/admin/rules"] = (Audience.Admin, false),
        ["PUT /api/admin/services/{id:int}"] = (Audience.Admin, false),
        ["PUT /api/admin/services/{id:int}/personal/{pid:int}"] = (Audience.Admin, false),
        ["PUT /api/admin/settings"] = (Audience.Admin, false),
        ["PUT /api/admin/sso"] = (Audience.Admin, false),
        ["PUT /api/admin/topdesk"] = (Audience.Admin, false),
        ["PUT /api/admin/topdesk/filter"] = (Audience.Admin, false),
        ["PUT /api/admin/campaigns/{id:int}"] = (Audience.Admin, false),
        ["PUT /api/admin/campaigns/{id:int}/texts"] = (Audience.Admin, false),
        ["PUT /api/admin/start-page"] = (Audience.Admin, false),
        ["PUT /api/admin/users/{id}/role"] = (Audience.Admin, false),
    };

    internal static IEnumerable<(string Key, RouteEndpoint Endpoint, string Method)> Endpoints(IServiceProvider services) =>
        services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? new[] { "GET" })
                .Select(m => ($"{m} {e.RoutePattern.RawText}", e, m)));

    [Fact]
    public void Every_endpoint_has_an_explicit_choice_and_the_table_has_no_old_entries()
    {
        var found = Endpoints(_app.Services).Select(x => x.Key).ToHashSet();
        var missing = found.Where(k => !Table.ContainsKey(k)).OrderBy(k => k).ToList();
        Assert.True(missing.Count == 0, "Eindpunten zonder keuze in EndpointAccessTests.Table:\n" + string.Join("\n", missing));
        var stale = Table.Keys.Where(k => !found.Contains(k)).ToList();
        Assert.True(stale.Count == 0, "Eindpunten in de tabel die niet (meer) bestaan:\n" + string.Join("\n", stale));
    }

    [Fact]
    public void The_choice_matches_the_authorization_in_the_code()
    {
        var wrong = new List<string>();
        foreach (var (key, e, _) in Endpoints(_app.Services))
        {
            if (!Table.TryGetValue(key, out var choice)) continue;
            var policies = e.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy ?? "").ToList();
            var anonymous = e.Metadata.GetMetadata<IAllowAnonymous>() is not null;
            var expected = choice.Audience switch
            {
                Audience.Admin => new[] { AuthPolicies.Admin },
                Audience.Desk => new[] { AuthPolicies.Desk },
                Audience.Session => new[] { "" },
                _ => Array.Empty<string>()
            };
            if (!policies.SequenceEqual(expected) || anonymous) wrong.Add($"{key}: verwacht {choice.Audience}, in de code [{string.Join(", ", policies)}]{(anonymous ? " met AllowAnonymous" : "")}");
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public void Every_changing_endpoint_is_under_api_where_the_csrf_check_applies()
    {
        var outside = Endpoints(_app.Services).Where(x => x.Method != "GET" && !x.Endpoint.RoutePattern.RawText!.StartsWith("/api/", StringComparison.Ordinal)).Select(x => x.Key).ToList();
        Assert.True(outside.Count == 0, string.Join("\n", outside));
    }
}

/// <summary>The same table against the behaviour outside Development: without a session, and without the CSRF header.</summary>
[Collection(WebCollection.Name)]
public class EndpointBehaviourTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;
    public EndpointBehaviourTests(ProductionApp app) => _app = app;

    private HttpClient Client() => _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });

    /// <summary>A request for the endpoint: values for the route parameters, and the query values the booking screens need.</summary>
    private static HttpRequestMessage RequestFor(RouteEndpoint e, string method, bool csrfHeader, string address)
    {
        var path = Regex.Replace(e.RoutePattern.RawText!, @"\{(\w+)(:[^}]*)?\}", m =>
            m.Groups[2].Value.Contains("int") ? "1" : m.Groups[2].Value.Contains("guid") ? Guid.NewGuid().ToString() : "x");
        var m = new HttpMethod(method);
        if (m == HttpMethod.Get) return Limits.Request(m, path + "?serviceId=1&date=2026-11-10", address: address);
        var r = new HttpRequestMessage(m, path) { Content = System.Net.Http.Json.JsonContent.Create(new { }) };
        if (csrfHeader) r.Headers.Add(CsrfProtection.HeaderName, CsrfProtection.HeaderValue);
        r.Headers.Add(AppFactory.ClientAddressHeader, address);
        return r;
    }

    [Fact]
    public void Outside_Development_only_the_development_endpoints_are_missing()
    {
        var found = EndpointAccessTests.Endpoints(_app.Services).Select(x => x.Key).ToHashSet();
        Assert.Empty(EndpointAccessTests.Table.Where(t => t.Value.DevOnly && found.Contains(t.Key)).Select(t => t.Key));
        Assert.Empty(EndpointAccessTests.Table.Where(t => !t.Value.DevOnly && !found.Contains(t.Key)).Select(t => t.Key));
    }

    [Fact]
    public async Task Without_a_session_only_public_endpoints_answer_and_the_others_give_401()
    {
        var client = Client();
        var wrong = new List<string>();
        var n = 0;
        foreach (var (key, e, method) in EndpointAccessTests.Endpoints(_app.Services))
        {
            var choice = EndpointAccessTests.Table[key];
            // every request from its own address, so no limit per address interferes
            using var r = await client.SendAsync(RequestFor(e, method, csrfHeader: true, $"198.51.100.{++n % 250 + 1}"));
            var status = (int)r.StatusCode;
            // Logging in with an empty form is a wrong combination: 401 with the error code, not a closed door.
            var wrongLogin = key == "POST /api/auth/login" && status == 401 && (await r.Content.ReadAsStringAsync()).Contains("Invalid");
            if (choice.Audience == EndpointAccessTests.Audience.Public ? status is 401 or 403 && !wrongLogin : status != 401)
                wrong.Add($"{key} ({choice.Audience}): {status}");
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public async Task Every_changing_request_without_the_csrf_header_is_refused_except_csp_reports()
    {
        var client = Client();
        var wrong = new List<string>();
        var n = 0;
        foreach (var (key, e, method) in EndpointAccessTests.Endpoints(_app.Services).Where(x => x.Method != "GET"))
        {
            using var r = await client.SendAsync(RequestFor(e, method, csrfHeader: false, $"203.0.113.{++n % 250 + 1}"));
            var refused = r.StatusCode == HttpStatusCode.Forbidden && (await r.Content.ReadAsStringAsync()).Contains(CsrfProtection.ErrorCode);
            if (refused == (key == "POST " + CspReportApi.Path)) wrong.Add($"{key}: {(int)r.StatusCode}");
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }
}
