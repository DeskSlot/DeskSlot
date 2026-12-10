using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Web;

/// <summary>
/// The session of the app for a user who signed in with SSO: its own cookie sp_user with only the
/// internal user id and the moment of signing in. It is not the default scheme, so it never counts for the admin
/// policies; it is read once per request by this middleware and then available through IUserProvider. On every
/// request the user must still exist and be allowed to sign in, and the session must be younger than Oidc:SessionHours.
/// </summary>
public static class UserSession
{
    public const string Scheme = "UserCookie";
    public const string CookieName = "sp_user";
    /// <summary>Set at signing out: the choice screen shows, also with SignInMode Automatic, until the next sign-in.</summary>
    public const string SignedOutCookie = "sp_signedout";
    public const string UserIdClaim = "uid";
    public const string LoginClaim = "login";
    /// <summary>A random id per sign-in, for the time-out without activity of a role with rights.</summary>
    public const string SessionIdClaim = "sid";
    private const string ItemKey = "DeskSlot.SsoUser";
    private const string RightsKey = "DeskSlot.SsoRights";
    /// <summary>Prefix of the name of an admin or desk user who signed in with SSO (audit "Who", with the internal id).</summary>
    public const string NamePrefix = AppUserRules.NamePrefix;

    /// <summary>
    /// The stable key of whoever is signed in to admin: for an SSO user the internal id, never
    /// the user name (that can change, and two forests can have the same one); for a local account its user name.
    /// Used by the limits per admin and for the previews that only their requester may see.
    /// </summary>
    public static string AdminKey(ClaimsPrincipal user) =>
        user.FindFirst(LocalAuth.SourceClaim)?.Value == SsoSource && user.FindFirst(UserIdClaim)?.Value is { Length: > 0 } uid
            ? "sso-id:" + uid
            : "local:" + (user.Identity?.Name ?? "").ToLowerInvariant();

    private const string IdTokenKey = "DeskSlot.SsoIdToken";
    /// <summary>The name of the id_token in the properties of the session cookie (encrypted with the cookie).</summary>
    public const string IdTokenName = "id_token";

    public static AppUser? Current(HttpContext c) => c.Items[ItemKey] as AppUser;

    /// <summary>The id_token kept in the valid session of this request, or null.</summary>
    public static string? CurrentIdToken(HttpContext c) => c.Items[IdTokenKey] as string;

    /// <summary>The value of the cookie sp_signedout as one of the known outcomes; any other value counts as "app".</summary>
    public static string SignedOutNote(string value) =>
        new[] { SignOutOutcome.Provider, SignOutOutcome.Unsupported, SignOutOutcome.Unavailable }.Select(OidcSignOut.CookieValue).Contains(value)
            ? value : OidcSignOut.CookieValue(SignOutOutcome.App);

    /// <summary>Always registered; the session length follows the settings in use (SsoRuntime builds the options again after a change).</summary>
    public static void Add(AuthenticationBuilder auth)
    {
        auth.AddCookie(Scheme, o =>
        {
            o.Cookie.Name = CookieName;
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;   // set on the return from the provider (another site)
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            o.SlidingExpiration = false;
            o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
            o.Events.OnValidatePrincipal = ValidateAsync;
        });
        auth.Services.AddOptions<CookieAuthenticationOptions>(Scheme).Configure<SsoRuntime>((o, sso) => o.ExpireTimeSpan = TimeSpan.FromHours(sso.Settings.SessionHours));
    }

    private static async Task ValidateAsync(CookieValidatePrincipalContext ctx)
    {
        var services = ctx.HttpContext.RequestServices;
        var settings = services.GetRequiredService<SsoRuntime>().Settings;
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var login = SessionLimit.Parse(ctx.Principal?.FindFirst(LoginClaim)?.Value);
        var id = ctx.Principal?.FindFirst(UserIdClaim)?.Value;
        // Too old, or the user no longer exists or may not sign in (blocked): the request is refused.
        var user = login is { } l && now - l <= TimeSpan.FromHours(settings.SessionHours) && now >= l && id is not null
            ? await services.GetRequiredService<SsoUsers>().FindActiveAsync(id) : null;
        // The organisation must still be allowed: a change of the list also ends running sessions.
        if (user is not null && !AccessRules.IsOrganizationAllowed(await services.GetRequiredService<AccessSettings>().GetAllowedAsync(), user.Organization))
            user = null;
        if (user is null)
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(Scheme);
            return;
        }
        ctx.HttpContext.Items[ItemKey] = user;
        ctx.HttpContext.Items[IdTokenKey] = ctx.Properties.GetTokenValue(IdTokenName);
        // Every request counts as activity; a session idle too long keeps its user session but loses its rights.
        var sessionId = ctx.Principal?.FindFirst(SessionIdClaim)?.Value;
        var active = sessionId is not null
            && services.GetRequiredService<SsoActivity>().Touch(sessionId, login!.Value, now, TimeSpan.FromMinutes(settings.IdleMinutes));
        // A role with rights comes from the database, never from the token, and counts only within
        // Oidc:PrivilegedSessionHours after signing in, without a pause longer than Oidc:IdleMinutes, and from an
        // address the IP restriction for admin allows.
        if (active && AppUserRules.HasRights(user.Role) && now - login!.Value <= TimeSpan.FromHours(settings.EffectivePrivilegedHours)
            && await AddressAllowsRightsAsync(ctx.HttpContext))
            ctx.HttpContext.Items[RightsKey] = RightsPrincipal(user, login.Value);
    }

    /// <summary>
    /// Does the address of this request fall within the IP restriction for admin (tab Instellingen)? The one rule for the
    /// rights of SSO users: at every request above, and at signing in for the audit line.
    /// </summary>
    public static async Task<bool> AddressAllowsRightsAsync(HttpContext c) =>
        IpRange.IsAllowed(LocalAuth.ClientIp(c), (await c.RequestServices.GetRequiredService<PortalSettings>().GetAsync()).AllowedRanges);

    /// <summary>
    /// The principal for the admin policies: the same claims as a local admin session (name, role, display), with the
    /// source "sso". Built per request and never stored in the cookie.
    /// </summary>
    private static ClaimsPrincipal RightsPrincipal(AppUser user, DateTime loginUtc) => new(new ClaimsIdentity(new[]
    {
        new Claim(ClaimTypes.Name, AppUserRules.AdminName(user.Username, user.Id)),
        new Claim(ClaimTypes.Role, user.Role),
        new Claim("display", user.DisplayName.Length > 0 ? user.DisplayName : user.Username ?? user.Id),
        new Claim(LocalAuth.SourceClaim, SsoSource),
        new Claim(LocalAuth.LoginClaim, SessionLimit.Format(loginUtc)),
        new Claim(UserIdClaim, user.Id)
    }, Scheme));

    public const string SsoSource = "sso";

    /// <summary>After a successful sign-in: the session of the app (never a role: SSO gives no admin or desk session).</summary>
    /// <param name="idToken">Kept encrypted in the cookie, only for signing out at the provider; null: nothing kept.</param>
    public static async Task SignInAsync(HttpContext c, AppUser user, DateTime nowUtc, string? idToken = null)
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(UserIdClaim, user.Id),
            new Claim(LoginClaim, SessionLimit.Format(nowUtc)),
            new Claim(SessionIdClaim, Guid.NewGuid().ToString("N"))
        }, Scheme);
        var properties = new AuthenticationProperties { IsPersistent = false };
        // A large cookie is split into chunks (sp_userC1, ...) by the cookie handler; signing out removes them all.
        if (idToken is not null) properties.StoreTokens(new[] { new AuthenticationToken { Name = IdTokenName, Value = idToken } });
        await c.SignInAsync(Scheme, new ClaimsPrincipal(identity), properties);
        c.Response.Cookies.Delete(SignedOutCookie);
    }

    public static async Task SignOutAsync(HttpContext c, SignOutOutcome outcome = SignOutOutcome.App)
    {
        await c.SignOutAsync(Scheme);
        await c.SignOutAsync(Sso.CookieScheme);   // the temporary diagnostic cookie too
        c.Response.Cookies.Append(SignedOutCookie, OidcSignOut.CookieValue(outcome), new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, IsEssential = true });
    }

    /// <summary>
    /// Runs after UseAuthentication and before the rate limiter (which needs the user): reads the session, and with
    /// SignInMode Automatic sends a page visit without session straight to SSO (API calls get 401 as before).
    /// </summary>
    public static async Task InvokeAsync(HttpContext c, RequestDelegate next)
    {
        var sso = c.RequestServices.GetRequiredService<SsoRuntime>();
        if (sso.IsOn && c.Request.Cookies.ContainsKey(CookieName))
        {
            await c.AuthenticateAsync(Scheme);
            // With rights: this request runs as that admin or desk user (the admin cookie, read later, wins if present).
            if (c.Items[RightsKey] is ClaimsPrincipal rights) c.User = rights;
        }
        if (sso.IsOn && sso.Settings.SignInMode == SignInMode.Automatic && IsUserPageVisit(c)
            && c.Request.IsHttps && !c.Request.Cookies.ContainsKey(SignedOutCookie)
            && c.RequestServices.GetRequiredService<IUserProvider>().GetUser(c) is null)
        {
            // The direct link to a service survives the sign-in: /?service=12 comes back after SSO.
            c.Response.Redirect($"{Sso.LoginPath}?returnUrl={Uri.EscapeDataString(BookingLink.ReturnPath(c.Request.Query[BookingLink.ServiceParameter]))}");
            return;
        }
        await next(c);
    }

    /// <summary>The booking page itself (/ or /index.html), opened in the browser; not an API call or a file.</summary>
    private static bool IsUserPageVisit(HttpContext c) =>
        HttpMethods.IsGet(c.Request.Method)
        && (c.Request.Path == "/" || c.Request.Path.Equals("/index.html", StringComparison.OrdinalIgnoreCase))
        && c.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase);
}
