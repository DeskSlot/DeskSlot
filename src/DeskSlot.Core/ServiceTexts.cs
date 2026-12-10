namespace DeskSlot.Core;

/// <summary>
/// Texts for managing services (one place per part, whole sentences with placeholders).
/// Moves to a language file later.
/// </summary>
public static class ServiceTexts
{
    /// <summary>
    /// The duration of an appointment: 5 to 240 minutes, so a service can be one session of a morning
    /// or an afternoon. One place: the server check and the field Sloturatie (min.) in admin.js (a test keeps them equal).
    /// </summary>
    public const int MinSlotMinutes = 5;
    public const int MaxSlotMinutes = 240;
    public const string SlotMinutesOutOfRange = "De sloturatie moet tussen {0} en {1} minuten liggen.";
    public const string DuplicateName = "Er bestaat al een dienst met deze naam en ondertitel. Kies een andere naam of ondertitel.";
    /// <summary>The existing service with this name and subtitle is not active.</summary>
    public const string DuplicateNameInactive = "Er bestaat al een niet-actieve dienst met deze naam en ondertitel. Hernoem die dienst of zet hem terug, of kies een andere ondertitel (bijvoorbeeld het jaar) voor een nieuwe ronde.";
    public const string CopySourceNotFound = "De dienst die je wilt kopiëren bestaat niet (meer).";

    /// <summary>Name of a copy: {0} = name of the original.</summary>
    public const string CopyName = "{0} (kopie)";
    /// <summary>Name of a further copy: {0} = name of the original, {1} = number (2, 3, ...).</summary>
    public const string CopyNameNumbered = "{0} (kopie {1})";


    /// <summary>The instructions are edited text: the limit is on the visible text, with a generous limit on the HTML.</summary>
    public const int MaxInstructions = 1000;
    public const int MaxInstructionsHtml = 10000;
    public const string InstructionsTooLong = "De instructies mogen maximaal {0} tekens hebben.";
    public const string InstructionsHtmlTooLong = "De instructies hebben te veel opmaak (maximaal {0} tekens inclusief opmaak). Maak de tekst korter of gebruik minder opmaak.";

    /// <summary>{0} = name, {1} = subtitle; only used when there is a subtitle.</summary>
    public const string NameWithSubtitle = "{0} ({1})";

    // ---- deleting a service ----
    /// <summary>
    /// {0} = name with subtitle, {1} = all reservations, {2} cancelled, {3} attended, {4} no-show, {5} unregistered,
    /// {6} past without a registration, {7} calendar rows, {8} reminders, {9} invitations, {10} holds, {11} access rules,
    /// {12} personal exceptions. Numbers only, never names or addresses of colleagues.
    /// </summary>
    public const string DeleteActive = "Deze dienst is actief. Alleen een dienst die niet actief is, kan worden verwijderd; zet hem eerst op niet actief.";
    /// <summary>{0} = the number of future appointments.</summary>
    public const string DeleteFuture = "Deze dienst heeft nog {0} toekomstige afspraken. Een dienst met toekomstige afspraken kan niet worden verwijderd; annuleer of verzet die afspraken eerst.";
    public const string DeleteFutureOne = "Deze dienst heeft nog 1 toekomstige afspraak. Een dienst met toekomstige afspraken kan niet worden verwijderd; annuleer of verzet die afspraak eerst.";
    /// <summary>A worker has claimed a row of the calendar, a reminder, an invitation or a cancellation mail.</summary>
    public const string DeleteBusy = "Er wordt nog iets verstuurd voor deze dienst; probeer het over een paar minuten opnieuw.";
    /// <summary>The service is in a running or paused campaign (a concept may: its link to the service goes).</summary>
    public const string DeleteCampaign = "Deze dienst zit in een lopende of gepauzeerde campagne; beëindig die campagne eerst.";
    public const string DeleteNotFound = "Deze dienst bestaat niet (meer); misschien is hij net verwijderd.";
    public const string DeleteNameMismatch = "De getypte naam klopt niet met de naam van de dienst. Er is niets verwijderd.";
    /// <summary>{0} = name with subtitle.</summary>
    public const string Deleted = "De dienst {0} is verwijderd.";
}

/// <summary>Rules for service names: when two services count as the same, and the name of a copy.</summary>
public static class ServiceNaming
{
    public const int MaxNameLength = 80;

    /// <summary>Trimmed, with runs of white space as one space; compare case-insensitively.</summary>
    public static string Normalize(string? text) =>
        string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// The one way to show a service with its subtitle: "name (subtitle)", or only the name when the subtitle is empty or
    /// only white space. The same rule as svcLabel in app.js.
    /// </summary>
    public static string Label(string? name, string? subtitle) =>
        string.IsNullOrWhiteSpace(subtitle) ? (name ?? "").Trim() : string.Format(ServiceTexts.NameWithSubtitle, (name ?? "").Trim(), subtitle.Trim());

    /// <summary>True if name and subtitle are the same, ignoring case and extra spaces.</summary>
    public static bool SameIdentity(string name1, string subtitle1, string name2, string subtitle2) =>
        string.Equals(Normalize(name1), Normalize(name2), StringComparison.OrdinalIgnoreCase)
        && string.Equals(Normalize(subtitle1), Normalize(subtitle2), StringComparison.OrdinalIgnoreCase);

    /// <summary>"name (kopie)", then "name (kopie 2)", ... until isTaken is false; never longer than MaxNameLength.</summary>
    public static string CopyName(string name, Func<string, bool> isTaken)
    {
        var baseName = Normalize(name);
        for (var n = 1; ; n++)
        {
            var candidate = Fit(baseName, n);
            if (!isTaken(candidate)) return candidate;
        }
    }

    private static string Fit(string baseName, int n)
    {
        string Make(string b) => n == 1 ? string.Format(ServiceTexts.CopyName, b) : string.Format(ServiceTexts.CopyNameNumbered, b, n);
        var room = MaxNameLength - Make("").Length;
        return Make(baseName.Length <= room ? baseName : baseName[..room].TrimEnd());
    }
}
