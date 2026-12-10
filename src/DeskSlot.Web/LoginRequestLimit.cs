using Microsoft.AspNetCore.Http.Features;

namespace DeskSlot.Web;

/// <summary>
/// Login and password change accept only small requests (4 KB), so nobody can send large bodies without an account.
/// Too large: HTTP 413 with error code TooLarge (the admin screen shows a Dutch message).
/// </summary>
public static class LoginRequestLimit
{
    public const int MaxBytes = 4096;

    private static bool Applies(HttpRequest r) =>
        HttpMethods.IsPost(r.Method)
        && (r.Path.Equals("/api/auth/login", StringComparison.OrdinalIgnoreCase)
            || r.Path.Equals("/api/auth/password", StringComparison.OrdinalIgnoreCase));

    public static async Task InvokeAsync(HttpContext c, RequestDelegate next)
    {
        if (Applies(c.Request))
        {
            if (c.Request.ContentLength > MaxBytes)
            {
                c.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                await c.Response.WriteAsJsonAsync(new { error = "TooLarge" });
                return;
            }
            // Requests without Content-Length (chunked): the server stops reading after the limit (also answered with 413).
            if (c.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } f) f.MaxRequestBodySize = MaxBytes;
        }
        await next(c);
    }
}
