using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using DeskSlot.Core;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>The made-up provider advertises an end_session_endpoint (as ADFS and Entra ID do).</summary>
public class SsoSignOutApp : SsoApp
{
    protected override bool WithEndSession => true;
}

/// <summary>The same, with "Ook afmelden bij de aanbieder" switched off (Oidc:ProviderSignOut=false).</summary>
public sealed class SsoSignOutOffApp : SsoSignOutApp
{
    protected override Dictionary<string, string> More => new() { ["Oidc__ProviderSignOut"] = "false" };
}

/// <summary>For the SSO tab: the setting is changed there, so this app has its own database.</summary>
public sealed class SsoSignOutPortalApp : SsoSignOutApp { }

/// <summary>
/// A provider whose discovery document can fail or hang after the sign-in: a configuration manager instead of a fixed
/// configuration, and a short time-out for signing out.
/// </summary>
public sealed class SsoSignOutUnreachableApp : SsoSignOutApp
{
    public SwitchableConfiguration Switch { get; } = new();

    protected override void ConfigureProvider(OpenIdConnectOptions o)
    {
        Switch.Configuration = Provider.Configuration();
        o.Configuration = null;
        o.ConfigurationManager = Switch;
    }

    protected override void MoreServices(IServiceCollection s) =>
        s.AddSingleton(sp => new SsoSignOut(sp.GetRequiredService<SsoRuntime>(), sp.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>(),
            sp.GetRequiredService<ILoggerFactory>(), sp.GetRequiredService<TimeProvider>()) { Timeout = TimeSpan.FromMilliseconds(300) });

    public sealed class SwitchableConfiguration : IConfigurationManager<OpenIdConnectConfiguration>
    {
        public enum Mode { Up, Down, Hang }
        public Mode State { get; set; }
        public OpenIdConnectConfiguration Configuration { get; set; } = new();

        public Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancel) => State switch
        {
            Mode.Down => throw new HttpRequestException("Geen verbinding met de aanbieder (proef)."),
            Mode.Hang => Task.Delay(Timeout.Infinite, cancel).ContinueWith(_ => Configuration, TaskScheduler.Default),
            _ => Task.FromResult(Configuration)
        };

        public void RequestRefresh() { }
    }
}

internal static class SignOutFlow
{
    public static Dictionary<string, object> Claims(string key, string extra = "") => new()
    {
        ["sub"] = "pairwise-" + key, ["objectguid"] = key, ["name"] = "Collega " + key, ["email"] = "collega@voorbeeld.nl",
        ["company"] = "Voorbeeldorganisatie", ["samaccountname"] = "collega",
        // A long claim (for example many groups) makes the id_token large.
        ["groups"] = extra
    };

    public static async Task<(HttpClient Client, HttpResponseMessage Callback)> SignInAsync(SsoApp app, Dictionary<string, object> claims)
    {
        var client = SsoFlow.Client(app);
        var callback = await SsoFlow.RoundTripAsync(app, client, claims);
        Assert.Equal("/", callback.Headers.Location!.OriginalString);
        return (client, callback);
    }

    public static async Task<(HttpResponseMessage Response, JsonObject Body)> LogoutAsync(HttpClient client, string path = "/api/sso/logout", object? body = null)
    {
        var r = await client.SendAsync(Limits.Request(HttpMethod.Post, path, body ?? new { }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (r, (await r.Content.ReadFromJsonAsync<JsonObject>())!);
    }

    /// <summary>The cookies of a response as name and value (only the part before the first ";").</summary>
    public static Dictionary<string, string> SetCookies(HttpResponseMessage r) =>
        (r.Headers.TryGetValues("Set-Cookie", out var values) ? values : Array.Empty<string>())
            .Select(v => v.Split(';', 2)[0].Split('=', 2)).GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.Last().ElementAtOrDefault(1) ?? "");

    /// <summary>The session cookie sp_user put together again (also from chunks) and opened with the keys of the app.</summary>
    public static AuthenticationTicket Ticket(AppFactory app, Dictionary<string, string> cookies)
    {
        var value = cookies[UserSession.CookieName];
        if (value.StartsWith("chunks-", StringComparison.Ordinal))
            value = string.Concat(Enumerable.Range(1, int.Parse(value["chunks-".Length..])).Select(i => cookies[$"{UserSession.CookieName}C{i}"]));
        var format = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(UserSession.Scheme).TicketDataFormat;
        return format.Unprotect(Uri.UnescapeDataString(value))!;
    }

    public static async Task<JsonObject> OptionsAsync(HttpClient client) =>
        (await (await client.GetAsync("/api/sign-in-options")).Content.ReadFromJsonAsync<JsonObject>())!;

    public static async Task<bool> SignedInAsync(HttpClient client) =>
        (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/me"))).StatusCode == HttpStatusCode.OK;
}

/// <summary>Signing out at the provider: end_session_endpoint from the discovery document.</summary>
[Collection(WebCollection.Name)]
public class SsoSignOutTests : IClassFixture<SsoSignOutApp>
{
    private readonly SsoSignOutApp _app;
    public SsoSignOutTests(SsoSignOutApp app) => _app = app;

    [Fact]
    public async Task Signing_out_ends_the_app_session_and_sends_the_browser_to_the_end_session_endpoint()
    {
        var (client, callback) = await SignOutFlow.SignInAsync(_app, SignOutFlow.Claims("AAECAwQFBgcICQoLDA0UAQ=="));
        var idToken = _app.Provider.LastIdToken!;
        // The id_token is kept in the session cookie, encrypted with the keys of the app (not readable as such).
        var cookies = SignOutFlow.SetCookies(callback);
        Assert.DoesNotContain(idToken, cookies[UserSession.CookieName]);
        Assert.Equal(idToken, SignOutFlow.Ticket(_app, cookies).Properties.GetTokenValue(UserSession.IdTokenName));

        var (logout, body) = await SignOutFlow.LogoutAsync(client);
        Assert.Equal("provider", (string)body["outcome"]!);
        var redirect = new Uri((string)body["redirect"]!);
        Assert.Equal(FakeIdentityProvider.EndSession, redirect.GetLeftPart(UriPartial.Path));
        var query = SsoFlow.Query(redirect);
        Assert.Equal(idToken, query["id_token_hint"]);
        Assert.Equal(FakeIdentityProvider.ClientId, query["client_id"]);
        Assert.Equal("https://localhost/", query["post_logout_redirect_uri"]);
        Assert.Equal(3, query.Count);   // nothing else is sent to the provider

        // The session of the app is already gone, before the browser reaches the provider.
        Assert.False(await SignOutFlow.SignedInAsync(client));
        Assert.Contains("expires=Thu, 01 Jan 1970", logout.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(UserSession.CookieName + "=")));
        var options = await SignOutFlow.OptionsAsync(client);
        Assert.True((bool)options["signedOut"]!);
        Assert.Equal("provider", (string)options["signedOutNote"]!);
    }

    [Fact]
    public async Task The_address_after_signing_out_is_fixed_and_never_comes_from_the_request()
    {
        var (client, _) = await SignOutFlow.SignInAsync(_app, SignOutFlow.Claims("AAECAwQFBgcICQoLDA0UAg=="));
        var (_, body) = await SignOutFlow.LogoutAsync(client,
            "/api/sso/logout?post_logout_redirect_uri=https%3A%2F%2Fandere.voorbeeld.nl%2F&returnUrl=%2F%2Fandere.voorbeeld.nl",
            new { postLogoutRedirectUri = "https://andere.voorbeeld.nl/", returnUrl = "https://andere.voorbeeld.nl/", redirect = "https://andere.voorbeeld.nl/" });
        var redirect = (string)body["redirect"]!;
        Assert.DoesNotContain("andere.voorbeeld.nl", redirect);
        Assert.Equal("https://localhost/", SsoFlow.Query(new Uri(redirect))["post_logout_redirect_uri"]);
    }

    [Fact]
    public async Task Signing_out_cannot_be_triggered_from_another_site()
    {
        var (client, _) = await SignOutFlow.SignInAsync(_app, SignOutFlow.Claims("AAECAwQFBgcICQoLDA0UAw=="));
        // A link (GET) is no sign-out, and a form post from elsewhere lacks the own header: the CSRF check refuses it.
        Assert.NotEqual(HttpStatusCode.OK, (await client.GetAsync("/api/sso/logout")).StatusCode);
        var crossSite = new HttpRequestMessage(HttpMethod.Post, "/api/sso/logout") { Content = new FormUrlEncodedContent(new Dictionary<string, string>()) };
        crossSite.Headers.Add("Origin", "https://andere.voorbeeld.nl");
        crossSite.Headers.Add("Sec-Fetch-Site", "cross-site");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(crossSite)).StatusCode);
        Assert.True(await SignOutFlow.SignedInAsync(client));
    }

    [Fact]
    public async Task An_expired_session_only_signs_out_of_the_app_and_says_so_clearly()
    {
        var (client, _) = await SignOutFlow.SignInAsync(_app, SignOutFlow.Claims("AAECAwQFBgcICQoLDA0UBA=="));
        _app.Clock.Now = _app.Clock.Now.AddHours(OidcSettings.DefaultSessionHours).AddMinutes(1);
        try
        {
            var (logout, body) = await SignOutFlow.LogoutAsync(client);
            Assert.Equal("app", (string)body["outcome"]!);
            Assert.Null(body["redirect"]);
            Assert.Contains("expires=Thu, 01 Jan 1970", logout.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(UserSession.CookieName + "=")));
            Assert.Equal("app", (string)(await SignOutFlow.OptionsAsync(client))["signedOutNote"]!);
        }
        finally { _app.Clock.Now = DateTimeOffset.UtcNow; }
    }

    [Fact]
    public async Task A_large_id_token_is_kept_in_chunks_and_every_chunk_is_removed_at_signing_out()
    {
        var (client, callback) = await SignOutFlow.SignInAsync(_app, SignOutFlow.Claims("AAECAwQFBgcICQoLDA0UBQ==", new string('g', 2200)));
        var idToken = _app.Provider.LastIdToken!;
        Assert.InRange(idToken.Length, 3000, OidcSignOut.MaxIdTokenLength);
        var cookies = SignOutFlow.SetCookies(callback);
        Assert.StartsWith("chunks-", cookies[UserSession.CookieName]);   // split by ASP.NET
        var chunks = int.Parse(cookies[UserSession.CookieName]["chunks-".Length..]);
        Assert.True(chunks >= 2);
        Assert.Equal(idToken, SignOutFlow.Ticket(_app, cookies).Properties.GetTokenValue(UserSession.IdTokenName));
        Assert.True(await SignOutFlow.SignedInAsync(client));   // the browser sends the chunks back and they are read

        var (logout, body) = await SignOutFlow.LogoutAsync(client);
        Assert.Equal(idToken, SsoFlow.Query(new Uri((string)body["redirect"]!))["id_token_hint"]);
        var removed = logout.Headers.GetValues("Set-Cookie").Where(c => c.Contains("expires=Thu, 01 Jan 1970")).Select(c => c.Split('=', 2)[0]).ToHashSet();
        Assert.Contains(UserSession.CookieName, removed);
        foreach (var i in Enumerable.Range(1, chunks)) Assert.Contains($"{UserSession.CookieName}C{i}", removed);
        Assert.False(await SignOutFlow.SignedInAsync(client));
    }

    [Fact]
    public async Task An_id_token_above_the_limit_is_not_kept_the_sign_in_works_and_signing_out_goes_without_hint()
    {
        var (client, callback) = await SignOutFlow.SignInAsync(_app, SignOutFlow.Claims("AAECAwQFBgcICQoLDA0UBg==", new string('g', 4000)));
        var idToken = _app.Provider.LastIdToken!;
        Assert.True(idToken.Length > OidcSignOut.MaxIdTokenLength);
        Assert.True(await SignOutFlow.SignedInAsync(client));
        Assert.Null(SignOutFlow.Ticket(_app, SignOutFlow.SetCookies(callback)).Properties.GetTokenValue(UserSession.IdTokenName));
        // One log line, without the token or personal data.
        var lines = _app.Logs.Lines.Where(l => l.Message == OidcTexts.LogIdTokenTooLarge).ToList();
        Assert.Single(lines);
        Assert.DoesNotContain(_app.Logs.Lines, l => l.Message.Contains(idToken[..40]) || l.Message.Contains("collega@voorbeeld.nl"));

        var (_, body) = await SignOutFlow.LogoutAsync(client);
        var query = SsoFlow.Query(new Uri((string)body["redirect"]!));
        Assert.False(query.ContainsKey("id_token_hint"));
        Assert.Equal(FakeIdentityProvider.ClientId, query["client_id"]);
        Assert.Equal("https://localhost/", query["post_logout_redirect_uri"]);
    }

    [Fact]
    public async Task The_local_emergency_account_keeps_its_own_sign_out()
    {
        var admin = await AdminSession.LoginAsync(_app, "noodaccountafmelden");
        // The SSO sign-out without an SSO session: only the cookies of the app, never to the provider.
        var (_, body) = await SignOutFlow.LogoutAsync(admin);
        Assert.Equal("app", (string)body["outcome"]!);
        Assert.Null(body["redirect"]);
        // The local sign-out is unchanged: the admin session ends, nothing goes to the provider.
        var local = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/logout", new { }, AdminSession.Address));
        Assert.Equal(HttpStatusCode.OK, local.StatusCode);
        Assert.DoesNotContain("redirect", await local.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/auth/me", address: AdminSession.Address))).StatusCode);
    }

    [Fact]
    public async Task A_test_user_only_signs_out_of_the_app()
    {
        var client = SsoFlow.Client(_app);
        var request = Limits.Request(HttpMethod.Post, "/api/sso/logout", new { });
        request.Headers.Add("Cookie", $"{DevUserProvider.Cookie}=USER1");
        var body = (await (await client.SendAsync(request)).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("app", (string)body["outcome"]!);
        Assert.Null(body["redirect"]);
    }
}

/// <summary>A provider without end_session_endpoint: signing out works as before (only the app), with a clear note.</summary>
[Collection(WebCollection.Name)]
public class SsoSignOutUnsupportedTests : IClassFixture<SsoApp>
{
    private readonly SsoApp _app;
    public SsoSignOutUnsupportedTests(SsoApp app) => _app = app;

    [Fact]
    public async Task Without_an_endpoint_nothing_is_kept_and_only_the_app_signs_out()
    {
        var (client, callback) = await SignOutFlow.SignInAsync(_app, SignOutFlow.Claims("AAECAwQFBgcICQoLDA0UCA=="));
        Assert.Null(SignOutFlow.Ticket(_app, SignOutFlow.SetCookies(callback)).Properties.GetTokenValue(UserSession.IdTokenName));
        var (_, body) = await SignOutFlow.LogoutAsync(client);
        Assert.Equal("unsupported", (string)body["outcome"]!);
        Assert.Null(body["redirect"]);
        Assert.False(await SignOutFlow.SignedInAsync(client));
        Assert.Equal("unsupported", (string)(await SignOutFlow.OptionsAsync(client))["signedOutNote"]!);
    }
}

/// <summary>"Ook afmelden bij de aanbieder" off: the endpoint exists, but only the app signs out and nothing is kept.</summary>
[Collection(WebCollection.Name)]
public class SsoSignOutOffTests : IClassFixture<SsoSignOutOffApp>
{
    private readonly SsoSignOutOffApp _app;
    public SsoSignOutOffTests(SsoSignOutOffApp app) => _app = app;

    [Fact]
    public async Task With_the_setting_off_only_the_app_signs_out()
    {
        var (client, callback) = await SignOutFlow.SignInAsync(_app, SignOutFlow.Claims("AAECAwQFBgcICQoLDA0UCQ=="));
        Assert.Null(SignOutFlow.Ticket(_app, SignOutFlow.SetCookies(callback)).Properties.GetTokenValue(UserSession.IdTokenName));
        var (_, body) = await SignOutFlow.LogoutAsync(client);
        Assert.Equal("app", (string)body["outcome"]!);
        Assert.Null(body["redirect"]);
        Assert.False(await SignOutFlow.SignedInAsync(client));
    }
}

/// <summary>A provider that cannot be reached at signing out: the app signs out anyway, quickly, with a clear note.</summary>
[Collection(WebCollection.Name)]
public class SsoSignOutUnreachableTests : IClassFixture<SsoSignOutUnreachableApp>
{
    private readonly SsoSignOutUnreachableApp _app;
    public SsoSignOutUnreachableTests(SsoSignOutUnreachableApp app) => _app = app;

    [Theory]
    [InlineData(SsoSignOutUnreachableApp.SwitchableConfiguration.Mode.Down, "AAECAwQFBgcICQoLDA0UCg==")]
    [InlineData(SsoSignOutUnreachableApp.SwitchableConfiguration.Mode.Hang, "AAECAwQFBgcICQoLDA0UCw==")]
    public async Task The_app_signs_out_and_shows_a_clear_note(SsoSignOutUnreachableApp.SwitchableConfiguration.Mode mode, string key)
    {
        _app.Switch.State = SsoSignOutUnreachableApp.SwitchableConfiguration.Mode.Up;
        var (client, _) = await SignOutFlow.SignInAsync(_app, SignOutFlow.Claims(key));
        _app.Switch.State = mode;
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var (_, body) = await SignOutFlow.LogoutAsync(client);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10));   // never hangs
            Assert.Equal("unavailable", (string)body["outcome"]!);
            Assert.Null(body["redirect"]);
            Assert.False(await SignOutFlow.SignedInAsync(client));
            Assert.Equal("unavailable", (string)(await SignOutFlow.OptionsAsync(client))["signedOutNote"]!);
        }
        finally { _app.Switch.State = SsoSignOutUnreachableApp.SwitchableConfiguration.Mode.Up; }
    }
}

/// <summary>The SSO tab: the setting, its audit line and direct effect, the fixed addresses and the connection test.</summary>
[Collection(WebCollection.Name)]
public class SsoSignOutPortalTests : IClassFixture<SsoSignOutPortalApp>
{
    private readonly SsoSignOutPortalApp _app;
    public SsoSignOutPortalTests(SsoSignOutPortalApp app) => _app = app;

    [Fact]
    public async Task The_tab_shows_both_addresses_and_the_test_checks_the_endpoint()
    {
        var admin = await AdminSession.LoginAsync(_app, "ssoafmeldadressen");
        var state = await SsoPortal.State(admin);
        Assert.Equal("https://localhost/signin-oidc", (string)state["callbackUrl"]!);
        Assert.Equal("https://localhost/", (string)state["postLogoutUrl"]!);
        Assert.True((bool)state["options"]!["providerSignOut"]!);   // on by default

        var test = await SsoPortal.Test(admin);
        Assert.True((bool)test["ok"]!);
        var steps = test["steps"]!.AsArray().Select(s => s!.AsObject()).ToDictionary(s => (string)s["name"]!);
        Assert.Equal("Ok", (string)steps[SsoPortalTexts.StepEndSession]["status"]!);
        Assert.Equal("Ok", (string)steps[SsoPortalTexts.StepPostLogout]["status"]!);
        Assert.Equal(SsoPortalTexts.PostLogoutKnown("https://localhost/"), (string)steps[SsoPortalTexts.StepPostLogout]["text"]!);
        Assert.True((bool)(await SsoPortal.State(admin))["endSession"]!);
    }

    [Fact]
    public async Task Switching_the_setting_off_writes_an_audit_line_and_works_at_once()
    {
        var admin = await AdminSession.LoginAsync(_app, "ssoafmeldinstelling");
        await SsoPortal.EnableAsync(admin);
        var options = JsonSerializer.SerializeToNode(SsoPortal.Options(true))!.AsObject();
        options["providerSignOut"] = false;
        Assert.Equal(HttpStatusCode.OK, (await SsoPortal.Save(admin, options)).StatusCode);
        Assert.False((bool)(await SsoPortal.State(admin))["options"]!["providerSignOut"]!);
        Assert.Contains(await SsoPortal.Audit(_app), a => a.Action == AuditTexts.SsoChangedText && a.Details.Contains("afmelden bij de aanbieder: aan → uit"));

        // Without a restart: the next sign-in keeps no id_token, and signing out stays in the app.
        var (client, callback) = await SignOutFlow.SignInAsync(_app, SignOutFlow.Claims("AAECAwQFBgcICQoLDA0UDA=="));
        Assert.Null(SignOutFlow.Ticket(_app, SignOutFlow.SetCookies(callback)).Properties.GetTokenValue(UserSession.IdTokenName));
        var (_, body) = await SignOutFlow.LogoutAsync(client);
        Assert.Equal("app", (string)body["outcome"]!);

        options["providerSignOut"] = true;
        Assert.Equal(HttpStatusCode.OK, (await SsoPortal.Save(admin, options)).StatusCode);
        Assert.Contains(await SsoPortal.Audit(_app), a => a.Action == AuditTexts.SsoChangedText && a.Details.Contains("afmelden bij de aanbieder: uit → aan"));
        var (again, _) = await SignOutFlow.SignInAsync(_app, SignOutFlow.Claims("AAECAwQFBgcICQoLDA0UDQ=="));
        Assert.Equal("provider", (string)(await SignOutFlow.LogoutAsync(again)).Body["outcome"]!);
    }
}

/// <summary>A provider without end_session_endpoint on the SSO tab: the test and the tab say so.</summary>
[Collection(WebCollection.Name)]
public class SsoSignOutUnsupportedPortalTests : IClassFixture<SsoPortalApp>
{
    private readonly SsoPortalApp _app;
    public SsoSignOutUnsupportedPortalTests(SsoPortalApp app) => _app = app;

    [Fact]
    public async Task The_test_warns_and_the_tab_knows_it()
    {
        var admin = await AdminSession.LoginAsync(_app, "ssogeenafmelden");
        Assert.Null((await SsoPortal.State(admin))["endSession"]);   // not tested yet
        var test = await SsoPortal.Test(admin);
        Assert.True((bool)test["ok"]!);   // a warning, not a failure
        var steps = test["steps"]!.AsArray().Select(s => s!.AsObject()).ToDictionary(s => (string)s["name"]!);
        Assert.Equal("Warning", (string)steps[SsoPortalTexts.StepEndSession]["status"]!);
        Assert.Equal(SsoPortalTexts.NoEndSession, (string)steps[SsoPortalTexts.StepEndSession]["text"]!);
        Assert.Equal("NotRun", (string)steps[SsoPortalTexts.StepPostLogout]["status"]!);
        Assert.False((bool)(await SsoPortal.State(admin))["endSession"]!);
    }
}
