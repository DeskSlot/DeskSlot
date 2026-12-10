using System.Globalization;
using DeskSlot.Core;

namespace DeskSlot.Web;

public record CapacityOverrideDto(int? Id, string? Date, int? Weekday, string? ValidFrom, string? ValidUntil,
    string? From, string? To, int Places, string? Reason);

// ConfirmShortWindow: the admin confirmed a booking window of 1 to 6 days.
public record RulesDto(SchedulingOptions? Options, List<CapacityOverrideDto>? Overrides, bool ConfirmShortWindow = false);

/// <summary>Converts the rules screen data to domain objects and validates them.</summary>
public static class RulesMapper
{
    public static (SchedulingOptions Options, List<CapacityOverride> Overrides, List<string> Errors) Parse(RulesDto dto)
    {
        var errors = new List<string>();
        var options = dto.Options ?? new SchedulingOptions();
        errors.AddRange(RulesValidator.Validate(options));

        var list = new List<CapacityOverride>();
        var number = 0;
        foreach (var d in dto.Overrides ?? new List<CapacityOverrideDto>())
        {
            number++;
            var o = new CapacityOverride
            {
                Date = ParseDate(d.Date, "datum", number, errors),
                Weekday = d.Weekday,
                ValidFrom = ParseDate(d.ValidFrom, "geldig van", number, errors),
                ValidUntil = ParseDate(d.ValidUntil, "geldig tot", number, errors),
                From = ParseTime(d.From, "van", number, errors),
                To = ParseTime(d.To, "tot", number, errors),
                Places = d.Places,
                Reason = (d.Reason ?? "").Trim()
            };
            errors.AddRange(RulesValidator.ValidateOverride(o).Select(m => $"Afwijking {number}: {m}"));
            list.Add(o);
        }
        return (options, list, errors);
    }

    private static DateOnly? ParseDate(string? s, string label, int number, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        errors.Add($"Afwijking {number}: {label} is geen geldige datum.");
        return null;
    }

    private static TimeOnly? ParseTime(string? s, string label, int number, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (TimeOnly.TryParseExact(s, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return t;
        errors.Add($"Afwijking {number}: '{label}' is geen geldige tijd (uu:mm).");
        return null;
    }

    public static object ToDto(CapacityOverride o) => new
    {
        id = o.Id,
        date = o.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        weekday = o.Weekday,
        validFrom = o.ValidFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        validUntil = o.ValidUntil?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        from = o.From?.ToString("HH:mm", CultureInfo.InvariantCulture),
        to = o.To?.ToString("HH:mm", CultureInfo.InvariantCulture),
        places = o.Places,
        reason = o.Reason
    };
}
