using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>Helpers for user management: an SSO user and the admin API.</summary>
internal static class UserAdmin
{
    public const string Address = AdminSession.Address;

    public static Dictionary<string, object> Claims(string key, string organisation = "Organisatie A", string department = "AB/CD") => new()
    {
        ["sub"] = "pw-" + key, ["objectguid"] = key, ["name"] = "Collega " + key[..4], ["email"] = "collega@voorbeeld.nl",
        ["company"] = organisation, ["department"] = department, ["samaccountname"] = "c" + key[..4]
    };

    /// <summary>An SSO user with a session; returns the client and the internal id.</summary>
    public static async Task<(HttpClient Client, string Id)> SsoUser(SsoApp app, Dictionary<string, object> claims)
    {
        var client = SsoFlow.Client(app);
        var callback = await SsoFlow.RoundTripAsync(app, client, claims);
        Assert.Equal("/", callback.Headers.Location!.OriginalString);
        return (client, (string)(await Me(client))!["sam"]!);
    }

    public static async Task<JsonObject?> Me(HttpClient client)
    {
        var r = await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/me", address: Address));
        return r.StatusCode == HttpStatusCode.OK ? await r.Content.ReadFromJsonAsync<JsonObject>() : null;
    }

    public static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string path, object? body = null) =>
        client.SendAsync(Limits.Request(method, path, body, Address));

    /// <summary>The search of the tab Gebruikers: the text in the body, never in the address.</summary>
    public static Task<HttpResponseMessage> Search(HttpClient client, string q = "", string organization = "", string department = "") =>
        Send(client, HttpMethod.Post, "/api/admin/users/search", new { q, organization, department });

    public static Task<HttpResponseMessage> SetRole(HttpClient admin, string id, string role) => Send(admin, HttpMethod.Put, $"/api/admin/users/{id}/role", new { role });

    public static async Task<List<AuditEntry>> Audit(AppFactory app, string action)
    {
        await using var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return (await db.AuditLog.AsNoTracking().OrderBy(a => a.Id).ToListAsync()).Where(a => a.Action == action || a.ActionText() == action).Select(a => a.Shown()).ToList();
    }
}

[Collection(WebCollection.Name)]
public class UserAdminTests : IClassFixture<SsoApp>
{
    private readonly SsoApp _app;
    public UserAdminTests(SsoApp app) => _app = app;

    [Fact]
    public async Task The_admin_sees_the_users_with_search_filters_and_identities()
    {
        var (_, id) = await UserAdmin.SsoUser(_app, UserAdmin.Claims("ZZlijst0AAECAwQFBgcI==", "Organisatie Lijst", "EF/GH"));
        var admin = await AdminSession.LoginAsync(_app, "lijstbeheer");
        var all = (await (await UserAdmin.Search(admin)).Content.ReadFromJsonAsync<JsonObject>())!;
        var row = all["users"]!.AsArray().Single(u => (string)u!["id"]! == id)!;
        Assert.Equal("Organisatie Lijst", (string)row["organization"]!);
        Assert.Equal("EF/GH", (string)row["department"]!);
        Assert.Equal("cZZli", (string)row["username"]!);
        Assert.Equal(Roles.User, (string)row["role"]!);
        Assert.False((bool)row["blocked"]!);
        Assert.Equal(1, (int)row["identities"]!);
        Assert.Contains("Organisatie Lijst", all["organizations"]!.AsArray().Select(o => (string)o!));

        var found = (await (await UserAdmin.Search(admin, q: "czzLI")).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(id, (string)found["users"]!.AsArray().Single()!["id"]!);
        var byDepartment = (await (await UserAdmin.Search(admin, department: "ef/gh")).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.All(byDepartment["users"]!.AsArray(), u => Assert.Equal("EF/GH", (string)u!["department"]!));
        var none = (await (await UserAdmin.Search(admin, organization: "Bestaat niet")).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(0, (int)none["total"]!);
    }

    /// <summary>The filter on role is a field in the body; an unknown value gives a Dutch 400, never a
    /// 500, and an empty or missing value means all (an older screen sends none).</summary>
    [Fact]
    public async Task The_role_filter_refuses_an_unknown_value_and_an_empty_value_means_all()
    {
        var (_, id) = await UserAdmin.SsoUser(_app, UserAdmin.Claims("ZZrolfilterAAECAwQF==", "Organisatie Rol", "RO/LF"));
        var admin = await AdminSession.LoginAsync(_app, "rolbeheer");
        async Task<JsonObject> Search(object body) => (await (await UserAdmin.Send(admin, HttpMethod.Post, "/api/admin/users/search", body)).Content.ReadFromJsonAsync<JsonObject>())!;
        var all = await Search(new { q = "", organization = "", department = "" });
        Assert.Equal((int)all["total"]!, (int)(await Search(new { q = "", organization = "", department = "", role = "" }))["total"]!);
        Assert.Contains((await Search(new { organization = "Organisatie Rol", role = "User" }))["users"]!.AsArray(), u => (string)u!["id"]! == id);
        Assert.Equal(0, (int)(await Search(new { organization = "Organisatie Rol", role = "Admin" }))["total"]!);

        foreach (var bad in new[] { "Beheerder", "admin", "Iedereen" })
        {
            var r = await UserAdmin.Send(admin, HttpMethod.Post, "/api/admin/users/search", new { role = bad });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Equal(AccessTexts.UnknownRoleFilter, (string)(await r.Content.ReadFromJsonAsync<JsonObject>())!["error"]!);
        }
    }

    [Fact]
    public async Task Only_admins_reach_user_management()
    {
        var (sso, id) = await UserAdmin.SsoUser(_app, UserAdmin.Claims("ZZtoegang0AAECAwQFBg=="));
        Assert.Equal(HttpStatusCode.Unauthorized, (await UserAdmin.Search(sso)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await UserAdmin.SetRole(sso, id, Roles.Admin)).StatusCode);
    }

    [Fact]
    public async Task Blocking_ends_a_running_session_and_refuses_signing_in_until_unblocked()
    {
        var claims = UserAdmin.Claims("ZZblok0AAECAwQFBgcIC==");
        var (sso, id) = await UserAdmin.SsoUser(_app, claims);
        var admin = await AdminSession.LoginAsync(_app, "blokbeheer");
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.Send(admin, HttpMethod.Post, $"/api/admin/users/{id}/block", new { })).StatusCode);
        Assert.Null(await UserAdmin.Me(sso));   // the running session is refused at the next request

        var again = SsoFlow.Client(_app);
        var callback = await SsoFlow.RoundTripAsync(_app, again, claims);
        Assert.Equal(Sso.RefusedUri(SsoRefusal.Blocked), callback.Headers.Location!.OriginalString);
        Assert.Contains(string.Format(AuditTexts.RefusedBlocked, id), (await UserAdmin.Audit(_app, AuditTexts.SsoRefusedText)).Select(a => a.Details));

        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.Send(admin, HttpMethod.Post, $"/api/admin/users/{id}/unblock", new { })).StatusCode);
        var (_, sameId) = await UserAdmin.SsoUser(_app, claims);
        Assert.Equal(id, sameId);
        var lines = (await UserAdmin.Audit(_app, AuditTexts.UserBlockedText)).Concat(await UserAdmin.Audit(_app, AuditTexts.UserUnblockedText)).Where(a => a.Details == string.Format(AuditTexts.User, id)).ToList();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, a => Assert.Equal("blokbeheer", a.Who));
    }

    [Fact]
    public async Task A_role_given_by_the_admin_counts_at_the_next_request_and_never_comes_from_the_token()
    {
        // The token asks for admin itself: that is ignored.
        var claims = UserAdmin.Claims("ZZrol0AAECAwQFBgcICQ==");
        claims["role"] = Roles.Admin;
        claims["http://schemas.microsoft.com/ws/2008/06/identity/claims/role"] = Roles.Admin;
        var (sso, id) = await UserAdmin.SsoUser(_app, claims);
        Assert.Equal(HttpStatusCode.Unauthorized, (await UserAdmin.Send(sso, HttpMethod.Get, "/api/admin/rules")).StatusCode);

        var admin = await AdminSession.LoginAsync(_app, "rolbeheer");
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(admin, id, Roles.Admin)).StatusCode);
        // Without signing in again:
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.Send(sso, HttpMethod.Get, "/api/admin/rules")).StatusCode);
        var me = (await (await UserAdmin.Send(sso, HttpMethod.Get, "/api/auth/me")).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(Roles.Admin, (string)me["role"]!);
        Assert.Equal(UserSession.SsoSource, (string)me["source"]!);
        // An SSO admin has no password here, and cannot block itself.
        Assert.Equal(HttpStatusCode.Forbidden, (await UserAdmin.Send(sso, HttpMethod.Post, "/api/auth/password", new { old = "x", @new = "y" })).StatusCode);
        var self = await UserAdmin.Send(sso, HttpMethod.Post, $"/api/admin/users/{id}/block", new { });
        Assert.Equal(HttpStatusCode.BadRequest, self.StatusCode);
        Assert.Contains(AccessTexts.NotYourself, await self.Content.ReadAsStringAsync());
        // Its own changes are audited under its sso name.
        var other = (await UserAdmin.SsoUser(_app, UserAdmin.Claims("ZZander0AAECAwQFBgcI=="))).Id;
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(sso, other, Roles.Desk)).StatusCode);
        Assert.Equal(AppUserRules.AdminName("cZZro", id), (await UserAdmin.Audit(_app, AuditTexts.UserRoleChangedText)).Last().Who);
        Assert.Equal($"sso:cZZro (id {id})", (await UserAdmin.Audit(_app, AuditTexts.UserRoleChangedText)).Last().Who);

        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(admin, id, Roles.User)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await UserAdmin.Send(sso, HttpMethod.Get, "/api/admin/rules")).StatusCode);
        Assert.NotNull(await UserAdmin.Me(sso));   // still an ordinary user
        var line = (await UserAdmin.Audit(_app, AuditTexts.UserRoleChangedText)).Last();
        Assert.Equal($"gebruiker {id}: Beheerder → Gebruiker", line.Details);
        Assert.DoesNotContain("voorbeeld.nl", line.Details);
    }

    [Fact]
    public async Task A_desk_role_gives_desk_rights_but_not_admin()
    {
        var (sso, id) = await UserAdmin.SsoUser(_app, UserAdmin.Claims("ZZbalie0AAECAwQFBgcI=="));
        var admin = await AdminSession.LoginAsync(_app, "baliebeheer");
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(admin, id, Roles.Desk)).StatusCode);
        var me = (await (await UserAdmin.Send(sso, HttpMethod.Get, "/api/auth/me")).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(Roles.Desk, (string)me["role"]!);
        Assert.Equal(HttpStatusCode.Forbidden, (await UserAdmin.Send(sso, HttpMethod.Get, "/api/admin/rules")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UserAdmin.SetRole(admin, id, "Superuser")).StatusCode);
    }

    [Fact]
    public async Task The_sign_in_options_tell_the_admin_page_about_an_sso_session_without_rights()
    {
        var (sso, _) = await UserAdmin.SsoUser(_app, UserAdmin.Claims("ZZopties0AAECAwQFBgc="));
        var o = (await (await UserAdmin.Send(sso, HttpMethod.Get, "/api/sign-in-options")).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.True((bool)o["ssoSignedIn"]!);
        Assert.Equal("/sso/login?returnUrl=%2Fadmin%2F", (string)o["ssoAdminUrl"]!);
    }
}

/// <summary>Allowed organisations: own app, because the list holds for every sign-in.</summary>
[Collection(WebCollection.Name)]
public class AllowedOrganizationTests : IClassFixture<SsoApp>
{
    private readonly SsoApp _app;
    public AllowedOrganizationTests(SsoApp app) => _app = app;

    [Fact]
    public async Task Only_listed_organisations_sign_in_ignoring_case_and_never_without_organisation()
    {
        // Signed in before the list existed: the session ends when the list leaves the organisation out.
        var (early, _) = await UserAdmin.SsoUser(_app, UserAdmin.Claims("ZZvroeg0AAECAwQFBgcI==", "Organisatie B"));
        var admin = await AdminSession.LoginAsync(_app, "toegangbeheer");
        var known = (await (await UserAdmin.Send(admin, HttpMethod.Get, "/api/admin/access")).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Empty(known["allowedOrganizations"]!.AsArray());
        Assert.Contains("Organisatie B", known["knownOrganizations"]!.AsArray().Select(o => (string)o!));

        var save = await UserAdmin.Send(admin, HttpMethod.Put, "/api/admin/access", new { allowedOrganizations = new[] { " Organisatie A ", "organisatie a", "" } });
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        Assert.Equal(new[] { "Organisatie A" }, (await save.Content.ReadFromJsonAsync<JsonObject>())!["allowedOrganizations"]!.AsArray().Select(o => (string)o!));
        Assert.Equal("(iedereen) → Organisatie A",
            (await UserAdmin.Audit(_app, AuditTexts.OrganizationsChangedText)).Last().Details);
        Assert.Null(await UserAdmin.Me(early));

        // Case does not matter; the name must otherwise be exact.
        await UserAdmin.SsoUser(_app, UserAdmin.Claims("ZZhoofd0AAECAwQFBgcI==", "ORGANISATIE A"));
        async Task Refused(Dictionary<string, object> claims, string details)
        {
            await using var db0 = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
            var before = await db0.Users.CountAsync();
            var client = SsoFlow.Client(_app);
            var callback = await SsoFlow.RoundTripAsync(_app, client, claims);
            Assert.Equal(Sso.RefusedUri(SsoRefusal.Organization), callback.Headers.Location!.OriginalString);
            Assert.Null(await UserAdmin.Me(client));
            Assert.Equal(before, await db0.Users.CountAsync());   // not created
            Assert.Equal(details, (await UserAdmin.Audit(_app, AuditTexts.SsoRefusedText)).Last().Details);
        }
        await Refused(UserAdmin.Claims("ZZanders0AAECAwQFBgc=", "Organisatie A2"), string.Format(AuditTexts.RefusedOrganization, "Organisatie A2"));
        var noOrganisation = UserAdmin.Claims("ZZgeen0AAECAwQFBgcI==");
        noOrganisation.Remove("company");
        await Refused(noOrganisation, AuditTexts.RefusedNoOrganization);
        var page = await SsoFlow.Client(_app).GetAsync(Sso.RefusedUri(SsoRefusal.Organization));
        Assert.Contains(OidcTexts.RefusedOrganization, await page.Content.ReadAsStringAsync());

        // Empty again: everyone.
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.Send(admin, HttpMethod.Put, "/api/admin/access", new { allowedOrganizations = Array.Empty<string>() })).StatusCode);
        await UserAdmin.SsoUser(_app, noOrganisation);
    }

    [Fact]
    public async Task A_too_long_name_is_refused()
    {
        var admin = await AdminSession.LoginAsync(_app, "toeganglang");
        var r = await UserAdmin.Send(admin, HttpMethod.Put, "/api/admin/access", new { allowedOrganizations = new[] { new string('x', AccessRules.MaxNameLength + 1) } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}

/// <summary>Rights of an SSO user only from an address the IP restriction allows.</summary>
[Collection(WebCollection.Name)]
public class SsoRightsAddressTests : IClassFixture<SsoApp>
{
    private readonly SsoApp _app;
    public SsoRightsAddressTests(SsoApp app) => _app = app;

    [Fact]
    public async Task Outside_the_allowed_addresses_an_sso_admin_is_an_ordinary_user()
    {
        var (sso, id) = await UserAdmin.SsoUser(_app, UserAdmin.Claims("ZZadres0AAECAwQFBgcI=="));
        var admin = await AdminSession.LoginAsync(_app, "adresbeheer");
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(admin, id, Roles.Admin)).StatusCode);

        var portal = _app.Services.GetRequiredService<PortalSettings>();
        var o = await portal.GetAsync();
        o.AllowedRanges = new List<string> { "192.0.2.0/24" };
        Assert.True((await portal.SaveAsync(o, portal.TimeZoneId, "test", null, confirmSelfExclusion: true, otherAdminLoginAvailable: false)).Ok);
        try
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await sso.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/rules", address: "198.51.100.7"))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await sso.SendAsync(Limits.Request(HttpMethod.Get, "/api/me", address: "198.51.100.7"))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await sso.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/rules", address: "192.0.2.10"))).StatusCode);
        }
        finally { await portal.ResetIpRestrictionAsync("test"); }
    }
}

/// <summary>Oidc:PrivilegedSessionHours shorter than the session: the rights end first.</summary>
public sealed class SsoShortRightsApp : SsoApp
{
    protected override Dictionary<string, string> More => new() { ["Oidc__PrivilegedSessionHours"] = "1" };
}

[Collection(WebCollection.Name)]
public class SsoRightsDurationTests : IClassFixture<SsoShortRightsApp>
{
    private readonly SsoShortRightsApp _app;
    public SsoRightsDurationTests(SsoShortRightsApp app) => _app = app;

    [Fact]
    public async Task Rights_end_after_the_privileged_session_length_the_session_stays()
    {
        var (sso, id) = await UserAdmin.SsoUser(_app, UserAdmin.Claims("ZZduur0AAECAwQFBgcI=="));
        var admin = await AdminSession.LoginAsync(_app, "duurbeheer");
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(admin, id, Roles.Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.Send(sso, HttpMethod.Get, "/api/admin/rules")).StatusCode);
        _app.Clock.Now = _app.Clock.Now.AddMinutes(61);
        try
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await UserAdmin.Send(sso, HttpMethod.Get, "/api/admin/rules")).StatusCode);
            Assert.NotNull(await UserAdmin.Me(sso));
        }
        finally { _app.Clock.Now = DateTimeOffset.UtcNow; }
    }
}
