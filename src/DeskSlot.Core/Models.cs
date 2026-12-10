namespace DeskSlot.Core;

/// <summary>Unregistered: an appointment that has ended while still Booked, so nobody recorded whether the
/// person came. Set when the same user books the same service again; the desk can correct it later.</summary>
public enum ReservationStatus { Booked = 0, Attended = 1, NoShow = 2, Cancelled = 3, Unregistered = 4 }

/// <summary>
/// Who cancelled an appointment: the user, the desk, or the user by moving it (the old row
/// of a change becomes Cancelled). None for every status other than Cancelled. Not a personal detail: it stays at the
/// anonymisation, so the counts per kind stay right after the retention period.
/// </summary>
public enum CancelledBy { None = 0, User = 1, Desk = 2, Moved = 3 }

public class Service
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string Icon { get; set; } = "laptop";   // key from IconLibrary
    public string Description { get; set; } = "";
    /// <summary>What to bring, as cleaned HTML (before that plain text, converted by the migration InstructionsAsHtml).</summary>
    public string Instructions { get; set; } = "";
    /// <summary>The own text of the appointment (cleaned HTML); empty = the default text of the tab Agenda en e-mail.</summary>
    public string AppointmentText { get; set; } = "";
    public int SlotMinutes { get; set; } = 25;   // length of the appointment; the margin comes on top
    public DateOnly? VisibleFrom { get; set; }
    public DateOnly? VisibleUntil { get; set; }
    public int ChangeDeadlineHours { get; set; } = 24;
    public int ReminderDays { get; set; } = 1;   // days before the appointment; 0 = no reminder
    public bool Active { get; set; } = true;
    public int SortOrder { get; set; }
    /// <summary>
    /// "Ook tonen als een gecombineerde dienst past": a service with one Soort (asset type) stays on the
    /// start page when a combined service with that Soort fits too. Default off: the most specific service wins.
    /// </summary>
    public bool ShowWhenCombined { get; set; }
    /// <summary>Without access: false = hide the tile (default), true = show it disabled with an explanation.</summary>
    public bool ShowWithoutAccess { get; set; }
}

public class Reservation
{
    public Guid Id { get; set; }
    public string Sam { get; set; } = "";   // sAMAccountName (four-letter code)
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Organization { get; set; } = "";
    public int ServiceId { get; set; }
    public Service? Service { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public ReservationStatus Status { get; set; } = ReservationStatus.Booked;
    /// <summary>Who cancelled; set together with the status Cancelled, in the same transaction.</summary>
    public CancelledBy CancelledBy { get; set; } = CancelledBy.None;
    public string TokenHash { get; set; } = "";   // for the change link (later step)
    /// <summary>
    /// The assets that made the tile fit at booking: Soort and asset id as a
    /// small JSON list (<see cref="BookedAssets"/>); null without assets. Taken over when moving, cleared at the anonymisation.
    /// </summary>
    public string? Assets { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime ModifiedUtc { get; set; }
}

/// <summary>Reserves a slot for a short time while the user looks at the summary screen.</summary>
public class Hold
{
    public Guid Id { get; set; }
    public string Sam { get; set; } = "";
    public int ServiceId { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public DateTime ExpiresUtc { get; set; }
    public Guid? ReplaceReservationId { get; set; }   // set when rescheduling
}

public record TimeSlot(DateTime StartUtc, DateTime EndUtc);

public readonly record struct Interval(DateTime StartUtc, DateTime EndUtc);

public static class Roles
{
    public const string Admin = "Admin";
    public const string Desk = "Desk";
    /// <summary>An ordinary user (colleague) of the booking screens; no admin or desk rights.</summary>
    public const string User = "User";
}

/// <summary>A different number of places: for one date or a recurring weekday, for the whole day or part of it.</summary>
public class CapacityOverride
{
    public int Id { get; set; }
    public DateOnly? Date { get; set; }   // either one date ...
    public int? Weekday { get; set; }   // ... or a recurring weekday: 1 = Monday ... 5 = Friday
    public DateOnly? ValidFrom { get; set; }   // recurring only, optional
    public DateOnly? ValidUntil { get; set; }
    public TimeOnly? From { get; set; }   // null = whole day
    public TimeOnly? To { get; set; }   // exclusive
    public int Places { get; set; }   // 0 = table closed
    public string Reason { get; set; } = "";
}

public class Setting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

public class LocalUser
{
    public int Id { get; set; }
    public string Username { get; set; } = "";   // always lower case
    public string DisplayName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Role { get; set; } = Roles.Admin;
    public string PasswordHash { get; set; } = "";
    public bool Active { get; set; } = true;
    public bool MustChangePassword { get; set; }
    public int FailedCount { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
    public DateTime? LastLoginUtc { get; set; }
    public string? TotpSecret { get; set; }   // optional two-factor authentication (later)
    /// <summary>
    /// Random value, renewed when the password, the role or the status of the account changes; a session carries it,
    /// and a session with another value ends at its next request. Empty in rows from before that rule.
    /// </summary>
    public string SecurityStamp { get; set; } = "";
}

public class AuditEntry
{
    public int Id { get; set; }
    public DateTime WhenUtc { get; set; }
    public string Who { get; set; } = "";
    public string Action { get; set; } = "";
    public string Details { get; set; } = "";
}
