using System.Net;
using DeskSlot.Core;
using DeskSlot.Data.Ews;

namespace DeskSlot.Tests;

/// <summary>
/// Real requests and answers (SOAP trace, Exchange SE), anonymised in Samples/Ews.
/// </summary>
public class EwsRealSampleTests
{
    [Fact]
    public void The_request_the_app_sent_in_the_lab_is_what_it_still_builds()
    {
        Assert.Equal(EwsSamples.Sample("GetFolder-request.xml"), EwsSoap.GetCalendarFolder("balie@voorbeeld.nl"));
    }

    [Fact]
    public void The_CreateItem_the_app_sent_in_the_lab_is_what_it_still_builds()
    {
        // Monday 26 October 2026 09:00 in Amsterdam, the first workday after the change to winter time: 08:00 UTC.
        var data = new AppointmentData(Guid.Parse("11111111-2222-3333-4444-555555555555"),
            "Monitor vervangen (Uitgifte 2021 en eerder) – Collega1",
            new DateTime(2026, 10, 26, 8, 0, 0, DateTimeKind.Utc), new DateTime(2026, 10, 26, 8, 25, 0, DateTimeKind.Utc), "Europe/Amsterdam",
            "Servicebalie", "Reservering Servicedesk",
            "Beste Collega1, je hebt een afspraak voor Monitor vervangen (Uitgifte 2021 en eerder) op maandag 26 oktober 2026 om 09:00.\n\nNeem je monitor en de bijbehorende kabels mee.",
            new CalendarAttendee("Collega1", "collega1@voorbeeld.nl"));
        // Line ends in the sample depend on the Git settings; the request itself uses CRLF in the body.
        Assert.Equal(EwsSamples.RequestSince60("CreateItem-request.xml").Replace("\r\n", "\n"),
            EwsSoap.CreateAppointment(data, "balie@voorbeeld.nl").Replace("\r\n", "\n"));
    }

    [Fact]
    public void The_real_CreateItem_answer_gives_the_item_id_and_change_key()
    {
        var p = EwsSoap.Parse(EwsSamples.Sample("CreateItem-success.xml"));
        Assert.True(p.IsSuccess);
        Assert.Equal(EwsCreateSamples.CreatedItemId, p.ItemId);
        Assert.Equal(EwsCreateSamples.CreatedChangeKey, p.ChangeKey);
    }

    [Fact]
    public void The_real_success_answer_is_read()
    {
        var p = EwsSoap.Parse(EwsSamples.Success);
        Assert.True(p.IsSuccess);
    }

    [Fact]
    public void The_real_answer_for_a_mailbox_that_does_not_exist()
    {
        var p = EwsSoap.Parse(EwsSamples.NoMailbox);
        Assert.Equal("ErrorNonExistentMailbox", p.ResponseCode);
        Assert.Equal("The SMTP address has no mailbox associated with it.", p.MessageText);
        var r = EwsErrors.ToResult(p, "nietbestaand@voorbeeld.nl");
        Assert.Equal(CalendarOutcome.Permanent, r.Outcome);
        Assert.Equal(string.Format(ConnectionTestTexts.MailboxNotFound, "nietbestaand@voorbeeld.nl"), r.ErrorText);
    }

    [Fact]
    public void The_real_answer_for_a_mailbox_without_rights_is_a_lasting_configuration_error()
    {
        var p = EwsSoap.Parse(EwsSamples.NoAccess);
        Assert.Equal("ErrorConnectionFailed", p.ResponseCode);
        Assert.Contains("Cannot open mailbox", p.MessageText);
        Assert.True(EwsErrors.IsNoMailboxAccess(p));
        var r = EwsErrors.ToResult(p, "collega1@voorbeeld.nl");
        Assert.Equal(CalendarOutcome.Permanent, r.Outcome);   // not a connection problem
        Assert.Equal("NoMailboxAccess", r.ErrorCode);
        Assert.Equal("Geen toegang tot de postbus. Controleer of het serviceaccount FullAccess heeft op collega1@voorbeeld.nl.", r.ErrorText);
    }

    [Fact]
    public void A_plain_ErrorConnectionFailed_stays_a_connection_problem()
    {
        var plain = EwsSamples.NoAccess.Replace(
            EwsSamples.NoAccess[EwsSamples.NoAccess.IndexOf("<m:MessageText>", StringComparison.Ordinal)..(EwsSamples.NoAccess.IndexOf("</m:MessageText>", StringComparison.Ordinal) + 16)],
            "<m:MessageText>Connection did not succeed. Try again later.</m:MessageText>");
        var p = EwsSoap.Parse(plain);
        Assert.Equal("ErrorConnectionFailed", p.ResponseCode);
        Assert.False(EwsErrors.IsNoMailboxAccess(p));
        Assert.Equal(CalendarOutcome.ConnectionProblem, EwsErrors.ToResult(p, "balie@voorbeeld.nl").Outcome);
    }

    [Fact]
    public void Send_as_denied_is_a_lasting_error_with_the_dutch_reason()
    {
        var r = EwsErrors.ToResult(new EwsParsed(true, "Error", "ErrorSendAsDenied", "The user account which was used to submit this request does not have the right to send mail on behalf of the specified sending account."), "balie@voorbeeld.nl");
        Assert.Equal(CalendarOutcome.Permanent, r.Outcome);
        Assert.Equal("Het serviceaccount mag niet versturen als de balie-postbus. Vraag de Exchange-beheerder om Send As voor het serviceaccount op de balie-postbus; zie de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange.", r.ErrorText);
    }

    [Fact]
    public async Task The_connection_test_names_the_missing_full_access()
    {
        var handler = new FakeEwsHandler { Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsSamples.NoAccess) };
        var kerberos = new FakeKerberos();
        var o = new CalendarOptions { ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "collega1@voorbeeld.nl" };
        var r = await new CalendarConnectionTest(new FakeProbes(), kerberos, new EwsClient(handler, new FakeProbes(), kerberos, TimeProvider.System)).RunAsync(o, default);
        Assert.Equal(StepStatus.Ok, r.Steps[5].Status);
        Assert.Equal(StepStatus.Failed, r.Steps[6].Status);
        Assert.Equal("Geen toegang tot de postbus. Controleer of het serviceaccount FullAccess heeft op collega1@voorbeeld.nl.", r.Steps[6].Text);
        Assert.Contains("NoMailboxAccess", r.Audit.Text);
    }

    [Fact]
    public async Task The_real_redirect_and_error_page_are_reported_not_followed()
    {
        var handler = new FakeEwsHandler();
        var client = new EwsClient(handler, new FakeProbes(), new FakeKerberos(), TimeProvider.System);
        var o = new CalendarOptions { ServiceUrl = "https://mail.voorbeeld.nl/Exchange.asmx", Mailbox = "balie@voorbeeld.nl" };

        handler.Answer = _ =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.Found) { Content = new StringContent(EwsSamples.Sample("redirect-302.html")) };
            r.Headers.Location = new Uri("/owa/Exchange.asmx", UriKind.Relative);
            return r;
        };
        var moved = await client.SendAsync(o, "<x/>", default);
        Assert.Equal(EwsCallStatus.Redirect, moved.Status);
        Assert.Equal("/owa/Exchange.asmx", moved.Detail);
        Assert.Single(handler.Requests);

        // A path with ":8443" (port typed after the path) gave an ASP.NET error page with a DOCTYPE: an HTTP error, read safely.
        handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.BadRequest, EwsSamples.Sample("error-400.html"));
        var bad = await client.SendAsync(o, "<x/>", default);
        Assert.Equal(EwsCallStatus.HttpError, bad.Status);
        Assert.Equal(400, bad.HttpStatus);
        Assert.Null(bad.Parsed);
    }

    [Fact]
    public void The_samples_contain_nothing_from_the_lab()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DeskSlot.slnx"))) root = Path.GetDirectoryName(root)!;
        foreach (var file in Directory.GetFiles(Path.Combine(root, "tests", "DeskSlot.Tests", "Samples", "Ews")))
        {
            var text = File.ReadAllText(file);
            // Only example domains for mail addresses.
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"[\w.-]+@([\w-]+(\.[\w-]+)+)"))
                Assert.Equal("voorbeeld.nl", m.Groups[1].Value);
            Assert.DoesNotContain(".local", text);
        }
    }
}
