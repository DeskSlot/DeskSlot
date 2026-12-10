namespace DeskSlot.Core;

/// <summary>The three texts at the top of the start page (FO 9.3). Body is cleaned HTML.</summary>
public record StartPageText(string Title, string Subtitle, string Body)
{
    public const int MaxTitle = 120;
    public const int MaxSubtitle = 250;
    public const int MaxBody = 20000;

    /// <summary>Neutral default text; deliberately free of organisation-specific content.</summary>
    public static StartPageText Standard { get; } = new(
        "Waarvoor wil je een afspraak maken?",
        "Kies de dienst die bij jouw apparaat past.",
        "<p>Kies hieronder de dienst waarvoor je een afspraak wilt maken. Twijfel je welke dienst bij jou past? Neem dan contact op met de Servicedesk.</p>");

    public static StartPageText Clean(StartPageText t) =>
        new((t.Title ?? "").Trim(), (t.Subtitle ?? "").Trim(), RichText.Clean(t.Body));

    /// <summary>Returns Dutch messages; empty when valid.</summary>
    public static List<string> Validate(StartPageText t)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(t.Title)) errors.Add("De titel is verplicht.");
        if (t.Title.Length > MaxTitle) errors.Add($"De titel mag maximaal {MaxTitle} tekens zijn.");
        if (t.Subtitle.Length > MaxSubtitle) errors.Add($"De ondertitel mag maximaal {MaxSubtitle} tekens zijn.");
        if (t.Body.Length > MaxBody) errors.Add("De toelichting is te lang.");
        return errors;
    }
}
