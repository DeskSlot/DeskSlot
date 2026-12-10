using System.Globalization;

namespace DeskSlot.Core;

/// <summary>
/// The audit line of the tab "Regels en capaciteit": only the changed fields, as
/// "field: old → new" separated by "; ", like the tabs Instellingen and Agenda en e-mail. The overrides only as a
/// count (their content, with the reason, is in the list itself). Nothing changed: no line.
/// </summary>
public static class SchedulingAudit
{
    /// <summary>The changed fields as codes and values; the text is in AuditTexts (cut there at 4000 characters).</summary>
    public static AuditChanges Describe(SchedulingOptions a, SchedulingOptions b, IReadOnlyList<CapacityOverride> before, IReadOnlyList<CapacityOverride> after)
    {
        var c = new AuditChanges()
            .Set(AuditSettingsFields.Capacity, a.Capacity, b.Capacity)
            .Set(AuditSettingsFields.Margin, a.MarginMinutes, b.MarginMinutes)
            .Set(AuditSettingsFields.Opening, a.OpeningStart, b.OpeningStart)
            .Set(AuditSettingsFields.Closing, a.OpeningEnd, b.OpeningEnd)
            .Set(AuditSettingsFields.MinDays, a.MinDaysAhead, b.MinDaysAhead)
            .Set(AuditSettingsFields.LeadTime, a.LeadTimeMinutes, b.LeadTimeMinutes)
            .Set(AuditSettingsFields.StartStep, a.StartStepMinutes, b.StartStepMinutes)
            .Set(AuditSettingsFields.MaxWeeks, a.MaxWeeksAhead, b.MaxWeeksAhead)
            .Set(AuditSettingsFields.Hold, a.HoldMinutes, b.HoldMinutes);
        var breaksA = a.Breaks.Select(x => x.From + "-" + x.To).ToList();
        var breaksB = b.Breaks.Select(x => x.From + "-" + x.To).ToList();
        if (!breaksA.SequenceEqual(breaksB)) c.Change(AuditSettingsFields.Breaks, breaksA, breaksB);
        var closedA = a.ClosedDates.Order(StringComparer.Ordinal).ToList();
        var closedB = b.ClosedDates.Order(StringComparer.Ordinal).ToList();
        if (!closedA.SequenceEqual(closedB)) c.Change(AuditSettingsFields.Closed, closedA, closedB);
        if (before.Count != after.Count) c.Change(AuditSettingsFields.Overrides, before.Count, after.Count);
        else if (!before.Select(Key).SequenceEqual(after.Select(Key))) c.Note(AuditSettingsFields.OverridesChanged, after.Count);
        return c;
    }

    // What makes an override the same (without its id); the reason is compared too, but never written.
    private static string Key(CapacityOverride o) => string.Join("|", o.Date, o.Weekday, o.ValidFrom, o.ValidUntil, o.From, o.To, o.Places, o.Reason);
}
