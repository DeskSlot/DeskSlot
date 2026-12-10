using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data;

/// <summary>What deleting a service would do, or did: the refusal (if any), the future reservations and the counts.</summary>
public sealed record ServiceDeleteInfo(bool Found, string Label, ServiceDeleteRefusal? Refusal, int Future, ServiceDeleteCounts Counts, bool Deleted = false, bool NameMismatch = false);

public partial class BookingService
{
    /// <summary>
    /// What deleting would remove, without changing anything: the refusal, the future reservations
    /// (FutureReservations, the same count as when archiving) and per kind what disappears. Only numbers.
    /// </summary>
    public async Task<ServiceDeleteInfo> PreviewServiceDeleteAsync(int serviceId)
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await ReadDeleteAsync(db, serviceId, NowUtc);
    }

    /// <summary>
    /// Deletes an inactive service without future reservations, with all its rows (option 1): its past
    /// reservations with their calendar, reminder and invitation rows, the holds, the access rules with their
    /// conditions and the personal exceptions; then the service itself, and one audit line with the name and numbers.
    /// Under the booking gate and in one transaction that first takes the write lock of the database (a no-op update of
    /// the service, only when it is still inactive), then checks everything again: a booking or a "Terugzetten" that
    /// comes in at the same moment either happens before (and is counted) or waits until the service is gone. The
    /// typed name must be the name as the list shows it. The calendar items in Exchange stay (like the clean-up task).
    /// Refused in a running or paused campaign, and while a worker has claimed a row of the
    /// calendar, a reminder, an invitation or a cancellation mail of one of its reservations (checked after the write
    /// lock, so a worker that claims later finds the row gone: its claim is a conditional update).
    /// </summary>
    public async Task<ServiceDeleteInfo> DeleteServiceAsync(int serviceId, string? typedName, string who)
    {
        await Gate.WaitAsync();
        try
        {
            await using var db = await _factory.CreateDbContextAsync();
            await using var tx = await db.Database.BeginTransactionAsync();
            var now = NowUtc;
            // The write lock first: from here on no other writer can change this service or its reservations.
            var locked = await db.Services.Where(s => s.Id == serviceId && !s.Active).ExecuteUpdateAsync(u => u.SetProperty(s => s.SortOrder, s => s.SortOrder));
            var info = await ReadDeleteAsync(db, serviceId, now);
            if (!info.Found || info.Refusal is not null || locked == 0) return info;
            var svc = await db.Services.AsNoTracking().FirstAsync(s => s.Id == serviceId);
            if (!ServiceDeletion.Confirmed(typedName, svc.Name, svc.Subtitle)) return info with { NameMismatch = true };

            var reservations = db.Reservations.Where(r => r.ServiceId == serviceId).Select(r => r.Id);
            // Explicit, also where the database would cascade: nothing may stay behind without its service.
            await db.Invitations.Where(x => reservations.Contains(x.ReservationId)).ExecuteDeleteAsync();
            await db.DeskCancellations.Where(x => reservations.Contains(x.ReservationId)).ExecuteDeleteAsync();
            await db.Reminders.Where(x => reservations.Contains(x.ReservationId)).ExecuteDeleteAsync();
            await db.CalendarSync.Where(x => reservations.Contains(x.ReservationId)).ExecuteDeleteAsync();
            await db.Holds.Where(h => h.ServiceId == serviceId || (h.ReplaceReservationId != null && reservations.Contains(h.ReplaceReservationId.Value))).ExecuteDeleteAsync();
            var rules = db.ServiceAccessRules.Where(r => r.ServiceId == serviceId).Select(r => r.Id);
            await db.ServiceAccessConditions.Where(c => rules.Contains(c.RuleId)).ExecuteDeleteAsync();
            await db.ServiceAccessRules.Where(r => r.ServiceId == serviceId).ExecuteDeleteAsync();
            await db.PersonalAccess.Where(p => p.ServiceId == serviceId).ExecuteDeleteAsync();
            await db.ServiceAssetTypes.Where(t => t.ServiceId == serviceId).ExecuteDeleteAsync();
            await db.CampaignServices.Where(t => t.ServiceId == serviceId).ExecuteDeleteAsync();
            await db.Reservations.Where(r => r.ServiceId == serviceId).ExecuteDeleteAsync();
            await db.Services.Where(s => s.Id == serviceId).ExecuteDeleteAsync();
            Audit.Add(db, who, AuditEvents.ServiceDeleted(info.Label, info.Counts));
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return info with { Deleted = true };
        }
        finally { Gate.Release(); }
    }

    private static async Task<ServiceDeleteInfo> ReadDeleteAsync(AppDbContext db, int serviceId, DateTime now)
    {
        var svc = await db.Services.AsNoTracking().FirstOrDefaultAsync(s => s.Id == serviceId);
        if (svc is null) return new ServiceDeleteInfo(false, "", null, 0, Empty);
        var label = ServiceNaming.Label(svc.Name, svc.Subtitle);
        var future = await db.Reservations.CountAsync(FutureReservations.Of(serviceId, now));
        var mine = db.Reservations.Where(r => r.ServiceId == serviceId);
        // A running or paused campaign keeps the service (a concept does not: its link goes with it).
        var liveCampaign = await db.CampaignServices.AnyAsync(cs => cs.ServiceId == serviceId
            && db.Campaigns.Any(c => c.Id == cs.CampaignId && (c.Status == CampaignStatus.Running || c.Status == CampaignStatus.Paused)));
        // A row that a worker has claimed right now (ServiceDeletion.IsBusy: LockedUntilUtc after now); a waiting row does not count.
        var busy = await db.CalendarSync.AnyAsync(x => mine.Any(r => r.Id == x.ReservationId) && x.LockedUntilUtc != null && x.LockedUntilUtc > now)
            || await db.Reminders.AnyAsync(x => mine.Any(r => r.Id == x.ReservationId) && x.LockedUntilUtc != null && x.LockedUntilUtc > now)
            || await db.Invitations.AnyAsync(x => mine.Any(r => r.Id == x.ReservationId) && x.LockedUntilUtc != null && x.LockedUntilUtc > now)
            || await db.DeskCancellations.AnyAsync(x => mine.Any(r => r.Id == x.ReservationId) && x.LockedUntilUtc != null && x.LockedUntilUtc > now);
        var refusal = ServiceDeletion.Check(svc.Active, future, liveCampaign, busy);
        var byStatus = await mine.GroupBy(r => r.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
        int N(ReservationStatus s) => byStatus.FirstOrDefault(x => x.Key == s)?.N ?? 0;
        var ids = mine.Select(r => r.Id);
        var counts = new ServiceDeleteCounts(
            N(ReservationStatus.Cancelled), N(ReservationStatus.Attended), N(ReservationStatus.NoShow), N(ReservationStatus.Unregistered),
            N(ReservationStatus.Booked) - future,
            await db.CalendarSync.CountAsync(x => ids.Contains(x.ReservationId)),
            await db.CalendarSync.CountAsync(x => ids.Contains(x.ReservationId) && x.State == CalendarSyncState.Pending),
            await db.Reminders.CountAsync(x => ids.Contains(x.ReservationId)),
            await db.Invitations.CountAsync(x => ids.Contains(x.ReservationId)),
            await db.Holds.CountAsync(h => h.ServiceId == serviceId || (h.ReplaceReservationId != null && ids.Contains(h.ReplaceReservationId.Value))),
            await db.ServiceAccessRules.CountAsync(r => r.ServiceId == serviceId),
            await db.PersonalAccess.CountAsync(p => p.ServiceId == serviceId));
        return new ServiceDeleteInfo(true, label, refusal, future, counts);
    }

    private static readonly ServiceDeleteCounts Empty = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
}
