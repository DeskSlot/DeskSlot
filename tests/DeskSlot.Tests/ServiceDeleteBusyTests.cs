using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Campaigns;

namespace DeskSlot.Tests;

/// <summary>
/// A service is not deleted while a worker has claimed a row of one of its
/// appointments (calendar, reminder, invitation or cancellation mail), nor while it is in a running or paused campaign.
/// A row that only waits, and a concept campaign, never keep it. Clock: Monday 5 October 2026 06:00 UTC.
/// </summary>
public class ServiceDeleteBusyTests
{
    private static readonly DateTime Now = new(2026, 10, 5, 6, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Past = new(2026, 10, 1);
    private const string Label = "Laptop vervangen (2022)";

    private sealed class Env : IDisposable
    {
        public DayEnv Day { get; } = new();
        public TestEnv E => Day.E;
        public int Target { get; }
        public Guid Reservation { get; }

        public Env()
        {
            using (var db = E.Factory.CreateDbContext())
            {
                var s = new Service { Name = "Laptop vervangen", Subtitle = "2022", SlotMinutes = 25, Active = false, SortOrder = 5 };
                db.Services.Add(s);
                db.SaveChanges();
                Target = s.Id;
            }
            // A past appointment with its calendar row (Synced, not claimed).
            Reservation = Day.Add(Past, "09:00", "Jan Voorbeeld", Target, ReservationStatus.Cancelled, CalendarSyncState.Synced);
        }

        /// <summary>A row of one of the four worker tables; claimed = LockedUntilUtc after now, else only waiting (Pending).</summary>
        public void Row(string table, bool claimed)
        {
            using var db = E.Factory.CreateDbContext();
            DateTime? locked = claimed ? Now.AddMinutes(2) : null;
            switch (table)
            {
                case "calendar":
                    var c = db.CalendarSync.Single(x => x.ReservationId == Reservation);
                    c.State = CalendarSyncState.Pending;
                    c.LockedUntilUtc = locked;
                    break;
                case "reminder":
                    db.Reminders.Add(new Reminder { ReservationId = Reservation, State = ReminderState.Pending, PlannedUtc = Now, NextAttemptUtc = Now, UpdatedUtc = Now, LockedUntilUtc = locked });
                    break;
                case "invitation":
                    db.Invitations.Add(new Invitation { ReservationId = Reservation, State = ReminderState.Pending, RequestedUtc = Now, NextAttemptUtc = Now, UpdatedUtc = Now, LockedUntilUtc = locked });
                    break;
                case "cancellation":
                    db.DeskCancellations.Add(new DeskCancellation { ReservationId = Reservation, Reason = "Gesloten.", State = ReminderState.Pending, RequestedUtc = Now, NextAttemptUtc = Now, UpdatedUtc = Now, LockedUntilUtc = locked });
                    break;
            }
            db.SaveChanges();
        }

        public int Campaign(CampaignStatus status)
        {
            using var db = E.Factory.CreateDbContext();
            var c = new Campaign { Name = "Ronde " + status, Status = status, StartDate = Past, Deadline = Past.AddDays(30), CreatedUtc = Now, ModifiedUtc = Now };
            c.Services.Add(new CampaignService { ServiceId = Target });
            db.Campaigns.Add(c);
            db.SaveChanges();
            return c.Id;
        }

        public bool Exists()
        {
            using var db = E.Factory.CreateDbContext();
            return db.Services.Any(s => s.Id == Target);
        }

        public void Dispose() => Day.Dispose();
    }

    [Fact]
    public void The_rule_and_its_messages()
    {
        Assert.Equal(ServiceDeleteRefusal.Campaign, ServiceDeletion.Check(false, 0, liveCampaign: true, busy: true));
        Assert.Equal(ServiceDeleteRefusal.Busy, ServiceDeletion.Check(false, 0, liveCampaign: false, busy: true));
        Assert.Equal(ServiceDeleteRefusal.FutureReservations, ServiceDeletion.Check(false, 2, liveCampaign: true, busy: true));
        Assert.Null(ServiceDeletion.Check(false, 0, false, false));
        Assert.Equal("Er wordt nog iets verstuurd voor deze dienst; probeer het over een paar minuten opnieuw.", ServiceDeletion.Message(ServiceDeleteRefusal.Busy, 0));
        Assert.Equal("Deze dienst zit in een lopende of gepauzeerde campagne; beëindig die campagne eerst.", ServiceDeletion.Message(ServiceDeleteRefusal.Campaign, 0));
        Assert.True(ServiceDeletion.IsBusy(Now.AddSeconds(1), Now));
        Assert.False(ServiceDeletion.IsBusy(Now, Now));               // a claim that has run out is no longer busy
        Assert.False(ServiceDeletion.IsBusy(null, Now));
    }

    [Theory]
    [InlineData("calendar")]
    [InlineData("reminder")]
    [InlineData("invitation")]
    [InlineData("cancellation")]
    public async Task A_claimed_row_refuses_the_check_and_the_deletion_and_changes_nothing(string table)
    {
        using var env = new Env();
        env.Row(table, claimed: true);
        var check = await env.E.Booking.PreviewServiceDeleteAsync(env.Target);
        Assert.Equal(ServiceDeleteRefusal.Busy, check.Refusal);
        var r = await env.E.Booking.DeleteServiceAsync(env.Target, Label, "beheerder1");
        Assert.False(r.Deleted);
        Assert.Equal(ServiceDeleteRefusal.Busy, r.Refusal);
        Assert.True(env.Exists());
    }

    [Theory]
    [InlineData("calendar")]
    [InlineData("reminder")]
    [InlineData("invitation")]
    [InlineData("cancellation")]
    public async Task A_row_that_only_waits_goes_with_the_service(string table)
    {
        using var env = new Env();
        env.Row(table, claimed: false);
        Assert.Null((await env.E.Booking.PreviewServiceDeleteAsync(env.Target)).Refusal);
        Assert.True((await env.E.Booking.DeleteServiceAsync(env.Target, Label, "beheerder1")).Deleted);
        Assert.False(env.Exists());
        using var db = env.E.Factory.CreateDbContext();
        Assert.False(db.CalendarSync.Any(x => x.ReservationId == env.Reservation) || db.Reminders.Any(x => x.ReservationId == env.Reservation)
            || db.Invitations.Any(x => x.ReservationId == env.Reservation) || db.DeskCancellations.Any(x => x.ReservationId == env.Reservation));
    }

    [Fact]
    public async Task A_claim_that_has_run_out_does_not_keep_the_service()
    {
        using var env = new Env();
        using (var db = env.E.Factory.CreateDbContext())
        {
            var c = db.CalendarSync.Single(x => x.ReservationId == env.Reservation);
            c.State = CalendarSyncState.Pending;
            c.LockedUntilUtc = Now.AddMinutes(-1);   // a worker that stopped: the claim has run out
            db.SaveChanges();
        }
        Assert.True((await env.E.Booking.DeleteServiceAsync(env.Target, Label, "beheerder1")).Deleted);
    }

    [Theory]
    [InlineData(CampaignStatus.Running, false)]
    [InlineData(CampaignStatus.Paused, false)]
    [InlineData(CampaignStatus.Concept, true)]
    [InlineData(CampaignStatus.Ended, true)]
    public async Task A_running_or_paused_campaign_keeps_the_service_a_concept_or_ended_one_not(CampaignStatus status, bool deleted)
    {
        using var env = new Env();
        var campaign = env.Campaign(status);
        var check = await env.E.Booking.PreviewServiceDeleteAsync(env.Target);
        Assert.Equal(deleted ? null : ServiceDeleteRefusal.Campaign, check.Refusal);
        var r = await env.E.Booking.DeleteServiceAsync(env.Target, Label, "beheerder1");
        Assert.Equal(deleted, r.Deleted);
        using var db = env.E.Factory.CreateDbContext();
        Assert.True(db.Campaigns.Any(c => c.Id == campaign));   // the campaign itself always stays
        Assert.Equal(!deleted, db.CampaignServices.Any(cs => cs.CampaignId == campaign && cs.ServiceId == env.Target));
    }

    [Fact]
    public async Task The_participants_of_an_ended_campaign_show_a_deleted_service()
    {
        using var env = new Env();
        var id = env.Campaign(CampaignStatus.Ended);
        using (var db = env.E.Factory.CreateDbContext())
        {
            db.CampaignPeople.Add(new CampaignPerson
            {
                CampaignId = id, TopdeskId = "p1", Username = "jvb", UsernameKey = "jvb", DisplayName = "Jan Voorbeeld", Email = "jan@voorbeeld.nl",
                ServiceId = env.Target, State = CampaignPersonState.Invited, AddedUtc = Now, UpdatedUtc = Now
            });
            db.SaveChanges();
        }
        Assert.True((await env.E.Booking.DeleteServiceAsync(env.Target, Label, "beheerder1")).Deleted);
        Campaign c;
        using (var db = env.E.Factory.CreateDbContext()) c = db.Campaigns.AsNoTracking().Include(x => x.Services).Single(x => x.Id == id);
        var row = Assert.Single(await new CampaignParticipants(env.E.Factory, env.E.Booking).RowsAsync(c, null, null));
        Assert.Equal(CampaignFollowUpTexts.DeletedService, row.Service);
        Assert.Equal("(verwijderde dienst)", row.Service);
    }
}
