using Microsoft.AspNetCore.StaticFiles;
using DeskSlot.Core;

namespace DeskSlot.Web;

/// <summary>
/// Security headers on every response, with all values in one place. HSTS is set separately by
/// UseHsts (outside Development only), with the values below. IIS adds its own Server and X-Powered-By headers;
/// web.config removes those, because the app cannot.
/// </summary>
public static class SecurityHeaders
{
    public static readonly IReadOnlyDictionary<string, string> Always = new Dictionary<string, string>
    {
        // The enforced Content Security Policy; the policy itself is in Core (ContentSecurity).
        [ContentSecurity.HeaderName] = ContentSecurity.Policy,
        // Endpoint "csp" for report-to (Reporting API), ready for a later test; the policy uses report-uri only.
        ["Reporting-Endpoints"] = $"csp=\"{ContentSecurity.ReportPath}\"",
        ["X-Content-Type-Options"] = "nosniff",
        // No address in the Referer header, also not the change link /r/<token>.
        ["Referrer-Policy"] = "no-referrer",
        ["X-Frame-Options"] = "DENY",
        ["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()",
        ["Cross-Origin-Opener-Policy"] = "same-origin",
        ["Cross-Origin-Resource-Policy"] = "same-origin",
    };

    /// <summary>API answers contain personal data: never in a browser or proxy cache (shared computers).</summary>
    public const string ApiCacheControl = "no-store";

    /// <summary>
    /// The page files (index.html and admin/index.html): the browser may keep them, but must ask the server
    /// on every visit (a cheap 304), so a visit always passes UserSession (the redirect of SignInMode Automatic). Not
    /// no-store; scripts, styles and the editor keep their normal caching.
    /// </summary>
    public const string PageCacheControl = "no-cache";

    /// <summary>
    /// An own script or style asked with the current version (?v=): the address changes with the content, so
    /// the browser may keep it for a year without asking. Only when ?v= is the current hash, so new content never stays
    /// stuck under an old address; without ?v= or with another value the file keeps its normal caching (no header).
    /// </summary>
    public const string VersionedCacheControl = "public, max-age=31536000, immutable";

    /// <summary>OnPrepareResponse of the static files (GET or HEAD, also on a 304): no-cache on a page file, the long caching on a versioned file.</summary>
    public static void PrepareStaticFile(StaticFileResponseContext ctx)
    {
        var c = ctx.Context;
        var method = c.Request.Method;
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method)) return;
        if (ctx.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
        {
            c.Response.Headers.CacheControl = PageCacheControl;
            return;
        }
        var asked = c.Request.Query[AssetVersions.QueryName];
        if (asked.Count == 1 && !string.IsNullOrEmpty(asked[0])
            && c.RequestServices.GetService<AssetVersions>() is { } versions
            && string.Equals(versions.Version((c.Request.Path.Value ?? "").TrimStart('/')), asked[0], StringComparison.Ordinal))
            c.Response.Headers.CacheControl = VersionedCacheControl;
    }

    /// <summary>HSTS: 30 days, without includeSubDomains and preload, so it only binds this host name and can expire.</summary>
    public static readonly TimeSpan HstsMaxAge = TimeSpan.FromDays(30);
    public const bool HstsIncludeSubDomains = false;
    public const bool HstsPreload = false;

    public static Task InvokeAsync(HttpContext c, RequestDelegate next)
    {
        var headers = c.Response.Headers;
        foreach (var (name, value) in Always) headers[name] = value;
        if (c.Request.Path.StartsWithSegments("/api")) headers.CacheControl = ApiCacheControl;
        return next(c);
    }
}
