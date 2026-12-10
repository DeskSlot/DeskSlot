using Microsoft.AspNetCore.Http.Features;

namespace DeskSlot.Web;

/// <summary>
/// One limit on the size of every request of the app in
/// one place: Kestrel (dotnet run and the tests), IIS in-process (IISServerOptions) and this middleware use
/// <see cref="MaxBytes"/>; web.config has the same value in requestLimits (a test keeps them equal). The largest real
/// request is a service with the most access rules (20 rules × 10 conditions × 20 values of 200 characters, about
/// 0.9 MB of JSON); the logo is at most about 0.7 MB (512 KB as base64). Login and password change keep their own,
/// stricter limit (<see cref="LoginRequestLimit"/>, 4 KB).
/// Too large: HTTP 413 with error code TooLarge (the screens show a Dutch sentence).
/// </summary>
public static class RequestSizeLimit
{
    public const long MaxBytes = 2 * 1024 * 1024;

    public static async Task InvokeAsync(HttpContext c, RequestDelegate next)
    {
        if (c.Request.ContentLength > MaxBytes)
        {
            c.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            await c.Response.WriteAsJsonAsync(new { error = "TooLarge" });
            return;
        }
        // Requests without Content-Length (chunked): the server stops reading after the limit (also answered with 413).
        if (c.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } f) f.MaxRequestBodySize = MaxBytes;
        await next(c);
    }
}
