using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>
/// The current address, looked up just before a new item is sent, with the fake calendar and the fake address
/// list. ABCD books with abcd@voorbeeld.nl (from the login); the allowed domain is voorbeeld.nl.
/// </summary>
public class CalendarAddressTests
{
    private const string Booked = "abcd@voorbeeld.nl";

    private static (OutboxEnv O, FakeAddressDirectory D) Make()
    {
        var d = new FakeAddressDirectory();
        return (new OutboxEnv(directory: d), d);
    }

    private static AddressLookupResult Found(string address) => new(AddressLookupOutcome.Found, address);

    private static Person? Person(OutboxEnv o, string sam = "ABCD")
    {
        using var db = o.E.Factory.CreateDbContext();
        return db.People.AsNoTracking().SingleOrDefault(p => p.Sam == sam);
    }

    private static AppointmentData OnlyItem(OutboxEnv o) => Assert.Single(o.Fake.Items).Value;

    [Fact]
    public async Task A_booking_remembers_the_address_from_the_login()
    {
        var (o, _) = Make();
        using var _o = o;
        await o.Book();
        var p = Person(o)!;
        Assert.Equal(Booked, p.Email);
        Assert.Null(p.CheckedUtc);

        // A later booking with another address from the login (spaces removed) replaces it.
        var first = (await o.E.BookFor("ABCD", o.E.Slot(2))).Reservation;   // already booked: refused, nothing changes
        Assert.Null(first);
        using (var db = o.E.Factory.CreateDbContext())
            Assert.True((await o.E.Booking.CancelAsync(db.Reservations.Single().Id, "ABCD")).Ok);
        var h = await o.E.Booking.CreateHoldAsync("ABCD", o.E.ServiceId, o.E.Slot(4).StartUtc);
        Assert.True((await o.E.Booking.BookAsync(h.HoldId, "ABCD", "Naam ABCD", " abcd.nieuw@voorbeeld.nl ", "Org")).Ok);
        Assert.Equal("abcd.nieuw@voorbeeld.nl", Person(o)!.Email);
    }

    [Fact]
    public async Task One_result_with_the_same_address_sends_to_it_without_a_warning()
    {
        var (o, d) = Make();
        using var _o = o;
        d.Answers[Booked] = Found(Booked);
        var id = await o.Book();
        await o.Run();
        Assert.Equal(new[] { Booked }, d.Calls);
        Assert.Equal(Booked, OnlyItem(o).Attendee!.Email);
        var row = o.Row(id);
        Assert.Equal(CalendarSyncState.Synced, row.State);
        Assert.Null(row.Warning);
        Assert.Equal(Booked, row.AttendeeEmail);
        Assert.Equal(o.Now, Person(o)!.CheckedUtc);
    }

    [Fact]
    public async Task One_result_with_another_address_sends_to_that_address_and_updates_People()
    {
        var (o, d) = Make();
        using var _o = o;
        d.Answers[Booked] = Found("a.bcd@voorbeeld.nl");
        var id = await o.Book();
        await o.Run();
        Assert.Equal("a.bcd@voorbeeld.nl", OnlyItem(o).Attendee!.Email);
        Assert.Null(o.Row(id).Warning);
        Assert.Equal("a.bcd@voorbeeld.nl", o.Row(id).AttendeeEmail);
        Assert.Equal("a.bcd@voorbeeld.nl", Person(o)!.Email);
        using var db = o.E.Factory.CreateDbContext();
        Assert.Equal(Booked, db.Reservations.Single(r => r.Id == id).Email);   // the reservation keeps the address of the booking
    }

    [Fact]
    public async Task No_result_uses_the_last_known_address_without_a_warning()
    {
        var (o, d) = Make();
        using var _o = o;
        var id = await o.Book();
        await o.Run();
        Assert.Single(d.Calls);
        Assert.Equal(Booked, OnlyItem(o).Attendee!.Email);
        Assert.Null(o.Row(id).Warning);
        Assert.Equal(CalendarSyncState.Synced, o.Row(id).State);
        Assert.Equal(o.Now, Person(o)!.CheckedUtc);
        Assert.Equal(Booked, Person(o)!.Email);
    }

    [Fact]
    public async Task The_last_known_address_is_the_one_in_People()
    {
        var (o, d) = Make();
        using var _o = o;
        var id = await o.Book();
        using (var db = o.E.Factory.CreateDbContext())
        {
            db.People.Single().Email = "abcd.later@voorbeeld.nl";   // as after an earlier lookup
            db.SaveChanges();
        }
        await o.Run();
        Assert.Equal(new[] { "abcd.later@voorbeeld.nl" }, d.Calls);
        Assert.Equal("abcd.later@voorbeeld.nl", OnlyItem(o).Attendee!.Email);
    }

    [Fact]
    public async Task More_than_one_result_uses_the_last_known_address_with_a_warning()
    {
        var (o, d) = Make();
        using var _o = o;
        d.Answers[Booked] = new(AddressLookupOutcome.Ambiguous);
        var id = await o.Book();
        await o.Run();
        Assert.Equal(Booked, OnlyItem(o).Attendee!.Email);
        Assert.Equal(AddressTexts.WarningAmbiguous, o.Row(id).Warning);
        Assert.Equal(CalendarSyncState.Synced, o.Row(id).State);
        Assert.Null(Person(o)!.CheckedUtc);
    }

    [Fact]
    public async Task A_lasting_error_uses_the_last_known_address_with_the_reason()
    {
        var (o, d) = Make();
        using var _o = o;
        d.Answers[Booked] = new(AddressLookupOutcome.Permanent, null, "ErrorNameResolutionNoMailbox", AddressTexts.NoMailbox);
        var id = await o.Book();
        await o.Run();
        Assert.Equal(Booked, OnlyItem(o).Attendee!.Email);
        Assert.Equal("Het adres kon niet in Exchange worden opgezocht: " + AddressTexts.NoMailbox, o.Row(id).Warning);
        Assert.Equal(CalendarSyncState.Synced, o.Row(id).State);
    }

    [Fact]
    public async Task A_connection_problem_pauses_the_link_and_sends_nothing()
    {
        var (o, d) = Make();
        using var _o = o;
        d.Answers[Booked] = new(AddressLookupOutcome.ConnectionProblem, null, "Kerberos", "geen ticket");
        var id = await o.Book();
        Assert.Equal(CalendarRunStatus.Paused, (await o.Run()).Status);
        Assert.Empty(o.Fake.Calls);
        Assert.Equal("geen ticket", o.Outbox.PauseReason);
        var row = o.Row(id);
        Assert.Equal(CalendarSyncState.Pending, row.State);
        Assert.Equal(0, row.Attempts);
    }

    [Fact]
    public async Task A_temporary_error_follows_the_retry_schedule()
    {
        var (o, d) = Make();
        using var _o = o;
        d.Next.Enqueue(new(AddressLookupOutcome.Transient, null, "ErrorServerBusy", "bezet"));
        var id = await o.Book();
        await o.Run();
        Assert.Empty(o.Fake.Calls);
        var row = o.Row(id);
        Assert.Equal(CalendarSyncState.Pending, row.State);
        Assert.Equal(1, row.Attempts);
        Assert.Equal("ErrorServerBusy", row.LastErrorCode);
        Assert.Equal(o.Now + CalendarRetry.Delay(1), row.NextAttemptUtc);

        o.Advance(CalendarRetry.Delay(1));
        await o.Run();
        Assert.Equal(2, d.Calls.Count);   // looked up again
        Assert.Equal(new[] { "find", "create" }, o.Fake.Calls);   // after a failed attempt: search first
        Assert.Equal(CalendarSyncState.Synced, o.Row(id).State);
    }

    [Fact]
    public async Task A_found_address_outside_the_allowed_domains_gets_no_invitation()
    {
        var (o, d) = Make();
        using var _o = o;
        d.Answers[Booked] = Found("abcd@ander-domein.nl");
        var id = await o.Book();
        await o.Run();
        Assert.Null(OnlyItem(o).Attendee);
        Assert.Equal(string.Format(CalendarTexts.WarningDomain, "abcd@ander-domein.nl"), o.Row(id).Warning);
        Assert.Equal("", o.Row(id).AttendeeEmail);
        Assert.Equal(CalendarSyncState.Synced, o.Row(id).State);
    }

    [Fact]
    public async Task An_address_that_is_not_a_plain_e_mail_address_is_never_looked_up()
    {
        var (o, d) = Make();
        using var _o = o;
        var h = await o.E.Booking.CreateHoldAsync("ABCD", o.E.ServiceId, o.E.Slot(2).StartUtc);
        var r = await o.E.Booking.BookAsync(h.HoldId, "ABCD", "Naam", "Naam <abcd@voorbeeld.nl>", "Org");
        await o.Run();
        Assert.Empty(d.Calls);
        Assert.Null(OnlyItem(o).Attendee);   // not in an allowed domain either, so no invitation
        Assert.NotNull(o.Row(r.Reservation!.Id).Warning);
    }

    [Fact]
    public async Task Moving_without_a_vanished_item_does_no_lookup_and_leaves_the_attendee()
    {
        var (o, d) = Make();
        using var _o = o;
        var first = await o.Book();
        await o.Run();
        d.Answers[Booked] = Found("a.bcd@voorbeeld.nl");   // the address has changed since

        var moved = await o.Book(slot: 4, replace: first);
        await o.Run();

        Assert.Single(d.Calls);   // only when the item was made
        Assert.Equal("update item-1", o.Fake.Calls[^1]);
        Assert.True(o.Fake.Notified[^1]);   // the update goes to the attendee of the item
        Assert.Equal(Booked, o.Fake.Items["item-1"].Attendee!.Email);
        Assert.Equal(Booked, o.Row(moved).AttendeeEmail);   // taken over from the old reservation
        Assert.Null(o.Row(first).AttendeeEmail);
    }

    [Fact]
    public async Task Moving_a_vanished_item_looks_up_the_current_address_when_it_is_made_again()
    {
        var (o, d) = Make();
        using var _o = o;
        var first = await o.Book();
        await o.Run();
        o.Fake.Items.Clear();   // deleted by hand in Outlook
        d.Answers[Booked] = Found("a.bcd@voorbeeld.nl");

        var moved = await o.Book(slot: 4, replace: first);
        await o.Run();

        Assert.Equal(2, d.Calls.Count);
        Assert.Equal(new[] { "update item-1", "find", "create" }, o.Fake.Calls.Skip(1));
        Assert.Equal("a.bcd@voorbeeld.nl", OnlyItem(o).Attendee!.Email);
        Assert.Equal(CalendarTexts.WarningMadeAgain, o.Row(moved).Warning);
        Assert.Equal("a.bcd@voorbeeld.nl", o.Row(moved).AttendeeEmail);
    }

    [Fact]
    public async Task Cancelling_uses_the_attendee_of_the_item_and_does_no_lookup()
    {
        var (o, d) = Make();
        using var _o = o;
        d.Answers[Booked] = Found("a.bcd@voorbeeld.nl");
        var id = await o.Book();
        await o.Run();
        using (var db = o.E.Factory.CreateDbContext())
        {
            db.People.Single().Email = "abcd@ander-domein.nl";   // whatever happens to People later
            db.SaveChanges();
        }

        Assert.True((await o.E.Booking.CancelAsync(id, "ABCD")).Ok);
        await o.Run();

        Assert.Single(d.Calls);
        Assert.Equal("cancel item-1", o.Fake.Calls[^1]);
        Assert.True(o.Fake.Notified[^1]);   // the cancellation goes to a.bcd@voorbeeld.nl, as when it was made
        Assert.Empty(o.Fake.Items);
    }

    [Fact]
    public async Task An_item_without_attendee_is_cancelled_without_a_cancellation()
    {
        var (o, d) = Make();
        using var _o = o;
        d.Answers[Booked] = Found("abcd@ander-domein.nl");
        var id = await o.Book();
        await o.Run();
        Assert.True((await o.E.Booking.CancelAsync(id, "ABCD")).Ok);
        await o.Run();
        Assert.False(o.Fake.Notified[^1]);
    }

    [Fact]
    public async Task Without_an_address_list_the_last_known_address_is_used()
    {
        using var o = new OutboxEnv();
        var id = await o.Book();
        await o.Run();
        Assert.Equal(Booked, OnlyItem(o).Attendee!.Email);
        Assert.Null(o.Row(id).Warning);
    }
}
