using System.Net;
using System.Net.Sockets;
using DeskSlot.Data.Net;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Ews;
using DeskSlot.Data.Topdesk;

namespace DeskSlot.Tests;

/// <summary>The answers of the TOPdesk API in Samples/Topdesk: real answers, anonymised, and a few made up (see README.md there).</summary>
internal static class TopdeskSamples
{
    public const string Laptop = "00000000-0000-4000-8000-000000000015";
    public const string Phone = "00000000-0000-4000-8000-000000000031";
    public const string Person = "00000000-0000-4000-8000-000000000045";

    public static string Folder()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DeskSlot.slnx"))) root = Path.GetDirectoryName(root)!;
        return Path.Combine(root, "tests", "DeskSlot.Tests", "Samples", "Topdesk");
    }

    public static System.Text.Json.JsonElement Parse(string name) => System.Text.Json.JsonDocument.Parse(Sample(name)).RootElement;

    public static string Sample(string name)
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DeskSlot.slnx"))) root = Path.GetDirectoryName(root)!;
        return File.ReadAllText(Path.Combine(root, "tests", "DeskSlot.Tests", "Samples", "Topdesk", name)).Trim();
    }
}

/// <summary>A made-up TOPdesk: answers per path, and remembers every request (also the headers).</summary>
internal sealed class FakeTopdesk : HttpMessageHandler
{
    public readonly List<HttpRequestMessage> Requests = new();
    public Func<HttpRequestMessage, HttpResponseMessage> Answer;
    public TimeSpan Delay = TimeSpan.Zero;
    /// <summary>Awaited before the answer, without the cancellation of the client: a request that only goes on when the test says so.</summary>
    public Func<HttpRequestMessage, Task>? Before;
    private int _running;
    public int MaxRunning;

    public FakeTopdesk() => Answer = Standard;

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    /// <summary>As TOPdesk does: a name that does not exist gives 200 with an empty "item", step h gives 206.</summary>
    public static HttpResponseMessage Standard(HttpRequestMessage r)
    {
        var path = r.RequestUri!.AbsolutePath;
        if (path == "/tas/api/version") return Json(TopdeskSamples.Sample("version.json"));
        if (path == "/tas/api/persons")
            return Json(TopdeskSamples.Sample(r.RequestUri.Query.Contains(Uri.EscapeDataString(TopdeskRules.TestUsername)) ? "a-persons-none.json" : "a-persons-found.json"));
        if (path == "/tas/api/assetmgmt/templates") return Json(TopdeskSamples.Sample("d-templates.json"));
        if (path == "/tas/api/assetmgmt/assets")
            return r.RequestUri.Query.Contains("linkedTo=") ? Json(TopdeskSamples.Sample("assets-v2-three.json")) : Json(TopdeskSamples.Sample("e-assets-pagesize-1.json"), HttpStatusCode.PartialContent);
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        lock (Requests) { Requests.Add(request); MaxRunning = Math.Max(MaxRunning, ++_running); }
        try
        {
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay, ct);
            if (Before is not null) await Before(request);
            return Answer(request);
        }
        finally { lock (Requests) _running--; }
    }
}

internal sealed class OkProbes : IConnectionProbes, IAddressProbes
{
    public static readonly IPAddress V4 = IPAddress.Parse("192.0.2.10");
    public static readonly IPAddress V6 = IPAddress.Parse("2001:db8::10");
    public ProbeResult Tls = new(true, "Vertrouwd certificaat.");
    public HostAddresses Found = new(true, [V4], [V6]);
    public PortProbe Port4 = new(true, TimeSpan.FromMilliseconds(80));
    public PortProbe Port6 = new(true, TimeSpan.FromMilliseconds(90));
    public Task<HostAddresses> ResolveAllAsync(string host, CancellationToken ct) => Task.FromResult(Found);
    public Task<PortProbe> ConnectToAsync(IPAddress address, CancellationToken ct) =>
        Task.FromResult(address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? Port6 : Port4);
    public Task<ProbeResult> ResolveAsync(string host, CancellationToken ct) => Task.FromResult(new ProbeResult(true, "gevonden"));
    public Task<ProbeResult> ConnectAsync(string host, CancellationToken ct) => Task.FromResult(new ProbeResult(true, "bereikbaar"));
    public Task<ProbeResult> TlsAsync(string host, CancellationToken ct) => Task.FromResult(Tls);
}

/// <summary>The TOPdesk link: the rules, the gate, the client, the settings and the connection test.</summary>
public class TopdeskTests
{
    private const string Address = "https://topdesk.voorbeeld.nl";
    private const string Login = "api-deskslot";
    private const string Password = "verzonnen-applicatiewachtwoord-1";

    // ---------------- rules ----------------

    [Theory]
    [InlineData(" https://TopDesk.Voorbeeld.nl/ ", "https://topdesk.voorbeeld.nl")]
    [InlineData("https://topdesk.voorbeeld.nl", "https://topdesk.voorbeeld.nl")]
    [InlineData("", "")]
    public void The_address_is_normalised(string input, string expected) => Assert.Equal(expected, TopdeskRules.NormalizeAddress(input));

    [Theory]
    [InlineData("https://topdesk.voorbeeld.nl", null)]
    [InlineData("", null)]
    [InlineData("http://topdesk.voorbeeld.nl", TopdeskTexts.AddressHttps)]
    [InlineData("https://topdesk.voorbeeld.nl/tas", TopdeskTexts.AddressPath)]
    [InlineData("https://topdesk.voorbeeld.nl/?x=1", TopdeskTexts.AddressPath)]
    [InlineData("https://iemand@topdesk.voorbeeld.nl", TopdeskTexts.AddressPath)]
    [InlineData("https://topdesk.voorbeeld.nl:8443", TopdeskTexts.AddressPort)]
    [InlineData("https://192.0.2.10", TopdeskTexts.AddressIp)]
    [InlineData("https://topdesk", TopdeskTexts.AddressDot)]
    public void The_address_must_be_https_with_a_host_name(string address, string? error) =>
        Assert.Equal(error, TopdeskRules.AddressError(TopdeskRules.NormalizeAddress(address)));

    [Theory]
    [InlineData("jvoorbeeld", true)]
    [InlineData("j.de-vries_2", true)]
    [InlineData("abcdefghijklmnopqrst", true)]
    [InlineData("abcdefghijklmnopqrstu", false)]   // 21: longer than networkLoginName
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("a;archived==true", false)]          // no FIQL in the query
    [InlineData("a,b", false)]
    [InlineData("a b", false)]
    [InlineData("jösé", false)]
    [InlineData("DOMEIN\\jan", false)]
    public void Only_a_plain_user_name_is_sent(string? name, bool ok) => Assert.Equal(ok, TopdeskRules.IsLookupName(name));

    [Theory]
    [InlineData(TopdeskSamples.Laptop, true)]
    [InlineData("11111111222243338444555555555555", true)]
    [InlineData("1111", false)]
    [InlineData("11111111-2222-4333-8444-55555555555'", false)]
    public void An_object_id_is_a_guid(string id, bool ok) => Assert.Equal(ok, TopdeskRules.IsObjectId(id));

    [Fact]
    public void The_login_name_has_no_colon_and_the_password_no_control_characters()
    {
        Assert.Contains(TopdeskTexts.LoginInvalid, TopdeskRules.Validate(new TopdeskOptions { Address = Address, LoginName = "a:b" }));
        Assert.Empty(TopdeskRules.Validate(new TopdeskOptions { Address = Address, LoginName = Login }));
        Assert.Null(TopdeskRules.PasswordError("met:dubbele:punt"));
        Assert.Equal(TopdeskTexts.PasswordInvalid, TopdeskRules.PasswordError("a\nb"));
        Assert.NotNull(TopdeskRules.PasswordError(new string('x', TopdeskRules.MaxPasswordLength + 1)));
    }

    // ---------------- the gate ----------------

    [Fact]
    public async Task After_a_failure_the_gate_waits_five_minutes_or_the_retry_after_capped_at_an_hour()
    {
        var time = new FixedTime(new DateTimeOffset(2026, 11, 25, 9, 0, 0, TimeSpan.Zero));
        var gate = new TopdeskGate(time);
        gate.Failed();
        Assert.Equal(TopdeskGateRefusal.Waiting, (await gate.TryEnterAsync(default)).Refusal);
        time.Now = time.Now.AddMinutes(4).AddSeconds(59);
        Assert.Equal(TopdeskGateRefusal.Waiting, (await gate.TryEnterAsync(default)).Refusal);
        time.Now = time.Now.AddSeconds(1);
        var (slot, refusal) = await gate.TryEnterAsync(default);
        Assert.Equal(TopdeskGateRefusal.None, refusal);
        slot!.Dispose();

        gate.Failed(TimeSpan.FromSeconds(30));
        Assert.Equal(time.Now.UtcDateTime.AddSeconds(30), gate.WaitUntilUtc);
        gate.Succeeded();
        Assert.Equal(DateTime.MinValue, gate.WaitUntilUtc);
        gate.Failed(TimeSpan.FromDays(2));
        Assert.Equal(time.Now.UtcDateTime + TopdeskGate.MaxBackOff, gate.WaitUntilUtc);
        // The connection test does not wait (it ignores the waiting time) and does not count as refused.
        using (await gate.EnterForTestAsync(default)) { }
    }

    [Fact]
    public async Task The_ceiling_is_300_per_minute_for_the_whole_app()
    {
        Assert.Equal(300, TopdeskGate.MaxPerMinute);
        var time = new FixedTime(new DateTimeOffset(2026, 11, 25, 9, 0, 0, TimeSpan.Zero));
        var gate = new TopdeskGate(time);
        for (var i = 0; i < TopdeskGate.MaxPerMinute; i++) (await gate.TryEnterAsync(default)).Slot!.Dispose();
        Assert.Equal(TopdeskGateRefusal.Ceiling, (await gate.TryEnterAsync(default)).Refusal);
        // Not a failure: no waiting time.
        Assert.Equal(DateTime.MinValue, gate.WaitUntilUtc);
        time.Now = time.Now.AddMinutes(1);
        var (slot, refusal) = await gate.TryEnterAsync(default);
        Assert.Equal(TopdeskGateRefusal.None, refusal);
        slot!.Dispose();
    }

    [Fact]
    public async Task At_most_two_calls_run_at_the_same_time()
    {
        using var env = new TestEnv();
        var fake = new FakeTopdesk { Delay = TimeSpan.FromMilliseconds(100) };
        var (client, _) = await ClientAsync(env, fake);
        var c = new TopdeskConnection(Address, Login, Password);
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => client.SendAsync(c, TopdeskClient.VersionPath, TopdeskClient.JsonType, test: false, default)));
        Assert.Equal(2, fake.MaxRunning);
        Assert.Equal(2, client.Gate.MaxSeenConcurrent);
    }

    // ---------------- the client ----------------

    private static async Task<(TopdeskClient Client, TopdeskSettings Settings)> ClientAsync(TestEnv env, FakeTopdesk fake, bool configure = true)
    {
        var settings = new TopdeskSettings(env.Factory, new SecretProtector(new EphemeralDataProtectionProvider(), NullLogger<SecretProtector>.Instance), env.Time);
        if (configure) Assert.True((await settings.SaveAsync(new TopdeskOptions { Address = Address, LoginName = Login }, Password, "beheerder")).Ok);
        return (new TopdeskClient(fake, settings, new TopdeskGate(env.Time)), settings);
    }

    private static AssetQuery Query(string username = "jvoorbeeld") => new(username, [TopdeskSamples.Laptop, TopdeskSamples.Phone], "purchase-date");

    [Fact]
    public async Task The_assets_of_a_person_are_found_with_two_calls_and_only_the_asked_fields()
    {
        using var env = new TestEnv();
        var fake = new FakeTopdesk();
        var (client, _) = await ClientAsync(env, fake);
        var r = await client.FindAsync(Query(), default);

        Assert.Equal(AssetLookupOutcome.Found, r.Outcome);
        Assert.Equal(2, fake.Requests.Count);
        var persons = fake.Requests[0];
        Assert.Equal("Basic", persons.Headers.Authorization!.Scheme);
        Assert.Equal(Login + ":" + Password, Encoding.UTF8.GetString(Convert.FromBase64String(persons.Headers.Authorization.Parameter!)));
        Assert.Equal(TopdeskClient.PersonsV2Type, persons.Headers.Accept.Single().MediaType);
        Assert.Equal("networkLoginName==jvoorbeeld;archived==false", Uri.UnescapeDataString(persons.RequestUri!.Query.Split('&')[0]["?query=".Length..]));
        var assets = fake.Requests[1];
        Assert.Equal(TopdeskClient.AssetsV2Type, assets.Headers.Accept.Single().MediaType);
        var query = Uri.UnescapeDataString(assets.RequestUri!.Query);
        Assert.Contains($"linkedTo=person/{TopdeskSamples.Person}", query);
        Assert.Contains("archived=false", query);
        Assert.Contains("fields=name,purchase-date", query);
        Assert.Contains($"$filter=templateId in ['{TopdeskSamples.Laptop}','{TopdeskSamples.Phone}']", query);

        Assert.Equal(new[] { "W21001", "G22002", "W19003" }, r.Assets.Select(a => a.Name));
        Assert.Equal(TopdeskSamples.Laptop, r.Assets[0].TemplateId);
        // Without "type_id": the template from "templates" of the same answer, by the name in "@type".
        Assert.Equal(TopdeskSamples.Laptop, r.Assets[2].TemplateId);
        Assert.Null(r.Assets[2].PurchasedUtc);
    }

    [Fact]
    public async Task A_template_that_was_not_asked_is_left_out()
    {
        using var env = new TestEnv();
        var (client, _) = await ClientAsync(env, new FakeTopdesk());
        var r = await client.FindAsync(new AssetQuery("jvoorbeeld", [TopdeskSamples.Phone], "purchase-date"), default);
        Assert.Equal(new[] { "G22002" }, r.Assets.Select(a => a.Name));
    }

    [Theory]
    // Winter: midnight 1 January in the Netherlands is 23:00 UTC the day before.
    [InlineData("2020-12-31T23:00:00.000", 2020, 12, 31, 23)]
    // Summer: midnight 1 July is 22:00 UTC.
    [InlineData("2022-06-30T22:00:00.000", 2022, 6, 30, 22)]
    [InlineData("2020-01-20T23:00:00.000Z", 2020, 1, 20, 23)]
    public void A_date_of_topdesk_is_read_as_utc(string value, int y, int m, int d, int h)
    {
        var parsed = TopdeskClient.ReadUtc(System.Text.Json.JsonDocument.Parse($"\"{value}\"").RootElement)!.Value;
        Assert.Equal(DateTimeKind.Utc, parsed.Kind);
        Assert.Equal(new DateTime(y, m, d, h, 0, 0, DateTimeKind.Utc), parsed);
    }

    [Fact]
    public void Empty_or_unreadable_dates_are_null()
    {
        Assert.Null(TopdeskClient.ReadUtc(System.Text.Json.JsonDocument.Parse("\"\"").RootElement));
        Assert.Null(TopdeskClient.ReadUtc(System.Text.Json.JsonDocument.Parse("null").RootElement));
        Assert.Null(TopdeskClient.ReadUtc(System.Text.Json.JsonDocument.Parse("\"gisteren\"").RootElement));
    }

    [Fact]
    public void Persons_are_read_in_version_2_and_version_1()
    {
        Assert.Equal(new[] { TopdeskSamples.Person }, TopdeskClient.ReadPersonIds(TopdeskSamples.Parse("a-persons-found.json")));
        Assert.Equal(new[] { TopdeskSamples.Person }, TopdeskClient.ReadPersonIds(TopdeskSamples.Parse("b-persons-fields-id.json")));
        Assert.Empty(TopdeskClient.ReadPersonIds(TopdeskSamples.Parse("a-persons-none.json")));
        Assert.Equal(new[] { TopdeskSamples.Person }, TopdeskClient.ReadPersonIds(System.Text.Json.JsonDocument.Parse(TopdeskSamples.Sample("persons-v1-one.json")).RootElement));
        Assert.Equal(2, TopdeskClient.ReadPersonIds(System.Text.Json.JsonDocument.Parse(TopdeskSamples.Sample("persons-v2-two.json")).RootElement).Count);
    }

    [Fact]
    public void Templates_are_read_with_their_name_in_text()
    {
        // An object with canCreate, canWrite, canReadActions and dataSet; per template id, text, icon, archived, properties.
        var t = TopdeskClient.ReadTemplates(TopdeskSamples.Parse("d-templates.json"));
        Assert.Equal(new[] { "Laptop", "Monitor", "Smartphone", "Tablet", "Telefoonnummer" }, t.Select(x => x.Name));
        Assert.Equal(TopdeskSamples.Laptop, t[0].Id);
        Assert.Equal("3.3.0", TopdeskClient.ReadVersion(System.Text.Json.JsonDocument.Parse(TopdeskSamples.Sample("version.json")).RootElement));
    }

    [Theory]
    [InlineData("persons-v2-two.json")]   // more than one person: never a guess
    [InlineData("a-persons-none.json")]   // 200 with an empty "item"
    [InlineData(null)]                    // 204: nobody
    public async Task No_person_or_more_than_one_person_is_unknown(string? sample)
    {
        using var env = new TestEnv();
        var fake = new FakeTopdesk();
        fake.Answer = r => r.RequestUri!.AbsolutePath == "/tas/api/persons"
            ? sample is null ? new HttpResponseMessage(HttpStatusCode.NoContent) : FakeTopdesk.Json(TopdeskSamples.Sample(sample))
            : FakeTopdesk.Standard(r);
        var (client, _) = await ClientAsync(env, fake);
        Assert.Equal(AssetLookupOutcome.PersonUnknown, (await client.FindAsync(Query(), default)).Outcome);
        Assert.Single(fake.Requests);
    }

    [Fact]
    public async Task A_name_that_may_not_be_sent_makes_no_call()
    {
        using var env = new TestEnv();
        var fake = new FakeTopdesk();
        var (client, _) = await ClientAsync(env, fake);
        Assert.Equal(AssetLookupOutcome.PersonUnknown, (await client.FindAsync(Query("a;archived==true"), default)).Outcome);
        Assert.Empty(fake.Requests);
    }

    [Fact]
    public async Task Without_settings_the_link_is_not_configured()
    {
        using var env = new TestEnv();
        var fake = new FakeTopdesk();
        var (client, _) = await ClientAsync(env, fake, configure: false);
        Assert.Equal(AssetLookupOutcome.NotConfigured, (await client.FindAsync(Query(), default)).Outcome);
        Assert.Empty(fake.Requests);
    }

    [Fact]
    public async Task A_429_gives_no_answer_and_the_gate_waits_the_retry_after()
    {
        using var env = new TestEnv();
        var fake = new FakeTopdesk();
        fake.Answer = _ => { var m = new HttpResponseMessage(HttpStatusCode.TooManyRequests); m.Headers.RetryAfter = new(TimeSpan.FromSeconds(120)); return m; };
        var (client, _) = await ClientAsync(env, fake);
        var r = await client.FindAsync(Query(), default);
        Assert.Equal(AssetLookupOutcome.NoAnswer, r.Outcome);
        Assert.Equal("http-429", r.Reason);
        Assert.Equal(env.Time.Now.UtcDateTime.AddSeconds(120), client.Gate.WaitUntilUtc);
        // While waiting: no call at all.
        Assert.Equal("waiting", (await client.FindAsync(Query(), default)).Reason);
        Assert.Single(fake.Requests);
    }

    [Fact]
    public async Task A_refused_sign_in_gives_no_answer_and_a_waiting_time_of_five_minutes()
    {
        using var env = new TestEnv();
        var fake = new FakeTopdesk { Answer = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized) };
        var (client, _) = await ClientAsync(env, fake);
        Assert.Equal("http-401", (await client.FindAsync(Query(), default)).Reason);
        Assert.Equal(env.Time.Now.UtcDateTime + TopdeskGate.DefaultBackOff, client.Gate.WaitUntilUtc);
    }

    [Fact]
    public async Task A_redirect_is_not_followed_and_a_large_or_broken_answer_is_not_read()
    {
        using var env = new TestEnv();
        var fake = new FakeTopdesk();
        var (client, _) = await ClientAsync(env, fake);
        var c = new TopdeskConnection(Address, Login, Password);
        fake.Answer = _ => { var m = new HttpResponseMessage(HttpStatusCode.Found); m.Headers.Location = new Uri("https://elders.voorbeeld.nl/"); return m; };
        Assert.Equal(TopdeskCallStatus.Redirect, (await client.SendAsync(c, TopdeskClient.VersionPath, TopdeskClient.JsonType, true, default)).Status);
        Assert.Single(fake.Requests);
        fake.Answer = _ => FakeTopdesk.Json("\"" + new string('x', TopdeskClient.MaxBytes) + "\"");
        Assert.Equal(TopdeskCallStatus.TooLarge, (await client.SendAsync(c, TopdeskClient.VersionPath, TopdeskClient.JsonType, true, default)).Status);
        fake.Answer = _ => FakeTopdesk.Json("{\"version\": ");
        Assert.Equal(TopdeskCallStatus.InvalidJson, (await client.SendAsync(c, TopdeskClient.VersionPath, TopdeskClient.JsonType, true, default)).Status);
        fake.Answer = _ => FakeTopdesk.Json(string.Concat(Enumerable.Repeat("[", TopdeskClient.MaxDepth + 2)) + string.Concat(Enumerable.Repeat("]", TopdeskClient.MaxDepth + 2)));
        Assert.Equal(TopdeskCallStatus.InvalidJson, (await client.SendAsync(c, TopdeskClient.VersionPath, TopdeskClient.JsonType, true, default)).Status);
    }

    [Fact]
    public async Task The_handler_follows_no_redirects_and_uses_no_proxy()
    {
        using var h = TopdeskClient.CreateHandler();
        Assert.False(h.AllowAutoRedirect);
        Assert.False(h.UseProxy);
        Assert.False(h.UseCookies);
        Assert.Null(h.SslOptions.RemoteCertificateValidationCallback);   // normal certificate checking, never off
        await Task.CompletedTask;
    }

    [Fact]
    public void The_lab_answer_of_the_assets_has_the_template_in_type_id()
    {
        // "@type" has only name and icon, "templates" is empty, the template is "type_id".
        var list = TopdeskClient.ReadAssets(TopdeskSamples.Parse("c-assets-of-person.json"), "purchase-date")!;
        var a = Assert.Single(list);
        Assert.Equal("W26001", a.Name);
        Assert.Equal(TopdeskSamples.Laptop, a.TemplateId);
        // "2026-09-01T22:00:00.000" is UTC without a Z: 2 September 2026 in the Netherlands.
        Assert.Equal(new DateTime(2026, 9, 1, 22, 0, 0, DateTimeKind.Utc), a.PurchasedUtc);
        // The answer of step h (fields=name) also has type_id.
        Assert.Single(TopdeskClient.ReadAssets(TopdeskSamples.Parse("e-assets-pagesize-1.json"), "")!);
    }

    [Fact]
    public void The_sample_answers_hold_no_data_of_an_organisation()
    {
        // No data of an organisation: only made-up GUIDs, the example domain, no IP addresses, and only five templates.
        foreach (var file in Directory.GetFiles(TopdeskSamples.Folder()))
        {
            var text = File.ReadAllText(file);
            var name = Path.GetFileName(file);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}"))
                Assert.True(m.Value.StartsWith("00000000-0000-4000-8000-0000000000", StringComparison.Ordinal), $"{name}: {m.Value}");
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"[\w.+-]+@([\w-]+\.)+[\w-]+"))
                Assert.EndsWith("@voorbeeld.nl", m.Value);
            Assert.DoesNotMatch(@"\b\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}\b", text);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"https?://([^/\s""`)]+)"))
                Assert.True(m.Groups[1].Value.EndsWith("voorbeeld.nl", StringComparison.Ordinal), $"{name}: {m.Value}");
        }
        var templates = TopdeskClient.ReadTemplates(TopdeskSamples.Parse("d-templates.json")).Select(t => t.Name);
        Assert.Equal(new[] { "Laptop", "Monitor", "Smartphone", "Tablet", "Telefoonnummer" }, templates);
    }

    [Fact]
    public void Every_sample_answer_is_read_within_the_maximum_depth()
    {
        foreach (var file in Directory.GetFiles(TopdeskSamples.Folder(), "*.json"))
            using (System.Text.Json.JsonDocument.Parse(File.ReadAllText(file), new System.Text.Json.JsonDocumentOptions { MaxDepth = TopdeskClient.MaxDepth })) { }
    }

    [Fact]
    public async Task An_error_answer_is_never_read_as_json()
    {
        using var env = new TestEnv();
        var fake = new FakeTopdesk();
        var (client, _) = await ClientAsync(env, fake);
        var c = new TopdeskConnection(Address, Login, Password);
        // TOPdesk returns the 401 as text/html.
        fake.Answer = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent(TopdeskSamples.Sample("f-version-401.html"), Encoding.UTF8, "text/html") };
        var call = await client.SendAsync(c, TopdeskClient.VersionPath, TopdeskClient.JsonType, true, default);
        Assert.Equal(TopdeskCallStatus.Unauthorized, call.Status);
        Assert.Null(call.Json);
        Assert.Equal("http-401", call.Code);
        // One asset in the v2 format gives 406 with an empty body without a content type.
        fake.Answer = _ => new HttpResponseMessage(HttpStatusCode.NotAcceptable) { Content = new ByteArrayContent([]) };
        Assert.Equal(TopdeskCallStatus.NotAcceptable, (await client.SendAsync(c, TopdeskClient.AssetsProbePath, TopdeskClient.AssetsV2Type, true, default)).Status);
    }

    // ---------------- the settings ----------------

    [Fact]
    public async Task The_password_is_stored_encrypted_and_never_in_an_audit_line()
    {
        using var env = new TestEnv();
        var (_, settings) = await ClientAsync(env, new FakeTopdesk());
        Assert.Equal(TopdeskPasswordStatus.Set, (await settings.GetAsync()).Password);
        Assert.Equal(Password, (await settings.GetConnectionAsync())!.Password);
        await using var db = env.Factory.CreateDbContext();
        Assert.DoesNotContain(db.Settings.ToList(), s => s.Value.Contains(Password));
        Assert.DoesNotContain(db.AuditLog.ToList(), a => (a.Details ?? "").Contains(Password) || a.Action.Contains(Password));
        Assert.Contains(db.AuditLog.ToList(), a => a.Action == AuditKeys.TopdeskPasswordChanged);
    }

    [Fact]
    public async Task Another_address_wipes_the_password_and_another_login_name_keeps_it()
    {
        using var env = new TestEnv();
        var (_, settings) = await ClientAsync(env, new FakeTopdesk());
        await settings.RecordTestAsync(Address, true, AuditEvents.TopdeskTestOk(Address), "beheerder");

        var r = await settings.SaveAsync(new TopdeskOptions { Address = Address, LoginName = "ander-account" }, null, "beheerder");
        Assert.True(r.Ok);
        Assert.False(r.PasswordWiped);
        Assert.Equal(TopdeskPasswordStatus.Set, (await settings.GetAsync()).Password);
        // A test counts only for the settings it was done with.
        Assert.Null(await settings.TestedAsync());

        r = await settings.SaveAsync(new TopdeskOptions { Address = "https://andere.voorbeeld.nl", LoginName = "ander-account" }, null, "beheerder");
        Assert.True(r.PasswordWiped);
        Assert.Equal(TopdeskPasswordStatus.NotSet, (await settings.GetAsync()).Password);
        Assert.Null(await settings.GetConnectionAsync());
        await using var db = env.Factory.CreateDbContext();
        var line = db.AuditLog.OrderBy(a => a.Id).ToList().Last(a => a.Action == AuditKeys.TopdeskSettingsChanged).Text();
        Assert.Contains("adres: https://topdesk.voorbeeld.nl → https://andere.voorbeeld.nl", line);
        Assert.Contains(AuditTexts.TopdeskPasswordWiped, line);
    }

    // Another address switches the filter off, in the same save.
    [Fact]
    public async Task Another_address_switches_the_filter_off_with_a_note_in_the_audit_line()
    {
        using var env = new TestEnv();
        var (_, settings) = await ClientAsync(env, new FakeTopdesk());
        await settings.RecordTestAsync(Address, true, AuditEvents.TopdeskTestOk(Address), "beheerder");
        Assert.True((await settings.SaveFilterAsync(new TopdeskFilterOptions { Enabled = true, ShowAllLink = true }, "beheerder")).Ok);

        var r = await settings.SaveAsync(new TopdeskOptions { Address = "https://andere.voorbeeld.nl", LoginName = Login }, null, "beheerder");
        Assert.True(r.Ok);
        Assert.True(r.FilterOff);
        var filter = await settings.GetFilterAsync();
        Assert.False(filter.Enabled);
        Assert.True(filter.ShowAllLink);   // the rest of the filter stays
        await using (var db = env.Factory.CreateDbContext())
        {
            var line = db.AuditLog.OrderBy(a => a.Id).ToList().Last(a => a.Action == AuditKeys.TopdeskSettingsChanged).Text();
            Assert.Contains(AuditTexts.TopdeskPasswordWiped, line);
            Assert.Contains(AuditTexts.TopdeskFilterOff, line);
        }
        // On again only after a successful test with the new address (the existing rule).
        Assert.False((await settings.SaveFilterAsync(new TopdeskFilterOptions { Enabled = true, ShowAllLink = true }, "beheerder")).Ok);
    }

    [Theory]
    [InlineData("ander-account", null)]
    [InlineData(Login, "nieuw-applicatiewachtwoord")]
    public async Task Another_login_name_or_a_new_password_leaves_the_filter_on(string login, string? password)
    {
        using var env = new TestEnv();
        var (_, settings) = await ClientAsync(env, new FakeTopdesk());
        await settings.RecordTestAsync(Address, true, AuditEvents.TopdeskTestOk(Address), "beheerder");
        Assert.True((await settings.SaveFilterAsync(new TopdeskFilterOptions { Enabled = true }, "beheerder")).Ok);
        var r = await settings.SaveAsync(new TopdeskOptions { Address = Address, LoginName = login }, password, "beheerder");
        Assert.True(r.Ok);
        Assert.False(r.FilterOff);
        Assert.True((await settings.GetFilterAsync()).Enabled);
    }

    [Fact]
    public async Task The_same_address_in_other_capitals_is_the_same_address_and_leaves_the_filter_on()
    {
        using var env = new TestEnv();
        var (_, settings) = await ClientAsync(env, new FakeTopdesk());
        await settings.RecordTestAsync(Address, true, AuditEvents.TopdeskTestOk(Address), "beheerder");
        Assert.True((await settings.SaveFilterAsync(new TopdeskFilterOptions { Enabled = true }, "beheerder")).Ok);
        var r = await settings.SaveAsync(new TopdeskOptions { Address = Address.ToUpperInvariant().Replace("HTTPS://", "https://"), LoginName = Login }, null, "beheerder");
        Assert.True(r.Ok);
        Assert.False(r.FilterOff);
        Assert.False(r.PasswordWiped);
        Assert.True((await settings.GetFilterAsync()).Enabled);
    }

    [Fact]
    public async Task Another_address_with_a_new_password_keeps_the_new_one()
    {
        using var env = new TestEnv();
        var (_, settings) = await ClientAsync(env, new FakeTopdesk());
        var r = await settings.SaveAsync(new TopdeskOptions { Address = "https://andere.voorbeeld.nl", LoginName = Login }, "nieuw-wachtwoord-2", "beheerder");
        Assert.False(r.PasswordWiped);
        Assert.Equal("nieuw-wachtwoord-2", (await settings.GetConnectionAsync())!.Password);
    }

    [Fact]
    public async Task Clearing_the_password_and_saving_nothing()
    {
        using var env = new TestEnv();
        var (_, settings) = await ClientAsync(env, new FakeTopdesk());
        Assert.Equal(TopdeskTexts.NoChanges, (await settings.SaveAsync(new TopdeskOptions { Address = Address, LoginName = Login }, "", "beheerder")).Changes);
        Assert.True(await settings.ClearPasswordAsync("beheerder"));
        Assert.False(await settings.ClearPasswordAsync("beheerder"));
        Assert.Equal(TopdeskPasswordStatus.NotSet, (await settings.GetAsync()).Password);
    }

    [Fact]
    public async Task Invalid_settings_are_refused()
    {
        using var env = new TestEnv();
        var (_, settings) = await ClientAsync(env, new FakeTopdesk(), configure: false);
        var r = await settings.SaveAsync(new TopdeskOptions { Address = "http://topdesk.voorbeeld.nl", LoginName = Login }, null, "beheerder");
        Assert.False(r.Ok);
        Assert.Contains(TopdeskTexts.AddressHttps, r.Errors);
    }

    // ---------------- the connection test ----------------

    private static async Task<(TopdeskConnectionTest Test, FakeTopdesk Fake, OkProbes Probes)> TestAsync(TestEnv env, bool configure = true)
    {
        var fake = new FakeTopdesk();
        var (client, settings) = await ClientAsync(env, fake, configure);
        var probes = new OkProbes();
        return (new TopdeskConnectionTest(probes, probes, client, settings), fake, probes);
    }

    [Fact]
    public async Task The_connection_test_runs_steps_a_to_h_and_reads_only()
    {
        using var env = new TestEnv();
        var (test, fake, _) = await TestAsync(env);
        var r = await test.RunAsync(default);
        Assert.True(r.Outcome.Ok);
        Assert.Equal(TopdeskTexts.Steps, r.Outcome.Steps.Select(s => s.Name));
        Assert.All(r.Outcome.Steps, s => Assert.Equal(StepStatus.Ok, s.Status));
        Assert.Contains("3.3.0", r.Outcome.Steps[4].Text);
        Assert.Equal("5 sjablonen gevonden.", r.Outcome.Steps[6].Text);
        // Step h: the real answer is 206 (Partial Content), which counts as an answer.
        Assert.Equal(StepStatus.Ok, r.Outcome.Steps[7].Status);
        Assert.All(fake.Requests, q => Assert.Equal(HttpMethod.Get, q.Method));
        Assert.Equal(4, fake.Requests.Count);
        Assert.Equal(TopdeskTexts.PersonsOk, r.Outcome.Steps[5].Text);
        Assert.Equal(AuditKeys.TopdeskTested, r.Outcome.Audit.Key);
    }

    [Fact]
    public async Task Without_settings_the_test_stops_at_a()
    {
        using var env = new TestEnv();
        var (test, fake, _) = await TestAsync(env, configure: false);
        var r = await test.RunAsync(default);
        Assert.False(r.Outcome.Ok);
        Assert.Equal(StepStatus.Failed, r.Outcome.Steps[0].Status);
        Assert.Equal(TopdeskTexts.AddressMissing, r.Outcome.Steps[0].Text);
        Assert.All(r.Outcome.Steps.Skip(1), s => Assert.Equal(StepStatus.NotRun, s.Status));
        Assert.Empty(fake.Requests);
    }

    [Theory]
    [InlineData("/tas/api/version", HttpStatusCode.Unauthorized, 4, TopdeskTexts.LoginRefused)]
    [InlineData("/tas/api/version", HttpStatusCode.Forbidden, 4, TopdeskTexts.LoginForbidden)]
    [InlineData("/tas/api/persons", HttpStatusCode.Forbidden, 5, TopdeskTexts.PersonsForbidden)]
    [InlineData("/tas/api/assetmgmt/templates", HttpStatusCode.Forbidden, 6, TopdeskTexts.TemplatesForbidden)]
    [InlineData("/tas/api/assetmgmt/assets", HttpStatusCode.Forbidden, 7, TopdeskTexts.AssetsForbidden)]
    [InlineData("/tas/api/assetmgmt/assets", HttpStatusCode.NotAcceptable, 7, TopdeskTexts.NotAcceptable)]
    public async Task Each_step_names_its_own_missing_right(string path, HttpStatusCode status, int step, string text)
    {
        using var env = new TestEnv();
        var (test, fake, _) = await TestAsync(env);
        fake.Answer = r => r.RequestUri!.AbsolutePath == path ? new HttpResponseMessage(status) : FakeTopdesk.Standard(r);
        var r = await test.RunAsync(default);
        Assert.False(r.Outcome.Ok);
        Assert.Equal(StepStatus.Failed, r.Outcome.Steps[step].Status);
        Assert.Equal(text, r.Outcome.Steps[step].Text);
        Assert.All(r.Outcome.Steps.Skip(step + 1), s => Assert.Equal(StepStatus.NotRun, s.Status));
        Assert.Equal(TopdeskTexts.Steps[step][..1], r.Outcome.Audit.Params["step"]!.ToString());
    }

    [Fact]
    public async Task A_certificate_chain_that_cannot_be_checked_gets_the_sentence_about_root_certificates()
    {
        using var env = new TestEnv();
        var (test, fake, probes) = await TestAsync(env);
        probes.Tls = new ProbeResult(false, "Het certificaat wordt niet vertrouwd.", "PartialChain");
        var r = await test.RunAsync(default);
        Assert.Equal(StepStatus.Failed, r.Outcome.Steps[3].Status);
        Assert.EndsWith(TopdeskTexts.ChainHint, r.Outcome.Steps[3].Text);
        Assert.Empty(fake.Requests);
        // A wrong name is not a chain problem.
        probes.Tls = new ProbeResult(false, "De naam staat niet in het certificaat.", "naam past niet");
        Assert.DoesNotContain(TopdeskTexts.ChainHint, (await test.RunAsync(default)).Outcome.Steps[3].Text);
    }

    [Fact]
    public async Task Steps_b_and_c_show_ipv4_and_ipv6_apart()
    {
        using var env = new TestEnv();
        var (test, _, _) = await TestAsync(env);
        var r = await test.RunAsync(default);
        Assert.Equal("topdesk.voorbeeld.nl gevonden. IPv4: 192.0.2.10. IPv6: 2001:db8::10.", r.Outcome.Steps[1].Text);
        Assert.Equal("IPv4: poort 443 bereikbaar (80 ms). IPv6: poort 443 bereikbaar (90 ms).", r.Outcome.Steps[2].Text);
    }

    [Fact]
    public async Task Ipv6_that_does_not_answer_is_fine_when_ipv4_works()
    {
        // A machine with an IPv6 address via Router Advertisement, but no IPv6 route to the outside.
        using var env = new TestEnv();
        var (test, _, probes) = await TestAsync(env);
        probes.Port6 = new PortProbe(false, NetworkProbes.ConnectTimeout, "time-out");
        var r = await test.RunAsync(default);
        Assert.True(r.Outcome.Ok);
        Assert.Equal(StepStatus.Ok, r.Outcome.Steps[2].Status);
        Assert.Equal("IPv4: poort 443 bereikbaar (80 ms). IPv6: poort 443 niet bereikbaar (geen antwoord binnen 5 seconden). " + TopdeskTexts.PortNoV6, r.Outcome.Steps[2].Text);
        // The other way round.
        probes.Port6 = new PortProbe(true, TimeSpan.FromMilliseconds(90));
        probes.Port4 = new PortProbe(false, TimeSpan.FromMilliseconds(12), "ConnectionRefused");
        r = await test.RunAsync(default);
        Assert.True(r.Outcome.Ok);
        Assert.EndsWith(TopdeskTexts.PortNoV4, r.Outcome.Steps[2].Text);
        Assert.Contains("IPv4: poort 443 niet bereikbaar (ConnectionRefused, na 12 ms).", r.Outcome.Steps[2].Text);
    }

    [Fact]
    public async Task Without_ipv6_addresses_step_c_tests_only_ipv4_and_without_any_working_family_it_fails()
    {
        using var env = new TestEnv();
        var (test, fake, probes) = await TestAsync(env);
        probes.Found = new HostAddresses(true, [OkProbes.V4], []);
        var r = await test.RunAsync(default);
        Assert.Contains("IPv6: geen.", r.Outcome.Steps[1].Text);
        Assert.Equal("IPv4: poort 443 bereikbaar (80 ms).", r.Outcome.Steps[2].Text);

        probes.Found = new HostAddresses(true, [OkProbes.V4], [OkProbes.V6]);
        probes.Port4 = new PortProbe(false, NetworkProbes.ConnectTimeout, "time-out");
        probes.Port6 = new PortProbe(false, NetworkProbes.ConnectTimeout, "time-out");
        fake.Requests.Clear();
        r = await test.RunAsync(default);
        Assert.False(r.Outcome.Ok);
        Assert.Equal(StepStatus.Failed, r.Outcome.Steps[2].Status);
        Assert.EndsWith(TopdeskTexts.PortNone, r.Outcome.Steps[2].Text);
        Assert.Equal("time-out", r.Outcome.Audit.Params["code"]!.ToString());
        Assert.Empty(fake.Requests);
    }

    [Fact]
    public async Task A_host_that_is_not_found_stops_at_b()
    {
        using var env = new TestEnv();
        var (test, _, probes) = await TestAsync(env);
        probes.Found = new HostAddresses(false, [], [], "De naam is niet gevonden.", "niet gevonden");
        var r = await test.RunAsync(default);
        Assert.Equal(StepStatus.Failed, r.Outcome.Steps[1].Status);
        Assert.Equal("niet gevonden", r.Outcome.Audit.Params["code"]!.ToString());
    }

    [Fact]
    public async Task No_templates_is_a_warning_not_a_failure()
    {
        using var env = new TestEnv();
        var (test, fake, _) = await TestAsync(env);
        fake.Answer = r => r.RequestUri!.AbsolutePath == "/tas/api/assetmgmt/templates" ? FakeTopdesk.Json("{\"dataSet\":[]}") : FakeTopdesk.Standard(r);
        var r = await test.RunAsync(default);
        Assert.True(r.Outcome.Ok);
        Assert.Equal(StepStatus.Warning, r.Outcome.Steps[6].Status);
    }

    [Fact]
    public async Task A_successful_test_ends_the_waiting_time_and_a_failed_one_starts_none()
    {
        using var env = new TestEnv();
        var fake = new FakeTopdesk();
        var (client, settings) = await ClientAsync(env, fake);
        var probes = new OkProbes();
        var test = new TopdeskConnectionTest(probes, probes, client, settings);
        fake.Answer = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        Assert.False((await test.RunAsync(default)).Outcome.Ok);
        Assert.Equal(DateTime.MinValue, client.Gate.WaitUntilUtc);
        client.Gate.Failed();
        fake.Answer = FakeTopdesk.Standard;
        Assert.True((await test.RunAsync(default)).Outcome.Ok);
        Assert.Equal(DateTime.MinValue, client.Gate.WaitUntilUtc);
    }
}


/// <summary>Connecting with IPv4 and IPv6 in turns (FastConnect).</summary>
public class FastConnectTests
{
    private sealed class Conn(IPAddress address) : IDisposable
    {
        public IPAddress Address { get; } = address;
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private static readonly IPAddress[] FiveV6 = Enumerable.Range(1, 5).Select(i => IPAddress.Parse($"2001:db8::{i}")).ToArray();
    private static readonly IPAddress V4 = IPAddress.Parse("192.0.2.10");

    /// <summary>An IPv6 attempt that hangs until it is cancelled, as without an IPv6 route (about 21 seconds per attempt on Windows).</summary>
    private static async Task<Conn> HangV6(IPAddress a, CancellationToken ct)
    {
        if (a.AddressFamily == AddressFamily.InterNetworkV6) await Task.Delay(Timeout.Infinite, ct);
        return new Conn(a);
    }

    [Fact]
    public void The_families_take_turns_starting_with_ipv6()
    {
        var order = FastConnect.Interleave([.. FiveV6, V4, IPAddress.Parse("192.0.2.11")]);
        Assert.Equal(new[] { "2001:db8::1", "192.0.2.10", "2001:db8::2", "192.0.2.11", "2001:db8::3", "2001:db8::4", "2001:db8::5" }, order.Select(a => a.ToString()));
        Assert.Equal(new[] { "192.0.2.10" }, FastConnect.Interleave([V4]).Select(a => a.ToString()));
    }

    [Fact]
    public async Task Ipv6_that_hangs_does_not_hold_up_ipv4()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var c = await FastConnect.ConnectAsync([.. FiveV6, V4], HangV6, FastConnect.HeadStart, TimeSpan.FromSeconds(21), default);
        Assert.Equal(V4, c.Address);
        // The sequential connect of .NET would take 5 × 21 seconds here; with the head start it is about 250 ms.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), watch.Elapsed.ToString());
    }

    [Fact]
    public async Task A_failed_attempt_starts_the_next_at_once_and_all_failing_gives_the_last_error()
    {
        var tried = new List<IPAddress>();
        Task<Conn> Refuse(IPAddress a, CancellationToken ct) { lock (tried) tried.Add(a); throw new SocketException((int)SocketError.ConnectionRefused); }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var e = await Assert.ThrowsAsync<SocketException>(() => FastConnect.ConnectAsync([.. FiveV6, V4], Refuse, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10), default));
        Assert.Equal(SocketError.ConnectionRefused, e.SocketErrorCode);
        Assert.Equal(6, tried.Count);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), watch.Elapsed.ToString());
    }

    [Fact]
    public async Task An_attempt_that_hangs_ends_with_a_time_out_and_the_losers_are_closed()
    {
        var e = await Assert.ThrowsAsync<SocketException>(() => FastConnect.ConnectAsync<Conn>(FiveV6[..1], HangV6, FastConnect.HeadStart, TimeSpan.FromMilliseconds(200), default));
        Assert.Equal(SocketError.TimedOut, e.SocketErrorCode);

        // Two that both connect, the slower one later: the later one is closed.
        var made = new List<Conn>();
        async Task<Conn> Both(IPAddress a, CancellationToken ct)
        {
            if (a.AddressFamily == AddressFamily.InterNetworkV6) await Task.Delay(400, CancellationToken.None);
            var c = new Conn(a);
            lock (made) made.Add(c);
            return c;
        }
        var winner = await FastConnect.ConnectAsync([FiveV6[0], V4], Both, TimeSpan.FromMilliseconds(50), TimeSpan.FromSeconds(5), default);
        Assert.Equal(V4, winner.Address);
        await Task.Delay(800);
        Assert.True(made.Single(m => m.Address.Equals(FiveV6[0])).Disposed);
        Assert.False(winner.Disposed);
    }

    [Fact]
    public async Task The_real_connection_falls_back_to_ipv4_when_ipv6_is_refused()
    {
        // localhost gives ::1 and 127.0.0.1; only IPv4 listens, so ::1 is refused and the real DNS and sockets fall back.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var accept = listener.AcceptTcpClientAsync();
        using var socket = await FastConnect.ConnectHostAsync("localhost", port, new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);
        Assert.Equal(AddressFamily.InterNetwork, socket.RemoteEndPoint!.AddressFamily);
        using var accepted = await accept;
    }

    [Fact]
    public async Task The_first_request_of_the_client_is_done_within_seconds_when_ipv6_hangs()
    {
        // A small HTTP server on 127.0.0.1; the five IPv6 addresses hang.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var buffer = new byte[4096];
            _ = await stream.ReadAsync(buffer);
            var answer = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 19\r\nConnection: close\r\n\r\n{\"version\":\"3.3.0\"}");
            await stream.WriteAsync(answer);
        });
        Task<Socket> Connect(string host, int p, CancellationToken ct) => FastConnect.ConnectAsync<Socket>([.. FiveV6, IPAddress.Loopback],
            async (a, c) => { if (a.AddressFamily == AddressFamily.InterNetworkV6) await Task.Delay(Timeout.Infinite, c); return await FastConnect.ConnectSocketAsync(a, port, c); },
            FastConnect.HeadStart, TimeSpan.FromSeconds(21), ct);
        using var handler = TopdeskClient.CreateHandler(Connect);
        using var http = new HttpClient(handler);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var text = await http.GetStringAsync($"http://topdesk.voorbeeld.nl:{port}/tas/api/version");
        Assert.Equal("{\"version\":\"3.3.0\"}", text);
        // 15 seconds, not 3. On a busy development VM (the unit, web and screen tests at the same time)
        // it once took 4.5 seconds. Still well below one IPv6 attempt (21 seconds here; five in a row without FastConnect:
        // 105), so the test still proves that the first request does not wait for the IPv6 addresses.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), watch.Elapsed.ToString());
        await server;
    }
}
