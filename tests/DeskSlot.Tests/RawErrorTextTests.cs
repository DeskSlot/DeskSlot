using System.Net;
using System.Security.Authentication;
using Microsoft.Extensions.Logging;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Ews;
using DeskSlot.Data.Reminders;

namespace DeskSlot.Tests;

/// <summary>
/// The raw text of a failure (Windows, the network or Exchange) can hold an internal
/// host name, an address or an e-mail address. It goes to the log only; the database, the audit log and the screen get
/// a fixed code with a fixed Dutch sentence. Every failure here carries a made-up host, IP address and e-mail address.
/// </summary>
public class RawErrorTextTests
{
    internal const string Raw = "Verbinding met exch01.intern.voorbeeld.nl (192.0.2.15) geweigerd voor jan.jansen@voorbeeld.nl";
    private static readonly string[] Leaks = ["exch01", "192.0.2.15", "jan.jansen"];

    internal static void AssertClean(string? text)
    {
        foreach (var leak in Leaks) Assert.DoesNotContain(leak, text ?? "");
    }

    public static TheoryData<string> Modes => new() { "connect", "network", "certificate", "redirect", "xml", "soap", "fault" };

    private static CalendarOptions Options() => new()
    {
        Enabled = true, ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl", AllowedDomains = new() { "voorbeeld.nl" }
    };

    private static (EwsClient Client, ListLogger<EwsClient> Log) Client(string mode)
    {
        var log = new ListLogger<EwsClient>();
        return (new EwsClient(new RawFailHandler(mode), new FakeProbes(), new FakeKerberos(), TimeProvider.System, log: log), log);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task A_calendar_call_gives_a_fixed_text_and_the_raw_text_goes_to_the_log(string mode)
    {
        var (client, log) = Client(mode);
        var service = new EwsCalendarService(client, new StaticCalendarOptions(Options()));
        var result = await service.CancelAsync(new CalendarItemRef("item-1", "ck-1"), false, default);
        Assert.NotEqual(CalendarOutcome.Ok, result.Outcome);
        Assert.False(string.IsNullOrEmpty(result.ErrorText));
        AssertClean(result.ErrorText);
        AssertClean(result.ErrorCode);
        // The detail is in the log (for unreadable XML the reason of the parser, which does not repeat the text).
        if (mode == "xml") Assert.NotEmpty(log.Lines);
        else Assert.Contains(log.Lines, l => l.Contains("exch01"));
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task An_address_lookup_gives_a_fixed_text(string mode)
    {
        var (client, _) = Client(mode);
        var result = await EwsAddressDirectory.LookupAsync(client, Options(), "collega@voorbeeld.nl", default);
        AssertClean(result.ErrorText);
        AssertClean(result.ErrorCode);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task The_connection_test_shows_no_raw_text_on_screen_or_in_the_audit_line(string mode)
    {
        var (client, _) = Client(mode);
        var test = new CalendarConnectionTest(new FakeProbes(), new FakeKerberos(), client);
        var result = await test.RunAsync(Options(), default);
        Assert.False(result.Ok);
        foreach (var step in result.Steps) AssertClean(step.Text);
        AssertClean(result.Audit.Text);
    }

    [Theory]
    [InlineData("network")]
    [InlineData("soap")]
    public async Task The_outbox_stores_no_raw_text_in_the_row(string mode)
    {
        using var env = new OutboxEnv();
        env.Options.Current = Options();
        var (client, _) = Client(mode);
        var outbox = new CalendarOutbox(env.E.Factory, new EwsCalendarService(client, env.Options), env.Options, env.AppUrl, new StaticSchedulingOptions(env.E.Opt), env.E.Time);
        var id = await env.Book();
        await outbox.RunOnceAsync();
        var row = env.Row(id);
        Assert.NotNull(row.LastErrorCode);
        AssertClean(row.LastErrorText);
        AssertClean(row.LastErrorCode);
        AssertClean(row.Warning);
    }

    [Fact]
    public async Task A_connection_problem_pauses_the_outbox_with_a_fixed_reason()
    {
        using var env = new OutboxEnv();
        env.Options.Current = Options();
        var (client, _) = Client("connect");
        var outbox = new CalendarOutbox(env.E.Factory, new EwsCalendarService(client, env.Options), env.Options, env.AppUrl, new StaticSchedulingOptions(env.E.Opt), env.E.Time);
        await env.Book();
        await outbox.RunOnceAsync();
        Assert.False(string.IsNullOrEmpty(outbox.PauseReason));
        AssertClean(outbox.PauseReason);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task A_failed_test_mail_shows_and_stores_no_raw_text(string mode)
    {
        using var r = new ReminderEnv();
        r.O.Options.Current.ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx";
        r.O.Options.Current.Mailbox = "balie@voorbeeld.nl";
        var (client, _) = Client(mode);
        var service = new ReminderService(r.E.Factory, r.Settings, r.O.Options, r.O.AppUrl, new StaticSchedulingOptions(r.E.Opt),
            new EwsMailService(client, r.O.Options), r.O.Outbox, r.Gate, r.E.Time);
        var result = await service.SendTestAsync(r.E.ServiceId, "proef@voorbeeld.nl", "beheerder1");
        Assert.False(result.Ok);
        AssertClean(result.Message);
        AssertClean(Assert.Single(r.Audit(AuditTexts.ReminderTestFailedText)).Details);
    }

    [Theory]
    [InlineData("network")]
    [InlineData("soap")]
    public async Task A_failed_reminder_stores_no_raw_text(string mode)
    {
        using var r = new ReminderEnv();
        r.O.Options.Current.ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx";
        r.O.Options.Current.Mailbox = "balie@voorbeeld.nl";
        var (client, _) = Client(mode);
        var service = new ReminderService(r.E.Factory, r.Settings, r.O.Options, r.O.AppUrl, new StaticSchedulingOptions(r.E.Opt),
            new EwsMailService(client, r.O.Options), r.O.Outbox, r.Gate, r.E.Time);
        var id = await r.O.Book();
        r.At(ReminderEnv.Moment);
        await service.RunOnceAsync();
        var row = r.Row(id)!;
        Assert.NotNull(row.LastErrorCode);
        AssertClean(row.LastErrorText);
        AssertClean(row.LastErrorCode);
        foreach (var line in r.Audit(AuditTexts.ReminderRunText)) AssertClean(line.Details);
    }

    [Fact]
    public void A_response_code_that_is_not_a_plain_name_is_not_shown()
    {
        Assert.Equal("ErrorServerBusy", EwsErrors.SafeCode("ErrorServerBusy"));
        Assert.Equal("Unknown", EwsErrors.SafeCode("Error <jan.jansen@voorbeeld.nl>"));
        Assert.Equal("Unknown", EwsErrors.SafeCode(null));
        Assert.Equal("Unknown", EwsErrors.SafeCode(new string('a', 81)));
    }
}

/// <summary>Fails every call in one way, always with the raw text of RawErrorTextTests.</summary>
internal sealed class RawFailHandler(string mode) : HttpMessageHandler
{
    private const string M = "http://schemas.microsoft.com/exchange/services/2006/messages";
    private const string Raw = RawErrorTextTests.Raw;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => mode switch
    {
        "connect" => throw new HttpRequestException(HttpRequestError.ConnectionError, Raw),
        "network" => throw new HttpRequestException(HttpRequestError.Unknown, Raw),
        "certificate" => throw new HttpRequestException(HttpRequestError.SecureConnectionError, "TLS", new AuthenticationException(Raw)),
        "redirect" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://exch01.intern.voorbeeld.nl/owa/?jan.jansen@voorbeeld.nl") } }),
        "xml" => Task.FromResult(FakeEwsHandler.Xml(HttpStatusCode.OK, "<a><b>" + Raw + "</a>")),
        "soap" => Task.FromResult(FakeEwsHandler.Xml(HttpStatusCode.OK,
            $"""<?xml version="1.0" encoding="utf-8"?><s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body><m:DeleteItemResponse xmlns:m="{M}"><m:ResponseMessages><m:DeleteItemResponseMessage ResponseClass="Error"><m:MessageText>{Raw}</m:MessageText><m:ResponseCode>ErrorInternalServerError</m:ResponseCode></m:DeleteItemResponseMessage></m:ResponseMessages></m:DeleteItemResponse></s:Body></s:Envelope>""")),
        _ => Task.FromResult(FakeEwsHandler.Xml(HttpStatusCode.InternalServerError,
            $"""<?xml version="1.0" encoding="utf-8"?><s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body><s:Fault><faultcode>s:Client</faultcode><faultstring>{Raw}</faultstring></s:Fault></s:Body></s:Envelope>"""))
    };
}

/// <summary>Keeps every log line, to show that the raw text does reach the log.</summary>
internal sealed class ListLogger<T> : ILogger<T>
{
    public List<string> Lines { get; } = new();
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (Lines) Lines.Add(formatter(state, exception));
    }
}
