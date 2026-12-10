using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using DeskSlot.Core;
using DeskSlot.Tests;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>
/// One limit on the size of every request (2 MB), the same in
/// web.config; login keeps 4 KB; the largest real request (a logo of almost 512 KB) goes through.
/// </summary>
[Collection(WebCollection.Name)]
public class RequestSizeLimitTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public RequestSizeLimitTests(DevelopmentApp app) => _app = app;

    /// <summary>A JSON body of exactly <paramref name="bytes"/> bytes, with a Content-Length (as a browser sends it).</summary>
    private static HttpRequestMessage Sized(HttpMethod method, string path, object fields, long bytes, string? address)
    {
        var json = JsonSerializer.Serialize(fields);
        // {"…","padding":"xxxx"}: the padding fills up to the size; an unknown field is ignored by the endpoint.
        var head = json[..^1] + ",\"padding\":\"";
        var tail = "\"}";
        var body = head + new string('x', (int)(bytes - Encoding.UTF8.GetByteCount(head + tail))) + tail;
        Assert.Equal(bytes, Encoding.UTF8.GetByteCount(body));
        var r = new HttpRequestMessage(method, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        r.Headers.Add(CsrfProtection.HeaderName, CsrfProtection.HeaderValue);
        if (address != null) r.Headers.Add(AppFactory.ClientAddressHeader, address);
        return r;
    }

    private static readonly object Announcement = new { enabled = false, level = "Info", text = "", from = "", until = "" };

    [Fact]
    public async Task A_request_just_under_the_limit_goes_through_and_one_above_gets_413()
    {
        var admin = await Desk.LoginAsync(_app, "grootteproef", "Admin");
        var under = await admin.SendAsync(Sized(HttpMethod.Put, "/api/admin/announcement", Announcement, RequestSizeLimit.MaxBytes - 1, Desk.Address));
        Assert.Equal(HttpStatusCode.OK, under.StatusCode);
        var over = await admin.SendAsync(Sized(HttpMethod.Put, "/api/admin/announcement", Announcement, RequestSizeLimit.MaxBytes + 1, Desk.Address));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, over.StatusCode);
        Assert.Contains("TooLarge", await over.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_largest_real_request_a_logo_of_almost_512_KB_goes_through()
    {
        var admin = await Desk.LoginAsync(_app, "grootlogo", "Admin");
        var png = TestPng.Make(416, 416, compress: false);
        Assert.InRange(png.Length, 500 * 1024, LogoRules.MaxBytes);
        // As the browser sends it (JSON.stringify): base64 without escaping, with a Content-Length.
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/logo")
        {
            Content = new StringContent("{\"data\":\"" + Convert.ToBase64String(png) + "\"}", Encoding.UTF8, "application/json")
        };
        request.Headers.Add(CsrfProtection.HeaderName, CsrfProtection.HeaderValue);
        request.Headers.Add(AppFactory.ClientAddressHeader, Desk.Address);
        var r = await admin.SendAsync(request);
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/logo/remove", new { }, Desk.Address))).StatusCode);
    }

    [Fact]
    public async Task Login_keeps_its_limit_of_4_KB()
    {
        var client = _app.CreateClient();
        var over = await client.SendAsync(Sized(HttpMethod.Post, "/api/auth/login", new { username = "x", password = "y" }, LoginRequestLimit.MaxBytes + 1, Desk.Address));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, over.StatusCode);
        var under = await client.SendAsync(Sized(HttpMethod.Post, "/api/auth/login", new { username = "x", password = "y" }, LoginRequestLimit.MaxBytes, Desk.Address));
        Assert.NotEqual(HttpStatusCode.RequestEntityTooLarge, under.StatusCode);
    }

    [Fact]
    public void The_admin_screen_checks_the_same_limit_before_sending()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        var js = File.ReadAllText(Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot", "admin", "admin.js"));
        Assert.Contains($"const MAX_REQUEST_BYTES = {RequestSizeLimit.MaxBytes};", js);
    }

    [Fact]
    public void Web_config_has_the_same_limit_as_the_app()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        var config = XDocument.Load(Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "web.config"));
        var limit = config.Descendants("requestLimits").Single().Attribute("maxAllowedContentLength")!.Value;
        Assert.Equal(RequestSizeLimit.MaxBytes.ToString(), limit);
    }
}
