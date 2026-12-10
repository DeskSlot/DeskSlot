using System.Net;
using System.Text;
using DeskSlot.Core;
using DeskSlot.Data.Ews;

namespace DeskSlot.Tests;

/// <summary>Answers of a fake EWS server; records what the app sent.</summary>
internal sealed class FakeEwsHandler : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = new();
    public List<string> Bodies { get; } = new();
    public Func<HttpRequestMessage, HttpResponseMessage> Answer { get; set; } = _ => Xml(HttpStatusCode.OK, EwsSamples.Success);

    public static HttpResponseMessage Xml(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "text/xml") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add(request);
        Bodies.Add(request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct));
        return Answer(request);
    }
}

internal sealed class FakeKerberos : IKerberosCheck
{
    public KerberosResult Result { get; set; } = new(true, "Completed", "Kerberos-ticket gekregen.");
    public int Calls { get; private set; }
    public KerberosResult Check(string host, bool fresh) { Calls++; return Result; }
}

internal sealed class FakeProbes : IConnectionProbes
{
    public ProbeResult Dns { get; set; } = new(true, "gevonden");
    public ProbeResult Port { get; set; } = new(true, "bereikbaar");
    public ProbeResult Tls { get; set; } = new(true, "vertrouwd");
    public Task<ProbeResult> ResolveAsync(string host, CancellationToken ct) => Task.FromResult(Dns);
    public Task<ProbeResult> ConnectAsync(string host, CancellationToken ct) => Task.FromResult(Port);
    public Task<ProbeResult> TlsAsync(string host, CancellationToken ct) => Task.FromResult(Tls);
}

/// <summary>Made-up EWS answers in the format of Exchange (no data from a real organisation).</summary>
internal static class EwsSamples
{
    private const string Head = """<?xml version="1.0" encoding="utf-8"?><s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Header><h:ServerVersionInfo MajorVersion="15" MinorVersion="2" xmlns:h="http://schemas.microsoft.com/exchange/services/2006/types"/></s:Header><s:Body>""";
    private const string Tail = "</s:Body></s:Envelope>";

    /// <summary>
    /// A real request of an older version of the app, as the app builds it now: the only intended difference is
    /// BodyType HTML instead of Text (the text itself is given by the test). The sample file stays as it was received.
    /// </summary>
    public static string RequestSince60(string name) => Sample(name).Replace("BodyType=\"Text\"", "BodyType=\"HTML\"");

    /// <summary>A real answer, anonymised (Samples/Ews, see LEESMIJ.md there).</summary>
    public static string Sample(string name)
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DeskSlot.slnx"))) root = Path.GetDirectoryName(root)!;
        return File.ReadAllText(Path.Combine(root, "tests", "DeskSlot.Tests", "Samples", "Ews", name)).TrimEnd('\r', '\n');
    }

    public static readonly string Success = Sample("GetFolder-success.xml");
    public static readonly string NoMailbox = Sample("GetFolder-nonexistent-mailbox.xml");
    public static readonly string NoAccess = Sample("GetFolder-no-access.xml");

    public const string AccessDenied = Head + """<m:GetFolderResponse xmlns:m="http://schemas.microsoft.com/exchange/services/2006/messages"><m:ResponseMessages><m:GetFolderResponseMessage ResponseClass="Error"><m:MessageText>Access is denied.</m:MessageText><m:ResponseCode>ErrorAccessDenied</m:ResponseCode></m:GetFolderResponseMessage></m:ResponseMessages></m:GetFolderResponse>""" + Tail;

    public const string Fault = """<?xml version="1.0" encoding="utf-8"?><s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body><s:Fault><faultcode xmlns:a="http://schemas.microsoft.com/exchange/services/2006/types">a:ErrorSchemaValidation</faultcode><faultstring xml:lang="en-US">The request failed schema validation.</faultstring><detail><e:ResponseCode xmlns:e="http://schemas.microsoft.com/exchange/services/2006/errors">ErrorSchemaValidation</e:ResponseCode><e:Message xmlns:e="http://schemas.microsoft.com/exchange/services/2006/errors">The request failed schema validation.</e:Message></detail></s:Fault></s:Body></s:Envelope>""";

    public const string WithDtd = """<?xml version="1.0"?><!DOCTYPE x [<!ENTITY e SYSTEM "file:///c:/windows/win.ini">]><s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body>&e;</s:Body></s:Envelope>""";

    public const string Laughs = """<?xml version="1.0"?><!DOCTYPE l [<!ENTITY a "aaaaaaaaaa"><!ENTITY b "&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;"><!ENTITY c "&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;">]><l>&c;</l>""";
}

public class EwsSoapTests
{
    [Fact]
    public void GetFolder_asks_for_the_calendar_of_the_desk_mailbox_with_server_version_2013_SP1()
    {
        Assert.Equal(
            """<?xml version="1.0" encoding="utf-8"?><soap:Envelope xmlns:t="http://schemas.microsoft.com/exchange/services/2006/types" xmlns:m="http://schemas.microsoft.com/exchange/services/2006/messages" xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Header><t:RequestServerVersion Version="Exchange2013_SP1" /></soap:Header><soap:Body><m:GetFolder><m:FolderShape><t:BaseShape>IdOnly</t:BaseShape></m:FolderShape><m:FolderIds><t:DistinguishedFolderId Id="calendar"><t:Mailbox><t:EmailAddress>balie@voorbeeld.nl</t:EmailAddress></t:Mailbox></t:DistinguishedFolderId></m:FolderIds></m:GetFolder></soap:Body></soap:Envelope>""",
            EwsSoap.GetCalendarFolder("balie@voorbeeld.nl"));
    }

    [Fact]
    public void Values_in_a_request_are_escaped()
    {
        var xml = EwsSoap.GetCalendarFolder("a<b>&\"c@voorbeeld.nl");
        Assert.Contains("<t:EmailAddress>a&lt;b&gt;&amp;\"c@voorbeeld.nl</t:EmailAddress>", xml);
    }

    [Fact]
    public void A_successful_answer_is_read()
    {
        var p = EwsSoap.Parse(EwsSamples.Success);
        Assert.True(p.IsSuccess);
        Assert.Equal("NoError", p.ResponseCode);
    }

    [Fact]
    public void An_error_answer_gives_code_and_text_also_when_the_text_comes_first()
    {
        var p = EwsSoap.Parse(EwsSamples.NoMailbox);
        Assert.False(p.IsSuccess);
        Assert.Equal("Error", p.ResponseClass);
        Assert.Equal("ErrorNonExistentMailbox", p.ResponseCode);
        Assert.Equal("The SMTP address has no mailbox associated with it.", p.MessageText);
    }

    [Fact]
    public void A_soap_fault_is_read_with_its_code()
    {
        var p = EwsSoap.Parse(EwsSamples.Fault);
        Assert.True(p.Valid);
        Assert.True(p.IsFault);
        Assert.Equal("ErrorSchemaValidation", p.ResponseCode);
        Assert.Equal("The request failed schema validation.", p.FaultText);
    }

    [Theory]
    [InlineData(EwsSamples.WithDtd)]
    [InlineData(EwsSamples.Laughs)]
    [InlineData("geen xml")]
    [InlineData("""<?xml version="1.0"?><x/>""")]
    public void Dtds_entities_and_other_documents_are_refused(string xml) =>
        Assert.False(EwsSoap.Parse(xml).Valid);

    [Fact]
    public void A_document_over_the_maximum_size_is_refused()
    {
        var big = EwsSamples.Success.Replace("<m:Folders>", "<m:Folders>" + new string(' ', EwsSoap.MaxResponseBytes));
        Assert.False(EwsSoap.Parse(big).Valid);
    }

    [Fact]
    public void Reader_settings_prohibit_dtds_and_resolving()
    {
        var s = EwsSoap.SafeReaderSettings();
        Assert.Equal(System.Xml.DtdProcessing.Prohibit, s.DtdProcessing);
        Assert.Equal(EwsSoap.MaxResponseBytes, s.MaxCharactersInDocument);
    }
}

public class EwsHttpTests
{
    [Theory]
    [InlineData("Basic", false)]
    [InlineData("NTLM", false)]
    [InlineData("Digest", false)]
    [InlineData("Negotiate", true)]
    [InlineData("negotiate", true)]
    public void Credentials_are_only_given_for_Negotiate(string scheme, bool expected)
    {
        var c = new NegotiateOnlyCredentials().GetCredential(new Uri("https://mail.voorbeeld.nl/"), scheme);
        Assert.Equal(expected, c != null);
        if (expected) Assert.Same(CredentialCache.DefaultNetworkCredentials, c);
    }

    [Fact]
    public void The_handler_follows_no_redirects_uses_no_proxy_and_only_Negotiate()
    {
        using var h = EwsHttp.CreateHandler();
        Assert.False(h.AllowAutoRedirect);
        Assert.False(h.UseProxy);
        Assert.False(h.UseCookies);
        Assert.False(h.PreAuthenticate);
        Assert.IsType<NegotiateOnlyCredentials>(h.Credentials);
        Assert.Null(h.SslOptions.RemoteCertificateValidationCallback);   // normal certificate checking, never switched off
        Assert.Equal(EwsHttp.ConnectTimeout, h.ConnectTimeout);
    }
}

public class EwsClientTests
{
    private static readonly CalendarOptions Options = new()
    {
        ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl", KerberosOnly = true
    };

    private static (EwsClient Client, FakeEwsHandler Handler, FakeKerberos Kerberos) Make(SoapTrace? trace = null, FakeProbes? probes = null)
    {
        var handler = new FakeEwsHandler();
        var kerberos = new FakeKerberos();
        return (new EwsClient(handler, probes ?? new FakeProbes(), kerberos, TimeProvider.System, trace), handler, kerberos);
    }

    [Fact]
    public async Task An_unknown_name_is_reported_before_Kerberos_and_no_call_is_made()
    {
        var probes = new FakeProbes { Dns = new(false, string.Format(ConnectionTestTexts.DnsNotFound, "mail.voorbeeld.nl"), "niet gevonden") };
        var (client, handler, kerberos) = Make(probes: probes);
        kerberos.Result = new KerberosResult(false, "TargetUnknown", "geen SPN");
        var r = await client.SendAsync(Options, "<x/>", default);
        Assert.Equal(EwsCallStatus.NameNotResolved, r.Status);
        Assert.StartsWith("De naam mail.voorbeeld.nl is niet gevonden in DNS.", r.Detail);
        Assert.Equal(0, kerberos.Calls);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Without_a_Kerberos_ticket_no_call_is_made()
    {
        var (client, handler, kerberos) = Make();
        kerberos.Result = new KerberosResult(false, "TargetUnknown", "geen SPN");
        var r = await client.SendAsync(Options, "<x/>", default);
        Assert.Equal(EwsCallStatus.KerberosBlocked, r.Status);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task With_Kerberos_only_off_the_call_is_made_without_ticket()
    {
        var (client, handler, kerberos) = Make();
        kerberos.Result = new KerberosResult(false, "TargetUnknown", "geen SPN");
        var o = Options.Copy();
        o.KerberosOnly = false;
        Assert.Equal(EwsCallStatus.Ok, (await client.SendAsync(o, "<x/>", default)).Status);
        Assert.Single(handler.Requests);
        Assert.Equal(0, kerberos.Calls);
    }

    [Fact]
    public async Task A_valid_call_posts_the_soap_with_the_anchor_mailbox()
    {
        var (client, handler, _) = Make();
        var r = await client.SendAsync(Options, EwsSoap.GetCalendarFolder("balie@voorbeeld.nl"), default);
        Assert.Equal(EwsCallStatus.Ok, r.Status);
        Assert.True(r.Parsed!.IsSuccess);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("text/xml", request.Content!.Headers.ContentType!.MediaType);
        Assert.Equal("balie@voorbeeld.nl", request.Headers.GetValues("X-AnchorMailbox").Single());
        Assert.False(request.Headers.Contains("Authorization"));   // added by the handler's Negotiate, never by the app
    }

    [Theory]
    [InlineData(HttpStatusCode.Found, EwsCallStatus.Redirect)]
    [InlineData(HttpStatusCode.Unauthorized, EwsCallStatus.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden, EwsCallStatus.Forbidden)]
    [InlineData(HttpStatusCode.NotFound, EwsCallStatus.NotFound)]
    [InlineData(HttpStatusCode.ServiceUnavailable, EwsCallStatus.HttpError)]
    public async Task Http_answers_are_reported_and_redirects_are_not_followed(HttpStatusCode status, EwsCallStatus expected)
    {
        var (client, handler, _) = Make();
        handler.Answer = _ =>
        {
            var r = new HttpResponseMessage(status) { Content = new StringContent("") };
            if (status == HttpStatusCode.Found) r.Headers.Location = new Uri("https://elders.voorbeeld.nl/owa/");
            return r;
        };
        var result = await client.SendAsync(Options, "<x/>", default);
        Assert.Equal(expected, result.Status);
        Assert.Single(handler.Requests);
        if (status == HttpStatusCode.Found) Assert.Equal("https://elders.voorbeeld.nl/owa/", result.Detail);
    }

    [Fact]
    public async Task A_soap_fault_and_unreadable_xml_are_reported()
    {
        var (client, handler, _) = Make();
        handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.InternalServerError, EwsSamples.Fault);
        Assert.Equal(EwsCallStatus.SoapFault, (await client.SendAsync(Options, "<x/>", default)).Status);
        handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsSamples.WithDtd);
        Assert.Equal(EwsCallStatus.InvalidXml, (await client.SendAsync(Options, "<x/>", default)).Status);
    }

    [Fact]
    public async Task An_invalid_url_makes_no_call()
    {
        var (client, handler, _) = Make();
        var o = Options.Copy();
        o.ServiceUrl = "https://192.0.2.10/EWS/Exchange.asmx";
        Assert.Equal(EwsCallStatus.InvalidSettings, (await client.SendAsync(o, "<x/>", default)).Status);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task The_trace_has_request_and_answer_but_never_headers()
    {
        var folder = Path.Combine(Path.GetTempPath(), "deskslot-trace-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (client, handler, _) = Make(new SoapTrace(folder));
            handler.Answer = request =>
            {
                // As the Negotiate handler would: an Authorization header on the request, a token in the answer.
                request.Headers.TryAddWithoutValidation("Authorization", "Negotiate GEHEIM-TOKEN-123");
                var r = FakeEwsHandler.Xml(HttpStatusCode.OK, EwsSamples.Success);
                r.Headers.TryAddWithoutValidation("WWW-Authenticate", "Negotiate ANTWOORD-TOKEN-456");
                return r;
            };
            await client.SendAsync(Options, EwsSoap.GetCalendarFolder("balie@voorbeeld.nl"), default);

            var text = File.ReadAllText(Assert.Single(Directory.GetFiles(folder, "soap-*.log")));
            Assert.Contains("<t:EmailAddress>balie@voorbeeld.nl</t:EmailAddress>", text);
            Assert.Contains("NoError", text);
            Assert.DoesNotContain("GEHEIM-TOKEN-123", text);
            Assert.DoesNotContain("ANTWOORD-TOKEN-456", text);
            Assert.DoesNotContain("Authorization", text);
            Assert.DoesNotContain("Negotiate", text);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public void The_default_trace_folder_is_outside_the_repository()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DeskSlot.slnx"))) root = Path.GetDirectoryName(root)!;
        Assert.False(SoapTrace.DefaultFolder().StartsWith(root, StringComparison.OrdinalIgnoreCase));
    }
}

public class KerberosCheckTests
{
    [Fact]
    public void A_success_is_remembered_for_ten_minutes_a_failure_for_one()
    {
        var time = new FixedTime(new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero));
        var answers = new Queue<KerberosResult>(new[]
        {
            new KerberosResult(false, "TargetUnknown", "nee"), new KerberosResult(true, "Completed", "ja"), new KerberosResult(false, "x", "nee")
        });
        var asked = 0;
        var check = new KerberosCheck(time, _ => { asked++; return answers.Dequeue(); });

        Assert.False(check.Check("mail.voorbeeld.nl", false).Ok);
        Assert.False(check.Check("mail.voorbeeld.nl", false).Ok);
        Assert.Equal(1, asked);
        time.Now += TimeSpan.FromMinutes(1);
        Assert.True(check.Check("mail.voorbeeld.nl", false).Ok);
        time.Now += TimeSpan.FromMinutes(9);
        Assert.True(check.Check("mail.voorbeeld.nl", false).Ok);
        Assert.Equal(2, asked);
        Assert.False(check.Check("mail.voorbeeld.nl", fresh: true).Ok);   // the connection test always asks anew
        Assert.Equal(3, asked);
    }
}

public class ConnectionTestTests
{
    private static readonly CalendarOptions Options = new()
    {
        ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl", KerberosOnly = true
    };

    private sealed class Env
    {
        public FakeProbes Probes { get; } = new();
        public FakeKerberos Kerberos { get; } = new();
        public FakeEwsHandler Handler { get; } = new()
        {
            // Step h asks ResolveNames; everything else gets the successful GetFolder.
            Answer = r => FakeEwsHandler.Xml(HttpStatusCode.OK, Body(r).Contains("<m:ResolveNames") ? EwsAddressSamples.One : EwsSamples.Success)
        };
        private static string Body(HttpRequestMessage r) => r.Content!.ReadAsStringAsync().Result;
        public Task<ConnectionTestResult> Run(CalendarOptions? o = null) =>
            new CalendarConnectionTest(Probes, Kerberos, new EwsClient(Handler, Probes, Kerberos, TimeProvider.System)).RunAsync(o ?? Options, default);
    }

    private static StepStatus[] Statuses(ConnectionTestResult r) => r.Steps.Select(s => s.Status).ToArray();
    private const StepStatus Ok = StepStatus.Ok, Failed = StepStatus.Failed, NotRun = StepStatus.NotRun, Warning = StepStatus.Warning;

    [Fact]
    public async Task With_everything_right_all_eight_steps_succeed_and_nothing_is_sent()
    {
        var env = new Env();
        var r = await env.Run();
        Assert.True(r.Ok);
        Assert.Equal(new[] { Ok, Ok, Ok, Ok, Ok, Ok, Ok, Ok }, Statuses(r));
        Assert.Equal(new[] { ConnectionTestTexts.StepUrl, ConnectionTestTexts.StepDns, ConnectionTestTexts.StepPort, ConnectionTestTexts.StepCertificate,
            ConnectionTestTexts.StepKerberos, ConnectionTestTexts.StepLogin, ConnectionTestTexts.StepMailbox, ConnectionTestTexts.StepDirectory }, r.Steps.Select(s => s.Name));
        // Only reading: GetFolder, then ResolveNames on the address of the desk mailbox.
        Assert.Equal(2, env.Handler.Bodies.Count);
        Assert.Contains("<m:GetFolder>", env.Handler.Bodies[0]);
        Assert.Contains("<m:UnresolvedEntry>SMTP:balie@voorbeeld.nl</m:UnresolvedEntry>", env.Handler.Bodies[1]);
        Assert.Equal(ConnectionTestTexts.Overall, r.Audit.Text);
        Assert.Equal(ConnectionTestTexts.SendAsNote, r.SendAsNote);
    }

    [Fact]
    public async Task Without_a_saved_url_step_a_fails()
    {
        var env = new Env();
        var r = await env.Run(new CalendarOptions { Mailbox = "balie@voorbeeld.nl" });
        Assert.Equal(new[] { Failed, NotRun, NotRun, NotRun, NotRun, NotRun, NotRun, NotRun }, Statuses(r));
        Assert.Empty(env.Handler.Requests);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_failing_network_step_stops_the_test(int failing)
    {
        var env = new Env();
        var fail = new ProbeResult(false, "mislukt", "proef");
        if (failing == 1) env.Probes.Dns = fail;
        if (failing == 2) env.Probes.Port = fail;
        if (failing == 3) env.Probes.Tls = fail;
        var r = await env.Run();
        Assert.False(r.Ok);
        Assert.Equal(Failed, r.Steps[failing].Status);
        Assert.All(r.Steps.Skip(failing + 1), s => Assert.Equal(NotRun, s.Status));
        Assert.Empty(env.Handler.Requests);
        Assert.Equal(0, env.Kerberos.Calls);
    }

    [Fact]
    public async Task With_Kerberos_only_and_no_ticket_no_call_is_made()
    {
        var env = new Env();
        env.Kerberos.Result = new KerberosResult(false, "TargetUnknown", "geen SPN");
        var r = await env.Run();
        Assert.Equal(new[] { Ok, Ok, Ok, Ok, Failed, NotRun, NotRun, NotRun }, Statuses(r));
        Assert.Equal(ConnectionTestTexts.KerberosRequired, r.Steps[5].Text);
        Assert.Equal(ConnectionTestTexts.KerberosRequired, r.Steps[7].Text);
        Assert.Empty(env.Handler.Requests);
        Assert.Contains("TargetUnknown", r.Audit.Text);
    }

    [Fact]
    public async Task With_Kerberos_only_off_a_missing_ticket_is_a_warning_and_the_call_is_made()
    {
        var env = new Env();
        env.Kerberos.Result = new KerberosResult(false, "TargetUnknown", "geen SPN.");
        var o = Options.Copy();
        o.KerberosOnly = false;
        var r = await env.Run(o);
        Assert.Equal(new[] { Ok, Ok, Ok, Ok, Warning, Ok, Ok, Ok }, Statuses(r));
        Assert.EndsWith(ConnectionTestTexts.KerberosNtlmAllowed, r.Steps[4].Text);
        Assert.Equal(2, env.Handler.Requests.Count);
        Assert.True(r.Ok);
        Assert.Contains("NTLM", r.Audit.Text);
    }

    [Fact]
    public async Task A_mailbox_that_does_not_exist_fails_step_g()
    {
        var env = new Env();
        env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsSamples.NoMailbox);
        var r = await env.Run();
        Assert.Equal(new[] { Ok, Ok, Ok, Ok, Ok, Ok, Failed, NotRun }, Statuses(r));
        Assert.Equal(string.Format(ConnectionTestTexts.MailboxNotFound, "balie@voorbeeld.nl"), r.Steps[6].Text);
        Assert.Contains("ErrorNonExistentMailbox", r.Audit.Text);
    }

    [Fact]
    public async Task No_access_to_the_mailbox_fails_step_g()
    {
        var env = new Env();
        env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsSamples.AccessDenied);
        var r = await env.Run();
        Assert.Equal(Failed, r.Steps[6].Status);
        Assert.Equal(string.Format(ConnectionTestTexts.MailboxNoAccess, "balie@voorbeeld.nl"), r.Steps[6].Text);
    }

    [Fact]
    public async Task A_refused_login_fails_step_f()
    {
        var env = new Env();
        env.Handler.Answer = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        var r = await env.Run();
        Assert.Equal(new[] { Ok, Ok, Ok, Ok, Ok, Failed, NotRun, NotRun }, Statuses(r));
        Assert.Equal(ConnectionTestTexts.LoginRefused, r.Steps[5].Text);
        Assert.Contains("HTTP 401", r.Audit.Text);
    }

    [Fact]
    public async Task A_soap_fault_means_logged_in_but_the_mailbox_step_fails()
    {
        var env = new Env();
        env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.InternalServerError, EwsSamples.Fault);
        var r = await env.Run();
        Assert.Equal(new[] { Ok, Ok, Ok, Ok, Ok, Ok, Failed, NotRun }, Statuses(r));
        Assert.Contains("ErrorSchemaValidation", r.Steps[6].Text);
    }
}
