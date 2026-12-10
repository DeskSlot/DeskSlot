namespace DeskSlot.Core;

/// <summary>Limits of an edited text: on the visible text, as on the start page, and generously on the stored HTML.</summary>
public static class RichTextLimits
{
    public static IEnumerable<string> Check(string? html, int maxVisible, int maxHtml, string tooLong, string htmlTooLong)
    {
        if (RichText.VisibleLength(html) > maxVisible) yield return string.Format(System.Globalization.CultureInfo.InvariantCulture, tooLong, maxVisible);
        else if ((html ?? "").Length > maxHtml) yield return string.Format(System.Globalization.CultureInfo.InvariantCulture, htmlTooLong, maxHtml);
    }
}

public static class ServiceValidator
{
    public static List<string> Validate(Service s)
    {
        var e = new List<string>();
        if (string.IsNullOrWhiteSpace(s.Name)) e.Add("Vul een naam in.");
        else if (s.Name.Length > 80) e.Add("De naam mag maximaal 80 tekens hebben.");
        if (s.Subtitle.Length > 120) e.Add("De ondertitel mag maximaal 120 tekens hebben.");
        if (s.Description.Length > 1000) e.Add("De omschrijving mag maximaal 1000 tekens hebben.");
        e.AddRange(RichTextLimits.Check(s.Instructions, ServiceTexts.MaxInstructions, ServiceTexts.MaxInstructionsHtml, ServiceTexts.InstructionsTooLong, ServiceTexts.InstructionsHtmlTooLong));
        e.AddRange(RichTextLimits.Check(s.AppointmentText, AppointmentTexts.MaxVisible, AppointmentTexts.MaxHtml, AppointmentTexts.TextTooLong, AppointmentTexts.TextHtmlTooLong));
        if (!IconLibrary.IsValid(s.Icon)) e.Add("Kies een icoon uit de bibliotheek.");
        if (s.SlotMinutes < ServiceTexts.MinSlotMinutes || s.SlotMinutes > ServiceTexts.MaxSlotMinutes)
            e.Add(string.Format(System.Globalization.CultureInfo.CurrentCulture, ServiceTexts.SlotMinutesOutOfRange, ServiceTexts.MinSlotMinutes, ServiceTexts.MaxSlotMinutes));
        if (s.ChangeDeadlineHours < 0 || s.ChangeDeadlineHours > 336) e.Add("Wijzigen/annuleren moet tussen 0 en 336 uur (14 dagen) voor aanvang liggen.");
        if (s.ReminderDays < 0 || s.ReminderDays > 14) e.Add("De herinnering moet tussen 0 en 14 dagen vooraf liggen.");
        if (s.VisibleFrom.HasValue && s.VisibleUntil.HasValue && s.VisibleFrom > s.VisibleUntil)
            e.Add("'Zichtbaar van' moet vóór 'zichtbaar tot' liggen.");
        return e;
    }
}
