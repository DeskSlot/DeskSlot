using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data;

/// <summary>Cancelling by the desk on the tab Afspraken, under the same gate as booking and cancelling.</summary>
public partial class BookingService
{
    /// <summary>
    /// Cancels one appointment (<paramref name="all"/> false: every id must be cancellable, otherwise the error) or all
    /// cancellable appointments of a list ("Alle afspraken van deze dag annuleren": the rows the screen showed; the
    /// others stay). Only Booked, not started, not anonymous and in the day overview (CancellationRules.Check); the
    /// change deadline of the service does not count for the desk. In one transaction per action: the status Cancelled,
    /// the change in the calendar outbox (the cancellation of Exchange, as when the colleague cancels), one row in
    /// DeskCancellations per appointment with the reason (Pending, or Skipped with the fixed sentence when
    /// <paramref name="noMail"/> says no mail goes) and one audit line with only the ids and what happens with the mail.
    /// </summary>
    /// <param name="noMail">CancellationRules.NoMail at the moment of cancelling: null = the mail is sent.</param>
    public async Task<(string? Error, List<Guid> Cancelled)> CancelByDeskAsync(IReadOnlyCollection<Guid> ids, string reason, string? noMail, string who, bool all)
    {
        var clean = CancellationRules.CleanReason(reason);
        if (CancellationRules.CheckReason(clean) is { } bad) return (bad, new List<Guid>());
        if (ids.Count > CancellationRules.MaxBulk) return ("TooMany", new List<Guid>());
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0) return (all ? "NoneToCancel" : "NotFound", new List<Guid>());

        await Gate.WaitAsync();
        try
        {
            await using var db = await _factory.CreateDbContextAsync();
            var now = NowUtc;
            var today = Today;
            var rows = await db.Reservations.Where(r => wanted.Contains(r.Id)).ToListAsync();
            var visible = rows.Where(r => AttendanceRules.Visible(DateOnly.FromDateTime(Local(r.StartUtc)), today)).ToList();
            List<Reservation> chosen;
            if (all)
            {
                chosen = visible.Where(r => CancellationRules.CanCancel(r.Status, Anonymous(r), ToUtc(r.StartUtc), now)).OrderBy(r => r.StartUtc).ToList();
                if (chosen.Count == 0) return ("NoneToCancel", new List<Guid>());
            }
            else
            {
                if (visible.Count != wanted.Count) return ("NotFound", new List<Guid>());
                foreach (var r in visible)
                    if (CancellationRules.Check(r.Status, Anonymous(r), ToUtc(r.StartUtc), now) is { } error) return (error, new List<Guid>());
                chosen = visible;
            }

            var skipped = noMail is null ? null : CancellationTexts.NoMailText(noMail);
            foreach (var r in chosen)
            {
                r.Status = ReservationStatus.Cancelled;
                r.CancelledBy = CancelledBy.Desk;
                r.ModifiedUtc = now;
                await CalendarOutbox.MarkChangedAsync(db, r.Id, now);
                // A row of an earlier cancellation cannot exist (a cancelled reservation never becomes Booked again).
                db.DeskCancellations.Add(new DeskCancellation
                {
                    ReservationId = r.Id, Reason = clean, RequestedUtc = now, NextAttemptUtc = now, UpdatedUtc = now,
                    State = skipped is null ? ReminderState.Pending : ReminderState.Skipped, LastErrorText = skipped
                });
            }
            await CampaignTracking.OnCancelledAsync(db, chosen.Select(r => r.Id).ToList(), now);
            Audit.Add(db, who, AuditEvents.DeskCancelled(chosen.Select(r => r.Id), AuditCancelMail.Of(noMail)));
            await db.SaveChangesAsync();
            _calendarSignal?.Notify();
            return (null, chosen.Select(r => r.Id).ToList());
        }
        finally { Gate.Release(); }
    }
}
