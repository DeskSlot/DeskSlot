using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using DeskSlot.Core;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>
/// GET /favicon.svg without signing in, image/svg+xml with the security headers, no-cache
/// with an ETag of the content (304 on a match), its own limit per address; every page links to it. Development, so
/// the real wwwroot (icons.js and tokens.css) is there.
/// </summary>
[Collection(WebCollection.Name)]
public class FaviconApiTests(DevelopmentApp app) : IClassFixture<DevelopmentApp>
{
    private HttpClient Client() => app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });

    private Task<HttpResponseMessage> Get(HttpClient c, string path, string address) => c.SendAsync(Limits.Request(HttpMethod.Get, path, address: address));

    [Fact]
    public async Task The_favicon_is_an_svg_without_signing_in_with_the_security_headers_and_no_cache()
    {
        var c = Client();
        var r = await Get(c, Favicon.Path, "192.0.2.91");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(Favicon.ContentType, r.Content.Headers.ContentType!.MediaType);
        Assert.Equal("no-cache", r.Headers.CacheControl?.ToString());
        Assert.NotNull(r.Headers.ETag);
        foreach (var (name, value) in SecurityHeaders.Always)
            Assert.Equal(value, string.Join(", ", r.Headers.TryGetValues(name, out var v) ? v : r.Content.Headers.GetValues(name)));
        var svg = await r.Content.ReadAsStringAsync();
        Assert.StartsWith("<svg ", svg);
        Assert.DoesNotContain("<script", svg);

        // The same content: 304 without a body; another ETag: the icon again.
        var again = Limits.Request(HttpMethod.Get, Favicon.Path, address: "192.0.2.91");
        again.Headers.IfNoneMatch.Add(r.Headers.ETag!);
        var r304 = await c.SendAsync(again);
        Assert.Equal(HttpStatusCode.NotModified, r304.StatusCode);
        Assert.Equal("", await r304.Content.ReadAsStringAsync());
        var other = Limits.Request(HttpMethod.Get, Favicon.Path, address: "192.0.2.91");
        other.Headers.IfNoneMatch.Add(new EntityTagHeaderValue("\"anders\""));
        Assert.Equal(HttpStatusCode.OK, (await c.SendAsync(other)).StatusCode);
    }

    [Fact]
    public async Task The_favicon_has_its_own_limit_per_address()
    {
        var c = Client();
        for (var i = 0; i < RateLimits.FaviconPerAddress; i++)
            Assert.Equal(HttpStatusCode.OK, (await Get(c, Favicon.Path, "192.0.2.92")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Get(c, Favicon.Path, "192.0.2.92")).StatusCode);
        // Another address, and a user API of the same address, are not affected.
        Assert.Equal(HttpStatusCode.OK, (await Get(c, Favicon.Path, "192.0.2.93")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Get(c, "/api/sign-in-options", "192.0.2.92")).StatusCode);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/admin/")]
    [InlineData("/admin/index.html")]
    [InlineData("/sso/refused?reden=geblokkeerd")]
    [InlineData("/sso/refused")]
    public async Task Every_page_links_to_the_favicon(string path)
    {
        var html = await (await Get(Client(), path, "192.0.2.94")).Content.ReadAsStringAsync();
        var head = Regex.Match(html, "<head>(.*?)</head>", RegexOptions.Singleline).Groups[1].Value;
        Assert.Contains("<link rel=\"icon\" href=\"/favicon.svg\" type=\"image/svg+xml\">", head);
    }
}
