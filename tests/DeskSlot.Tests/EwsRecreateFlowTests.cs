using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Ews;

namespace DeskSlot.Tests;

/// <summary>
/// A real flow (anonymised in Samples/Ews as Recreate-1 to Recreate-8): the desk cancelled
/// the appointment in Outlook, then the colleague moved it in the app. The app sent UpdateItem (ErrorItemNotFound),
/// FindItem (nothing), ResolveNames (one result) and CreateItem with the attendee, in that order.
/// </summary>
public class EwsRecreateFlowTests
{
    private const string VanishedItem = "AAMkdm9vcmJlZWxkLXZlcmR3ZW5lbi1hZnNwcmFhaw==";
    private const string NewItem = "AAMkdm9vcmJlZWxkLW5pZXV3ZS1hZnNwcmFhaw==";

    private static string Normal(string xml) => xml.Replace("\r\n", "\n");
    private static string Op(string body) => Regex.Match(body, @"<soap:Body><m:(\w+)").Groups[1].Value;

    [Fact]
    public void The_four_requests_of_the_lab_are_what_the_app_still_builds()
    {
        // Thursday 29 October 2026 09:00 in Amsterdam (winter time): 08:00 UTC.
        var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var data = new AppointmentData(id,
            "Telefoon vervangen (Uitgifte 2021 en eerder) – Collega1",
            new DateTime(2026, 10, 29, 8, 0, 0, DateTimeKind.Utc), new DateTime(2026, 10, 29, 8, 25, 0, DateTimeKind.Utc), "Europe/Amsterdam",
            "Servicebalie", "Reservering Servicedesk",
            "Beste Collega1, je hebt een afspraak voor Telefoon vervangen (Uitgifte 2021 en eerder) op donderdag 29 oktober 2026 om 09:00.\n\nNeem je telefoon, lader en pincode mee.",
            new CalendarAttendee("Collega1", "collega1@voorbeeld.nl"));

        Assert.Equal(Normal(EwsSamples.RequestSince60("Recreate-1-UpdateItem-request.xml")), Normal(EwsSoap.UpdateAppointment(VanishedItem, data)));
        // Finding the item depends only on the hidden property with the reservation id, never on the text.
        Assert.Equal(EwsSamples.Sample("Recreate-3-FindItem-request.xml"), EwsSoap.FindByReservation(id, "balie@voorbeeld.nl"));
        Assert.Equal(EwsSamples.Sample("Recreate-5-ResolveNames-request.xml"), EwsSoap.ResolveAddress("collega1@voorbeeld.nl"));
        Assert.Equal(Normal(EwsSamples.RequestSince60("Recreate-7-CreateItem-request.xml")), Normal(EwsSoap.CreateAppointment(data, "balie@voorbeeld.nl")));
    }

    [Fact]
    public void The_four_answers_of_the_lab_are_read()
    {
        Assert.Equal("ErrorItemNotFound", EwsSoap.Parse(EwsSamples.Sample("Recreate-2-UpdateItem-item-not-found.xml")).ResponseCode);
        var find = EwsSoap.Parse(EwsSamples.Sample("Recreate-4-FindItem-no-results.xml"));
        Assert.True(find.IsSuccess);
        Assert.Null(find.ItemId);
        var resolved = Assert.Single(EwsSoap.Parse(EwsSamples.Sample("Recreate-6-ResolveNames-one-result.xml")).Resolutions!);
        Assert.Equal("collega1@voorbeeld.nl", resolved.EmailAddress);
        Assert.Equal("SMTP", resolved.RoutingType);
        Assert.Equal(NewItem, EwsSoap.Parse(EwsSamples.Sample("Recreate-8-CreateItem-success.xml")).ItemId);
    }

    [Fact]
    public async Task Moving_an_appointment_the_desk_cancelled_runs_the_same_steps_as_in_the_lab()
    {
        using var e = new TestEnv();
        var handler = new FakeEwsHandler();
        var options = new StaticCalendarOptions(new CalendarOptions
        {
            Enabled = true, ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl",
            AllowedDomains = new() { "voorbeeld.nl" }, Category = "Reservering Servicedesk"
        });
        var ews = new EwsClient(handler, new FakeProbes(), new FakeKerberos(), TimeProvider.System);
        var outbox = new CalendarOutbox(e.Factory, new EwsCalendarService(ews, options), options, new StaticAppUrl(""), new StaticSchedulingOptions(e.Opt), e.Time,
            directory: new EwsAddressDirectory(ews, options));
        CalendarSync Row(Guid id) { using var db = e.Factory.CreateDbContext(); return db.CalendarSync.AsNoTracking().Single(s => s.ReservationId == id); }

        // Booked and sent: the real answers, with the made-up item id of CreateItem-success.xml for the first item.
        handler.Answer = r => FakeEwsHandler.Xml(HttpStatusCode.OK, Op(r.Content!.ReadAsStringAsync().Result) == "ResolveNames"
            ? EwsSamples.Sample("Recreate-6-ResolveNames-one-result.xml") : EwsCreateSamples.Created);
        var first = (await e.BookFor("COLLEGA1", e.Slot(2))).Reservation!.Id;
        await outbox.RunOnceAsync();
        Assert.Equal(EwsCreateSamples.CreatedItemId, Row(first).ExternalId);
        var before = handler.Bodies.Count;

        // The desk cancels it in Outlook; then the colleague moves it in the app.
        handler.Answer = r => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsSamples.Sample(Op(r.Content!.ReadAsStringAsync().Result) switch
        {
            "UpdateItem" => "Recreate-2-UpdateItem-item-not-found.xml",
            "FindItem" => "Recreate-4-FindItem-no-results.xml",
            "ResolveNames" => "Recreate-6-ResolveNames-one-result.xml",
            _ => "Recreate-8-CreateItem-success.xml"
        }));
        var moved = (await e.BookFor("COLLEGA1", e.Slot(4), first)).Reservation!.Id;
        await outbox.RunOnceAsync();

        var calls = handler.Bodies.Skip(before).ToList();
        Assert.Equal(new[] { "UpdateItem", "FindItem", "ResolveNames", "CreateItem" }, calls.Select(Op));
        Assert.Contains($"<t:ItemId Id=\"{EwsCreateSamples.CreatedItemId}\" />", calls[0]);
        Assert.Contains($"<t:Constant Value=\"{moved:D}\" />", calls[1]);
        Assert.Contains("<m:UnresolvedEntry>SMTP:collega1@voorbeeld.nl</m:UnresolvedEntry>", calls[2]);
        Assert.Contains("<t:EmailAddress>collega1@voorbeeld.nl</t:EmailAddress><t:RoutingType>SMTP</t:RoutingType>", calls[3]);
        Assert.Contains("SendMeetingInvitations=\"SendToAllAndSaveCopy\"", calls[3]);

        var row = Row(moved);
        Assert.Equal(CalendarSyncState.Synced, row.State);
        Assert.Equal(NewItem, row.ExternalId);
        Assert.Equal(CalendarTexts.WarningMadeAgain, row.Warning);
        Assert.Equal("collega1@voorbeeld.nl", row.AttendeeEmail);
    }
}
