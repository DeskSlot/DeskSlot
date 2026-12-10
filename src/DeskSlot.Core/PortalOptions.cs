using System.Text;

namespace DeskSlot.Core;

/// <summary>Options of the Settings tab. The time zone lives in SchedulingOptions but is edited on the same tab.</summary>
public class PortalOptions
{
    public const string DefaultOrganizationName = "Reserveringssysteem";

    public bool LocalLoginEnabled { get; set; } = true;
    public List<string> AllowedRanges { get; set; } = new() { "0.0.0.0" };   // empty or "0.0.0.0" = no restriction
    public string OrganizationName { get; set; } = DefaultOrganizationName;
    /// <summary>The web address of the app behind {link} in all mails, as https://host/ (AppUrlRules); empty = the sentence with the link is left out. Moved here from the calendar link.</summary>
    public string AppUrl { get; set; } = "";

    public PortalOptions Copy() => new()
    {
        LocalLoginEnabled = LocalLoginEnabled,
        AllowedRanges = AllowedRanges.ToList(),
        OrganizationName = OrganizationName,
        AppUrl = AppUrl
    };
}

public static class PortalOptionsValidator
{
    public const int MaxRanges = 50;
    public const int MaxRangeLength = 50;
    public const int MaxOrganizationName = 60;

    /// <summary>Local login may only be switched off when admins can log in another way (ADFS, not built yet). A parameter, so the rule can be relaxed later.</summary>
    public static string? CheckLocalLoginOff(PortalOptions o, bool otherAdminLoginAvailable) =>
        !o.LocalLoginEnabled && !otherAdminLoginAvailable
            ? "Lokale login kan nu niet uit: er is nog geen andere manier waarop beheerders kunnen inloggen (ADFS volgt in een latere stap). Zo voorkomen we dat niemand meer in het beheer kan."
            : null;

    /// <summary>Validates cleaned options. Returns Dutch messages; empty when valid.</summary>
    public static List<string> Validate(PortalOptions o, string timeZoneId, bool otherAdminLoginAvailable)
    {
        var e = new List<string>();
        var off = CheckLocalLoginOff(o, otherAdminLoginAvailable);
        if (off != null) e.Add(off);

        e.AddRange(ValidateRanges(o.AllowedRanges));

        if (string.IsNullOrWhiteSpace(o.OrganizationName)) e.Add("De organisatienaam is verplicht.");
        else if (o.OrganizationName.Length > MaxOrganizationName) e.Add($"De organisatienaam mag maximaal {MaxOrganizationName} tekens zijn.");

        if (AppUrlRules.Check(o.AppUrl) is { } appUrlError) e.Add(appUrlError);
        if (!TimeZoneHelper.IsValidChoice(timeZoneId)) e.Add("Kies een tijdzone uit de lijst.");
        return e;
    }

    /// <summary>The IP rules of the Settings tab; also used by --set-ip-restriction, so both check the same way.</summary>
    public static List<string> ValidateRanges(IReadOnlyList<string> ranges)
    {
        var e = new List<string>();
        if (ranges.Count > MaxRanges) e.Add($"Er mogen maximaal {MaxRanges} IP-regels zijn.");
        for (var i = 0; i < ranges.Count && i < MaxRanges; i++)
        {
            var problem = IpRange.ValidateEntry(ranges[i]);
            if (problem != null) e.Add($"IP-regel {i + 1} ('{Shorten(ranges[i])}'): {problem}");
        }
        return e;
    }

    public static bool ExcludesAddress(System.Net.IPAddress? ip, IEnumerable<string> ranges) => !IpRange.IsAllowed(ip, ranges);

    private static string Shorten(string s) => s.Length > 40 ? s[..40] + "…" : s;
}

/// <summary>Removes control and invisible characters and collapses white space.</summary>
public static class PlainText
{
    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        var space = false;
        foreach (var c in text.Normalize(NormalizationForm.FormC))
        {
            if (char.IsWhiteSpace(c)) { space = sb.Length > 0; continue; }
            if (char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format) continue;
            if (space) { sb.Append(' '); space = false; }
            sb.Append(c);
        }
        return sb.ToString();
    }
}
