using System.Globalization;
using System.Text;

namespace DeskSlot.Core;

/// <summary>
/// The announcement banner on the user pages: one plain-text message from the admin,
/// with a level and an optional period. Stored as JSON under the Settings key "announcement".
/// </summary>
public sealed class AnnouncementOptions
{
    public bool Enabled { get; set; }
    /// <summary>One of <see cref="AnnouncementRules.Levels"/>.</summary>
    public string Level { get; set; } = AnnouncementRules.Info;
    /// <summary>Plain text; never HTML. Line breaks are "\n".</summary>
    public string Text { get; set; } = "";
    /// <summary>Shown from this day (local day of the app), or always when empty.</summary>
    public DateOnly? From { get; set; }
    /// <summary>Shown up to and including this day (local day of the app), or always when empty.</summary>
    public DateOnly? Until { get; set; }

    public AnnouncementOptions Copy() => new() { Enabled = Enabled, Level = Level, Text = Text, From = From, Until = Until };
}

/// <summary>The rules of the announcement, without database or web: clean, validate and "is it shown today".</summary>
public static class AnnouncementRules
{
    public const string Info = "Info", Warning = "Warning", Outage = "Outage";
    public static readonly IReadOnlyList<string> Levels = new[] { Info, Warning, Outage };
    /// <summary>At most this many characters, after cleaning (a line break counts as one).</summary>
    public const int MaxLength = 300;

    /// <summary>
    /// Trims the text, makes every line break "\n" and removes other control characters (the text is plain text and is
    /// shown with textContent; a line break is at most a line break). An unknown level stays, so Validate can refuse it.
    /// </summary>
    public static AnnouncementOptions Clean(AnnouncementOptions input)
    {
        var c = input.Copy();
        var text = (c.Text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
            if (ch == '\n' || !char.IsControl(ch)) sb.Append(ch);
        c.Text = sb.ToString().Trim();
        c.Level = (c.Level ?? "").Trim();
        return c;
    }

    /// <summary>Errors as whole Dutch sentences; empty when the announcement may be saved.</summary>
    public static List<string> Validate(AnnouncementOptions o)
    {
        var errors = new List<string>();
        if (!Levels.Contains(o.Level)) errors.Add(AnnouncementTexts.UnknownLevel);
        if (o.Enabled && o.Text.Length == 0) errors.Add(AnnouncementTexts.TextRequired);
        if (o.Text.Length > MaxLength) errors.Add(string.Format(CultureInfo.InvariantCulture, AnnouncementTexts.TooLong, MaxLength));
        if (o.From is { } from && o.Until is { } until && until < from) errors.Add(AnnouncementTexts.UntilBeforeFrom);
        return errors;
    }

    /// <summary>Shown today: switched on, with text, and today within the period (both days included).</summary>
    public static bool IsActive(AnnouncementOptions o, DateOnly today) =>
        o.Enabled && o.Text.Length > 0 && Levels.Contains(o.Level)
        && (o.From is not { } from || today >= from)
        && (o.Until is not { } until || today <= until);

    /// <summary>Today in the time zone of the app (the server, not the browser).</summary>
    public static DateOnly Today(DateTimeOffset now, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);

    /// <summary>The changed fields as "field: old → new", separated by "; " (like the other tabs); empty when nothing changed.</summary>
    /// <summary>The changed fields for the audit line: codes and values; the text is in AuditTexts.</summary>
    public static AuditChanges Changes(AnnouncementOptions old, AnnouncementOptions @new) => new AuditChanges()
        .Set(AuditMaintenanceFields.AnnouncementEnabled, old.Enabled, @new.Enabled)
        .Set(AuditMaintenanceFields.AnnouncementLevel, old.Level, @new.Level)
        .Set(AuditMaintenanceFields.AnnouncementText, old.Text, @new.Text)
        .Set(AuditMaintenanceFields.AnnouncementFrom, old.From, @new.From)
        .Set(AuditMaintenanceFields.AnnouncementUntil, old.Until, @new.Until);

    public static string LevelName(string level) => level switch
    {
        Info => AnnouncementTexts.LevelInfo,
        Warning => AnnouncementTexts.LevelWarning,
        Outage => AnnouncementTexts.LevelOutage,
        _ => level
    };

}

/// <summary>Texts of the announcement on the server (one place).</summary>
public static class AnnouncementTexts
{
    public const string UnknownLevel = "Kies een niveau: Info, Waarschuwing of Storing.";
    public const string TextRequired = "Vul een tekst in, of zet de mededeling uit.";
    public const string TooLong = "De tekst mag hooguit {0} tekens hebben.";
    public const string UntilBeforeFrom = "\"Tonen tot en met\" ligt vóór \"Tonen vanaf\". Kies een einddatum op of na de begindatum.";
    public const string InvalidDate = "Vul een geldige datum in (jjjj-mm-dd), of laat het veld leeg.";
    public const string NoChanges = "geen wijzigingen";
    public const string LevelInfo = "Info", LevelWarning = "Waarschuwing", LevelOutage = "Storing";
}
