namespace DeskSlot.Core;

public record TimeZoneChoice(string Id, string Label);

public static class TimeZoneHelper
{
    /// <summary>Accepts Windows ("W. Europe Standard Time") and IANA ("Europe/Amsterdam") ids.</summary>
    public static TimeZoneInfo Find(string? id)
    {
        foreach (var candidate in new[] { id, "Europe/Amsterdam", "W. Europe Standard Time" })
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            try { return TimeZoneInfo.FindSystemTimeZoneById(candidate); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        throw new InvalidOperationException("Tijdzone Europe/Amsterdam niet gevonden op dit systeem.");
    }

    private static readonly Lazy<IReadOnlyList<TimeZoneChoice>> ChoiceList = new(() =>
        TimeZoneInfo.GetSystemTimeZones().Select(z => new TimeZoneChoice(z.Id, z.DisplayName)).ToList());

    public static IReadOnlyList<TimeZoneChoice> Choices() => ChoiceList.Value;

    /// <summary>The id as it appears in Choices(), also for the other spelling (IANA or Windows); null if unknown.</summary>
    public static string? Canonical(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        if (Choices().Any(c => c.Id == id)) return id;
        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var win) && Choices().Any(c => c.Id == win)) return win;
        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var iana) && Choices().Any(c => c.Id == iana)) return iana;
        return null;
    }

    public static bool IsValidChoice(string? id) => Canonical(id) != null;

    public static bool SameZone(string? a, string? b) => Canonical(a) is { } ca && ca == Canonical(b);

    /// <summary>Neutral initial value for a new installation.</summary>
    public static string ServerZoneId() => TimeZoneInfo.Local.Id;
}
