using System.Net;
using DeskSlot.Core;
using DeskSlot.Data.Ews;

namespace DeskSlot.Tests;

/// <summary>
/// Answers for ResolveNames. One result, no result and a mail contact are real (anonymised
/// in Samples/Ews). More than one result has no real example yet: that file follows the EWS documentation and
/// says "Verzonnen voorbeeld"; ErrorNameResolutionNoMailbox below is made up as well.
/// </summary>
internal static class EwsAddressSamples
{
    public static readonly string One = EwsSamples.Sample("ResolveNames-one-result.xml");
    public static readonly string None = EwsSamples.Sample("ResolveNames-no-results.xml");
    public static readonly string Contact = EwsSamples.Sample("ResolveNames-contact.xml");
    public static readonly string Multiple = EwsSamples.Sample("ResolveNames-multiple-results.xml");

    /// <summary>Made up: a caller without a mailbox of its own (no real example yet).</summary>
    public const string NoMailbox = """<?xml version="1.0" encoding="utf-8"?><s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body><m:ResolveNamesResponse xmlns:m="http://schemas.microsoft.com/exchange/services/2006/messages" xmlns:t="http://schemas.microsoft.com/exchange/services/2006/types"><m:ResponseMessages><m:ResolveNamesResponseMessage ResponseClass="Error"><m:MessageText>The caller does not have a mailbox.</m:MessageText><m:ResponseCode>ErrorNameResolutionNoMailbox</m:ResponseCode><m:DescriptiveLinkKey>0</m:DescriptiveLinkKey></m:ResolveNamesResponseMessage></m:ResponseMessages></m:ResolveNamesResponse></s:Body></s:Envelope>""";

    /// <summary>Made up: a result that is not an SMTP address.</summary>
    public const string NotSmtp = """<?xml version="1.0" encoding="utf-8"?><s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body><m:ResolveNamesResponse xmlns:m="http://schemas.microsoft.com/exchange/services/2006/messages" xmlns:t="http://schemas.microsoft.com/exchange/services/2006/types"><m:ResponseMessages><m:ResolveNamesResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode><m:ResolutionSet TotalItemsInView="1" IncludesLastItemInRange="true"><t:Resolution><t:Mailbox><t:Name>Collega1</t:Name><t:EmailAddress>/o=Voorbeeld/ou=Exchange/cn=Recipients/cn=collega1</t:EmailAddress><t:RoutingType>EX</t:RoutingType><t:MailboxType>Mailbox</t:MailboxType></t:Mailbox></t:Resolution></m:ResolutionSet></m:ResolveNamesResponseMessage></m:ResponseMessages></m:ResolveNamesResponse></s:Body></s:Envelope>""";
}

public class AddressRulesTests
{
    [Theory]
    [InlineData("collega1@voorbeeld.nl")]
    [InlineData("Collega.Een@Sub.Voorbeeld.NL")]
    [InlineData("o'brien+balie@voorbeeld.nl")]
    [InlineData("a&b@voorbeeld.nl")]
    public void A_plain_address_may_be_looked_up(string address) => Assert.True(AddressRules.IsLookupAddress(address));

    [Theory]
    [InlineData("")]
    [InlineData("Jan de Vries")]
    [InlineData("jan")]
    [InlineData("Jan <jan@voorbeeld.nl>")]
    [InlineData("\"jan\"@voorbeeld.nl")]
    [InlineData("jan@voorbeeld.nl; piet@voorbeeld.nl")]
    [InlineData("jan,piet@voorbeeld.nl")]
    [InlineData("SMTP:jan@voorbeeld.nl")]
    [InlineData(" jan@voorbeeld.nl")]
    [InlineData("jan@voorbeeld.nl\r\n")]
    [InlineData("jan@@voorbeeld.nl")]
    [InlineData("jan@voorbeeld")]
    [InlineData("jan@-voorbeeld.nl")]
    [InlineData(".jan@voorbeeld.nl")]
    [InlineData("jan..de.vries@voorbeeld.nl")]
    [InlineData("<t:x/>@voorbeeld.nl")]
    [InlineData("jän@voorbeeld.nl")]
    [InlineData("jan@voorbeeld.nl\u0000")]
    public void Anything_else_is_never_looked_up(string address) => Assert.False(AddressRules.IsLookupAddress(address));

    [Fact]
    public void At_most_254_characters()
    {
        var domain = "@" + string.Join(".", Enumerable.Repeat(new string('d', 47), 4)) + ".nl";   // 195 characters
        Assert.True(AddressRules.IsLookupAddress(new string('a', 254 - domain.Length) + domain));    // 254
        Assert.False(AddressRules.IsLookupAddress(new string('a', 255 - domain.Length) + domain));   // 255
        Assert.False(AddressRules.IsLookupAddress(new string('a', 65) + "@voorbeeld.nl"));            // local part over 64
    }
}

public class EwsAddressRequestTests
{
    [Fact]
    public void ResolveNames_asks_for_exactly_this_address_in_the_address_list_without_contact_data()
    {
        var xml = EwsSoap.ResolveAddress("collega1@voorbeeld.nl");
        Assert.Contains("""<t:RequestServerVersion Version="Exchange2013_SP1" />""", xml);
        Assert.Contains("""<m:ResolveNames ReturnFullContactData="false" SearchScope="ActiveDirectory"><m:UnresolvedEntry>SMTP:collega1@voorbeeld.nl</m:UnresolvedEntry></m:ResolveNames>""", xml);
        Assert.DoesNotContain("Impersonat", xml);
        Assert.DoesNotContain("ContactDataShape", xml);
    }

    [Fact]
    public void The_address_is_escaped_in_the_xml()
    {
        var xml = EwsSoap.ResolveAddress("a&b@voorbeeld.nl");
        Assert.Contains("<m:UnresolvedEntry>SMTP:a&amp;b@voorbeeld.nl</m:UnresolvedEntry>", xml);
        Assert.NotNull(System.Xml.Linq.XDocument.Parse(xml));
    }
}

public class EwsAddressDirectoryTests
{
    private sealed class Env
    {
        public FakeEwsHandler Handler { get; } = new();
        public FakeKerberos Kerberos { get; } = new();
        public FakeProbes Probes { get; } = new();
        public StaticCalendarOptions Options { get; } = new(new CalendarOptions
        {
            Enabled = true, ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl", KerberosOnly = true
        });
        public EwsAddressDirectory Directory => new(new EwsClient(Handler, Probes, Kerberos, TimeProvider.System), Options);
        public Task<AddressLookupResult> Lookup(string address, string? answer = null)
        {
            if (answer != null) Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, answer);
            return Directory.LookupAsync(address, default);
        }
    }

    [Fact]
    public async Task One_result_gives_its_smtp_address()
    {
        var env = new Env();
        var r = await env.Lookup("collega1@voorbeeld.nl", EwsAddressSamples.One);
        Assert.Equal(AddressLookupOutcome.Found, r.Outcome);
        Assert.Equal("collega1.nieuw@voorbeeld.nl", r.Address);
        Assert.Contains("SMTP:collega1@voorbeeld.nl", Assert.Single(env.Handler.Bodies));
    }

    [Fact]
    public async Task No_result_is_not_found()
    {
        var r = await new Env().Lookup("extern@voorbeeld.nl", EwsAddressSamples.None);
        Assert.Equal(AddressLookupOutcome.NotFound, r.Outcome);
        Assert.Null(r.Address);
    }

    [Fact]
    public async Task A_mail_contact_is_one_result_and_its_address_is_used()
    {
        // A mail contact for an address of another organisation is found, with MailboxType Contact.
        var r = await new Env().Lookup("contact1@voorbeeld.nl", EwsAddressSamples.Contact);
        Assert.Equal(AddressLookupOutcome.Found, r.Outcome);
        Assert.Equal("contact1@voorbeeld.nl", r.Address);
    }

    [Fact]
    public async Task More_than_one_result_is_ambiguous_and_gives_no_address()
    {
        var r = await new Env().Lookup("collega1@voorbeeld.nl", EwsAddressSamples.Multiple);
        Assert.Equal(AddressLookupOutcome.Ambiguous, r.Outcome);
        Assert.Null(r.Address);
    }

    [Fact]
    public void The_samples_are_read_as_expected()
    {
        Assert.Equal(new[] { "collega1.nieuw@voorbeeld.nl" }, EwsSoap.Parse(EwsAddressSamples.One).Resolutions!.Select(x => x.EmailAddress));
        Assert.Null(EwsSoap.Parse(EwsAddressSamples.None).Resolutions);
        Assert.Equal("ErrorNameResolutionNoResults", EwsSoap.Parse(EwsAddressSamples.None).ResponseCode);
        Assert.Equal(new[] { "Contact" }, EwsSoap.Parse(EwsAddressSamples.Contact).Resolutions!.Select(x => x.MailboxType));
        var multiple = EwsSoap.Parse(EwsAddressSamples.Multiple);
        Assert.Equal("ErrorNameResolutionMultipleResults", multiple.ResponseCode);
        Assert.Equal(new[] { "Mailbox", "Contact" }, multiple.Resolutions!.Select(x => x.MailboxType));
    }

    [Fact]
    public void Only_the_made_up_sample_says_it_is_not_from_the_lab()
    {
        Assert.Contains("Verzonnen voorbeeld; niet tegen een echte Exchange gecontroleerd", EwsSamples.Sample("ResolveNames-multiple-results.xml").Split('\n')[1]);
        foreach (var name in new[] { "ResolveNames-one-result.xml", "ResolveNames-no-results.xml", "ResolveNames-contact.xml" })
            Assert.DoesNotContain("Niet in het lab", EwsSamples.Sample(name));
    }

    [Fact]
    public async Task A_caller_without_mailbox_or_rights_is_a_lasting_error_with_a_reason()
    {
        var noMailbox = await new Env().Lookup("collega1@voorbeeld.nl", EwsAddressSamples.NoMailbox);
        Assert.Equal(AddressLookupOutcome.Permanent, noMailbox.Outcome);
        Assert.Equal(AddressTexts.NoMailbox, noMailbox.ErrorText);

        var denied = await new Env().Lookup("collega1@voorbeeld.nl", EwsSamples.AccessDenied);
        Assert.Equal(AddressLookupOutcome.Permanent, denied.Outcome);
        Assert.Equal(AddressTexts.AccessDenied, denied.ErrorText);
    }

    [Fact]
    public async Task A_result_that_is_not_smtp_is_not_used()
    {
        var r = await new Env().Lookup("collega1@voorbeeld.nl", EwsAddressSamples.NotSmtp);
        Assert.Equal(AddressLookupOutcome.Permanent, r.Outcome);
        Assert.Null(r.Address);
    }

    [Fact]
    public async Task An_unknown_error_code_is_lasting_and_server_busy_is_temporary()
    {
        const string Head = """<?xml version="1.0" encoding="utf-8"?><s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body><m:ResolveNamesResponse xmlns:m="http://schemas.microsoft.com/exchange/services/2006/messages"><m:ResponseMessages><m:ResolveNamesResponseMessage ResponseClass="Error"><m:MessageText>proef</m:MessageText><m:ResponseCode>""";
        const string Tail = "</m:ResponseCode></m:ResolveNamesResponseMessage></m:ResponseMessages></m:ResolveNamesResponse></s:Body></s:Envelope>";
        Assert.Equal(AddressLookupOutcome.Permanent, (await new Env().Lookup("collega1@voorbeeld.nl", Head + "ErrorSomethingNew" + Tail)).Outcome);
        Assert.Equal(AddressLookupOutcome.Transient, (await new Env().Lookup("collega1@voorbeeld.nl", Head + "ErrorServerBusy" + Tail)).Outcome);
    }

    [Fact]
    public async Task A_time_out_is_temporary_and_a_refused_login_is_a_connection_problem()
    {
        var env = new Env();
        env.Handler.Answer = _ => throw new TaskCanceledException();
        Assert.Equal(AddressLookupOutcome.Transient, (await env.Lookup("collega1@voorbeeld.nl")).Outcome);
        env.Handler.Answer = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        Assert.Equal(AddressLookupOutcome.ConnectionProblem, (await env.Lookup("collega1@voorbeeld.nl")).Outcome);
    }

    [Fact]
    public async Task Without_a_kerberos_ticket_no_call_is_made()
    {
        var env = new Env();
        env.Kerberos.Result = new KerberosResult(false, "TargetUnknown", "geen SPN");
        Assert.Equal(AddressLookupOutcome.ConnectionProblem, (await env.Lookup("collega1@voorbeeld.nl")).Outcome);
        Assert.Empty(env.Handler.Requests);
    }

    [Theory]
    [InlineData("Jan de Vries")]
    [InlineData("Jan <jan@voorbeeld.nl>")]
    [InlineData("jan@voorbeeld.nl; piet@voorbeeld.nl")]
    [InlineData("SMTP:jan@voorbeeld.nl")]
    [InlineData("</m:UnresolvedEntry><x>@voorbeeld.nl")]
    [InlineData("jan&amp;@voorbeeld.nl ")]
    [InlineData("")]
    public async Task An_invalid_address_or_a_name_with_special_characters_never_reaches_Exchange(string input)
    {
        var env = new Env();
        var r = await env.Lookup(input);
        Assert.Equal(AddressLookupOutcome.Permanent, r.Outcome);
        Assert.Equal("InvalidAddress", r.ErrorCode);
        Assert.Empty(env.Handler.Requests);
        Assert.Equal(0, env.Kerberos.Calls);
    }

    [Fact]
    public async Task A_too_long_address_never_reaches_Exchange()
    {
        var env = new Env();
        var domain = "@" + string.Join(".", Enumerable.Repeat(new string('d', 47), 4)) + ".nl";
        var r = await env.Lookup(new string('a', 64) + domain);   // 259 characters
        Assert.Equal("InvalidAddress", r.ErrorCode);
        Assert.Empty(env.Handler.Requests);
    }
}

public class ConnectionTestDirectoryStepTests
{
    private static async Task<ConnectionTestResult> Run(string resolveAnswer)
    {
        var probes = new FakeProbes();
        var kerberos = new FakeKerberos();
        var handler = new FakeEwsHandler
        {
            Answer = r => FakeEwsHandler.Xml(HttpStatusCode.OK,
                r.Content!.ReadAsStringAsync().Result.Contains("<m:ResolveNames") ? resolveAnswer : EwsSamples.Success)
        };
        var o = new CalendarOptions { ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl", KerberosOnly = true };
        return await new CalendarConnectionTest(probes, kerberos, new EwsClient(handler, probes, kerberos, TimeProvider.System)).RunAsync(o, default);
    }

    [Fact]
    public async Task A_lookup_that_is_not_possible_is_a_warning_and_the_link_still_works()
    {
        var r = await Run(EwsAddressSamples.NoMailbox);
        Assert.True(r.Ok);
        var h = r.Steps[^1];
        Assert.Equal(ConnectionTestTexts.StepDirectory, h.Name);
        Assert.Equal(StepStatus.Warning, h.Status);
        Assert.Equal(string.Format(ConnectionTestTexts.DirectoryFailed, AddressTexts.NoMailbox), h.Text);
        Assert.Equal(ConnectionTestTexts.Overall + ConnectionTestTexts.OverallDirectory, r.Audit.Text);
    }

    [Fact]
    public async Task Not_found_or_ambiguous_is_a_warning_too()
    {
        Assert.Equal(StepStatus.Warning, (await Run(EwsAddressSamples.None)).Steps[^1].Status);
        Assert.Equal(StepStatus.Warning, (await Run(EwsAddressSamples.Multiple)).Steps[^1].Status);
        Assert.True((await Run(EwsAddressSamples.Multiple)).Ok);
    }
}
