using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>
/// The two page files (/, /index.html, /admin/, /admin/index.html) get Cache-Control: no-cache, so the
/// browser asks the server on every visit (a cheap 304) and the redirect of SignInMode Automatic is not skipped by a
/// copy from the disk cache. Scripts, styles and the editor keep their normal caching.
/// </summary>
[Collection(WebCollection.Name)]
public class PageCacheTests : IClassFixture<DevelopmentApp>
{
    private readonly HttpClient _https;

    public PageCacheTests(DevelopmentApp app) =>
        _https = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });

    private static string? CacheControl(HttpResponseMessage r) =>
        r.Headers.TryGetValues("Cache-Control", out var v) ? string.Join(", ", v) : null;

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/admin/")]
    [InlineData("/admin/index.html")]
    public async Task A_page_is_always_checked_with_the_server(string path)
    {
        var get = await _https.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal(SecurityHeaders.PageCacheControl, CacheControl(get));
        Assert.Equal("no-cache", SecurityHeaders.PageCacheControl);   // not no-store: a 304 keeps the page cheap

        var head = await _https.SendAsync(new HttpRequestMessage(HttpMethod.Head, path));
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.Equal("no-cache", CacheControl(head));

        // A conditional request with the ETag of the first answer: 304, and still no-cache.
        var again = new HttpRequestMessage(HttpMethod.Get, path);
        again.Headers.IfNoneMatch.Add(get.Headers.ETag!);
        var notModified = await _https.SendAsync(again);
        Assert.Equal(HttpStatusCode.NotModified, notModified.StatusCode);
        Assert.Equal("no-cache", CacheControl(notModified));
    }

    [Theory]
    [InlineData("/js/app.js")]
    [InlineData("/css/site.css")]
    [InlineData("/lib/quill/quill.js")]
    [InlineData("/admin/admin.js")]
    public async Task Scripts_styles_and_the_editor_keep_their_caching(string path)
    {
        var r = await _https.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Null(CacheControl(r));
    }
}

/// <summary>SignInMode Automatic: a conditional request for the page never skips the redirect to SSO.</summary>
[Collection(WebCollection.Name)]
public class PageCacheAutomaticTests : IClassFixture<SsoAutomaticApp>
{
    private readonly SsoAutomaticApp _app;
    public PageCacheAutomaticTests(SsoAutomaticApp app) => _app = app;

    private static HttpRequestMessage Page(string path)
    {
        var r = new HttpRequestMessage(HttpMethod.Get, path);
        r.Headers.Accept.ParseAdd("text/html");
        return r;
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    public async Task A_conditional_request_without_session_still_goes_to_sso(string path)
    {
        var client = SsoFlow.Client(_app);
        // An earlier answer of the page itself (the choice screen after signing out), with its ETag and Last-Modified.
        var earlier = Page(path);
        earlier.Headers.Add("Cookie", $"{UserSession.SignedOutCookie}=app");
        var first = await client.SendAsync(earlier);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("no-cache", string.Join(", ", first.Headers.GetValues("Cache-Control")));
        var etag = first.Headers.ETag!;
        var modified = first.Content.Headers.LastModified!.Value;

        // The same browser later, without session and without the sign-out cookie, asks whether its copy is still good.
        var byTag = Page(path);
        byTag.Headers.IfNoneMatch.Add(etag);
        var r1 = await client.SendAsync(byTag);
        Assert.Equal(HttpStatusCode.Redirect, r1.StatusCode);
        Assert.Equal("/sso/login?returnUrl=%2F", r1.Headers.Location!.OriginalString);

        var byDate = Page(path);
        byDate.Headers.IfModifiedSince = modified;
        var r2 = await client.SendAsync(byDate);
        Assert.Equal(HttpStatusCode.Redirect, r2.StatusCode);
        Assert.Equal("/sso/login?returnUrl=%2F", r2.Headers.Location!.OriginalString);
    }
}

/// <summary>The direct link to a service (/?service=12) survives SignInMode Automatic and the test login.</summary>
[Collection(WebCollection.Name)]
public class BookingLinkSignInTests : IClassFixture<SsoAutomaticApp>
{
    private readonly SsoAutomaticApp _app;
    public BookingLinkSignInTests(SsoAutomaticApp app) => _app = app;

    [Theory]
    [InlineData("/?service=12", "/sso/login?returnUrl=%2F%3Fservice%3D12")]
    [InlineData("/index.html?service=3", "/sso/login?returnUrl=%2F%3Fservice%3D3")]
    [InlineData("/?service=abc", "/sso/login?returnUrl=%2F")]
    [InlineData("/?service=%2F%2Felders.voorbeeld.nl", "/sso/login?returnUrl=%2F")]
    [InlineData("/?other=1", "/sso/login?returnUrl=%2F")]
    public async Task A_page_visit_without_session_keeps_only_a_valid_service(string path, string expected)
    {
        var r = new HttpRequestMessage(HttpMethod.Get, path);
        r.Headers.Accept.ParseAdd("text/html");
        var answer = await SsoFlow.Client(_app).SendAsync(r);
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        Assert.Equal(expected, answer.Headers.Location!.OriginalString);
    }
}

/// <summary>In Development the test login goes back to the direct link too.</summary>
[Collection(WebCollection.Name)]
public class BookingLinkDevLoginTests : IClassFixture<DevelopmentApp>
{
    private readonly HttpClient _client;
    public BookingLinkDevLoginTests(DevelopmentApp app) =>
        _client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Theory]
    [InlineData("/api/dev/login?sam=LINK1&service=5", "/?service=5")]
    [InlineData("/api/dev/login?sam=LINK1&service=0", "/")]
    [InlineData("/api/dev/login?sam=LINK1", "/")]
    public async Task The_test_login_goes_back_to_the_link(string path, string expected)
    {
        var r = await _client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal(expected, r.Headers.Location!.OriginalString);
    }
}
