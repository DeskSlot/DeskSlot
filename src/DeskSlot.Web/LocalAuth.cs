using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Web;

/// <summary>Web side of local login: cookie, client address and session check. Accounts and logging: LocalAccounts.</summary>
public static class LocalAuth
{
    /// <summary>The session of a local user; loginUtc is the moment of logging in, kept for the maximum duration (SessionLimit).</summary>
    public static ClaimsPrincipal ToPrincipal(LocalUser u, DateTime loginUtc)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, u.Username),
            new(ClaimTypes.Role, u.Role),
            new("display", u.DisplayName),
            new(SourceClaim, LocalSource),
            new(LoginClaim, SessionLimit.Format(loginUtc)),
            new(StampClaim, u.SecurityStamp)
        };
        if (u.MustChangePassword) claims.Add(new Claim("mustchange", "1"));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme));
    }

    /// <summary>How the user logged in; only local sessions are subject to the IP restriction (ADFS comes later).</summary>
    public const string Scheme = "AdminCookie";   // internal name of the cookie scheme; the cookie itself is sp_admin
    public const string SourceClaim = "source";
    public const string LocalSource = "local";
    /// <summary>Moment of logging in (UTC); a session older than SessionLimit.MaxAge ends.</summary>
    public const string LoginClaim = "login";
    /// <summary>The security stamp of the account at login; another value in the database ends the session.</summary>
    public const string StampClaim = "stamp";

    /// <summary>
    /// The address as the server sees the connection. Deliberately no X-Forwarded-For: anyone can send that header.
    /// Behind a proxy or load balancer, see TO 5.5.
    /// </summary>
    public static IPAddress? ClientIp(HttpContext c)
    {
        var ip = c.Connection.RemoteIpAddress;
        return ip is { IsIPv4MappedToIPv6: true } ? ip.MapToIPv4() : ip;
    }

    /// <summary>
    /// Runs on every request with an admin session. A local session ends at once when it is older than the maximum
    /// duration (8 hours after logging in, or no login time: from before that rule), when the account changed
    /// (password; role; status; the security stamp), when local login is no longer allowed, or not from
    /// this address (settings and account are read fresh from the database every time).
    /// </summary>
    public static async Task ValidateSessionAsync(CookieValidatePrincipalContext ctx)
    {
        var principal = ctx.Principal;
        var source = principal?.FindFirst(SourceClaim)?.Value ?? LocalSource;   // older sessions do not have the claim yet
        if (principal is null || source != LocalSource) return;

        var services = ctx.HttpContext.RequestServices;
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var age = SessionLimit.Check(principal.FindFirst(LoginClaim)?.Value, now);
        if (age != SessionAge.Valid)
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(Scheme);
            await services.GetRequiredService<LocalAccounts>()
                .LogSessionTooOldAsync(principal.Identity?.Name, age == SessionAge.NoStart, (int)SessionLimit.MaxAge.TotalHours, principal.FindFirst(StampClaim)?.Value);
            return;
        }

        var accounts = services.GetRequiredService<LocalAccounts>();
        var check = await accounts.CheckSessionAsync(principal.Identity?.Name, principal.FindFirst(ClaimTypes.Role)?.Value, principal.FindFirst(StampClaim)?.Value);
        if (check != LocalSessionCheck.Valid)
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(Scheme);
            await accounts.LogSessionChangedAsync(principal.Identity?.Name, check, principal.FindFirst(StampClaim)?.Value);
            return;
        }

        var ip = ClientIp(ctx.HttpContext);
        var refused = await ctx.HttpContext.RequestServices.GetRequiredService<PortalSettings>().CheckLocalLoginAsync(ip);
        if (refused is null) return;

        ctx.RejectPrincipal();
        await ctx.HttpContext.SignOutAsync(Scheme);
        await ctx.HttpContext.RequestServices.GetRequiredService<LocalAccounts>()
            .LogSessionEndedAsync(principal.Identity?.Name, refused, ip, principal.FindFirst(StampClaim)?.Value);
    }
}
