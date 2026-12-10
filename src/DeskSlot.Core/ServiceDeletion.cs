using System.Globalization;
using System.Linq.Expressions;

namespace DeskSlot.Core;

// Deleting a service: only a service that is not active and has no future reservation.
// Its past reservations go with it (option 1), with their calendar, reminder and invitation rows.

/// <summary>
/// The one definition of "a future reservation" of a service: status Booked and not yet over (the end after now). Used
/// by the count on the tab Diensten, the audit line when archiving and the check before deleting, so they never differ.
/// A reservation that has started but not ended counts as future (it is still going on).
/// </summary>
public static class FutureReservations
{
    public static Expression<Func<Reservation, bool>> Of(DateTime nowUtc) =>
        r => r.Status == ReservationStatus.Booked && r.EndUtc > nowUtc;

    public static Expression<Func<Reservation, bool>> Of(int serviceId, DateTime nowUtc) =>
        r => r.ServiceId == serviceId && r.Status == ReservationStatus.Booked && r.EndUtc > nowUtc;

    /// <summary>The same rule for one reservation in memory (tests and the rule below).</summary>
    public static bool Is(ReservationStatus status, DateTime endUtc, DateTime nowUtc) => status == ReservationStatus.Booked && endUtc > nowUtc;
}

/// <summary>
/// Why a service cannot be deleted (or null: it can). Campaign (in a running or paused campaign) and Busy
/// (a worker is sending something for one of its appointments right now).
/// </summary>
public enum ServiceDeleteRefusal { Active, FutureReservations, Campaign, Busy }

/// <summary>
/// What disappears with a service: the reservations per kind and the rows that belong to them or to the service. Only
/// numbers, never names or addresses (for the confirmation and the audit line).
/// </summary>
public sealed record ServiceDeleteCounts(int Cancelled, int Attended, int NoShow, int Unregistered, int PastBooked,
    int CalendarRows, int CalendarPending, int Reminders, int Invitations, int Holds, int AccessRules, int PersonalExceptions)
{
    /// <summary>All reservations that disappear (none of them can be a future one: then deleting is refused).</summary>
    public int Reservations => Cancelled + Attended + NoShow + Unregistered + PastBooked;
}

public static class ServiceDeletion
{
    /// <summary>
    /// The rule: never an active service, never with a future reservation (counted with FutureReservations), never in a
    /// running or paused campaign, and never while a worker has claimed a row of one of its appointments (
    /// <see cref="IsBusy"/>). The first reason that applies, in this order.
    /// </summary>
    public static ServiceDeleteRefusal? Check(bool active, int future, bool liveCampaign = false, bool busy = false) =>
        active ? ServiceDeleteRefusal.Active
        : future > 0 ? ServiceDeleteRefusal.FutureReservations
        : liveCampaign ? ServiceDeleteRefusal.Campaign
        : busy ? ServiceDeleteRefusal.Busy
        : null;

    /// <summary>
    /// A row is busy when a worker has claimed it (LockedUntilUtc after now). A row that only waits is
    /// not: it disappears in the same transaction, and a worker can no longer claim it then (the claim is a conditional
    /// update). So a waiting row never keeps a service, also when the calendar link is off or paused.
    /// </summary>
    public static bool IsBusy(DateTime? lockedUntilUtc, DateTime nowUtc) => lockedUntilUtc is { } l && l > nowUtc;

    /// <summary>The message for a refusal, in plain language with the number.</summary>
    public static string Message(ServiceDeleteRefusal r, int future) => r switch
    {
        ServiceDeleteRefusal.Active => ServiceTexts.DeleteActive,
        ServiceDeleteRefusal.Campaign => ServiceTexts.DeleteCampaign,
        ServiceDeleteRefusal.Busy => ServiceTexts.DeleteBusy,
        _ => string.Format(CultureInfo.InvariantCulture, Plural.Pick(future, ServiceTexts.DeleteFutureOne, ServiceTexts.DeleteFuture), future)
    };

    /// <summary>The typed confirmation must be the name as the list shows it (name plus subtitle), after trimming.</summary>
    public static bool Confirmed(string? typed, string name, string? subtitle) =>
        string.Equals((typed ?? "").Trim(), ServiceNaming.Label(name, subtitle), StringComparison.Ordinal);

    /// <summary>The audit line: the name of the service and numbers only.</summary>
}
