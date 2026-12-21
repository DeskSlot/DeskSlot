using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>Development without Oidc configuration: everything through the SSO tab.</summary>
public sealed class SsoPortalApp : SsoApp
{
    protected override IReadOnlyDictionary<string, string> Variables => new Dictionary<string, string>();
}

/// <summary>Production without Oidc configuration: SSO set up in the portal must work outside Development.</summary>
public sealed class SsoPortalProductionApp : SsoApp
{
    public SsoPortalProductionApp() : base("Production") { }
    protected override IReadOnlyDictionary<string, string> Variables => new Dictionary<string, string>();
}

internal static class SsoPortal
{
    public const string Secret = FakeIdentityProvider.ClientSecret;

    public static object Options(bool enabled, string key = "objectguid", string authority = FakeIdentityProvider.Issuer) => new
    {
        enabled, authority, clientId = FakeIdentityProvider.ClientId, scopes = "openid profile email", usePkce = true,
        claimKey = key, claimEmail = "email", claimDisplayName = "name", claimOrganisation = "company", claimDepartment = "department",
        claimUsername = "samaccountname", requireEmail = true, sessionHours = 8, privilegedSessionHours = 8, idleMinutes = 30, signInMode = "Keuzescherm"
    };

    public static Task<HttpResponseMessage> Save(HttpClient admin, object options, string? secret = null, bool confirm = true) =>
        UserAdmin.Send(admin, HttpMethod.Put, "/api/admin/sso", new { options, clientSecret = secret, confirmIdentityChange = confirm });

    public static async Task<JsonObject> Test(HttpClient admin, string authority = FakeIdentityProvider.Issuer)
    {
        var r = await UserAdmin.Send(admin, HttpMethod.Post, "/api/admin/sso/test", new { authority, usePkce = true });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    public static async Task<JsonObject> State(HttpClient admin) =>
        (await (await UserAdmin.Send(admin, HttpMethod.Get, "/api/admin/sso")).Content.ReadFromJsonAsync<JsonObject>())!;

    /// <summary>Test, then save switched on with the secret: the normal way to set SSO up.</summary>
    public static async Task EnableAsync(HttpClient admin, string key = "objectguid")
    {
        Assert.True((bool)(await Test(admin))["ok"]!);
        var r = await Save(admin, Options(true, key), Secret);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("On", (string)(await State(admin))["state"]!);
    }

    public static async Task<List<AuditEntry>> Audit(AppFactory app)
    {
        await using var db = await app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return (await db.AuditLog.AsNoTracking().OrderBy(a => a.Id).ToListAsync()).Select(a => a.Shown()).ToList();
    }
}

[Collection(WebCollection.Name)]
public class SsoPortalTests : IClassFixture<SsoPortalApp>
{
    private readonly SsoPortalApp _app;
    public SsoPortalTests(SsoPortalApp app) => _app = app;

    [Fact]
    public async Task Switching_on_needs_a_secret_and_a_successful_test_with_this_address()
    {
        var admin = await AdminSession.LoginAsync(_app, "ssovoorwaarden");
        // Another address than the one tested: refused, even with a secret.
        await SsoPortal.Test(admin);
        var other = await SsoPortal.Save(admin, SsoPortal.Options(true, authority: "https://andere-aanbieder.voorbeeld.nl/adfs"), SsoPortal.Secret);
        Assert.Equal(HttpStatusCode.BadRequest, other.StatusCode);
        Assert.Contains(SsoPortalTexts.NeedsTest, await other.Content.ReadAsStringAsync());
        // A failed test (the address has no discovery document) does not count either.
        var failed = await SsoPortal.Test(admin, "https://andere-aanbieder.voorbeeld.nl/adfs");
        Assert.False((bool)failed["ok"]!);
        Assert.Equal(HttpStatusCode.BadRequest, (await SsoPortal.Save(admin, SsoPortal.Options(true, authority: "https://andere-aanbieder.voorbeeld.nl/adfs"), SsoPortal.Secret)).StatusCode);
        // Off may be saved without a test.
        Assert.Equal(HttpStatusCode.OK, (await SsoPortal.Save(admin, SsoPortal.Options(false, authority: "https://andere-aanbieder.voorbeeld.nl/adfs"))).StatusCode);
        Assert.Contains(AuditTexts.SsoTestedText, (await SsoPortal.Audit(_app)).Select(a => a.Action));
    }

    [Fact]
    public async Task Another_address_of_the_provider_wipes_the_secret_switches_sso_off_and_says_so()
    {
        var admin = await AdminSession.LoginAsync(_app, "ssoanderadres");
        await SsoPortal.EnableAsync(admin);
        var r = await SsoPortal.Save(admin, SsoPortal.Options(true, authority: "https://andere-aanbieder.voorbeeld.nl/adfs"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = (await r.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.True((bool)body["secretWiped"]!);
        Assert.True((bool)body["turnedOff"]!);
        Assert.Equal(SsoPortalTexts.SecretWipedAddress, (string)body["message"]!);
        var state = await SsoPortal.State(admin);
        Assert.NotEqual("On", (string)state["state"]!);
        Assert.NotEqual("set", (string)state["secret"]!);
        Assert.Contains(await SsoPortal.Audit(_app), a => a.Details.Contains(AuditTexts.SsoSecretWipedAddress));
        // Back to the old address: off and without a secret until it is entered and tested again.
        Assert.Equal(HttpStatusCode.OK, (await SsoPortal.Save(admin, SsoPortal.Options(false))).StatusCode);
        await SsoPortal.EnableAsync(admin);
    }

    [Fact]
    public async Task The_secret_is_never_returned_logged_or_audited_and_is_stored_encrypted()
    {
        var admin = await AdminSession.LoginAsync(_app, "ssogeheim");
        await SsoPortal.EnableAsync(admin);
        var body = await (await UserAdmin.Send(admin, HttpMethod.Get, "/api/admin/sso")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(SsoPortal.Secret, body);
        Assert.Equal("set", (string)JsonNode.Parse(body)!["secret"]!);
        Assert.DoesNotContain(_app.Logs.Lines, l => l.Message.Contains(SsoPortal.Secret, StringComparison.Ordinal));
        Assert.DoesNotContain(await SsoPortal.Audit(_app), a => (a.Who + a.Action + a.Details).Contains(SsoPortal.Secret, StringComparison.Ordinal));
        Assert.Contains(AuditTexts.SsoSecretChangedText, (await SsoPortal.Audit(_app)).Select(a => a.Action));
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var stored = await db.Settings.AsNoTracking().Where(s => s.Key == SsoSettings.SecretKey).Select(s => s.Value).SingleAsync();
        Assert.DoesNotContain(SsoPortal.Secret, stored);

        // An empty field keeps the secret.
        Assert.Equal(HttpStatusCode.OK, (await SsoPortal.Save(admin, SsoPortal.Options(true), "")).StatusCode);
        Assert.Equal("On", (string)(await SsoPortal.State(admin))["state"]!);
    }

    [Fact]
    public async Task Clearing_the_secret_switches_sso_off_and_the_secret_is_never_sent_back()
    {
        var admin = await AdminSession.LoginAsync(_app, "ssowissen");
        await SsoPortal.EnableAsync(admin);
        // The stored secret is in no answer: not in the API, not in the admin page or its script.
        foreach (var path in new[] { "/api/admin/sso", "/admin/", "/admin/admin.js" })
            Assert.DoesNotContain(SsoPortal.Secret, await (await UserAdmin.Send(admin, HttpMethod.Get, path)).Content.ReadAsStringAsync());
        // An empty field keeps it.
        Assert.Equal(HttpStatusCode.OK, (await SsoPortal.Save(admin, SsoPortal.Options(true), "")).StatusCode);
        Assert.Equal("set", (string)(await SsoPortal.State(admin))["secret"]!);

        var clear = await UserAdmin.Send(admin, HttpMethod.Post, "/api/admin/sso/secret/clear", new { });
        Assert.Equal(HttpStatusCode.OK, clear.StatusCode);
        Assert.True((bool)(await clear.Content.ReadFromJsonAsync<JsonObject>())!["turnedOff"]!);
        var state = await SsoPortal.State(admin);
        Assert.Equal(("notSet", "Off"), ((string)state["secret"]!, (string)state["state"]!));
        Assert.Equal(HttpStatusCode.NotFound, (await SsoFlow.Client(_app).GetAsync("/sso/login")).StatusCode);
        // Without a secret SSO cannot be switched on; clearing again has nothing to clear.
        var on = await SsoPortal.Save(admin, SsoPortal.Options(true));
        Assert.Equal(HttpStatusCode.BadRequest, on.StatusCode);
        Assert.Contains(SsoPortalTexts.SecretMissing, await on.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await UserAdmin.Send(admin, HttpMethod.Post, "/api/admin/sso/secret/clear", new { })).StatusCode);
        var line = (await SsoPortal.Audit(_app)).Last(a => a.Action == AuditTexts.SsoSecretClearedText);
        Assert.Equal(("ssowissen", ""), (line.Who, line.Details));
        // Without the own header the CSRF check refuses it.
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync("/api/admin/sso/secret/clear", null)).StatusCode);
        await SsoPortal.EnableAsync(admin);
    }

    [Fact]
    public async Task The_cancel_button_is_the_prominent_one_in_the_warnings_of_admin()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DeskSlot.slnx"))) root = Path.GetDirectoryName(root)!;
        var js = File.ReadAllText(Path.Combine(root, "src", "DeskSlot.Web", "wwwroot", "admin", "admin.js"));
        Assert.Contains("<button class=\"btn\" data-a=\"ssocancel\">", js);
        Assert.Contains("<button class=\"btn sec\" data-a=\"ssosaveconfirm\" data-v=\"${esc(tab)}\">", js);   // per tab
        Assert.Contains("<button class=\"btn\" data-a=\"settingscancelwarning\">Niet opslaan</button><button class=\"btn sec\" data-a=\"settingssaveconfirm\">Toch opslaan</button>", js);
        Assert.Contains("autocomplete=\"new-password\"", js);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task A_change_works_at_once_and_signing_in_uses_the_new_settings()
    {
        var admin = await AdminSession.LoginAsync(_app, "ssodirect");
        await SsoPortal.EnableAsync(admin);
        var start = await SsoFlow.Client(_app).GetAsync("/sso/login");
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        Assert.StartsWith(FakeIdentityProvider.Issuer + "/oauth2/authorize?", start.Headers.Location!.AbsoluteUri);
        // Switched off: at once, without a restart.
        Assert.Equal(HttpStatusCode.OK, (await SsoPortal.Save(admin, SsoPortal.Options(false))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SsoFlow.Client(_app).GetAsync("/sso/login")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SsoFlow.Client(_app).GetAsync("/signin-oidc?code=x&state=y")).StatusCode);
        await SsoPortal.EnableAsync(admin);
        var (_, id) = await UserAdmin.SsoUser(_app, UserAdmin.Claims("ZZportaal0AAECAwQFBg=="));
        Assert.True(Guid.TryParse(id, out _));
    }

    [Fact]
    public async Task Another_key_claim_with_linked_users_needs_a_confirmation()
    {
        var admin = await AdminSession.LoginAsync(_app, "ssosleutel");
        await SsoPortal.EnableAsync(admin);
        var claims = UserAdmin.Claims("ZZsleutel0AAECAwQFBg==");
        var (_, first) = await UserAdmin.SsoUser(_app, claims);

        var ask = await SsoPortal.Save(admin, SsoPortal.Options(true, key: "sub"), confirm: false);
        Assert.Equal(HttpStatusCode.Conflict, ask.StatusCode);
        var askBody = (await ask.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("ConfirmIdentityChange", (string)askBody["error"]!);
        Assert.True((int)askBody["linkedUsers"]! >= 1);
        Assert.Equal("objectguid", (string)(await SsoPortal.State(admin))["options"]!["claimKey"]!);   // nothing saved

        Assert.Equal(HttpStatusCode.OK, (await SsoPortal.Save(admin, SsoPortal.Options(true, key: "sub"), confirm: true)).StatusCode);
        Assert.Contains(AuditTexts.SsoIdentityChangedText, (await SsoPortal.Audit(_app)).Select(a => a.Action));
        // The same person now has another key: a new user, as the warning said.
        var (_, second) = await UserAdmin.SsoUser(_app, claims);
        Assert.NotEqual(first, second);
        Assert.Equal(HttpStatusCode.OK, (await SsoPortal.Save(admin, SsoPortal.Options(true))).StatusCode);
    }

    [Fact]
    public async Task An_unreadable_secret_switches_only_sso_off_with_a_message_and_an_audit_line()
    {
        var admin = await AdminSession.LoginAsync(_app, "ssoonleesbaar");
        await SsoPortal.EnableAsync(admin);
        await using (var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
        {
            (await db.Settings.SingleAsync(s => s.Key == SsoSettings.SecretKey)).Value = "dit-is-geen-versleuteld-geheim";
            await db.SaveChangesAsync();
        }
        await _app.Services.GetRequiredService<SsoRuntime>().ReloadAsync();   // as at the next start
        var state = await SsoPortal.State(admin);
        Assert.Equal("SecretUnreadable", (string)state["state"]!);
        Assert.Equal("unreadable", (string)state["secret"]!);
        Assert.Equal(SsoPortalTexts.SecretUnreadable, (string)state["problem"]!);
        Assert.Contains(AuditTexts.SsoSecretUnreadableText, (await SsoPortal.Audit(_app)).Select(a => a.Action));
        Assert.Equal(HttpStatusCode.NotFound, (await SsoFlow.Client(_app).GetAsync("/sso/login")).StatusCode);
        // Local login is not affected.
        var other = await AdminSession.LoginAsync(_app, "ssoonleesbaar2");
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.Send(other, HttpMethod.Get, "/api/admin/rules")).StatusCode);
        // Entering it again repairs it.
        Assert.Equal(HttpStatusCode.OK, (await SsoPortal.Save(admin, SsoPortal.Options(true), SsoPortal.Secret)).StatusCode);
        Assert.Equal("On", (string)(await SsoPortal.State(admin))["state"]!);
    }

    [Fact]
    public async Task Unusable_stored_settings_switch_sso_off_and_leave_the_app_alone()
    {
        var admin = await AdminSession.LoginAsync(_app, "ssoongeldig");
        await SsoPortal.EnableAsync(admin);
        await using (var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
        {
            var row = await db.Settings.SingleAsync(s => s.Key == SsoSettings.OptionsKey);
            row.Value = row.Value.Replace(FakeIdentityProvider.Issuer, "http://niet-https.voorbeeld.nl");
            await db.SaveChangesAsync();
        }
        await _app.Services.GetRequiredService<SsoRuntime>().ReloadAsync();
        var state = await SsoPortal.State(admin);
        Assert.Equal("Invalid", (string)state["state"]!);
        Assert.Contains(SsoPortalTexts.AuthorityHttps, (string)state["problem"]!);
        Assert.Equal(HttpStatusCode.NotFound, (await SsoFlow.Client(_app).GetAsync("/sso/login")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.Send(admin, HttpMethod.Get, "/api/admin/rules")).StatusCode);
        await SsoPortal.EnableAsync(admin);
    }

    [Fact]
    public async Task Only_admins_reach_the_sso_tab_and_the_test_is_limited()
    {
        var anonymous = SsoFlow.Client(_app);
        Assert.Equal(HttpStatusCode.Unauthorized, (await UserAdmin.Send(anonymous, HttpMethod.Get, "/api/admin/sso")).StatusCode);
        var admin = await AdminSession.LoginAsync(_app, "ssolimiet");
        for (var i = 0; i < RateLimits.SsoTestsPerAdmin; i++) await SsoPortal.Test(admin);
        await Limits.AssertTooMany(await UserAdmin.Send(admin, HttpMethod.Post, "/api/admin/sso/test", new { authority = FakeIdentityProvider.Issuer, usePkce = true }));
    }

    [Fact]
    public async Task The_way_to_the_provider_is_a_link_and_a_redirect_so_the_csp_form_action_does_not_block_it()
    {
        var admin = await AdminSession.LoginAsync(_app, "ssocsp");
        await SsoPortal.EnableAsync(admin);
        // /sso/login answers with a redirect (GET navigation), not a form: form-action 'self' does not apply.
        var start = await SsoFlow.Client(_app).GetAsync("/sso/login?returnUrl=%2Fadmin%2F");
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        Assert.Equal(new Uri(FakeIdentityProvider.Issuer).Host, start.Headers.Location!.Host);
        var page = await SsoFlow.Client(_app).GetAsync("/admin/");
        var csp = page.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("form-action 'self'", csp);
        Assert.DoesNotContain("navigate-to", csp);
        // Both entry points are links.
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DeskSlot.slnx"))) root = Path.GetDirectoryName(root)!;
        Assert.Contains("<a class=\"btn\" href=\"${esc(localUrl(o.ssoAdminUrl))}\">", File.ReadAllText(Path.Combine(root, "src", "DeskSlot.Web", "wwwroot", "admin", "admin.js")));
        // The address may carry the direct link to a service (withLinkReturn), still a link.
        Assert.Contains("<a class=\"btn\" href=\"${esc(localUrl(withLinkReturn(o.ssoUrl)))}\">", File.ReadAllText(Path.Combine(root, "src", "DeskSlot.Web", "wwwroot", "js", "app.js")));
    }
}

[Collection(WebCollection.Name)]
public class SsoPortalProductionTests : IClassFixture<SsoPortalProductionApp>
{
    private readonly SsoPortalProductionApp _app;
    public SsoPortalProductionTests(SsoPortalProductionApp app) => _app = app;

    [Fact]
    public async Task Outside_development_sso_from_the_portal_works_and_the_claims_page_stays_away()
    {
        var admin = await AdminSession.LoginAsync(_app, "ssoproductie");
        Assert.Equal(HttpStatusCode.NotFound, (await SsoFlow.Client(_app).GetAsync("/sso/login")).StatusCode);
        await SsoPortal.EnableAsync(admin);
        var (client, id) = await UserAdmin.SsoUser(_app, UserAdmin.Claims("ZZproductie0AAECAwQ="));
        var me = (await UserAdmin.Me(client))!;
        Assert.Equal(UserInfo.SsoSource, (string)me["source"]!);
        Assert.Equal(id, (string)me["sam"]!);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/dev/claims")).StatusCode);
        Assert.Contains(OidcTexts.LogOn, _app.Logs.Messages("DeskSlot.Sso"));
    }
}

/// <summary>Outside Development the temporary cookie sp_sso (all claims of the id_token) is never set.</summary>
[Collection(WebCollection.Name)]
public class SsoNoClaimsCookieTests : IClassFixture<SsoPortalProductionApp>
{
    private readonly SsoPortalProductionApp _app;
    public SsoNoClaimsCookieTests(SsoPortalProductionApp app) => _app = app;

    [Fact]
    public async Task Outside_development_no_sp_sso_cookie_is_set_and_signing_in_and_out_still_work()
    {
        var admin = await AdminSession.LoginAsync(_app, "ssozondercookie");
        await SsoPortal.EnableAsync(admin);

        // Signing in: the session of the app (sp_user), never the cookie with all the claims.
        var client = SsoFlow.Client(_app);
        var callback = await SsoFlow.RoundTripAsync(_app, client, UserAdmin.Claims("ZZgeencookie0AAECAw="), "/admin/");
        Assert.Equal("/admin/", callback.Headers.Location!.OriginalString);
        var set = SignOutFlow.SetCookies(callback);
        Assert.Contains(UserSession.CookieName, set.Keys);
        Assert.DoesNotContain(set.Keys, k => k.StartsWith(Sso.CookieName, StringComparison.Ordinal));
        Assert.Equal(UserInfo.SsoSource, (string)(await UserAdmin.Me(client))!["source"]!);

        // A refused sign-in (no key claim): the refusal page, and no cookie either.
        var noKey = UserAdmin.Claims("ZZgeensleutel0AAEC=");
        noKey.Remove("objectguid");
        var refused = await SsoFlow.RoundTripAsync(_app, SsoFlow.Client(_app), noKey);
        Assert.Equal(Sso.RefusedUri(SsoRefusal.NoKey), refused.Headers.Location!.OriginalString);
        Assert.DoesNotContain(SignOutFlow.SetCookies(refused).Keys, k => k.StartsWith(Sso.CookieName, StringComparison.Ordinal) || k == UserSession.CookieName);

        // Signing out works as before; clearing sp_sso is harmless when it does not exist.
        var (logout, _) = await SignOutFlow.LogoutAsync(client);
        Assert.Contains("expires=Thu, 01 Jan 1970", logout.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(UserSession.CookieName + "=")));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/me"))).StatusCode);
    }
}

/// <summary>A role with rights ends after 30 minutes without a request; the user session stays.</summary>
[Collection(WebCollection.Name)]
public class SsoIdleTests : IClassFixture<SsoApp>
{
    private readonly SsoApp _app;
    public SsoIdleTests(SsoApp app) => _app = app;

    [Fact]
    public async Task Rights_end_after_the_idle_time_the_session_stays_and_a_new_sign_in_brings_them_back()
    {
        var claims = UserAdmin.Claims("ZZinactief0AAECAwQF==");
        var (sso, id) = await UserAdmin.SsoUser(_app, claims);
        var admin = await AdminSession.LoginAsync(_app, "inactiefbeheer");
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(admin, id, Roles.Admin)).StatusCode);
        try
        {
            // Activity within 30 minutes keeps the rights (each request counts).
            _app.Clock.Now = _app.Clock.Now.AddMinutes(25);
            Assert.Equal(HttpStatusCode.OK, (await UserAdmin.Send(sso, HttpMethod.Get, "/api/admin/rules")).StatusCode);
            _app.Clock.Now = _app.Clock.Now.AddMinutes(25);
            Assert.Equal(HttpStatusCode.OK, (await UserAdmin.Send(sso, HttpMethod.Get, "/api/admin/rules")).StatusCode);
            // 31 minutes without a request: the rights are gone, the user session is not.
            _app.Clock.Now = _app.Clock.Now.AddMinutes(31);
            Assert.Equal(HttpStatusCode.Unauthorized, (await UserAdmin.Send(sso, HttpMethod.Get, "/api/admin/rules")).StatusCode);
            Assert.NotNull(await UserAdmin.Me(sso));
            // Being active again does not bring them back: only a new sign-in does.
            Assert.Equal(HttpStatusCode.Unauthorized, (await UserAdmin.Send(sso, HttpMethod.Get, "/api/admin/rules")).StatusCode);
            var (again, sameId) = await UserAdmin.SsoUser(_app, claims);
            Assert.Equal(id, sameId);
            Assert.Equal(HttpStatusCode.OK, (await UserAdmin.Send(again, HttpMethod.Get, "/api/admin/rules")).StatusCode);
        }
        finally { _app.Clock.Now = DateTimeOffset.UtcNow; }
    }
}

/// <summary>A list that shuts out a user with a role asks for confirmation first.</summary>
[Collection(WebCollection.Name)]
public class AccessWarningTests : IClassFixture<SsoApp>
{
    private readonly SsoApp _app;
    public AccessWarningTests(SsoApp app) => _app = app;

    [Fact]
    public async Task Leaving_out_the_organisation_of_a_user_with_a_role_asks_first()
    {
        var (_, id) = await UserAdmin.SsoUser(_app, UserAdmin.Claims("ZZwaarschuw0AAECAwQ=", "Organisatie A"));
        var admin = await AdminSession.LoginAsync(_app, "waarschuwbeheer");
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(admin, id, Roles.Desk)).StatusCode);

        // A list with that organisation: no question.
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.Send(admin, HttpMethod.Put, "/api/admin/access", new { allowedOrganizations = new[] { "organisatie a", "Organisatie B" } })).StatusCode);
        // Without it: a warning with the users, nothing saved.
        var ask = await UserAdmin.Send(admin, HttpMethod.Put, "/api/admin/access", new { allowedOrganizations = new[] { "Organisatie B" } });
        Assert.Equal(HttpStatusCode.Conflict, ask.StatusCode);
        var body = (await ask.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("ExcludesRoles", (string)body["error"]!);
        Assert.Contains(AccessTexts.ExcludedUser("Collega ZZwa", Roles.Desk, "Organisatie A"), body["users"]!.AsArray().Select(u => (string)u!));
        var current = (await (await UserAdmin.Send(admin, HttpMethod.Get, "/api/admin/access")).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(2, current["allowedOrganizations"]!.AsArray().Count);
        // With confirmation: saved.
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.Send(admin, HttpMethod.Put, "/api/admin/access", new { allowedOrganizations = new[] { "Organisatie B" }, confirmExclusion = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.Send(admin, HttpMethod.Put, "/api/admin/access", new { allowedOrganizations = Array.Empty<string>() })).StatusCode);
    }
}
