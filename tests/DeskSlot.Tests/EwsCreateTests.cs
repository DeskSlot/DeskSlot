using System.Net;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Ews;

namespace DeskSlot.Tests;

/// <summary>
/// Answers for CreateItem and FindItem. The successful CreateItem and the FindItem without a result are real
/// (anonymised in Samples/Ews); ErrorSendAsDenied and the FindItem with a result are made up
/// in the format of Exchange (no real example yet).
/// </summary>
internal static class EwsCreateSamples
{
    private const string Head = """<?xml version="1.0" encoding="utf-8"?><s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body>""";
    private const string Tail = "</s:Body></s:Envelope>";
    private const string Ns = """xmlns:m="http://schemas.microsoft.com/exchange/services/2006/messages" xmlns:t="http://schemas.microsoft.com/exchange/services/2006/types" """;

    public static readonly string Created = EwsSamples.Sample("CreateItem-success.xml");
    public const string CreatedItemId = "AAMkdm9vcmJlZWxkLWFmc3ByYWFrLWlk";
    public const string CreatedChangeKey = "Dwdm9vcmJlZWxkLXZlcnNpZQ==";

    /// <summary>Made up: no real example of this answer yet (Send As not revoked in a test).</summary>
    public const string SendAsDenied = Head + "<m:CreateItemResponse " + Ns + """><m:ResponseMessages><m:CreateItemResponseMessage ResponseClass="Error"><m:MessageText>The user account which was used to submit this request does not have the right to send mail on behalf of the specified sending account.</m:MessageText><m:ResponseCode>ErrorSendAsDenied</m:ResponseCode><m:DescriptiveLinkKey>0</m:DescriptiveLinkKey><m:Items/></m:CreateItemResponseMessage></m:ResponseMessages></m:CreateItemResponse>""" + Tail;

    /// <summary>Made up: no real example of a FindItem with a result yet.</summary>
    public const string Found =Head + "<m:FindItemResponse " + Ns + """><m:ResponseMessages><m:FindItemResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode><m:RootFolder IndexedPagingOffset="1" TotalItemsInView="1" IncludesLastItemInRange="true"><t:Items><t:CalendarItem><t:ItemId Id="AAMkAGgevonden=" ChangeKey="DwAAABgevonden"/></t:CalendarItem></t:Items></m:RootFolder></m:FindItemResponseMessage></m:ResponseMessages></m:FindItemResponse>""" + Tail;

    public static readonly string NotFound = EwsSamples.Sample("FindItem-no-results.xml");
}

public class EwsCreateRequestTests
{
    private static readonly Guid Id = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static AppointmentData Data(CalendarAttendee? attendee) => new(Id, "Laptop vervangen (uitgifte 2021) – Naam ABCD",
        new DateTime(2026, 10, 26, 8, 0, 0, DateTimeKind.Utc), new DateTime(2026, 10, 26, 8, 25, 0, DateTimeKind.Utc), "Europe/Amsterdam",
        "Servicebalie & 1e verdieping", "Reservering Servicedesk", "Beste Naam ABCD, je hebt een afspraak.\n\nNeem je laptop <en> lader mee.", attendee);

    [Fact]
    public void CreateItem_puts_the_appointment_in_the_desk_calendar_with_an_smtp_attendee_and_invitations()
    {
        var xml = EwsSoap.CreateAppointment(Data(new CalendarAttendee("Naam ABCD", "abcd@voorbeeld.nl")), "balie@voorbeeld.nl");
        Assert.Contains("""<t:RequestServerVersion Version="Exchange2013_SP1" />""", xml);
        Assert.Contains("""<m:CreateItem SendMeetingInvitations="SendToAllAndSaveCopy">""", xml);
        Assert.Contains("""<m:SavedItemFolderId><t:DistinguishedFolderId Id="calendar"><t:Mailbox><t:EmailAddress>balie@voorbeeld.nl</t:EmailAddress></t:Mailbox></t:DistinguishedFolderId></m:SavedItemFolderId>""", xml);
        Assert.Contains("<t:Subject>Laptop vervangen (uitgifte 2021) – Naam ABCD</t:Subject>", xml);
        Assert.Contains("<t:Body BodyType=\"HTML\">Beste Naam ABCD, je hebt een afspraak.\r\n\r\nNeem je laptop &lt;en&gt; lader mee.</t:Body>", xml);
        Assert.Contains("<t:Categories><t:String>Reservering Servicedesk</t:String></t:Categories>", xml);
        Assert.Contains($"""<t:ExtendedProperty><t:ExtendedFieldURI PropertySetId="{EwsSoap.PropertySetId}" PropertyName="DeskSlotReservationId" PropertyType="String" /><t:Value>11111111-2222-3333-4444-555555555555</t:Value></t:ExtendedProperty>""", xml);
        // Monday after the change to winter time: 09:00 local is 08:00 UTC; the zone goes along as a Windows id.
        Assert.Contains("<t:Start>2026-10-26T08:00:00Z</t:Start><t:End>2026-10-26T08:25:00Z</t:End>", xml);
        Assert.Contains("<t:Location>Servicebalie &amp; 1e verdieping</t:Location>", xml);
        Assert.Contains("<t:RequiredAttendees><t:Attendee><t:Mailbox><t:Name>Naam ABCD</t:Name><t:EmailAddress>abcd@voorbeeld.nl</t:EmailAddress><t:RoutingType>SMTP</t:RoutingType></t:Mailbox></t:Attendee></t:RequiredAttendees>", xml);
        Assert.Contains("""<t:StartTimeZone Id="W. Europe Standard Time" /><t:EndTimeZone Id="W. Europe Standard Time" />""", xml);
        Assert.DoesNotContain("Impersonat", xml);
    }

    [Fact]
    public void The_elements_follow_the_order_of_the_ews_schema()
    {
        var xml = EwsSoap.CreateAppointment(Data(new CalendarAttendee("Naam", "abcd@voorbeeld.nl")), "balie@voorbeeld.nl");
        var order = new[] { "<t:Subject>", "<t:Body ", "<t:Categories>", "<t:ExtendedProperty>", "<t:Start>", "<t:End>", "<t:Location>", "<t:RequiredAttendees>", "<t:StartTimeZone ", "<t:EndTimeZone " }
            .Select(tag => xml.IndexOf(tag, StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, order);
        Assert.Equal(order.OrderBy(i => i), order);
    }

    [Fact]
    public void Without_an_attendee_there_are_no_required_attendees()
    {
        Assert.DoesNotContain("RequiredAttendees", EwsSoap.CreateAppointment(Data(null), "balie@voorbeeld.nl"));
    }

    [Theory]
    [InlineData("Europe/Amsterdam", "W. Europe Standard Time")]
    [InlineData("W. Europe Standard Time", "W. Europe Standard Time")]
    [InlineData("Europe/London", "GMT Standard Time")]
    public void The_time_zone_goes_to_ews_as_a_windows_id(string setting, string expected) =>
        Assert.Equal(expected, EwsSoap.WindowsZoneId(setting));

    [Fact]
    public void FindItem_searches_the_desk_calendar_on_the_hidden_property()
    {
        var xml = EwsSoap.FindByReservation(Id, "balie@voorbeeld.nl");
        Assert.Contains("""<m:FindItem Traversal="Shallow">""", xml);
        Assert.Contains($"""<t:IsEqualTo><t:ExtendedFieldURI PropertySetId="{EwsSoap.PropertySetId}" PropertyName="DeskSlotReservationId" PropertyType="String" /><t:FieldURIOrConstant><t:Constant Value="11111111-2222-3333-4444-555555555555" /></t:FieldURIOrConstant></t:IsEqualTo>""", xml);
        Assert.Contains("""<m:ParentFolderIds><t:DistinguishedFolderId Id="calendar"><t:Mailbox><t:EmailAddress>balie@voorbeeld.nl</t:EmailAddress>""", xml);
    }

    [Fact]
    public void The_item_id_of_a_new_or_found_appointment_is_read()
    {
        var created = EwsSoap.Parse(EwsCreateSamples.Created);
        Assert.True(created.IsSuccess);
        Assert.Equal(EwsCreateSamples.CreatedItemId, created.ItemId);
        Assert.Equal(EwsCreateSamples.CreatedChangeKey, created.ChangeKey);
        Assert.Equal("AAMkAGgevonden=", EwsSoap.Parse(EwsCreateSamples.Found).ItemId);
        Assert.Null(EwsSoap.Parse(EwsCreateSamples.NotFound).ItemId);
        // The folder id in the GetFolder answer is not an item id.
        Assert.Null(EwsSoap.Parse(EwsSamples.Success).ItemId);
    }
}

public class EwsCalendarServiceTests
{
    private sealed class Env
    {
        public FakeEwsHandler Handler { get; } = new();
        public FakeKerberos Kerberos { get; } = new();
        public StaticCalendarOptions Options { get; } = new(new CalendarOptions
        {
            Enabled = true, ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl", AllowedDomains = new() { "voorbeeld.nl" }
        });
        public EwsCalendarService Service => new(new EwsClient(Handler, new FakeProbes(), Kerberos, TimeProvider.System), Options);
    }

    private static AppointmentData Data() => new(Guid.NewGuid(), "Onderwerp", new DateTime(2026, 10, 12, 7, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 10, 12, 7, 25, 0, DateTimeKind.Utc), "Europe/Amsterdam", "", "", "Tekst", new CalendarAttendee("Naam", "abcd@voorbeeld.nl"));

    [Fact]
    public async Task A_created_appointment_gives_its_item_id()
    {
        var env = new Env();
        env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsCreateSamples.Created);
        var r = await env.Service.CreateAsync(Data(), default);
        Assert.Equal(CalendarOutcome.Ok, r.Outcome);
        Assert.Equal(new CalendarItemRef(EwsCreateSamples.CreatedItemId, EwsCreateSamples.CreatedChangeKey), r.Item);
        Assert.Contains("<m:CreateItem ", Assert.Single(env.Handler.Bodies));
    }

    [Fact]
    public async Task Missing_send_as_is_a_lasting_error_with_the_dutch_reason()
    {
        var env = new Env();
        env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsCreateSamples.SendAsDenied);
        var r = await env.Service.CreateAsync(Data(), default);
        Assert.Equal(CalendarOutcome.Permanent, r.Outcome);
        Assert.Equal("ErrorSendAsDenied", r.ErrorCode);
        Assert.Equal("Het serviceaccount mag niet versturen als de balie-postbus. Vraag de Exchange-beheerder om Send As voor het serviceaccount op de balie-postbus; zie de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange.", r.ErrorText);
    }

    [Fact]
    public async Task A_mailbox_without_rights_is_a_lasting_error_and_a_plain_connection_failure_a_connection_problem()
    {
        var env = new Env();
        env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsSamples.NoAccess);
        Assert.Equal(CalendarOutcome.Permanent, (await env.Service.CreateAsync(Data(), default)).Outcome);
        env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsSamples.NoAccess.Replace(", Cannot open mailbox", ""));
        Assert.Equal(CalendarOutcome.ConnectionProblem, (await env.Service.CreateAsync(Data(), default)).Outcome);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, CalendarOutcome.ConnectionProblem)]
    [InlineData(HttpStatusCode.NotFound, CalendarOutcome.ConnectionProblem)]
    [InlineData(HttpStatusCode.Found, CalendarOutcome.ConnectionProblem)]
    [InlineData(HttpStatusCode.ServiceUnavailable, CalendarOutcome.Transient)]   // may come after the item was made: search next time
    public async Task Http_problems_map_to_the_right_outcome(HttpStatusCode status, CalendarOutcome expected)
    {
        var env = new Env();
        env.Handler.Answer = _ => new HttpResponseMessage(status) { Content = new StringContent("") };
        Assert.Equal(expected, (await env.Service.CreateAsync(Data(), default)).Outcome);
    }

    [Fact]
    public async Task Without_a_kerberos_ticket_nothing_is_sent_and_the_link_pauses()
    {
        var env = new Env();
        env.Kerberos.Result = new KerberosResult(false, "TargetUnknown", "geen SPN");
        var r = await env.Service.CreateAsync(Data(), default);
        Assert.Equal(CalendarOutcome.ConnectionProblem, r.Outcome);
        Assert.Empty(env.Handler.Requests);
    }

    [Fact]
    public async Task Finding_gives_the_item_or_not_found()
    {
        var env = new Env();
        env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsCreateSamples.Found);
        Assert.Equal("AAMkAGgevonden=", (await env.Service.FindByReservationAsync(Guid.NewGuid(), DateTime.UtcNow, default)).Item!.Id);
        env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsCreateSamples.NotFound);
        Assert.Equal(CalendarOutcome.NotFound, (await env.Service.FindByReservationAsync(Guid.NewGuid(), DateTime.UtcNow, default)).Outcome);
    }
}

/// <summary>The outbox with the real EWS service on a fake HTTP layer: what goes over the wire.</summary>
public class OutboxWithEwsTests
{
    private sealed class Env : IDisposable
    {
        public TestEnv E { get; } = new();
        public FakeEwsHandler Handler { get; } = new();
        public FakeProbes Probes { get; } = new();
        public FakeKerberos Kerberos { get; } = new();
        public StaticCalendarOptions Options { get; } = new(new CalendarOptions
        {
            Enabled = true, ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl",
            AllowedDomains = new() { "voorbeeld.nl" }, Category = "Reservering Servicedesk"
        });
        public CalendarOutbox Outbox { get; }
        public Env(bool development = false) => Outbox = new CalendarOutbox(E.Factory,
            new EwsCalendarService(new EwsClient(Handler, Probes, Kerberos, TimeProvider.System), Options), Options, new StaticAppUrl(""),
            new StaticSchedulingOptions(E.Opt), E.Time, development: development);
        public CalendarSync Row(Guid id) { using var db = E.Factory.CreateDbContext(); return db.CalendarSync.AsNoTracking().Single(s => s.ReservationId == id); }
        public void Dispose() => E.Dispose();
    }

    [Fact]
    public async Task A_booking_is_sent_as_CreateItem_and_the_item_id_is_kept()
    {
        using var env = new Env();
        env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsCreateSamples.Created);
        var id = (await env.E.BookFor("ABCD", env.E.Slot(2))).Reservation!.Id;
        await env.Outbox.RunOnceAsync();

        var body = Assert.Single(env.Handler.Bodies);
        Assert.Contains("<t:EmailAddress>abcd@voorbeeld.nl</t:EmailAddress><t:RoutingType>SMTP</t:RoutingType>", body);
        Assert.Contains($"<t:Value>{id:D}</t:Value>", body);
        Assert.Contains("<t:Subject>Laptop vervangen (Test) – Naam ABCD</t:Subject>", body);
        var row = env.Row(id);
        Assert.Equal(CalendarSyncState.Synced, row.State);
        Assert.Equal(EwsCreateSamples.CreatedItemId, row.ExternalId);
        Assert.Null(row.Warning);
    }

    [Fact]
    public async Task After_a_time_out_the_next_attempt_finds_the_appointment_and_does_not_create_a_second()
    {
        using var env = new Env();
        env.Handler.Answer = _ => throw new TaskCanceledException("time-out");
        var id = (await env.E.BookFor("ABCD", env.E.Slot(2))).Reservation!.Id;
        await env.Outbox.RunOnceAsync();
        Assert.Equal(1, env.Row(id).Attempts);

        env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsCreateSamples.Found);
        env.E.Time.Now += TimeSpan.FromMinutes(1);
        await env.Outbox.RunOnceAsync();
        Assert.Contains("<m:FindItem ", env.Handler.Bodies[^1]);
        Assert.Equal(2, env.Handler.Bodies.Count(b => b.Contains("<m:")));   // one CreateItem, one FindItem
        Assert.Equal("AAMkAGgevonden=", env.Row(id).ExternalId);
    }

    [Fact]
    public async Task Missing_send_as_ends_as_failed_with_the_reason_and_can_be_retried()
    {
        using var env = new Env();
        env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsCreateSamples.SendAsDenied);
        var id = (await env.E.BookFor("ABCD", env.E.Slot(2))).Reservation!.Id;
        await env.Outbox.RunOnceAsync();
        var row = env.Row(id);
        Assert.Equal(CalendarSyncState.Failed, row.State);
        Assert.Equal("Het serviceaccount mag niet versturen als de balie-postbus. Vraag de Exchange-beheerder om Send As voor het serviceaccount op de balie-postbus; zie de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange.", row.LastErrorText);

        var status = await env.Outbox.GetStatusAsync();
        var failed = Assert.Single(status.Failed);
        Assert.Equal("Laptop vervangen (Test)", failed.Service);
        Assert.Equal("Naam ABCD", failed.Name);
        Assert.Equal("Het serviceaccount mag niet versturen als de balie-postbus. Vraag de Exchange-beheerder om Send As voor het serviceaccount op de balie-postbus; zie de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange.", failed.Reason);

        Assert.True(await env.Outbox.RetryAsync(id, "beheerder1"));
        Assert.False(await env.Outbox.RetryAsync(id, "beheerder1"));   // only a failed row
        Assert.Equal(CalendarSyncState.Pending, env.Row(id).State);
        using var db = env.E.Factory.CreateDbContext();
        var audit = db.AuditLog.AsNoTracking().OrderBy(a => a.Id).ToList().Select(a => a.Shown()).Last();
        Assert.Equal(AuditTexts.CalendarRetriedText, audit.Action);
        Assert.Equal("beheerder1", audit.Who);
        Assert.Contains("Send As", audit.Details);

        env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsCreateSamples.Created);
        await env.Outbox.RunOnceAsync();
        Assert.Equal(CalendarSyncState.Synced, env.Row(id).State);
    }

    [Fact]
    public async Task An_address_outside_the_allowed_domains_gives_an_appointment_without_invitation_and_a_warning()
    {
        using var env = new Env();
        env.Options.Current.AllowedDomains = new() { "example.nl" };
        env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsCreateSamples.Created);
        var id = (await env.E.BookFor("ABCD", env.E.Slot(2))).Reservation!.Id;
        await env.Outbox.RunOnceAsync();

        Assert.DoesNotContain("RequiredAttendees", Assert.Single(env.Handler.Bodies));
        var row = env.Row(id);
        Assert.Equal(CalendarSyncState.Synced, row.State);
        Assert.Equal(string.Format(CalendarTexts.WarningDomain, "abcd@voorbeeld.nl"), row.Warning);
        var warning = Assert.Single((await env.Outbox.GetStatusAsync()).Warnings);
        Assert.Equal(row.Warning, warning.Reason);
    }

    [Fact]
    public async Task Without_an_address_the_appointment_is_made_with_a_warning()
    {
        using var env = new Env();
        env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsCreateSamples.Created);
        var hold = await env.E.Booking.CreateHoldAsync("ABCD", env.E.ServiceId, env.E.Slot(2).StartUtc);
        var id = (await env.E.Booking.BookAsync(hold.HoldId, "ABCD", "Naam", "", "Organisatie")).Reservation!.Id;
        await env.Outbox.RunOnceAsync();
        Assert.Equal(CalendarTexts.WarningNoAddress, env.Row(id).Warning);
        Assert.DoesNotContain("RequiredAttendees", Assert.Single(env.Handler.Bodies));
    }

    [Fact]
    public async Task The_test_domain_applies_only_in_development()
    {
        foreach (var development in new[] { true, false })
        {
            using var env = new Env(development);
            env.Options.Current.DevEmailDomain = "lab.voorbeeld.nl";
            env.Options.Current.AllowedDomains = new() { "voorbeeld.nl", "lab.voorbeeld.nl" };
            env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsCreateSamples.Created);
            await env.E.BookFor("USER1", env.E.Slot(2));
            await env.Outbox.RunOnceAsync();
            Assert.Contains(development ? "<t:EmailAddress>user1@lab.voorbeeld.nl</t:EmailAddress>" : "<t:EmailAddress>user1@voorbeeld.nl</t:EmailAddress>",
                Assert.Single(env.Handler.Bodies));
        }
    }

    [Fact]
    public async Task A_connection_problem_pauses_and_new_settings_lift_the_pause()
    {
        using var env = new Env();
        env.Handler.Answer = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        await env.E.BookFor("ABCD", env.E.Slot(2));
        Assert.Equal(CalendarRunStatus.Paused, (await env.Outbox.RunOnceAsync()).Status);
        Assert.NotNull((await env.Outbox.GetStatusAsync()).PausedUntilUtc);
        env.Outbox.ResetPause();
        Assert.Null((await env.Outbox.GetStatusAsync()).PausedUntilUtc);
    }

    [Fact]
    public async Task An_unknown_server_name_pauses_with_the_dns_reason_not_the_kerberos_one()
    {
        using var env = new Env();
        env.Probes.Dns = new(false, string.Format(ConnectionTestTexts.DnsNotFound, "mail.voorbeeld.nl"), "niet gevonden");
        env.Kerberos.Result = new KerberosResult(false, "TargetUnknown", string.Format(ConnectionTestTexts.KerberosNoSpn, "mail.voorbeeld.nl"));
        await env.E.BookFor("ABCD", env.E.Slot(2));
        Assert.Equal(CalendarRunStatus.Paused, (await env.Outbox.RunOnceAsync()).Status);
        var reason = (await env.Outbox.GetStatusAsync()).PauseReason;
        Assert.StartsWith("De naam mail.voorbeeld.nl is niet gevonden in DNS.", reason);
        Assert.DoesNotContain("Kerberos", reason);
        Assert.Equal(0, env.Kerberos.Calls);
        Assert.Empty(env.Handler.Requests);
    }
}

public class AttendeeAddressTests
{
    [Fact]
    public void The_stored_address_unless_a_test_domain_in_development()
    {
        var r = new Reservation { Sam = "USER1", Email = " user1@voorbeeld.nl " };
        var o = new CalendarOptions { DevEmailDomain = "lab.voorbeeld.nl" };
        Assert.Equal("user1@lab.voorbeeld.nl", AttendeeAddress.For(r, o, development: true));
        Assert.Equal("user1@voorbeeld.nl", AttendeeAddress.For(r, o, development: false));
        Assert.Equal("user1@voorbeeld.nl", AttendeeAddress.For(r, new CalendarOptions(), development: true));
    }

    [Theory]
    [InlineData("abcd@voorbeeld.nl", true)]
    [InlineData("ABCD@Voorbeeld.NL", true)]
    [InlineData("abcd@sub.voorbeeld.nl", false)]
    [InlineData("abcd@voorbeeld.nl.example.com", false)]
    [InlineData("abcd", false)]
    [InlineData("abcd@", false)]
    public void Only_addresses_in_an_allowed_domain_get_an_invitation(string address, bool expected) =>
        Assert.Equal(expected, CalendarOptionsRules.IsAllowedRecipient(address, new[] { "voorbeeld.nl" }));
}
