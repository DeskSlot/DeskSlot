using System.Globalization;

namespace DeskSlot.Core;

/// <summary>
/// Attendance on the tab Afspraken: the desk records per appointment whether the person
/// came. Only the rules here; the change itself is in BookingService (under its gate) and the server always checks the
/// current status and the transition, never the client.
///
/// Allowed transitions (also in TO 10.2):
///   Booked        → Attended, NoShow       (from the start of the appointment)
///   Unregistered  → Attended, NoShow       (correction afterwards)
///   Attended      → NoShow, cleared
///   NoShow        → Attended, cleared
///   Cancelled     → nothing
/// "Cleared" (the button Terugzetten) gives Booked, or Unregistered when the same user already has another Booked
/// appointment for the same service (the unique index allows one Booked row; that is also the status the appointment
/// would have had after a new booking). An appointment made anonymous does not change any more.
/// </summary>
public static class AttendanceRules
{
    /// <summary>The targets a request may ask for; Booked means: clear the registration.</summary>
    public static readonly IReadOnlyList<ReservationStatus> Targets = [ReservationStatus.Attended, ReservationStatus.NoShow, ReservationStatus.Booked];

    /// <summary>At most this many appointments in one "Alles verschenen" (the maximum of one day overview).</summary>
    public const int MaxBulk = DayReportRules.MaxAppointments;

    /// <summary>
    /// Null when the change is allowed (also when nothing changes: the target is the current status); otherwise an
    /// error code: BadStatus, Cancelled, Anonymous, NotStarted or NotAllowed.
    /// </summary>
    public static string? Check(ReservationStatus current, ReservationStatus target, bool anonymous, DateTime startUtc, DateTime nowUtc)
    {
        if (!Targets.Contains(target)) return "BadStatus";
        if (current == ReservationStatus.Cancelled) return "Cancelled";
        if (anonymous) return "Anonymous";
        if (startUtc > nowUtc) return "NotStarted";
        if (current == target) return null;
        return Actions(current, true).Contains(target) ? null : "NotAllowed";
    }

    /// <summary>The buttons of a row: what this status may become (empty before the start of the appointment).</summary>
    public static IReadOnlyList<ReservationStatus> Actions(ReservationStatus current, bool started) => !started ? [] : current switch
    {
        ReservationStatus.Booked or ReservationStatus.Unregistered => [ReservationStatus.Attended, ReservationStatus.NoShow],
        ReservationStatus.Attended => [ReservationStatus.NoShow, ReservationStatus.Booked],
        ReservationStatus.NoShow => [ReservationStatus.Attended, ReservationStatus.Booked],
        _ => []
    };

    /// <summary>The status after "Terugzetten": Booked, or Unregistered when the user has another Booked appointment for the service.</summary>
    public static ReservationStatus Cleared(bool otherBooked) => otherBooked ? ReservationStatus.Unregistered : ReservationStatus.Booked;

    /// <summary>"Alles verschenen" takes only Booked appointments that have started.</summary>
    public static bool TakesPartInAll(ReservationStatus current, bool anonymous, DateTime startUtc, DateTime nowUtc) =>
        current == ReservationStatus.Booked && !anonymous && startUtc <= nowUtc;

    /// <summary>The desk may change what the day overview shows: not older than its limit of one year (DayReportRules).</summary>
    public static bool Visible(DateOnly localDate, DateOnly today) => DayReportRules.WithinRetention(localDate, today);

    /// <summary>Earlier days without registration (FO 8.1): Booked or Unregistered, not anonymous.</summary>
    public static bool Unrecorded(ReservationStatus s) => s is ReservationStatus.Booked or ReservationStatus.Unregistered;
}

/// <summary>Texts of the attendance; the screen has its own list (DAY_TXT in admin.js).</summary>
public static class AttendanceTexts
{
    public static readonly CultureInfo Culture = ReportTexts.Culture;

    public static string Message(string error) => error switch
    {
        "BadStatus" => BadStatus,
        "Cancelled" => Cancelled,
        "Anonymous" => Anonymous,
        "NotStarted" => NotStarted,
        "NotAllowed" => NotAllowed,
        "TooMany" => string.Format(Culture, TooMany, AttendanceRules.MaxBulk),
        _ => NotFound
    };

    public const string NotFound = "Deze afspraak bestaat niet of staat niet (meer) in het dagoverzicht.";
    public const string BadStatus = "Deze status kan hier niet worden gekozen.";
    public const string Cancelled = "Deze afspraak is geannuleerd; de aanwezigheid kan niet worden vastgelegd.";
    public const string Anonymous = "Deze afspraak is geanonimiseerd (bewaartermijn); de status blijft zoals hij is.";
    public const string NotStarted = "Deze afspraak is nog niet begonnen. Je kunt de aanwezigheid vastleggen vanaf het begin van de afspraak.";
    public const string NotAllowed = "Deze wijziging van de status kan niet.";
    /// <summary>{0} = the maximum.</summary>
    public const string TooMany = "Je kunt hooguit {0} afspraken tegelijk op Verschenen zetten.";

    // ---- audit: only the id of the appointment, the old and the new status, and who (never names or addresses) ----
}
