using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data;

/// <summary>
/// The invitation campaign: a booking for the service of a participant counts
/// as booked (after the deadline: booked after the deadline); the participant is recognised by the user name (from
/// Users), otherwise by the e-mail address of the booking. Cancelled again: reminders come back while the maximum and
/// the deadline allow it. In the transaction of the booking or the cancellation, under the booking gate.
/// </summary>
internal static class CampaignTracking
{
    private static readonly CampaignPersonState[] Open = { CampaignPersonState.Waiting, CampaignPersonState.Invited, CampaignPersonState.Failed };
    private static readonly CampaignStatus[] Live = { CampaignStatus.Running, CampaignStatus.Paused };

    /// <param name="oldId">Moving: the participant of the old appointment keeps counting as booked, with the new one.</param>
    public static async Task OnBookedAsync(AppDbContext db, Reservation r, Guid? oldId, DateOnly today, DateTime now)
    {
        if (oldId is Guid old)
        {
            var moved = await db.CampaignPeople.Where(p => p.ReservationId == old).ToListAsync();
            foreach (var p in moved) { p.ReservationId = r.Id; p.UpdatedUtc = now; }
            if (moved.Count > 0) return;
        }
        var username = await db.Users.AsNoTracking().Where(u => u.Id == r.Sam).Select(u => u.Username).FirstOrDefaultAsync();
        var key = (username ?? "").Trim().ToLowerInvariant();
        var email = (r.Email ?? "").Trim().ToLowerInvariant();
        if (key.Length == 0 && email.Length == 0) return;
        var rows = await (from p in db.CampaignPeople
                          join c in db.Campaigns on p.CampaignId equals c.Id
                          where Live.Contains(c.Status) && p.ServiceId == r.ServiceId && Open.Contains(p.State)
                                && ((key != "" && p.UsernameKey == key) || (email != "" && p.Email == email))
                          select new { Person = p, c.Deadline }).ToListAsync();
        foreach (var x in rows)
        {
            x.Person.State = today > x.Deadline ? CampaignPersonState.BookedLate : CampaignPersonState.Booked;
            x.Person.ReservationId = r.Id;
            x.Person.UserId = r.Sam;
            x.Person.Reason = null;
            x.Person.UpdatedUtc = now;
        }
    }

    public static async Task OnCancelledAsync(AppDbContext db, IReadOnlyCollection<Guid> reservationIds, DateTime now)
    {
        var ids = reservationIds.ToList();
        var rows = await (from p in db.CampaignPeople
                          join c in db.Campaigns on p.CampaignId equals c.Id
                          where p.ReservationId != null && ids.Contains(p.ReservationId.Value) && Live.Contains(c.Status)
                          select p).ToListAsync();
        foreach (var p in rows)
        {
            p.State = CampaignSendRules.AfterCancel(p);
            p.ReservationId = null;
            p.UpdatedUtc = now;
        }
    }
}
