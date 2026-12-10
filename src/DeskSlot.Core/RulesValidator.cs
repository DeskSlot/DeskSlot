using System.Globalization;

namespace DeskSlot.Core;

public static class RulesValidator
{
    private static bool Time(string? s, out TimeOnly t) =>
        TimeOnly.TryParseExact(s ?? "", "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out t);

    public static List<string> Validate(SchedulingOptions o)
    {
        var e = new List<string>();
        var okStart = Time(o.OpeningStart, out var start);
        var okEnd = Time(o.OpeningEnd, out var end);
        if (!okStart) e.Add("De openingstijd is geen geldige tijd (uu:mm).");
        if (!okEnd) e.Add("De sluitingstijd is geen geldige tijd (uu:mm).");
        if (okStart && okEnd && start >= end) e.Add("De openingstijd moet vóór de sluitingstijd liggen.");

        foreach (var b in o.Breaks)
        {
            if (!Time(b.From, out var from) || !Time(b.To, out var to)) { e.Add("Een pauze heeft een ongeldige tijd (uu:mm)."); continue; }
            if (from >= to) e.Add($"Pauze {b.From}-{b.To}: het begin moet vóór het einde liggen.");
            else if (okStart && okEnd && (from < start || to > end)) e.Add($"Pauze {b.From}-{b.To} valt buiten de openingstijden.");
        }

        if (o.Capacity < 1 || o.Capacity > 50) e.Add("Het aantal plekken moet tussen 1 en 50 liggen.");
        if (o.MarginMinutes < 0 || o.MarginMinutes > 60) e.Add("De marge moet tussen 0 en 60 minuten liggen.");
        if (o.MinDaysAhead < 0 || o.MinDaysAhead > 14) e.Add("Minimaal dagen vooruit moet tussen 0 en 14 liggen.");
        if (o.LeadTimeMinutes < 0 || o.LeadTimeMinutes > 240) e.Add("De minimale voorbereidingstijd moet tussen 0 en 240 minuten liggen.");
        if (o.MaxWeeksAhead < 1 || o.MaxWeeksAhead > 26) e.Add("Maximaal weken vooruit moet tussen 1 en 26 liggen.");
        // The combination; only when both values are in range, so one wrong value gives one message.
        else if (o.MinDaysAhead is >= 0 and <= 14 && BookingWindow.IsEmpty(o)) e.Add(BookingWindowTexts.Empty(o));
        if (o.HoldMinutes < 1 || o.HoldMinutes > 60) e.Add("De vasthoudtijd moet tussen 1 en 60 minuten liggen.");
        if (!SchedulingOptions.StartSteps.Contains(o.StartStepMinutes)) e.Add("De stap voor begintijden moet 5, 10, 15, 20 of 30 minuten zijn.");
        foreach (var d in o.ClosedDates)
            if (!DateOnly.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                e.Add($"Gesloten dag '{d}' is geen geldige datum.");
        return e;
    }

    public static List<string> ValidateOverride(CapacityOverride o)
    {
        var e = new List<string>();
        if (o.Date.HasValue == o.Weekday.HasValue) e.Add("Vul óf een datum óf een weekdag in.");
        if (o.Weekday is < 1 or > 5) e.Add("De weekdag moet maandag tot en met vrijdag zijn.");
        if (o.Date.HasValue && (o.ValidFrom.HasValue || o.ValidUntil.HasValue)) e.Add("'Geldig van/tot' hoort alleen bij een terugkerende weekdag.");
        if (o.Places < 0 || o.Places > 50) e.Add("Het aantal plekken moet tussen 0 en 50 liggen.");
        if (o.From.HasValue && o.To.HasValue && o.From >= o.To) e.Add("'Van' moet vóór 'tot' liggen.");
        if (o.ValidFrom.HasValue && o.ValidUntil.HasValue && o.ValidFrom > o.ValidUntil) e.Add("'Geldig van' moet vóór 'geldig tot' liggen.");
        return e;
    }
}
