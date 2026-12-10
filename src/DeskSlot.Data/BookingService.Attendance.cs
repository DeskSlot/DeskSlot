using System.Globalization;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data;

/// <summary>The outcome of recording attendance: the status after the change, or an error code (AttendanceRules.Check).</summary>
public sealed record AttendanceResult(bool Ok, string? Error = null, ReservationStatus Status = default, bool Changed = false);

/// <summary>Attendance on the tab Afspraken, under the same gate as booking and cancelling.</summary>
public partial class BookingService
{
    /// <summary>
    /// Sets one appointment to Attended or NoShow, or clears the registration (target Booked: Booked again, or
    /// Unregistered when the user has another Booked appointment for the service). The server checks the current status,
    /// the transition, the start and that the day is in the day overview; nothing else changes (not the calendar, not
    /// the reminder). One audit line with only the id, the old and the new status. The gate keeps it apart from a
    /// booking of the same user, which also changes statuses and relies on the unique index.
    /// </summary>
    public async Task<AttendanceResult> SetAttendanceAsync(Guid reservationId, ReservationStatus target, string who)
    {
        await Gate.WaitAsync();
        try
        {
            await using var db = await _factory.CreateDbContextAsync();
            var r = await db.Reservations.FirstOrDefaultAsync(x => x.Id == reservationId);
            var now = NowUtc;
            if (r is null || !AttendanceRules.Visible(DateOnly.FromDateTime(Local(r.StartUtc)), Today)) return new AttendanceResult(false, "NotFound");
            var error = AttendanceRules.Check(r.Status, target, Anonymous(r), ToUtc(r.StartUtc), now);
            if (error != null) return new AttendanceResult(false, error, r.Status);
            if (r.Status == target) return new AttendanceResult(true, null, r.Status);

            var next = target;
            if (target == ReservationStatus.Booked)
                next = AttendanceRules.Cleared(await db.Reservations.AnyAsync(x => x.Id != r.Id && x.Sam == r.Sam && x.ServiceId == r.ServiceId && x.Status == ReservationStatus.Booked));
            var old = r.Status;
            r.Status = next;
            r.ModifiedUtc = now;
            Audit.Add(db, who, AuditEvents.AttendanceSet(r.Id, old, next));
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException e) when (AppDbContext.IsActivePerServiceViolation(e))
            {
                // A booking from another process between the check and the save (one instance is the rule).
                return new AttendanceResult(false, "NotAllowed", old);
            }
            return new AttendanceResult(true, null, next, true);
        }
        finally { Gate.Release(); }
    }

    /// <summary>
    /// "Alles verschenen": every appointment of the list that is Booked and has started becomes Attended; the others
    /// stay as they are (the screen sends the rows it showed, so nothing it did not show changes). One audit line with
    /// the number and the ids. Returns the ids that changed.
    /// </summary>
    public async Task<(string? Error, List<Guid> Changed)> MarkAllAttendedAsync(IReadOnlyCollection<Guid> ids, string who)
    {
        if (ids.Count > AttendanceRules.MaxBulk) return ("TooMany", new List<Guid>());
        var wanted = ids.Distinct().ToList();
        await Gate.WaitAsync();
        try
        {
            await using var db = await _factory.CreateDbContextAsync();
            var now = NowUtc;
            var today = Today;
            var rows = await db.Reservations.Where(r => wanted.Contains(r.Id) && r.Status == ReservationStatus.Booked).ToListAsync();
            var changed = rows
                .Where(r => AttendanceRules.TakesPartInAll(r.Status, Anonymous(r), ToUtc(r.StartUtc), now)
                    && AttendanceRules.Visible(DateOnly.FromDateTime(Local(r.StartUtc)), today))
                .OrderBy(r => r.StartUtc).ToList();
            if (changed.Count == 0) return (null, new List<Guid>());
            foreach (var r in changed)
            {
                r.Status = ReservationStatus.Attended;
                r.ModifiedUtc = now;
            }
            Audit.Add(db, who, AuditEvents.AttendanceAll(changed.Select(r => r.Id)));
            await db.SaveChangesAsync();
            return (null, changed.Select(r => r.Id).ToList());
        }
        finally { Gate.Release(); }
    }

    /// <summary>Made anonymous by the clean-up task: no user and no name any more.</summary>
    private static bool Anonymous(Reservation r) => r.Sam.Length == 0 || r.Name.Length == 0;
}
