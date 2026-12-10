using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>
/// Every own script and style in a page has ?v=&lt;hash of the file&gt;, so after an update the browser
/// fetches a changed file by itself. The pages keep no-cache, their security headers and ETag/304; a file
/// asked with the current version may be kept for a year; the ETag of a page follows its content, also when only a
/// script changed.
/// </summary>
[Collection(WebCollection.Name)]
public class AssetVersionTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    private readonly HttpClient _https;

    public AssetVersionTests(DevelopmentApp app)
    {
        _app = app;
        _https = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
    }

    private string WebRoot => _app.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;

    private static string? CacheControl(HttpResponseMessage r) =>
        r.Headers.TryGetValues("Cache-Control", out var v) ? string.Join(", ", v) : null;

    private static string HashOf(string file) => WebEncoders.Base64UrlEncode(SHA256.HashData(File.ReadAllBytes(file)), 0, 8);

    // Every <script src> and <link href> to a script or style in a page, in any quotes. Not the favicon: the server
    // builds it at a fixed address with an ETag of its content.
    private static readonly Regex Tag = new("""<(?:script|link)\b[^>]*?\b(?:src|href)\s*=\s*(["'])(?<url>[^"'?]*\.(?:js|css)(?:\?[^"']*)?)\1""", RegexOptions.IgnoreCase);

    /// <summary>Every page file in wwwroot, as its address (a new page is in here by itself).</summary>
    public static IEnumerable<object[]> Pages()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "DeskSlot.Web", "wwwroot");
        foreach (var f in Directory.GetFiles(root, "*.html", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, f).Replace('\\', '/');
            if (rel.StartsWith("lib/", StringComparison.Ordinal)) continue;
            yield return new object[] { "/" + rel };
        }
    }

    private void AssertVersioned(string page, string html)
    {
        var dir = page.EndsWith('/') ? page.TrimStart('/') : page.TrimStart('/')[..(page.TrimStart('/').LastIndexOf('/') + 1)];
        var found = Tag.Matches(html).Select(m => m.Groups["url"].Value).ToList();
        Assert.NotEmpty(found);
        foreach (var url in found)
        {
            var q = url.IndexOf('?');
            Assert.True(q > 0, $"{page}: eigen script of stijl zonder ?v=: {url}");
            var target = AssetVersions.Resolve(dir, url[..q]);
            Assert.NotNull(target);
            var file = Path.Combine(WebRoot, target!.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(file), $"{page}: {url} bestaat niet");
            Assert.Equal($"v={HashOf(file)}", url[(q + 1)..]);
        }
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Every_page_loads_its_own_scripts_and_styles_with_the_version_of_the_content(string page)
    {
        var r = await _https.GetAsync(page);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        AssertVersioned(page, await r.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/admin/")]
    public async Task The_folder_address_gives_the_same_page_with_versions(string path)
    {
        var r = await _https.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("text/html", r.Content.Headers.ContentType!.MediaType);
        AssertVersioned(path, await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_pages_of_the_sign_in_have_versions_too()
    {
        var r = await _https.GetAsync("/sso/refused?reden=geblokkeerd");
        AssertVersioned("/", await r.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/admin/")]
    [InlineData("/admin/index.html")]
    public async Task A_page_keeps_its_security_headers_no_cache_and_the_etag(string path)
    {
        var get = await _https.GetAsync(path);
        Assert.Equal("no-cache", CacheControl(get));
        foreach (var (name, value) in SecurityHeaders.Always)
            Assert.Equal(value, string.Join(", ", get.Headers.GetValues(name)));
        Assert.NotNull(get.Headers.ETag);
        Assert.NotNull(get.Content.Headers.LastModified);
        var body = await get.Content.ReadAsByteArrayAsync();
        Assert.Equal(body.Length, get.Content.Headers.ContentLength);

        var head = await _https.SendAsync(new HttpRequestMessage(HttpMethod.Head, path));
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.Equal(get.Headers.ETag, head.Headers.ETag);
        Assert.Empty(await head.Content.ReadAsByteArrayAsync());

        var again = new HttpRequestMessage(HttpMethod.Get, path);
        again.Headers.IfNoneMatch.Add(get.Headers.ETag!);
        var notModified = await _https.SendAsync(again);
        Assert.Equal(HttpStatusCode.NotModified, notModified.StatusCode);
        Assert.Equal("no-cache", CacheControl(notModified));
        Assert.Equal(SecurityHeaders.Always["X-Frame-Options"], string.Join(", ", notModified.Headers.GetValues("X-Frame-Options")));

        var other = new HttpRequestMessage(HttpMethod.Get, path);
        other.Headers.IfNoneMatch.Add(new System.Net.Http.Headers.EntityTagHeaderValue("\"anders\""));
        Assert.Equal(HttpStatusCode.OK, (await _https.SendAsync(other)).StatusCode);
    }

    [Theory]
    [InlineData("js/app.js")]
    [InlineData("admin/admin.js")]
    [InlineData("css/site.css")]
    [InlineData("lib/quill/quill.js")]
    public async Task A_file_with_the_current_version_may_be_kept_for_a_year(string file)
    {
        var v = HashOf(Path.Combine(WebRoot, file.Replace('/', Path.DirectorySeparatorChar)));
        var r = await _https.GetAsync($"/{file}?v={v}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("public, max-age=31536000, immutable", CacheControl(r));
        Assert.Equal(SecurityHeaders.VersionedCacheControl, CacheControl(r));

        var again = new HttpRequestMessage(HttpMethod.Get, $"/{file}?v={v}");
        again.Headers.IfNoneMatch.Add(r.Headers.ETag!);
        var notModified = await _https.SendAsync(again);
        Assert.Equal(HttpStatusCode.NotModified, notModified.StatusCode);
        Assert.Equal(SecurityHeaders.VersionedCacheControl, CacheControl(notModified));

        // An old or wrong version, or none: the normal caching, so new content never sticks under an old address.
        Assert.Null(CacheControl(await _https.GetAsync($"/{file}?v=oud")));
        Assert.Null(CacheControl(await _https.GetAsync($"/{file}")));
    }

    /// <summary>
    /// A script or style that loads another own file by itself would not get a version; there is none now. A new one
    /// must get ?v= first (AssetVersions), and then be added here.
    /// </summary>
    [Fact]
    public void No_own_script_or_style_loads_another_file_by_itself()
    {
        var bad = new Regex("""createElement\(\s*["'](?:script|link)["']|(?<![.\w])import\s*\(|@import|url\(|importScripts|new\s+(?:Shared)?Worker|serviceWorker""");
        var found = new List<string>();
        foreach (var f in Directory.GetFiles(WebRoot, "*.*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(WebRoot, f).Replace('\\', '/');
            if (rel.StartsWith("lib/", StringComparison.Ordinal) || !(rel.EndsWith(".js") || rel.EndsWith(".css"))) continue;
            var lines = File.ReadAllLines(f);
            for (var i = 0; i < lines.Length; i++)
                if (bad.IsMatch(lines[i])) found.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
        }
        Assert.True(found.Count == 0, "Een eigen bestand laadt zelf een ander bestand (krijgt geen ?v=):\n" + string.Join("\n", found));
    }
}

/// <summary>AssetVersions on a folder of its own: the version follows the content, and so does the ETag of the page.</summary>
public class AssetVersionContentTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sp-assets-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string Write(string rel, string content, DateTime? modified = null)
    {
        var f = Path.Combine(_dir, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllText(f, content);
        if (modified is { } m) File.SetLastWriteTimeUtc(f, m);
        return f;
    }

    [Fact]
    public void The_version_changes_only_with_the_content()
    {
        Write("js/a.js", "var a = 1;");
        var versions = new AssetVersions(new PhysicalFileProvider(_dir));
        var first = versions.Version("js/a.js");
        Assert.NotNull(first);
        Assert.Equal(first, versions.Version("js/a.js"));
        Assert.Equal(first, new AssetVersions(new PhysicalFileProvider(_dir)).Version("js/a.js"));   // also after a restart

        Write("js/a.js", "var a = 2;", DateTime.UtcNow.AddMinutes(1));
        Assert.NotEqual(first, versions.Version("js/a.js"));
        Assert.Null(versions.Version("js/b.js"));
        Assert.Equal("/js/b.js", versions.Url("/js/b.js"));
        Assert.Equal($"/js/a.js?v={versions.Version("js/a.js")}", versions.Url("/js/a.js"));
    }

    [Fact]
    public void A_changed_script_changes_the_page_and_its_etag_also_when_the_time_does_not_help()
    {
        var pageTime = new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
        Write("admin/index.html", "<link rel=\"stylesheet\" href=\"../css/s.css\"><script src='admin.js'></script><script src=\"/js/x.js\"></script><a href=\"https://example.nl/a.js\">");
        File.SetLastWriteTimeUtc(Path.Combine(_dir, "admin", "index.html"), pageTime);
        Write("css/s.css", "a{}", pageTime.AddDays(-2));
        Write("admin/admin.js", "one", pageTime.AddDays(-1));
        Write("js/x.js", "x", pageTime.AddDays(-3));
        var versions = new AssetVersions(new PhysicalFileProvider(_dir));

        var before = versions.GetPage("admin/index.html")!;
        var html = System.Text.Encoding.UTF8.GetString(before.Content);
        Assert.Contains($"href=\"../css/s.css?v={versions.Version("css/s.css")}\"", html);
        Assert.Contains($"src='admin.js?v={versions.Version("admin/admin.js")}'", html);
        Assert.Contains($"src=\"/js/x.js?v={versions.Version("js/x.js")}\"", html);
        Assert.Contains("href=\"https://example.nl/a.js\"", html);   // an outside address is left alone
        Assert.Equal(3, before.References.Length);
        Assert.Equal(pageTime, before.LastModified.UtcDateTime);
        Assert.Same(before, versions.GetPage("admin/index.html"));   // nothing changed: the same page

        // A rollback: admin.js changes, with a time older than the page, so the newest time stays the same. A ETag from
        // time and size (UseStaticFiles) would stay the same too; this one follows the content.
        Write("admin/admin.js", "two", pageTime.AddDays(-5));
        var after = versions.GetPage("admin/index.html")!;
        Assert.Equal(before.LastModified, after.LastModified);
        Assert.NotEqual(before.ETag, after.ETag);
        Assert.Contains($"src='admin.js?v={versions.Version("admin/admin.js")}'", System.Text.Encoding.UTF8.GetString(after.Content));
    }

    [Theory]
    [InlineData("admin/", "../js/a.js", "js/a.js")]
    [InlineData("admin/", "admin.js", "admin/admin.js")]
    [InlineData("", "js/./a.js", "js/a.js")]
    [InlineData("admin/", "/css/s.css", "css/s.css")]
    [InlineData("", "../a.js", null)]
    [InlineData("", "https://example.nl/a.js", null)]
    [InlineData("", "//example.nl/a.js", null)]
    public void A_reference_resolves_to_a_path_in_wwwroot(string dir, string url, string? expected) =>
        Assert.Equal(expected, AssetVersions.Resolve(dir, url));
}
