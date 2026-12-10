using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>Security headers on pages, API answers and errors.</summary>
[Collection(WebCollection.Name)]
public class SecurityHeadersInProductionTests : IClassFixture<ProductionApp>
{
    // HSTS is only sent over https and never for localhost, so these requests use an example host name over https.
    private readonly HttpClient _https;

    public SecurityHeadersInProductionTests(ProductionApp app) =>
        _https = app.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://deskslot.example.nl")
        });

    [Theory]
    [InlineData("/api/organization")]   // API, 200
    [InlineData("/api/me")]             // API, 401 (no user outside Development)
    [InlineData("/bestaat-niet")]       // 404
    public async Task Every_response_has_the_security_headers(string path)
    {
        var response = await _https.GetAsync(path);
        foreach (var (name, value) in SecurityHeaders.Always)
            Assert.Equal(value, Header(response, name));
    }

    [Fact]
    public async Task The_values_are_the_agreed_ones()
    {
        var response = await _https.GetAsync("/api/organization");
        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        Assert.Equal("no-referrer", Header(response, "Referrer-Policy"));
        Assert.Equal("DENY", Header(response, "X-Frame-Options"));
        Assert.Equal("same-origin", Header(response, "Cross-Origin-Opener-Policy"));
        Assert.Equal("same-origin", Header(response, "Cross-Origin-Resource-Policy"));
        Assert.Contains("camera=()", Header(response, "Permissions-Policy"));
    }

    [Fact]
    public async Task Api_answers_are_never_cached()
    {
        var response = await _https.GetAsync("/api/organization");
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Pages_outside_the_api_do_not_get_no_store()
    {
        var response = await _https.GetAsync("/bestaat-niet");
        Assert.NotEqual("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Hsts_is_sent_for_30_days_without_subdomains_and_preload()
    {
        var response = await _https.GetAsync("/api/organization");
        Assert.Equal("max-age=2592000", Header(response, "Strict-Transport-Security"));
    }

    [Fact]
    public async Task Hsts_is_not_sent_over_http()
    {
        var response = await _https.GetAsync("http://deskslot.example.nl/api/organization");
        Assert.Null(Header(response, "Strict-Transport-Security"));
    }

    internal static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var v) || response.Content.Headers.TryGetValues(name, out v)
            ? string.Join(", ", v) : null;
}

[Collection(WebCollection.Name)]
public class SecurityHeadersInDevelopmentTests : IClassFixture<DevelopmentApp>
{
    private readonly HttpClient _https;

    public SecurityHeadersInDevelopmentTests(DevelopmentApp app) =>
        _https = app.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://deskslot.example.nl")
        });

    [Fact]
    public async Task No_hsts_in_development()
    {
        var response = await _https.GetAsync("/api/organization");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(SecurityHeadersInProductionTests.Header(response, "Strict-Transport-Security"));
    }

    [Fact]
    public async Task The_other_headers_are_also_sent_in_development()
    {
        var response = await _https.GetAsync("/api/organization");
        foreach (var (name, value) in SecurityHeaders.Always)
            Assert.Equal(value, SecurityHeadersInProductionTests.Header(response, name));
    }
}
