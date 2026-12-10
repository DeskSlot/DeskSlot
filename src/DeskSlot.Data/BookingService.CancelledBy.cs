using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data;

/// <summary>The counts of <see cref="BookingService.FillCancelledByAsync"/>: what an older cancelled appointment became.</summary>
public sealed record CancelledByFill(int Desk, int Moved, int User)
{
    public int Total => Desk + Moved + User;
}

public partial class BookingService
{
    /// <summary>
    /// Once after the update (called at every start, but only rows without a value count): a cancelled
    /// appointment from before the column CancelledBy gets one. With a row in DeskCancellations: the desk. A move made
    /// the old row Cancelled and the new one in the same moment (BookAsync: old.ModifiedUtc and new.CreatedUtc are the
    /// same value) for the same user and service: moved. The rest: the user. Since this version every cancellation sets
    /// the value itself, so after the first start nothing is left. Only EF Core, in one transaction.
    /// Limits: a desk cancellation that was already anonymised lost its row in DeskCancellations, and the anonymisation
    /// changes ModifiedUtc; both then count as the user.
    /// </summary>
    public async Task<CancelledByFill> FillCancelledByAsync()
    {
        await Gate.WaitAsync();
        try
        {
            await using var db = await _factory.CreateDbContextAsync();
            await using var tx = await db.Database.BeginTransactionAsync();
            var open = db.Reservations.Where(r => r.Status == ReservationStatus.Cancelled && r.CancelledBy == CancelledBy.None);
            var desk = await open.Where(r => db.DeskCancellations.Any(d => d.ReservationId == r.Id))
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.CancelledBy, CancelledBy.Desk));
            var moved = await open.Where(r => db.Reservations.Any(n => n.Id != r.Id && n.ServiceId == r.ServiceId && n.Sam == r.Sam && n.CreatedUtc == r.ModifiedUtc))
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.CancelledBy, CancelledBy.Moved));
            var user = await open.ExecuteUpdateAsync(u => u.SetProperty(r => r.CancelledBy, CancelledBy.User));
            await tx.CommitAsync();
            return new CancelledByFill(desk, moved, user);
        }
        finally { Gate.Release(); }
    }
}
