using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data.Ews;
using DeskSlot.Data.Topdesk;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>
/// The app with a made-up TOPdesk: the client talks to a handler in memory, and the network steps of
/// the connection test (DNS, port, certificate) always succeed. No call leaves the test.
/// </summary>
public sealed class TopdeskApp : AppFactory
{
    public TopdeskApp() : base("Development") { }

    public const string Version = "{\"version\":\"3.3.0\"}";
    public readonly List<HttpRequestMessage> Requests = new();
    public Func<HttpRequestMessage, HttpResponseMessage> Answer = Standard;

    public static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Standard(HttpRequestMessage r) => r.RequestUri!.AbsolutePath switch
    {
        "/tas/api/version" => Json(Version),
        // A name that does not exist gives 200 with an empty "item".
        "/tas/api/persons" => Json("{\"item\":[],\"size\":0}"),
        "/tas/api/assetmgmt/templates" => Json("{\"canCreate\":false,\"canWrite\":false,\"canReadActions\":false,\"dataSet\":[{\"id\":\"00000000-0000-4000-8000-000000000015\",\"text\":\"Laptop\",\"icon\":\"laptop\",\"archived\":false,\"properties\":null}]}"),
        "/tas/api/assetmgmt/assets" => new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new StringContent("{\"dataSet\":[],\"templates\":[]}", Encoding.UTF8, "application/x.topdesk-am-assets-v2+json") },
        _ => new HttpResponseMessage(HttpStatusCode.NotFound)
    };

    private sealed class Handler(TopdeskApp app) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (app.Requests) app.Requests.Add(request);
            return Task.FromResult(app.Answer(request));
        }
    }

    private sealed class Probes : IConnectionProbes, IAddressProbes
    {
        public Task<HostAddresses> ResolveAllAsync(string host, CancellationToken ct) =>
            Task.FromResult(new HostAddresses(true, [System.Net.IPAddress.Parse("192.0.2.10")], []));
        public Task<PortProbe> ConnectToAsync(System.Net.IPAddress address, CancellationToken ct) => Task.FromResult(new PortProbe(true, TimeSpan.FromMilliseconds(20)));
        public Task<ProbeResult> ResolveAsync(string host, CancellationToken ct) => Task.FromResult(new ProbeResult(true, "gevonden"));
        public Task<ProbeResult> ConnectAsync(string host, CancellationToken ct) => Task.FromResult(new ProbeResult(true, "bereikbaar"));
        public Task<ProbeResult> TlsAsync(string host, CancellationToken ct) => Task.FromResult(new ProbeResult(true, "vertrouwd"));
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<Probes>();
            s.AddSingleton<IConnectionProbes>(sp => sp.GetRequiredService<Probes>());
            s.AddSingleton<IAddressProbes>(sp => sp.GetRequiredService<Probes>());
            s.AddSingleton(sp => new TopdeskClient(new Handler(this), sp.GetRequiredService<TopdeskSettings>(), sp.GetRequiredService<TopdeskGate>(), null, sp.GetRequiredService<TopdeskHealth>()));
        });
    }
}

[Collection(WebCollection.Name)]
public class TopdeskApiTests : IClassFixture<TopdeskApp>
{
    private const string Address = AdminSession.Address;
    private const string Password = "verzonnen-applicatiewachtwoord-1";
    private readonly TopdeskApp _app;

    public TopdeskApiTests(TopdeskApp app) => _app = app;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TopdeskApp, Task<HttpClient>> Admins = new();
    private Task<HttpClient> Admin() => Admins.GetValue(_app, a => AdminSession.LoginAsync(a, "topdeskbeheer"));

    private static Task<HttpResponseMessage> Send(HttpClient c, HttpMethod m, string path, object? body = null) => c.SendAsync(Limits.Request(m, path, body, Address));

    private static async Task<JsonObject> Ok(Task<HttpResponseMessage> call)
    {
        var r = await call;
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private async Task<HttpClient> ConfiguredAsync(string address = "https://topdesk.voorbeeld.nl")
    {
        var admin = await Admin();
        await Ok(Send(admin, HttpMethod.Put, "/api/admin/topdesk", new { address, loginName = "api-deskslot", password = Password }));
        return admin;
    }

    [Fact]
    public async Task The_password_is_never_sent_back_and_the_state_says_whether_it_is_set()
    {
        var admin = await ConfiguredAsync();
        var r = await Send(admin, HttpMethod.Get, "/api/admin/topdesk");
        var text = await r.Content.ReadAsStringAsync();
        Assert.DoesNotContain(Password, text);
        var s = JsonNode.Parse(text)!;
        Assert.Equal("set", (string)s["password"]!);
        Assert.Equal("https://topdesk.voorbeeld.nl", (string)s["address"]!);
        Assert.True((bool)s["configured"]!);
        Assert.DoesNotContain(_app.Logs.Lines, l => l.Message.Contains(Password));
    }

    [Fact]
    public async Task The_connection_test_reads_four_times_with_basic_and_records_the_tested_address()
    {
        var admin = await ConfiguredAsync();
        lock (_app.Requests) _app.Requests.Clear();
        var t = await Ok(Send(admin, HttpMethod.Post, "/api/admin/topdesk/test", new { }));
        Assert.True((bool)t["ok"]!);
        Assert.Equal(TopdeskTexts.Steps.Length, t["steps"]!.AsArray().Count);
        List<HttpRequestMessage> calls;
        lock (_app.Requests) calls = _app.Requests.ToList();
        Assert.Equal(4, calls.Count);
        Assert.All(calls, c => Assert.Equal("Basic", c.Headers.Authorization!.Scheme));
        Assert.All(calls, c => Assert.Equal(HttpMethod.Get, c.Method));
        Assert.NotNull((string?)(await Ok(Send(admin, HttpMethod.Get, "/api/admin/topdesk")))["tested"]);
        var audit = await UserAdmin.Audit(_app, AuditTexts.TopdeskTestedText);
        Assert.Contains(audit, a => a.Details == "gelukt voor https://topdesk.voorbeeld.nl");
    }

    [Fact]
    public async Task A_refused_sign_in_stops_the_test_at_e()
    {
        var admin = await ConfiguredAsync();
        // TOPdesk returns the 401 as text/html.
        _app.Answer = r => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("<html><body>Unauthorized</body></html>", Encoding.UTF8, "text/html") };
        try
        {
            var t = await Ok(Send(admin, HttpMethod.Post, "/api/admin/topdesk/test", new { }));
            Assert.False((bool)t["ok"]!);
            var e = t["steps"]!.AsArray()[4]!;
            Assert.Equal("Failed", (string)e["status"]!);
            Assert.Equal(TopdeskTexts.LoginRefused, (string)e["text"]!);
            // The audit line shows a sentence, not the code.
            var audit = await UserAdmin.Audit(_app, AuditTexts.TopdeskTestedText);
            Assert.Contains(audit, a => a.Details!.Contains("TOPdesk weigerde de aanmelding (401)"));
            Assert.DoesNotContain(audit, a => a.Details!.Contains("http-401"));
        }
        finally { _app.Answer = TopdeskApp.Standard; }
    }

    [Fact]
    public async Task Another_address_wipes_the_password_with_a_message_and_an_audit_line()
    {
        var admin = await ConfiguredAsync();
        // With the filter on, another address also switches it off.
        Assert.True((bool)(await Ok(Send(admin, HttpMethod.Post, "/api/admin/topdesk/test", new { })))["ok"]!);
        await Ok(Send(admin, HttpMethod.Put, "/api/admin/topdesk/filter",
            new { enabled = true, showAllLink = false, dateField = "purchase-date", yearFallback = true, organizationField = "", departmentField = "" }));
        var r = await Ok(Send(admin, HttpMethod.Put, "/api/admin/topdesk", new { address = "https://andere.voorbeeld.nl", loginName = "api-deskslot", password = "" }));
        Assert.True((bool)r["passwordWiped"]!);
        Assert.Equal(TopdeskTexts.PasswordWipedAddress, (string)r["message"]!);
        Assert.Equal("notSet", (string)r["topdesk"]!["password"]!);
        Assert.True((bool)r["filterOff"]!);
        Assert.False((bool)r["topdesk"]!["filter"]!["enabled"]!);
        var audit = await UserAdmin.Audit(_app, AuditTexts.TopdeskChangedText);
        Assert.Contains(audit, a => a.Details!.Contains(AuditTexts.TopdeskPasswordWiped) && a.Details!.Contains(AuditTexts.TopdeskFilterOff));
        await ConfiguredAsync();
    }

    [Fact]
    public async Task Invalid_settings_give_400_and_clearing_twice_gives_400()
    {
        var admin = await ConfiguredAsync();
        var bad = await Send(admin, HttpMethod.Put, "/api/admin/topdesk", new { address = "https://topdesk.voorbeeld.nl/tas", loginName = "x", password = "" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains(TopdeskTexts.AddressPath, await bad.Content.ReadAsStringAsync());
        await Ok(Send(admin, HttpMethod.Post, "/api/admin/topdesk/password/clear", new { }));
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(admin, HttpMethod.Post, "/api/admin/topdesk/password/clear", new { })).StatusCode);
        Assert.Contains(await UserAdmin.Audit(_app, AuditTexts.TopdeskPasswordClearedText), _ => true);
        await ConfiguredAsync();
    }

    [Fact]
    public async Task Only_admins_reach_the_page_and_the_test_is_limited()
    {
        var anonymous = _app.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(anonymous, HttpMethod.Get, "/api/admin/topdesk")).StatusCode);
        var desk = await Desk.LoginAsync(_app, "topdeskbalie", Roles.Desk);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(desk, HttpMethod.Get, "/api/admin/topdesk")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(desk, HttpMethod.Post, "/api/admin/topdesk/test", new { })).StatusCode);

        var admin = await AdminSession.LoginAsync(_app, "topdesklimiet");
        await Ok(Send(admin, HttpMethod.Put, "/api/admin/topdesk", new { address = "https://topdesk.voorbeeld.nl", loginName = "api-deskslot", password = Password }));
        for (var i = 0; i < RateLimits.TopdeskTestsPerAdmin; i++) await Ok(Send(admin, HttpMethod.Post, "/api/admin/topdesk/test", new { }));
        await Limits.AssertTooMany(await Send(admin, HttpMethod.Post, "/api/admin/topdesk/test", new { }));
    }
}
