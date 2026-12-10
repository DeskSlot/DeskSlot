using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>
/// A made-up identity provider for the sign-in with OpenID Connect: the discovery document is given directly (so the
/// app fetches nothing), and the token endpoint answers with an id_token signed by a test key. Only the app side of
/// the flow is tested; what a real provider (ADFS, Entra ID) sends is only visible in a test environment with that provider.
/// </summary>
public sealed class FakeIdentityProvider : HttpMessageHandler
{
    public const string Issuer = "https://idp.voorbeeld.nl/adfs";
    public const string ClientId = "deskslot-test";
    /// <summary>Made up for the tests; the tests check it never appears in the logs, the audit log or a page.</summary>
    public const string ClientSecret = "Proef-clientgeheim-dat-nergens-mag-staan-7Q2";
    public const string AccessToken = "proef-access-token-mag-niet-op-de-pagina";

    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "proefsleutel" };

    /// <summary>The claims of the next id_token (besides iss, aud, iat, nbf, exp, nonce and at_hash).</summary>
    public Dictionary<string, object> Claims { get; set; } = new();
    public string? LastIdToken { get; private set; }
    public string? LastTokenRequest { get; private set; }
    public string? Nonce { get; set; }

    /// <summary>The end_session_endpoint, only advertised with AdvertiseEndSession.</summary>
    public const string EndSession = Issuer + "/oauth2/logout";
    public bool AdvertiseEndSession { get; set; }

    public string Discovery => JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["issuer"] = Issuer, ["authorization_endpoint"] = Issuer + "/oauth2/authorize", ["token_endpoint"] = Issuer + "/oauth2/token",
        ["jwks_uri"] = Issuer + "/discovery/keys", ["response_types_supported"] = new[] { "code", "id_token" },
        ["code_challenge_methods_supported"] = new[] { "plain", "S256" }
    }.Concat(AdvertiseEndSession ? new Dictionary<string, object> { ["end_session_endpoint"] = EndSession } : new()).ToDictionary());

    public OpenIdConnectConfiguration Configuration()
    {
        var c = new OpenIdConnectConfiguration
        {
            Issuer = Issuer,
            AuthorizationEndpoint = Issuer + "/oauth2/authorize",
            TokenEndpoint = Issuer + "/oauth2/token",
            EndSessionEndpoint = AdvertiseEndSession ? EndSession : null
        };
        c.SigningKeys.Add(_key);
        return c;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // The discovery document, for the connection test of the SSO tab.
        if (request.RequestUri!.AbsoluteUri == Issuer + "/.well-known/openid-configuration")
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Discovery, Encoding.UTF8, "application/json") };
        if (request.RequestUri!.AbsoluteUri != Issuer + "/oauth2/token") return new HttpResponseMessage(HttpStatusCode.NotFound);
        LastTokenRequest = await request.Content!.ReadAsStringAsync(cancellationToken);
        var claims = new Dictionary<string, object>(Claims) { ["nonce"] = Nonce!, ["at_hash"] = AtHash(AccessToken) };
        var now = DateTime.UtcNow;
        LastIdToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Audience = ClientId, IssuedAt = now, NotBefore = now, Expires = now.AddHours(1),
            Claims = claims, SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256)
        });
        var json = JsonSerializer.Serialize(new { id_token = LastIdToken, access_token = AccessToken, token_type = "Bearer", expires_in = 3600 });
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private static string AtHash(string token) => Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(token))[..16]);
}

/// <summary>Development, with all Oidc settings and the made-up provider; claim names as an organisation might set them.</summary>
public class SsoApp : AppFactory
{
    public FakeIdentityProvider Provider { get; } = new();
    /// <summary>The clock of the app (cookies, session length); starts at the real time.</summary>
    public TestClock Clock { get; } = new();

    public SsoApp() : base("Development") => Provider.AdvertiseEndSession = WithEndSession;
    protected SsoApp(string environment) : base(environment) => Provider.AdvertiseEndSession = WithEndSession;

    /// <summary>Whether the made-up provider advertises an end_session_endpoint; ADFS does.</summary>
    protected virtual bool WithEndSession => false;

    protected virtual Dictionary<string, string> Claims => new()
    {
        ["Oidc__Claims__Key"] = "objectguid", ["Oidc__Claims__Organisation"] = "company",
        ["Oidc__Claims__Username"] = "samaccountname", ["Oidc__Claims__Department"] = "department",
        ["Oidc__Claims__GivenName"] = "given_name"
    };

    /// <summary>Other Oidc settings for a variant (SignInMode, SessionHours).</summary>
    protected virtual Dictionary<string, string> More => new();

    protected override IReadOnlyDictionary<string, string> Variables => new Dictionary<string, string>(Claims.Concat(More))
    {
        ["Oidc__Authority"] = FakeIdentityProvider.Issuer,
        ["Oidc__ClientId"] = FakeIdentityProvider.ClientId,
        ["Oidc__ClientSecret"] = FakeIdentityProvider.ClientSecret,
        ["Oidc__Scopes"] = "openid profile email voorbeeldscope"
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<TimeProvider>(Clock);
            s.AddSingleton(new DeskSlot.Data.Sso.OidcConnectionTest(Provider));   // the test talks to the made-up provider
            s.Configure<OpenIdConnectOptions>(Sso.Scheme, o =>
            {
                ConfigureProvider(o);
                o.BackchannelHttpHandler = Provider;
            });
            MoreServices(s);
        });
    }

    /// <summary>The discovery document given directly (no network); a variant can give a configuration manager instead.</summary>
    protected virtual void ConfigureProvider(OpenIdConnectOptions o) => o.Configuration = Provider.Configuration();

    protected virtual void MoreServices(IServiceCollection s) { }
}

/// <summary>The same, but with the generic defaults (sub, email, name, no organisation).</summary>
public sealed class SsoDefaultsApp : SsoApp
{
    protected override Dictionary<string, string> Claims => new();
}

/// <summary>Production with all Oidc settings: in this step the sign-in stays off outside Development.</summary>
public sealed class SsoProductionApp : AppFactory
{
    public SsoProductionApp() : base("Production") { }

    protected override IReadOnlyDictionary<string, string> Variables => new Dictionary<string, string>
    {
        ["Oidc__Authority"] = FakeIdentityProvider.Issuer,
        ["Oidc__ClientId"] = FakeIdentityProvider.ClientId,
        ["Oidc__ClientSecret"] = FakeIdentityProvider.ClientSecret
    };
}

internal static class SsoFlow
{
    public static HttpClient Client(AppFactory app) =>
        app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    public static Dictionary<string, string> Query(Uri uri) => uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
        .Select(p => p.Split('=', 2)).ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1].Replace('+', ' ')));

    /// <summary>/sso/login, the provider (made up) sends the browser back; returns the answer to the return (a redirect).</summary>
    /// <param name="address">The client address of the return from the provider (test header); null: none.</param>
    public static async Task<HttpResponseMessage> RoundTripAsync(SsoApp app, HttpClient client, Dictionary<string, object> claims, string returnUrl = "/", string? address = null)
    {
        var start = await client.GetAsync("/sso/login?returnUrl=" + Uri.EscapeDataString(returnUrl));
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var query = Query(start.Headers.Location!);
        app.Provider.Claims = claims;
        app.Provider.Nonce = query["nonce"];
        using var back = new HttpRequestMessage(HttpMethod.Get, $"/signin-oidc?code=proefcode&state={Uri.EscapeDataString(query["state"])}");
        if (address is not null) back.Headers.Add(AppFactory.ClientAddressHeader, address);
        var callback = await client.SendAsync(back);
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        return callback;
    }

    /// <summary>The whole round trip: /sso/login, the provider (made up) sends the browser back, then /dev/claims.</summary>
    public static async Task<(HttpClient Client, HttpResponseMessage Callback, string Page)> SignInAsync(SsoApp app, Dictionary<string, object> claims,
        string expectedReturn = "/dev/claims")
    {
        var client = Client(app);
        var callback = await RoundTripAsync(app, client, claims, "/dev/claims");
        Assert.Equal(expectedReturn, callback.Headers.Location!.OriginalString);
        var page = await client.GetAsync("/dev/claims");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        return (client, callback, await page.Content.ReadAsStringAsync());
    }

    public static Dictionary<string, object> LabLikeClaims() => new()
    {
        ["sub"] = "pairwise-waarde-per-applicatie",
        ["email"] = "collega1@voorbeeld.nl",
        ["name"] = "Collega Een",
        ["upn"] = "collega1@voorbeeld.nl",
        ["windowsaccountname"] = "VOORBEELD\\collega1",
        ["objectguid"] = "AAECAwQFBgcICQoLDA0ODw==",
        ["company"] = "Voorbeeldorganisatie <b>&</b>",
        ["department"] = "AB/CD",
        ["samaccountname"] = "collega1"
    };
}

[Collection(WebCollection.Name)]
public class SsoTests : IClassFixture<SsoApp>
{
    private readonly SsoApp _app;
    public SsoTests(SsoApp app) => _app = app;

    [Fact]
    public async Task Login_sends_the_browser_to_the_provider_with_code_flow_pkce_and_the_configured_scopes()
    {
        var r = await SsoFlow.Client(_app).GetAsync("/sso/login");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        var location = r.Headers.Location!;
        Assert.StartsWith(FakeIdentityProvider.Issuer + "/oauth2/authorize?", location.AbsoluteUri);
        var q = SsoFlow.Query(location);
        Assert.Equal(FakeIdentityProvider.ClientId, q["client_id"]);
        Assert.Equal("code", q["response_type"]);
        // No form_post: ASP.NET leaves response_mode out for "query", which is the default of the code flow.
        Assert.False(q.ContainsKey("response_mode") && q["response_mode"] != "query");
        Assert.Equal("openid profile email voorbeeldscope", q["scope"]);
        Assert.Equal("S256", q["code_challenge_method"]);
        Assert.Equal("https://localhost/signin-oidc", q["redirect_uri"]);
        Assert.DoesNotContain(FakeIdentityProvider.ClientSecret, location.AbsoluteUri);
        // Correlation and nonce cookies: secure and Lax (ordinary return).
        var cookies = r.Headers.GetValues("Set-Cookie").ToList();
        Assert.Equal(2, cookies.Count);
        Assert.All(cookies, c => { Assert.Contains("secure", c); Assert.Contains("samesite=lax", c); Assert.Contains("httponly", c); });
    }

    [Theory]
    [InlineData("https://andere-site.voorbeeld.nl/")]
    [InlineData("//andere-site.voorbeeld.nl/")]
    [InlineData("/\\andere-site.voorbeeld.nl/")]
    [InlineData("http:/andere-site.voorbeeld.nl")]
    [InlineData("dev/claims")]
    [InlineData("")]
    public async Task Login_refuses_an_address_outside_this_site(string returnUrl)
    {
        var r = await SsoFlow.Client(_app).GetAsync("/sso/login?returnUrl=" + Uri.EscapeDataString(returnUrl));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Null(r.Headers.Location);
        Assert.Contains(OidcTexts.BadReturnUrlTitle, await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Over_http_both_pages_say_to_use_https()
    {
        var http = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://localhost"), AllowAutoRedirect = false });
        foreach (var path in new[] { "/sso/login", "/dev/claims" })
        {
            var r = await http.GetAsync(path);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Null(r.Headers.Location);
            Assert.Contains(OidcTexts.HttpsOnlyTitle, await r.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Without_sso_cookie_the_claims_page_sends_to_the_login()
    {
        var r = await SsoFlow.Client(_app).GetAsync("/dev/claims");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("/sso/login?returnUrl=%2Fdev%2Fclaims", r.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task The_claims_page_shows_all_claims_raw_and_the_configured_mapping()
    {
        var (_, callback, page) = await SsoFlow.SignInAsync(_app, SsoFlow.LabLikeClaims());

        // The token request carried the secret to the provider (only there), with the PKCE verifier.
        Assert.Contains("client_secret=" + Uri.EscapeDataString(FakeIdentityProvider.ClientSecret), _app.Provider.LastTokenRequest);
        Assert.Contains("code_verifier=", _app.Provider.LastTokenRequest);

        // Temporary cookie: secure, HttpOnly, Lax, and no expiry date (ends when the browser closes).
        var cookie = Assert.Single(callback.Headers.GetValues("Set-Cookie"), c => c.StartsWith(Sso.CookieName + "="));
        Assert.Contains("secure", cookie);
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=lax", cookie);
        Assert.DoesNotContain("expires=", cookie);

        // Raw claims with their original names, HTML-encoded.
        Assert.Contains("windowsaccountname", page);
        Assert.Contains("VOORBEELD\\collega1", page);
        Assert.Contains("AAECAwQFBgcICQoLDA0ODw==", page);
        Assert.Contains("Voorbeeldorganisatie &lt;b&gt;&amp;&lt;/b&gt;", page);
        Assert.DoesNotContain("<b>&</b>", page);
        Assert.Contains(FakeIdentityProvider.Issuer, page);
        Assert.Contains(FakeIdentityProvider.ClientId, page);
        Assert.Contains(OidcTexts.ExpiresLabel, page);
        Assert.Contains(" UTC)", page);
        // Mapping from the configuration: key objectguid, organisation company.
        Assert.Contains("<td>Gebruikerssleutel</td><td class=\"raw\">objectguid</td><td class=\"raw\">AAECAwQFBgcICQoLDA0ODw==</td>", page);
        Assert.Contains("<td>Organisatie</td><td class=\"raw\">company</td>", page);
        // Another key claim is configured: no warning about sub.
        Assert.DoesNotContain(OidcTexts.SubWarning, page);
        Assert.DoesNotContain(OidcTexts.KeyIsSub, page);
        // No tokens on the page.
        Assert.DoesNotContain(_app.Provider.LastIdToken!, page);
        Assert.DoesNotContain(FakeIdentityProvider.AccessToken, page);
        Assert.DoesNotContain(FakeIdentityProvider.ClientSecret, page);
    }

    [Fact]
    public async Task A_missing_claim_is_shown_as_not_found()
    {
        var claims = SsoFlow.LabLikeClaims();
        claims.Remove("company");
        claims.Remove("objectguid");
        var (_, _, page) = await SsoFlow.SignInAsync(_app, claims, Sso.RefusedUri(DeskSlot.Data.SsoRefusal.NoKey));
        Assert.Contains($"<td>Gebruikerssleutel</td><td class=\"raw\">objectguid</td><td class=\"raw\">{OidcTexts.NotFound}</td>", page);
        Assert.Contains($"<td>Organisatie</td><td class=\"raw\">company</td><td class=\"raw\">{OidcTexts.NotFound}</td>", page);
    }

    [Fact]
    public async Task The_sso_cookie_gives_no_access_to_anything_else()
    {
        var (client, _, _) = await SsoFlow.SignInAsync(_app, SsoFlow.LabLikeClaims());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/rules", address: AdminSession.Address))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/calendar", address: AdminSession.Address))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/auth/me", address: AdminSession.Address))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/privacy", address: AdminSession.Address))).StatusCode);
    }

    [Fact]
    public async Task The_local_admin_login_still_works_next_to_sso()
    {
        var admin = await AdminSession.LoginAsync(_app, "ssonaast");
        Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/rules", address: AdminSession.Address))).StatusCode);
        // The admin cookie does not open the claims page: that needs the sso cookie (the page sends to the login).
        var claims = await admin.GetAsync("/dev/claims");
        Assert.NotEqual(HttpStatusCode.OK, claims.StatusCode);
        Assert.DoesNotContain(OidcTexts.PageTitle, await claims.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_failed_sign_in_shows_a_fixed_sentence_with_the_moment_and_logs_the_technical_reason()
    {
        // The cookies of the site are gone between the start and the return (as when a user clears them
        // in the browser), so the handler gives "Correlation failed". That text belongs in the log, not on the page.
        var start = await SsoFlow.Client(_app).GetAsync("/sso/login?returnUrl=%2F");
        var state = SsoFlow.Query(start.Headers.Location!)["state"];
        var fresh = SsoFlow.Client(_app);

        var back = await fresh.GetAsync($"/signin-oidc?code=proefcode&state={Uri.EscapeDataString(state)}");
        var page = await back.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, back.StatusCode);
        Assert.Contains(OidcTexts.FailedTitle, page);
        Assert.Contains(System.Net.WebUtility.HtmlEncode(OidcTexts.Failed), page);
        Assert.Contains("Tijdstip: ", page);
        Assert.DoesNotContain("Correlation", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PKCE", page, StringComparison.Ordinal);
        var line = Assert.Single(_app.Logs.Lines, l => l.Category == "DeskSlot.Sso" && l.Message.Contains("Correlation failed", StringComparison.Ordinal));
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Warning, line.Level);
        // The page and the log line give the same moment, so the admin finds the line.
        var moment = System.Text.RegularExpressions.Regex.Match(page, @"Tijdstip: (\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})").Groups[1].Value;
        Assert.NotEqual("", moment);
        Assert.Contains(moment, line.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Claim_values_and_the_secret_never_reach_the_logs_or_the_audit_log()
    {
        await SsoFlow.SignInAsync(_app, SsoFlow.LabLikeClaims());
        var secret = new[] { FakeIdentityProvider.ClientSecret, FakeIdentityProvider.AccessToken, _app.Provider.LastIdToken! };
        var values = SsoFlow.LabLikeClaims().Values.Select(v => v.ToString()!).ToArray();
        var logs = _app.Logs.Lines.Select(l => l.Message).ToList();
        Assert.Contains(OidcTexts.LogOnFromConfiguration, logs);   // the portal is empty: the configuration gives the initial values
        foreach (var s in secret.Concat(values)) Assert.DoesNotContain(logs, l => l.Contains(s, StringComparison.Ordinal));

        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var audit = (await db.AuditLog.AsNoTracking().ToListAsync()).Select(a => a.Shown()).ToList();
        foreach (var s in secret.Concat(values))
            Assert.DoesNotContain(audit, a => (a.Who + a.Action + a.Details).Contains(s, StringComparison.Ordinal));
    }
}

[Collection(WebCollection.Name)]
public class SsoDefaultsTests : IClassFixture<SsoDefaultsApp>
{
    private readonly SsoDefaultsApp _app;
    public SsoDefaultsTests(SsoDefaultsApp app) => _app = app;

    [Fact]
    public async Task With_the_defaults_the_key_is_sub_and_no_organisation_is_needed()
    {
        var (_, _, page) = await SsoFlow.SignInAsync(_app, new Dictionary<string, object>
        {
            ["sub"] = "abc-123", ["email"] = "collega2@voorbeeld.nl", ["name"] = "Collega Twee"
        });
        Assert.Contains("<td>Gebruikerssleutel</td><td class=\"raw\">sub</td><td class=\"raw\">abc-123</td>", page);
        Assert.Contains("<td>E-mailadres</td><td class=\"raw\">email</td><td class=\"raw\">collega2@voorbeeld.nl</td>", page);
        Assert.Contains("<td>Naam</td><td class=\"raw\">name</td><td class=\"raw\">Collega Twee</td>", page);
        Assert.Contains($"<td>Organisatie</td><td class=\"raw\">-</td><td class=\"raw\">{OidcTexts.NotConfigured}</td>", page);
        Assert.Contains(OidcTexts.KeyIsSub, page);
        Assert.Contains(OidcTexts.SubWarning, page);
    }

    [Fact]
    public async Task Without_a_given_name_claim_set_the_given_name_is_never_stored()
    {
        // Oidc:Claims:GivenName empty = not used, even when the provider sends given_name.
        var (_, _, page) = await SsoFlow.SignInAsync(_app, new Dictionary<string, object>
        {
            ["sub"] = "abc-456", ["email"] = "collega3@voorbeeld.nl", ["name"] = "Drie, Collega", ["given_name"] = "Collega"
        });
        Assert.Contains($"<td>Voornaam (aanhef)</td><td class=\"raw\">-</td><td class=\"raw\">{OidcTexts.NotConfigured}</td>", page);
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.DisplayName == "Drie, Collega");
        Assert.Equal("", user.GivenName);
    }
}

/// <summary>Without the settings the app starts as before, and the new endpoints say that SSO is off.</summary>
[Collection(WebCollection.Name)]
public class SsoOffTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public SsoOffTests(DevelopmentApp app) => _app = app;

    [Fact]
    public async Task Without_settings_sso_is_off_and_the_app_works()
    {
        var client = SsoFlow.Client(_app);
        var login = await client.GetAsync("/sso/login");
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);
        var text = await login.Content.ReadAsStringAsync();
        Assert.Contains(OidcTexts.OffNotConfigured, text);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/dev/claims")).StatusCode);
        // Nothing registered for the callback either.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/signin-oidc?code=x&state=y")).StatusCode);
        Assert.Contains(OidcTexts.LogIncomplete(new[] { "Oidc:Authority", "Oidc:ClientId", "Oidc:ClientSecret" }), _app.Logs.Messages("DeskSlot.Sso"));
        // The app itself still works.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/organization")).StatusCode);
        var admin = await AdminSession.LoginAsync(_app, "zondersso");
        Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/rules", address: AdminSession.Address))).StatusCode);
    }
}

[Collection(WebCollection.Name)]
public class SsoProductionTests : IClassFixture<SsoProductionApp>
{
    private readonly SsoProductionApp _app;
    public SsoProductionTests(SsoProductionApp app) => _app = app;

    [Fact]
    public async Task Outside_development_the_claims_page_does_not_exist_and_the_secret_from_the_configuration_is_not_used()
    {
        var client = SsoFlow.Client(_app);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/dev/claims")).StatusCode);
        var login = await client.GetAsync("/sso/login");
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);
        // The secret from the configuration counts only in Development: here SSO is incomplete, so off.
        Assert.Contains(OidcTexts.OffNotConfigured, await login.Content.ReadAsStringAsync());
        Assert.Contains(OidcTexts.LogIncomplete(new[] { "Oidc:ClientSecret" }), _app.Logs.Messages("DeskSlot.Sso"));
        Assert.DoesNotContain(_app.Logs.Lines, l => l.Message.Contains(FakeIdentityProvider.ClientSecret, StringComparison.Ordinal));
    }
}

/// <summary>Development settings: https on 5443 next to http on 5080, and a store for dotnet user-secrets.</summary>
public class SsoProjectSettingsTests
{
    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DeskSlot.slnx"))) root = Path.GetDirectoryName(root)!;
        return root;
    }

    [Fact]
    public void Dotnet_run_uses_development_with_https_5443_and_http_5080()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "src", "DeskSlot.Web", "Properties", "launchSettings.json")));
        var first = doc.RootElement.GetProperty("profiles").EnumerateObject().First().Value;   // dotnet run takes the first profile
        Assert.Equal("Development", first.GetProperty("environmentVariables").GetProperty("ASPNETCORE_ENVIRONMENT").GetString());
        Assert.Equal(new[] { "https://localhost:5443", "http://localhost:5080" }, first.GetProperty("applicationUrl").GetString()!.Split(';'));
    }

    [Fact]
    public void The_web_project_has_a_user_secrets_store_and_no_oidc_values_in_appsettings()
    {
        Assert.Matches("<UserSecretsId>[0-9a-f-]{36}</UserSecretsId>", File.ReadAllText(Path.Combine(Root(), "src", "DeskSlot.Web", "DeskSlot.Web.csproj")));
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), "src", "DeskSlot.Web"), "appsettings*.json"))
            Assert.DoesNotContain("Oidc", File.ReadAllText(file));
    }
}

/// <summary>The warning about sub (pairwise at some providers) appears only while the key claim is sub.</summary>
public class SsoClaimsPageTests
{
    private static readonly (string, string)[] Claims = { ("sub", "abc"), ("http://schemas.voorbeeld.nl/claims/objectguid", "AAECAwQFBgcICQoLDA0ODw==") };

    [Fact]
    public void With_the_default_key_sub_the_page_warns()
    {
        var page = Sso.ClaimsBody(Claims, new OidcClaimMap());
        Assert.Contains(OidcTexts.SubWarning, page);
        Assert.Contains(OidcTexts.KeyIsSub, page);
    }

    [Fact]
    public void With_another_key_claim_the_page_does_not_warn_about_sub()
    {
        var page = Sso.ClaimsBody(Claims, new OidcClaimMap { Key = "http://schemas.voorbeeld.nl/claims/objectguid" });
        Assert.DoesNotContain(OidcTexts.SubWarning, page);
        Assert.DoesNotContain(OidcTexts.KeyIsSub, page);
        Assert.Contains("AAECAwQFBgcICQoLDA0ODw==", page);
    }
}