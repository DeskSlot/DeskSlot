using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using DeskSlot.Core;

namespace DeskSlot.Web;

/// <summary>
/// The favicon, built once at start from wwwroot/js/icons.js and wwwroot/css/tokens.css
/// (both only change with an update). Public, outside /api, with its own limit per address.
/// </summary>
public sealed class FaviconProvider
{
    /// <summary>The SVG as bytes; null when the icon could not be built (then the endpoint gives 404).</summary>
    public byte[]? Content { get; }
    /// <summary>The ETag from the content, so a new colour after an update is fetched at once.</summary>
    public string? ETag { get; }

    public FaviconProvider(IWebHostEnvironment env)
    {
        var svg = Favicon.Build(Read(env, "js/icons.js"), Read(env, "css/tokens.css"));
        if (svg is null) return;
        Content = Encoding.UTF8.GetBytes(svg);
        ETag = "\"" + WebEncoders.Base64UrlEncode(SHA256.HashData(Content), 0, 8) + "\"";
    }

    private static string Read(IWebHostEnvironment env, string path)
    {
        var file = env.WebRootFileProvider.GetFileInfo(path);
        if (!file.Exists) return "";
        using var s = file.CreateReadStream();
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}

public static class FaviconApi
{
    public static void Map(WebApplication app)
    {
        // no-cache with an ETag of the content: the browser asks every time and gets a cheap 304, and a new colour after
        // an update is visible at once (the address has no version: the pages link to a fixed address).
        app.MapGet(Favicon.Path, (HttpContext c, FaviconProvider icon) =>
        {
            if (icon.Content is null || icon.ETag is null) return Results.NotFound();
            c.Response.Headers.CacheControl = "no-cache";
            c.Response.Headers.ETag = icon.ETag;
            if (c.Request.Headers.IfNoneMatch.Any(v => v is not null && v.Split(',').Any(t => t.Trim() == icon.ETag || t.Trim() == "*")))
                return Results.StatusCode(StatusCodes.Status304NotModified);
            return Results.Bytes(icon.Content, Favicon.ContentType);
        }).Limit(RateLimits.Favicon);
    }
}
