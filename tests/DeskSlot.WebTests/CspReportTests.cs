using System.Net;
using System.Text;
using DeskSlot.Core;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>The enforced CSP and the report endpoint (step 6 and 11).</summary>
[Collection(WebCollection.Name)]
public class CspReportTests : IClassFixture<ProductionApp>
{
    private const string Category = "DeskSlot.CspReports";
    private readonly ProductionApp _app;
    private readonly HttpClient _client;

    public CspReportTests(ProductionApp app)
    {
        _app = app;
        _client = app.CreateClient();
    }

    private Task<HttpResponseMessage> Post(string body, string contentType) =>
        _client.PostAsync(CspReportApi.Path, new StringContent(body, Encoding.UTF8, contentType));

    [Fact]
    public async Task Answers_get_the_enforced_policy_and_no_report_only_policy()
    {
        var response = await _client.GetAsync("/api/organization");
        var policy = SecurityHeadersInProductionTests.Header(response, "Content-Security-Policy")!;
        Assert.Equal(ContentSecurity.Policy, policy);
        foreach (var part in new[] { "default-src 'self'", "object-src 'none'", "base-uri 'none'", "frame-ancestors 'none'",
                     "form-action 'self'", "connect-src 'self'", "report-uri /api/csp-report" })
            Assert.Contains(part, policy);
        // With report-to present, Edge ignores report-uri; report-to did not work in the test with Edge.
        Assert.DoesNotContain("report-to", policy);
        Assert.DoesNotContain("unsafe-inline", policy);
        Assert.DoesNotContain("unsafe-eval", policy);
        Assert.Null(SecurityHeadersInProductionTests.Header(response, "Content-Security-Policy-Report-Only"));
        Assert.Equal("csp=\"/api/csp-report\"", SecurityHeadersInProductionTests.Header(response, "Reporting-Endpoints"));
        Assert.Equal(ContentSecurity.ReportPath, CspReportApi.Path);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/admin/")]
    [InlineData("/admin/index.html")]
    [InlineData("/sso/refused?reden=sleutel")]
    [InlineData("/sso/refused?reden=geblokkeerd")]
    [InlineData("/sso/login?returnUrl=%2F")]
    [InlineData("/js/app.js")]
    [InlineData("/css/site.css")]
    public async Task Pages_files_and_the_sign_in_pages_get_exactly_one_enforced_policy(string path)
    {
        var response = await _client.GetAsync(path);
        Assert.True((int)response.StatusCode < 500, $"{path}: {(int)response.StatusCode}");
        Assert.True(response.Headers.TryGetValues("Content-Security-Policy", out var values), path);
        Assert.Equal(ContentSecurity.Policy, Assert.Single(values));
        Assert.False(response.Headers.Contains("Content-Security-Policy-Report-Only"), path);
    }

    [Fact]
    public async Task A_report_in_the_old_format_is_logged_without_personal_data()
    {
        var body = """
            {"csp-report":{"document-uri":"https://deskslot.example.nl/admin/?x=1","referrer":"https://intranet.example.nl/referrer-geheim",
            "effective-directive":"style-src-attr","blocked-uri":"inline","source-file":"https://deskslot.example.nl/admin/admin.js",
            "script-sample":"voorbeeld-geheim","original-policy":"default-src 'self'"}}
            """;
        var response = await Post(body, "application/csp-report");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var line = Assert.Single(_app.Logs.Messages(Category), m => m.Contains("style-src-attr"));
        Assert.Contains("geblokkeerd inline", line);
        Assert.Contains("pagina /admin/", line);
        Assert.StartsWith("CSP-melding (tegengehouden door de browser): ", line);
        Assert.DoesNotContain("report-only", line);
        Assert.DoesNotContain("geheim", string.Join("\n", _app.Logs.Lines.Select(l => l.Message)));
    }

    [Fact]
    public async Task A_report_in_the_new_format_keeps_only_scheme_and_host_and_hides_the_token()
    {
        var body = """
            [{"type":"csp-violation","url":"https://deskslot.example.nl/r/TOKEN-geheim-123","user_agent":"Mozilla/5.0 browser-geheim",
              "body":{"documentURL":"https://deskslot.example.nl/r/TOKEN-geheim-123","blockedURL":"https://cdn.example.com/pad-geheim.js?q=geheim",
              "effectiveDirective":"script-src-elem","sample":"","referrer":""}}]
            """;
        var response = await Post(body, "application/reports+json");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var line = Assert.Single(_app.Logs.Messages(Category), m => m.Contains("script-src-elem"));
        Assert.Contains("geblokkeerd https://cdn.example.com,", line);
        Assert.Contains("pagina /r/…", line);
        Assert.DoesNotContain("geheim", string.Join("\n", _app.Logs.Lines.Select(l => l.Message)));
    }

    [Fact]
    public async Task The_same_report_twice_gives_one_log_line()
    {
        var body = """{"csp-report":{"document-uri":"https://deskslot.example.nl/","effective-directive":"img-src","blocked-uri":"data"}}""";
        await Post(body, "application/csp-report");
        await Post(body, "application/csp-report");
        Assert.Single(_app.Logs.Messages(Category), m => m.Contains("regel img-src"));
    }

    [Fact]
    public async Task Control_characters_do_not_reach_the_log()
    {
        var body = "{\"csp-report\":{\"document-uri\":\"https://deskslot.example.nl/\",\"effective-directive\":\"font-src\\r\\nNEPREGEL\",\"blocked-uri\":\"inline\"}}";
        Assert.Equal(HttpStatusCode.NoContent, (await Post(body, "application/csp-report")).StatusCode);
        Assert.DoesNotContain(_app.Logs.Messages(Category), m => m.Contains('\r') || m.Contains('\n'));
    }

    [Fact]
    public async Task A_body_over_8_KB_is_refused()
    {
        var body = "{\"csp-report\":{\"document-uri\":\"" + new string('a', 9000) + "\"}}";
        var response = await Post(body, "application/csp-report");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task A_body_over_8_KB_without_content_length_is_refused()
    {
        var content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(new string('a', 9000))));
        content.Headers.ContentType = new("application/csp-report");
        var request = new HttpRequestMessage(HttpMethod.Post, CspReportApi.Path) { Content = content };
        request.Headers.TransferEncodingChunked = true;
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("application/json")]
    public async Task Other_content_types_are_refused(string contentType)
    {
        var response = await Post("""{"csp-report":{}}""", contentType);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task Invalid_json_gives_400()
    {
        var response = await Post("geen json", "application/csp-report");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task The_endpoint_only_accepts_post()
    {
        var response = await _client.GetAsync(CspReportApi.Path);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }
}

/// <summary>Own app instance: the limit counts per app, so other tests do not use up the budget.</summary>
[Collection(WebCollection.Name)]
public class CspReportLimitTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;

    public CspReportLimitTests(ProductionApp app) => _app = app;

    [Fact]
    public async Task Above_20_reports_per_minute_from_one_address_gives_429_and_one_warning()
    {
        var client = _app.CreateClient();
        var body = """{"csp-report":{"document-uri":"https://deskslot.example.nl/","effective-directive":"img-src","blocked-uri":"inline"}}""";
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < RateLimits.CspReportsPerAddress + 3; i++)
            codes.Add((await client.PostAsync(CspReportApi.Path, new StringContent(body, Encoding.UTF8, "application/csp-report"))).StatusCode);

        Assert.All(codes.Take(RateLimits.CspReportsPerAddress), c => Assert.Equal(HttpStatusCode.NoContent, c));
        Assert.All(codes.Skip(RateLimits.CspReportsPerAddress), c => Assert.Equal(HttpStatusCode.TooManyRequests, c));

        var last = await client.PostAsync(CspReportApi.Path, new StringContent(body, Encoding.UTF8, "application/csp-report"));
        Assert.Equal("60", last.Headers.RetryAfter?.ToString());
        Assert.Contains("TooManyRequests", await last.Content.ReadAsStringAsync());
        // one summary warning per minute, not one per refused request
        var warning = Assert.Single(_app.Logs.Messages("DeskSlot.RateLimits"));
        Assert.Contains("Limiet csp-report-per-address geraakt", warning);
    }
}
