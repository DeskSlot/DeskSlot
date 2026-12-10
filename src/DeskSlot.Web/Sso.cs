using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Web;

/// <summary>
/// Signing in with OpenID Connect: generic, from the discovery document of any
/// provider. An extra scheme next to the admin cookie: the default scheme (AdminCookie) and the policies stay as they
/// are. Its temporary cookie sp_sso (every claim of the id_token, for /dev/claims) is only set in Development
/// elsewhere the sign-in ends in OnTicketReceived with the session of the app (sp_user) only. The options come from SsoRuntime (admin portal, or the configuration as initial
/// values) and are built again after every change, without a restart.
/// </summary>
public static class Sso
{
    public const string Scheme = "Oidc";
    public const string CookieScheme = "OidcCookie";
    /// <summary>The temporary diagnostic cookie; only in Development.</summary>
    public const string CookieName = "sp_sso";
    public const string CallbackPath = "/signin-oidc";
    public const string LoginPath = "/sso/login";
    public const string ClaimsPath = "/dev/claims";
    public const string RefusedPath = "/sso/refused";
    private const string IdTokenItem = "DeskSlot.IdToken";

    /// <summary>
    /// The base of the addresses the provider must know (redirect URI, address after signing out): https and the host
    /// name the browser used, as the OpenID Connect handler builds its redirect URI. Never from a query or form value.
    /// </summary>
    public static string BaseUrl(HttpRequest r) => $"https://{r.Host}";

    /// <summary>The temporary cookie (Development only) ends after this time at the latest (and when the browser closes).</summary>
    public static readonly TimeSpan CookieLifetime = TimeSpan.FromHours(1);

    /// <summary>The Oidc settings from the configuration; the client secret only in Development.</summary>
    public static OidcSettings Read(IConfiguration configuration, bool isDevelopment) =>
        OidcSettings.From(key => key == "ClientSecret" && !isDevelopment ? null : configuration[$"{OidcSettings.Section}:{key}"]);

    /// <summary>Always registered; SsoRuntime removes the OpenID Connect scheme while SSO is off.</summary>
    public static void Add(AuthenticationBuilder auth)
    {
        auth.AddCookie(CookieScheme, o =>
        {
            o.Cookie.Name = CookieName;
            o.Cookie.HttpOnly = true;
            // Lax, not Strict: the browser comes back from the provider (another site) and is then sent on to /dev/claims.
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            o.ExpireTimeSpan = CookieLifetime;
            o.SlidingExpiration = false;
            o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
        });
        auth.AddOpenIdConnect(Scheme, _ => { });
        auth.Services.AddOptions<OpenIdConnectOptions>(Scheme).Configure<SsoRuntime>((o, sso) =>
        {
            var s = sso.Settings;
            o.Authority = s.Authority;   // the metadata comes from <Authority>/.well-known/openid-configuration
            o.ClientId = s.ClientId;
            o.ClientSecret = s.ClientSecret;
            o.ResponseType = "code";
            // Ordinary return (GET) instead of form_post, so the cookies can stay SameSite=Lax.
            o.ResponseMode = "query";
            o.UsePkce = s.UsePkce;
            o.Scope.Clear();
            foreach (var scope in s.Scopes) o.Scope.Add(scope);
            o.SignInScheme = CookieScheme;
            o.CallbackPath = CallbackPath;
            o.GetClaimsFromUserInfoEndpoint = false;   // the claims are in the id_token
            o.SaveTokens = false;                      // no tokens in the cookie
            o.MapInboundClaims = false;                // the original claim names, as the provider sends them
            o.ClaimActions.Clear();                    // keep every claim (also iss, aud, exp) for the development page
            o.CorrelationCookie.SameSite = SameSiteMode.Lax;
            o.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;
            o.NonceCookie.SameSite = SameSiteMode.Lax;
            o.NonceCookie.SecurePolicy = CookieSecurePolicy.Always;
            // The checked id_token, only for this request: SignInUserAsync may keep it for signing out.
            o.Events.OnTokenValidated = c =>
            {
                c.HttpContext.Items[IdTokenItem] = c.TokenEndpointResponse?.IdToken ?? c.ProtocolMessage?.IdToken;
                return Task.CompletedTask;
            };
            // After the token is checked: find or create the user of the app and start its session.
            o.Events.OnTicketReceived = async c =>
            {
                await SignInUserAsync(c, c.HttpContext.RequestServices.GetRequiredService<SsoRuntime>().Settings);
                // The temporary cookie sp_sso holds every claim of the id_token and is only for /dev/claims:
                // outside Development the handler stops here, so it never signs in to that cookie, and the browser
                // goes on to the return address (or the refusal page) itself.
                if (!c.HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment())
                {
                    c.HandleResponse();
                    c.Response.Headers.CacheControl = SecurityHeaders.ApiCacheControl;
                    c.Response.Redirect(c.ReturnUri is { Length: > 0 } r && OidcRules.IsLocalReturnUrl(r) ? r : "/");
                }
            };
            o.Events.OnRemoteFailure = async c =>
            {
                c.HandleResponse();
                await c.HttpContext.RequestServices.GetRequiredService<SsoUsers>().LogFailedAsync();
                // The reason is the message of the provider or of the token check (an IDX code, "Correlation failed"): it
                // goes only to the log, as a warning with the moment; the page has a fixed sentence with the same moment.
                // IdentityModel leaves personal data out of its messages; no tokens or claims are logged.
                var services = c.HttpContext.RequestServices;
                var moment = LocalTime.Format(services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime,
                    LocalTime.Zone(services.GetRequiredService<ISchedulingOptionsProvider>()), LocalTime.Seconds);
                var reason = c.Failure?.Message is { Length: > 0 } m ? m : OidcTexts.FailedUnknown;
                services.GetRequiredService<ILoggerFactory>().CreateLogger("DeskSlot.Sso")
                    .LogWarning("{Text}", OidcTexts.LogFailed(moment, c.Failure?.GetType().Name ?? OidcTexts.FailedUnknown, reason));
                await WritePage(c.Response, 400, OidcTexts.FailedTitle, P(OidcTexts.Failed) + P(OidcTexts.FailedMoment(moment)));
            };
        });
    }

    /// <summary>
    /// The user for this sign-in: found by (issuer, key value), created at the first sign-in, details updated. Without
    /// the key claim nobody gets a session of the app (in Development only the temporary diagnostic cookie, which gives no access).
    /// </summary>
    private static async Task SignInUserAsync(TicketReceivedContext c, OidcSettings s)
    {
        var claims = c.Principal!.Claims.Select(x => (x.Type, x.Value)).ToList();
        var users = c.HttpContext.RequestServices.GetRequiredService<SsoUsers>();
        // The provider is identified by the issuer of the checked token; the key value is opaque text.
        var provider = claims.Where(x => x.Type == OidcProtocolClaims.Issuer).Select(x => x.Value).FirstOrDefault() ?? s.Authority;
        var profile = s.Claims.Profile(claims);
        if (profile is null)
        {
            await users.LogRefusedAsync(SsoRefusal.NoKey, s.Claims);
            c.ReturnUri = RefusedUri(SsoRefusal.NoKey);
            return;
        }
        // The list of allowed organisations is read fresh, so a change in admin works at the next sign-in.
        var allowed = await c.HttpContext.RequestServices.GetRequiredService<AccessSettings>().GetAllowedAsync();
        var result = await users.SignInAsync(provider, profile, s.RequireEmail, allowed);
        if (result.Refusal != SsoRefusal.None || result.User is null)
        {
            await users.LogRefusedAsync(result.Refusal, s.Claims, profile.Organisation, result.User?.Id ?? "");
            c.ReturnUri = RefusedUri(result.Refusal);
            return;
        }
        var now = c.HttpContext.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var idToken = await c.HttpContext.RequestServices.GetRequiredService<SsoSignOut>()
            .TokenToKeepAsync(c.HttpContext.Items[IdTokenItem] as string, c.HttpContext.RequestAborted);
        await UserSession.SignInAsync(c.HttpContext, result.User, now, idToken);
        // The TOPdesk filter: the lookup starts now, so the tiles are ready when the page asks for them.
        await c.HttpContext.RequestServices.GetRequiredService<TopdeskAssets>().StartAtSignInAsync(result.User.Id, result.User.Username);
        // With a role with rights: an audit line, with whether the rights count from this address. At this
        // moment the session is new, so only the IP restriction can withhold them (the same rule as UserSession).
        if (AppUserRules.HasRights(result.User.Role))
            await users.LogPrivilegedSignInAsync(result.User, await UserSession.AddressAllowsRightsAsync(c.HttpContext));
    }

    /// <summary>The refusal page with the reason as a short code (no personal data in the address).</summary>
    public static string RefusedUri(SsoRefusal refusal) => $"{RefusedPath}?reden={refusal switch
    {
        SsoRefusal.NoEmail => "email",
        SsoRefusal.Organization => "organisatie",
        SsoRefusal.Blocked => "geblokkeerd",
        _ => "sleutel"
    }}";

    /// <summary>For the user page: which ways to sign in exist, and signing out (in the /api group: CSRF and limits apply).</summary>
    public static void MapApi(RouteGroupBuilder api, SsoRuntime sso)
    {
        api.MapGet("/sign-in-options", (HttpContext c, DevUserProvider dev) => Results.Ok(new
        {
            // Signed in with SSO (with or without rights): the admin page explains why there is no access.
            ssoSignedIn = UserSession.Current(c) is not null,
            ssoAdminUrl = $"{LoginPath}?returnUrl=%2Fadmin%2F",
            sso = sso.IsOn,
            ssoUrl = $"{LoginPath}?returnUrl=%2F",
            local = dev.IsAvailable,
            signedOut = c.Request.Cookies.ContainsKey(UserSession.SignedOutCookie),
            // How the last signing out ended (app, provider, unsupported, unavailable), for the note on the choice screen.
            signedOutNote = c.Request.Cookies[UserSession.SignedOutCookie] is { } note ? UserSession.SignedOutNote(note) : null
        }));
        // POST in the /api group: the CSRF check applies, so a link or form on another site cannot sign anyone out.
        api.MapPost("/sso/logout", async (HttpContext c, SsoSignOut signOut) =>
        {
            if (!sso.IsOn) return Results.NotFound();
            var r = await signOut.SignOutAsync(c);
            // The screen sends the browser to the provider when there is an address; otherwise the choice screen.
            return Results.Ok(new { outcome = OidcSignOut.CookieValue(r.Outcome), redirect = r.Redirect });
        });
    }

    /// <summary>The endpoints; /dev/claims exists only in Development (otherwise 404, as for any unknown address).</summary>
    public static void Map(WebApplication app, SsoRuntime sso)
    {
        app.MapGet(LoginPath, async (string? returnUrl, HttpContext c) =>
        {
            if (!sso.IsOn) { await WriteOff(c.Response); return; }
            if (!c.Request.IsHttps) { await WriteHttpsOnly(c.Response); return; }
            var target = returnUrl ?? "/";
            if (!OidcRules.IsLocalReturnUrl(target)) { await WritePage(c.Response, 400, OidcTexts.BadReturnUrlTitle, P(OidcTexts.BadReturnUrl)); return; }
            await c.ChallengeAsync(Scheme, new AuthenticationProperties { RedirectUri = target, IsPersistent = false });
        });

        app.MapGet(RefusedPath, async (string? reden, HttpContext c) =>
        {
            if (!sso.IsOn) { await WriteOff(c.Response); return; }
            var text = reden switch
            {
                "email" => OidcTexts.RefusedNoEmail,
                "organisatie" => OidcTexts.RefusedOrganization,
                "geblokkeerd" => OidcTexts.RefusedBlocked,
                _ => OidcTexts.RefusedNoKey
            };
            var hint = reden is null or "sleutel" or "email" && app.Environment.IsDevelopment() ? P(OidcTexts.RefusedDevHint, "hint") : "";
            await WritePage(c.Response, 403, OidcTexts.RefusedTitle, P(text) + hint);
        });

        if (!app.Environment.IsDevelopment()) return;
        app.MapGet(ClaimsPath, async (HttpContext c) =>
        {
            if (!sso.IsOn) { await WriteOff(c.Response); return; }
            if (!c.Request.IsHttps) { await WriteHttpsOnly(c.Response); return; }
            var result = await c.AuthenticateAsync(CookieScheme);
            if (!result.Succeeded || result.Principal is null)
            {
                c.Response.Headers.CacheControl = SecurityHeaders.ApiCacheControl;
                c.Response.Redirect($"{LoginPath}?returnUrl={Uri.EscapeDataString(ClaimsPath)}");
                return;
            }
            var claims = result.Principal.Claims.Select(x => (x.Type, x.Value)).ToList();
            await WritePage(c.Response, 200, OidcTexts.PageTitle, ClaimsBody(claims, sso.Settings.Claims));
        });
    }

    /// <summary>The page body: token values, the role mapping and every claim raw. Everything is HTML-encoded.</summary>
    public static string ClaimsBody(IReadOnlyList<(string Type, string Value)> claims, OidcClaimMap map)
    {
        string First(string type) => claims.Where(x => x.Type == type).Select(x => x.Value).FirstOrDefault() is { } v ? v : OidcTexts.NotPresent;
        var aud = claims.Where(x => x.Type == OidcProtocolClaims.Audience).Select(x => x.Value).ToList();
        var expRaw = First(OidcProtocolClaims.Expires);
        var exp = long.TryParse(expRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
            ? OidcTexts.ExpiresValue(expRaw, DateTimeOffset.FromUnixTimeSeconds(seconds).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
            : expRaw;

        var b = new StringBuilder();
        b.Append(P(OidcTexts.PageIntro, "hint"));
        b.Append(H2(OidcTexts.TokenHeading)).Append("<table><tbody>");
        Row(b, OidcTexts.IssuerLabel, First(OidcProtocolClaims.Issuer));
        Row(b, OidcTexts.AudienceLabel, aud.Count == 0 ? OidcTexts.NotPresent : string.Join(", ", aud));
        Row(b, OidcTexts.ExpiresLabel, exp);
        b.Append("</tbody></table>");

        b.Append(H2(OidcTexts.RolesHeading));
        // The warning only matters while the key is sub; with another key claim configured it would only confuse.
        if (map.Key == OidcClaimMap.DefaultKey) b.Append(P(OidcTexts.SubWarning, "warn")).Append(P(OidcTexts.KeyIsSub, "hint"));
        b.Append("<table><thead><tr>").Append(Th(OidcTexts.RoleColumn)).Append(Th(OidcTexts.ClaimColumn)).Append(Th(OidcTexts.ValueColumn)).Append("</tr></thead><tbody>");
        foreach (var r in map.Resolve(claims))
        {
            var value = r.ClaimType is null ? OidcTexts.NotConfigured
                : r.Values.Count == 0 ? OidcTexts.NotFound
                : r.Values[0] == "" ? OidcTexts.Empty : r.Values[0];
            var cell = Enc(value) + (r.Values.Count > 1 ? $"<br><span class=\"hint\">{Enc(OidcTexts.MoreValues(r.Values.Count))}</span>" : "");
            b.Append("<tr><td>").Append(Enc(OidcTexts.RoleName(r.Role))).Append("</td><td class=\"raw\">").Append(Enc(r.ClaimType ?? "-"))
                .Append("</td><td class=\"raw\">").Append(cell).Append("</td></tr>");
        }
        b.Append("</tbody></table>");

        b.Append(H2(OidcTexts.AllHeading));
        b.Append("<table><thead><tr>").Append(Th(OidcTexts.TypeColumn)).Append(Th(OidcTexts.RawValueColumn)).Append("</tr></thead><tbody>");
        foreach (var (type, value) in claims)
            b.Append("<tr><td class=\"raw\">").Append(Enc(type)).Append("</td><td class=\"raw\">").Append(Enc(value == "" ? OidcTexts.Empty : value)).Append("</td></tr>");
        b.Append("</tbody></table>");
        return b.ToString();
    }

    /// <summary>Too many sign-ins from this address in the last minute: a page, not JSON, because a browser opens it.</summary>
    public static Task WriteTooManyAsync(HttpResponse r) => WritePage(r, StatusCodes.Status429TooManyRequests, OidcTexts.TooManyTitle, P(OidcTexts.TooMany));

    private static Task WriteOff(HttpResponse r) => WritePage(r, 404, OidcTexts.OffTitle, P(OidcTexts.OffNotConfigured));

    // The cookies of this sign-in are Secure: over http they would never come back (and the return address would not match).
    private static Task WriteHttpsOnly(HttpResponse r) => WritePage(r, 400, OidcTexts.HttpsOnlyTitle, P(OidcTexts.HttpsOnly));

    private static async Task WritePage(HttpResponse r, int status, string title, string body)
    {
        r.StatusCode = status;
        r.ContentType = "text/html; charset=utf-8";
        r.Headers.CacheControl = SecurityHeaders.ApiCacheControl;   // claims are personal data: never in a cache
        var v = r.HttpContext.RequestServices.GetRequiredService<AssetVersions>();   // ?v= behind the own files
        await r.WriteAsync(
            "<!DOCTYPE html><html lang=\"nl\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
            $"<title>{Enc(title)}</title><link rel=\"stylesheet\" href=\"{v.Url("/css/tokens.css")}\"><link rel=\"stylesheet\" href=\"{v.Url("/css/site.css")}\">" +
            // The favicon: a fixed address, the server builds it.
            $"<link rel=\"icon\" href=\"{Favicon.Path}\" type=\"{Favicon.ContentType}\"></head>" +
            // The announcement banner, filled by the scripts (the policy allows no inline script).
            "<body><div id=\"notice\" class=\"notice\" hidden></div>" +
            $"<main class=\"admin-main\"><h1>{Enc(title)}</h1>{body}</main>" +
            $"<script src=\"{v.Url("/js/notice.js")}\"></script><script src=\"{v.Url("/js/notice-start.js")}\"></script></body></html>");
    }

    private static void Row(StringBuilder b, string label, string value) =>
        b.Append("<tr><th scope=\"row\">").Append(Enc(label)).Append("</th><td class=\"raw\">").Append(Enc(value)).Append("</td></tr>");

    private static string Enc(string s) => HtmlEncoder.Default.Encode(s);
    private static string P(string text, string? cls = null) => cls is null ? $"<p>{Enc(text)}</p>" : $"<p class=\"{cls}\">{Enc(text)}</p>";
    private static string H2(string text) => $"<h2>{Enc(text)}</h2>";
    private static string Th(string text) => $"<th scope=\"col\">{Enc(text)}</th>";
}
