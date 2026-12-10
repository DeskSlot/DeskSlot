namespace DeskSlot.Web;

/// <summary>
/// CSRF protection for the JSON API. Every changing /api request (POST, PUT,
/// DELETE, PATCH) must carry the header X-DeskSlot-Request: 1. Another site can only send such a header with CORS
/// permission, which this app never gives. In addition, when the browser sends Origin it must be this site, and when
/// it sends Sec-Fetch-Site it must be same-origin (not same-site: other intranet sites under the same domain are
/// same-site). Exception: POST /api/csp-report, because the browser itself sends those reports without the header.
/// No antiforgery tokens: there are no HTML forms, and the API only accepts JSON.
/// </summary>
public static class CsrfProtection
{
    public const string HeaderName = "X-DeskSlot-Request";
    public const string HeaderValue = "1";
    public const string ErrorCode = "CsrfCheckFailed";

    private static bool Applies(HttpRequest r) =>
        r.Path.StartsWithSegments("/api")
        && (HttpMethods.IsPost(r.Method) || HttpMethods.IsPut(r.Method) || HttpMethods.IsDelete(r.Method) || HttpMethods.IsPatch(r.Method))
        && !(HttpMethods.IsPost(r.Method) && r.Path.Equals(CspReportApi.Path, StringComparison.OrdinalIgnoreCase));

    /// <summary>True when the request may pass: not a changing API request, or one that passes all three checks.</summary>
    public static bool IsAllowed(HttpRequest r)
    {
        if (!Applies(r)) return true;
        if (r.Headers[HeaderName] != HeaderValue) return false;
        var site = r.Headers["Sec-Fetch-Site"];
        if (site.Count > 0 && site != "same-origin") return false;
        var origin = r.Headers.Origin;
        return origin.Count == 0 || IsOwnOrigin(origin.ToString(), r);
    }

    /// <summary>Origin equals scheme, host and port of this request (default ports filled in; "null" is never ours).</summary>
    private static bool IsOwnOrigin(string origin, HttpRequest r)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var o) || !r.Host.HasValue) return false;
        if (!Uri.TryCreate($"{r.Scheme}://{r.Host.Value}", UriKind.Absolute, out var own)) return false;
        return string.Equals(o.Scheme, own.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(o.Host, own.Host, StringComparison.OrdinalIgnoreCase)
            && o.Port == own.Port
            && o.AbsolutePath == "/";
    }

    public static async Task InvokeAsync(HttpContext c, RequestDelegate next)
    {
        if (IsAllowed(c.Request)) { await next(c); return; }
        c.Response.StatusCode = StatusCodes.Status403Forbidden;
        await c.Response.WriteAsJsonAsync(new { error = ErrorCode });
    }
}
