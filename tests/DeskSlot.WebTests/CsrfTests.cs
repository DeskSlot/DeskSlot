using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Data;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>CSRF protection: own header plus Origin and Sec-Fetch-Site on changing API requests.</summary>
[Collection(WebCollection.Name)]
public class CsrfTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;
    private readonly HttpClient _client;

    public CsrfTests(ProductionApp app)
    {
        _app = app;
        _client = app.CreateClient();
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, bool withHeader = true, string? origin = null, string? fetchSite = null)
    {
        var r = new HttpRequestMessage(method, path) { Content = JsonContent.Create(new { }) };
        if (withHeader) r.Headers.Add(CsrfProtection.HeaderName, CsrfProtection.HeaderValue);
        if (origin != null) r.Headers.Add("Origin", origin);
        if (fetchSite != null) r.Headers.Add("Sec-Fetch-Site", fetchSite);
        return r;
    }

    private static async Task AssertRefused(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains(CsrfProtection.ErrorCode, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Without_the_header_a_changing_request_gives_403()
    {
        await AssertRefused(await _client.SendAsync(Request(HttpMethod.Post, "/api/auth/logout", withHeader: false)));
    }

    [Fact]
    public async Task With_the_header_the_request_passes()
    {
        var response = await _client.SendAsync(Request(HttpMethod.Post, "/api/auth/logout"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("PUT", "/api/admin/rules")]
    [InlineData("DELETE", "/api/admin/services/1")]
    [InlineData("PATCH", "/api/admin/settings")]
    [InlineData("POST", "/api/hold")]
    [InlineData("POST", "/api/book")]
    public async Task All_changing_methods_need_the_header(string method, string path)
    {
        // Refused before login or routing is looked at: 403, not 401 or 405.
        await AssertRefused(await _client.SendAsync(Request(new HttpMethod(method), path, withHeader: false)));
    }

    [Fact]
    public async Task A_wrong_header_value_gives_403()
    {
        var request = Request(HttpMethod.Post, "/api/auth/logout", withHeader: false);
        request.Headers.Add(CsrfProtection.HeaderName, "0");
        await AssertRefused(await _client.SendAsync(request));
    }

    [Fact]
    public async Task Login_without_the_header_gives_403_and_no_audit_line()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { username = "csrf-test", password = "x" }) };
        await AssertRefused(await _client.SendAsync(request));

        var factory = _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        Assert.False(await db.AuditLog.AnyAsync(a => a.Who == "csrf-test"));
    }

    [Fact]
    public async Task Login_with_the_header_reaches_the_password_check()
    {
        var request = Request(HttpMethod.Post, "/api/auth/login");
        request.Content = JsonContent.Create(new { username = "bestaat-niet", password = "fout" });
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(request)).StatusCode);
    }

    [Theory]
    [InlineData("https://andere-site.example.nl")]
    [InlineData("http://localhost:8080")]     // the test server is http://localhost: another port is another origin
    [InlineData("https://localhost")]
    [InlineData("null")]
    public async Task A_foreign_origin_gives_403(string origin)
    {
        await AssertRefused(await _client.SendAsync(Request(HttpMethod.Post, "/api/auth/logout", origin: origin)));
    }

    [Fact]
    public async Task The_own_origin_with_same_origin_passes()
    {
        var response = await _client.SendAsync(Request(HttpMethod.Post, "/api/auth/logout", origin: "http://localhost", fetchSite: "same-origin"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("same-site")]
    [InlineData("cross-site")]
    [InlineData("none")]
    public async Task Sec_fetch_site_other_than_same_origin_gives_403(string value)
    {
        await AssertRefused(await _client.SendAsync(Request(HttpMethod.Post, "/api/auth/logout", fetchSite: value)));
    }

    [Fact]
    public async Task Reading_needs_no_header()
    {
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/organization")).StatusCode);
    }

    [Fact]
    public async Task Csp_reports_work_without_the_header()
    {
        var body = """{"csp-report":{"document-uri":"https://deskslot.example.nl/","effective-directive":"img-src","blocked-uri":"inline"}}""";
        var request = new HttpRequestMessage(HttpMethod.Post, CspReportApi.Path) { Content = new StringContent(body, Encoding.UTF8, "application/csp-report") };
        request.Headers.Add("Sec-Fetch-Site", "same-origin");
        Assert.Equal(HttpStatusCode.NoContent, (await _client.SendAsync(request)).StatusCode);
    }
}

/// <summary>The Origin comparison itself, without a server (scheme, host and port must all match).</summary>
public class CsrfOriginTests
{
    private static bool Allowed(string scheme, string host, string? origin)
    {
        var c = new DefaultHttpContext();
        c.Request.Method = "POST";
        c.Request.Path = "/api/book";
        c.Request.Scheme = scheme;
        c.Request.Host = new HostString(host);
        c.Request.Headers[CsrfProtection.HeaderName] = CsrfProtection.HeaderValue;
        if (origin != null) c.Request.Headers.Origin = origin;
        return CsrfProtection.IsAllowed(c.Request);
    }

    [Theory]
    [InlineData("https", "deskslot.example.nl", "https://deskslot.example.nl", true)]
    [InlineData("https", "deskslot.example.nl", "https://DESKSLOT.example.nl", true)]
    [InlineData("https", "deskslot.example.nl:443", "https://deskslot.example.nl", true)]
    [InlineData("http", "localhost:5080", "http://localhost:5080", true)]
    [InlineData("https", "deskslot.example.nl", null, true)]
    [InlineData("https", "deskslot.example.nl", "http://deskslot.example.nl", false)]
    [InlineData("https", "deskslot.example.nl", "https://deskslot.example.nl:8443", false)]
    [InlineData("https", "deskslot.example.nl", "https://intranet.example.nl", false)]
    [InlineData("https", "deskslot.example.nl", "https://deskslot.example.nl.andere-site.example", false)]
    [InlineData("http", "localhost:5080", "http://localhost:5081", false)]
    [InlineData("https", "deskslot.example.nl", "null", false)]
    [InlineData("https", "deskslot.example.nl", "geen adres", false)]
    public void Origin_must_be_exactly_this_site(string scheme, string host, string? origin, bool expected) =>
        Assert.Equal(expected, Allowed(scheme, host, origin));

    [Fact]
    public void Only_the_csp_report_endpoint_is_an_exception()
    {
        var c = new DefaultHttpContext();
        c.Request.Method = "POST";
        c.Request.Path = CspReportApi.Path;
        Assert.True(CsrfProtection.IsAllowed(c.Request));
        c.Request.Method = "PUT";
        Assert.False(CsrfProtection.IsAllowed(c.Request));
        c.Request.Method = "POST";
        c.Request.Path = CspReportApi.Path + "-anders";
        Assert.False(CsrfProtection.IsAllowed(c.Request));
    }
}
