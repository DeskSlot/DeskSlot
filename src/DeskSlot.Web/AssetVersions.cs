using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.FileProviders;
using Microsoft.Net.Http.Headers;

namespace DeskSlot.Web;

/// <summary>
/// Every reference of a page to an own script or style gets ?v=&lt;hash of the file&gt;, so after an
/// update the browser fetches a changed file by itself instead of keeping an old copy next to a new page. The hash is
/// the first 8 bytes of the SHA-256 of the content (base64url), like asp-append-version: it only changes when the file
/// changes, also in Development, and says nothing about the version of the app (that stays for administrators
/// only). The files in wwwroot stay as they are; the server fills in the versions when it serves a page.
/// </summary>
public sealed partial class AssetVersions(IFileProvider files)
{
    public const string QueryName = "v";

    // src="..." or href="..." to a .js or .css file, in single or double quotes, without a query or fragment.
    [GeneratedRegex("""\b(?<attr>src|href)=(?<q>["'])(?<url>[^"'?#\s]+\.(?:js|css))\k<q>""", RegexOptions.IgnoreCase)]
    private static partial Regex Reference();

    private readonly ConcurrentDictionary<string, (DateTimeOffset Modified, long Length, string Hash)> _hashes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Page> _pages = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The page as served: its content with the versions filled in, the ETag from that content, and the newest change.</summary>
    public sealed record Page(byte[] Content, string ETag, DateTimeOffset LastModified, DateTimeOffset SourceModified, long SourceLength, string Fingerprint, string[] References);

    /// <summary>The version of a file in wwwroot ("js/app.js"), or null if there is no such file. Computed again only when the file changes.</summary>
    public string? Version(string subpath)
    {
        var file = files.GetFileInfo(subpath);
        if (!file.Exists || file.IsDirectory) return null;
        if (_hashes.TryGetValue(subpath, out var known) && known.Modified == file.LastModified && known.Length == file.Length)
            return known.Hash;
        using var stream = file.CreateReadStream();
        var hash = Hash(SHA256.HashData(stream));
        _hashes[subpath] = (file.LastModified, file.Length, hash);
        return hash;
    }

    /// <summary>An address from the root ("/css/site.css") with its version, for the pages the server writes itself (Sso.WritePage).</summary>
    public string Url(string rootPath)
    {
        var v = Version(rootPath.TrimStart('/'));
        return v is null ? rootPath : $"{rootPath}?{QueryName}={v}";
    }

    /// <summary>A page file of wwwroot ("admin/index.html") with the versions filled in, or null if there is no such file.</summary>
    public Page? GetPage(string subpath)
    {
        var file = files.GetFileInfo(subpath);
        if (!file.Exists || file.IsDirectory) return null;
        if (_pages.TryGetValue(subpath, out var known) && known.SourceModified == file.LastModified && known.SourceLength == file.Length
            && Fingerprint(known.References) == known.Fingerprint)
            return known;

        string source;
        using (var reader = new StreamReader(file.CreateReadStream(), new UTF8Encoding(false)))
            source = reader.ReadToEnd();
        var directory = subpath.Contains('/') ? subpath[..(subpath.LastIndexOf('/') + 1)] : "";
        var references = new List<string>();
        var newest = file.LastModified;
        var html = Reference().Replace(source, m =>
        {
            var target = Resolve(directory, m.Groups["url"].Value);
            if (target is null) return m.Value;
            var v = Version(target);
            if (v is null) return m.Value;
            references.Add(target);
            var modified = files.GetFileInfo(target).LastModified;
            if (modified > newest) newest = modified;
            var q = m.Groups["q"].Value;
            return $"{m.Groups["attr"].Value}={q}{m.Groups["url"].Value}?{QueryName}={v}{q}";
        });
        var content = new UTF8Encoding(false).GetBytes(html);
        // The ETag comes from the content as served, not from the time and size of the page file: otherwise
        // a changed script leaves the ETag of the page the same, the browser gets a 304 and keeps the old ?v=.
        var page = new Page(content, $"\"{Hash(SHA256.HashData(content))}\"", newest, file.LastModified, file.Length,
            Fingerprint(references), [.. references]);
        _pages[subpath] = page;
        return page;
    }

    private string Fingerprint(IEnumerable<string> references) => string.Join("|", references.Select(r => Version(r) ?? "-"));

    private static string Hash(byte[] sha256) => WebEncoders.Base64UrlEncode(sha256, 0, 8);

    /// <summary>A reference relative to the page (or from the root) as a path in wwwroot; null for an outside address or one above the root.</summary>
    public static string? Resolve(string directory, string url)
    {
        if (url.Contains(':') || url.StartsWith("//", StringComparison.Ordinal)) return null;
        var parts = new List<string>();
        var start = url.StartsWith('/') ? url.TrimStart('/') : directory + url;
        foreach (var part in start.Split('/'))
        {
            if (part is "" or ".") continue;
            if (part == "..") { if (parts.Count == 0) return null; parts.RemoveAt(parts.Count - 1); continue; }
            parts.Add(part);
        }
        return parts.Count == 0 ? null : string.Join('/', parts);
    }
}

/// <summary>
/// Serves the page files of wwwroot (a path ending in .html, or a folder with index.html) with the versions filled in
/// instead of UseDefaultFiles and UseStaticFiles. Same as before: after SecurityHeaders and UserSession
/// (so the redirect of SignInMode Automatic comes first), GET and HEAD, Content-Type text/html, Cache-Control no-cache
/// an ETag with 304 on If-None-Match, and Last-Modified (the newest of the page and its files).
/// If-Modified-Since alone is not answered with a 304: the time cannot see a changed script (the ETag can).
/// </summary>
public static class VersionedPages
{
    public static Task InvokeAsync(HttpContext c, RequestDelegate next)
    {
        var request = c.Request;
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method)) return next(c);
        var path = request.Path.Value ?? "";
        if (path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)) return next(c);
        string subpath;
        if (path.EndsWith('/')) subpath = path.TrimStart('/') + "index.html";
        else if (path.EndsWith(".html", StringComparison.OrdinalIgnoreCase)) subpath = path.TrimStart('/');
        else return next(c);

        var page = c.RequestServices.GetRequiredService<AssetVersions>().GetPage(subpath);
        if (page is null) return next(c);
        return WriteAsync(c, page);
    }

    private static async Task WriteAsync(HttpContext c, AssetVersions.Page page)
    {
        var response = c.Response;
        var headers = response.GetTypedHeaders();
        response.Headers.CacheControl = SecurityHeaders.PageCacheControl;
        response.Headers.ETag = page.ETag;
        headers.LastModified = new DateTimeOffset(page.LastModified.UtcDateTime.AddTicks(-(page.LastModified.UtcDateTime.Ticks % TimeSpan.TicksPerSecond)), TimeSpan.Zero);

        var ifNoneMatch = c.Request.GetTypedHeaders().IfNoneMatch;
        if (ifNoneMatch.Count > 0 && ifNoneMatch.Any(t => t.Equals(EntityTagHeaderValue.Any) || t.Compare(new EntityTagHeaderValue(page.ETag), useStrongComparison: false)))
        {
            response.StatusCode = StatusCodes.Status304NotModified;
            return;
        }
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = "text/html";
        response.ContentLength = page.Content.Length;
        if (HttpMethods.IsHead(c.Request.Method)) return;
        await response.Body.WriteAsync(page.Content);
    }
}
