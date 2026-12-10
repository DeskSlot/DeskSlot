using DeskSlot.Core;

namespace DeskSlot.Tests;

/// <summary>"Visible from/until" and "active" apply to every booking step, not only to the tiles.</summary>
public class BookableServiceTests
{
    // TestEnv: today is Monday 5 October 2026, the test day is 12 October.
    private static void SetService(TestEnv e, Action<Service> change)
    {
        using var db = e.Factory.CreateDbContext();
        var s = db.Services.Find(e.ServiceId)!;
        change(s);
        db.SaveChanges();
    }

    public static TheoryData<string> Hidden => new() { "until-yesterday", "from-tomorrow", "inactive" };

    private static void Hide(TestEnv e, string how) => SetService(e, s =>
    {
        if (how == "until-yesterday") s.VisibleUntil = new DateOnly(2026, 10, 4);
        else if (how == "from-tomorrow") s.VisibleFrom = new DateOnly(2026, 10, 6);
        else s.Active = false;
    });

    [Theory, MemberData(nameof(Hidden))]
    public async Task A_service_that_is_not_bookable_is_refused_in_every_step(string how)
    {
        using var e = new TestEnv();
        var slot = e.Slot(2);
        Hide(e, how);

        Assert.DoesNotContain(await e.Booking.GetServicesAsync(), s => s.Id == e.ServiceId);
        Assert.Empty(await e.Booking.GetAvailableDaysAsync(e.ServiceId, 2026, 10));
        Assert.Empty(await e.Booking.GetAvailableSlotsAsync(e.ServiceId, e.Day));
        var hold = await e.Booking.CreateHoldAsync("ABCD", e.ServiceId, slot.StartUtc);
        Assert.False(hold.Ok);
        Assert.Equal("ServiceNotFound", hold.Error);
    }

    [Fact]
    public async Task A_hold_cannot_be_booked_once_the_visibility_period_has_ended()
    {
        using var e = new TestEnv();
        var hold = await e.Booking.CreateHoldAsync("ABCD", e.ServiceId, e.Slot(2).StartUtc);
        Assert.True(hold.Ok);
        SetService(e, s => s.VisibleUntil = new DateOnly(2026, 10, 4));

        var r = await e.Booking.BookAsync(hold.HoldId, "ABCD", "Naam", "abcd@voorbeeld.nl", "Organisatie");
        Assert.False(r.Ok);
        Assert.Equal("ServiceNotFound", r.Error);
    }

    [Fact]
    public async Task Rescheduling_follows_the_same_rule_but_cancelling_still_works()
    {
        using var e = new TestEnv();
        var booked = await e.BookFor("ABCD", e.Slot(2));
        Assert.True(booked.Ok);
        SetService(e, s => s.VisibleUntil = new DateOnly(2026, 10, 4));

        var move = await e.Booking.CreateHoldAsync("ABCD", e.ServiceId, e.Slot(4).StartUtc, booked.Reservation!.Id);
        Assert.False(move.Ok);
        Assert.Equal("ServiceNotFound", move.Error);

        var mine = Assert.Single(await e.Booking.GetMyReservationsAsync("ABCD"));
        Assert.True(e.Booking.CanChange(mine, mine.Service!));   // within the change deadline: cancelling is allowed
        Assert.False(e.Booking.IsOpen(mine.Service!));   // so the screen offers only "cancel"
        Assert.True((await e.Booking.CancelAsync(mine.Id, "ABCD")).Ok);
    }

    [Fact]
    public void The_last_visible_day_still_counts_as_bookable()
    {
        using var e = new TestEnv();
        var s = new Service { Active = true, VisibleFrom = new DateOnly(2026, 10, 5), VisibleUntil = new DateOnly(2026, 10, 5) };
        Assert.True(e.Booking.IsOpen(s));
    }
}
