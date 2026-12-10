namespace DeskSlot.Core;

// Personal exceptions to the access rules: per service, for one person, "always allow"
// or "always refuse". Layer 1 of the evaluation: an active exception comes before all rules (step 0 in AccessEvaluator).
// On screen and in the documentation they are called "persoonlijke uitzonderingen".

public enum PersonalAccessKind { Allow = 0, Deny = 1 }

/// <summary>
/// One personal exception, stored in PersonalAccess. Either linked to a known user (UserId, the internal user id), or
/// open: only an e-mail address, linked at a later sign-in when the provider gives that address. PersonKey makes one
/// exception per person per service unique without a provider-specific filter: "user:&lt;id&gt;" or "email:&lt;address in lower case&gt;".
/// </summary>
public class PersonalAccess
{
    public int Id { get; set; }
    public int ServiceId { get; set; }
    public string? UserId { get; set; }
    /// <summary>The address the admin typed (trimmed). Kept after linking, as a record of how it was made.</summary>
    public string? Email { get; set; }
    public string PersonKey { get; set; } = "";
    public PersonalAccessKind Kind { get; set; }
    /// <summary>Why (required, at most PersonalAccessLimits.MaxRemark characters). Never in the audit log.</summary>
    public string Remark { get; set; } = "";
    /// <summary>Valid up to and including this day (in the time zone of the settings); null = no end.</summary>
    public DateOnly? EndDate { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    /// <summary>The audit line "verlopen" has been written (once, by PersonalAccessStore.LogExpiredAsync).</summary>
    public bool ExpiryLogged { get; set; }
}

public static class PersonalAccessRules
{
    public static string UserKey(string userId) => "user:" + userId;
    public static string EmailKey(string email) => "email:" + email.Trim().ToLowerInvariant();

    /// <summary>Still valid on this day: no end date, or the end date is today or later (up to and including that day).</summary>
    public static bool IsActive(PersonalAccess p, DateOnly today) => p.EndDate is not DateOnly end || end >= today;

    /// <summary>The active exception of this user for this service, if any (one per person per service).</summary>
    public static PersonalAccess? ActiveFor(IEnumerable<PersonalAccess> list, int serviceId, string? userKey, DateOnly today) =>
        string.IsNullOrEmpty(userKey) ? null
            : list.FirstOrDefault(p => p.ServiceId == serviceId && p.UserId == userKey && IsActive(p, today));

    /// <summary>Kind as text in the API (English, like all names in the code).</summary>
    public static string Key(PersonalAccessKind kind) => kind == PersonalAccessKind.Allow ? "allow" : "deny";

    public static bool TryParse(string? key, out PersonalAccessKind kind)
    {
        kind = key == "deny" ? PersonalAccessKind.Deny : PersonalAccessKind.Allow;
        return key is "allow" or "deny";
    }

    /// <summary>The remark: trimmed, required, at most MaxRemark characters, no control characters. Null when fine.</summary>
    public static string? RemarkError(string? remark)
    {
        var r = (remark ?? "").Trim();
        if (r.Length == 0) return PersonalAccessTexts.RemarkRequired;
        return r.Length > PersonalAccessLimits.MaxRemark || r.Any(char.IsControl) ? PersonalAccessTexts.RemarkTooLong(PersonalAccessLimits.MaxRemark) : null;
    }
}

/// <summary>Limits on the personal exceptions.</summary>
public static class PersonalAccessLimits
{
    public const int MaxPerService = 200;
    public const int MaxRemark = 200;
    /// <summary>The search for a known user starts at this many characters.</summary>
    public const int MinSearch = 2;
    public const int MaxSuggestions = 10;
    /// <summary>The impact message lists at most this many appointments, then "en N meer".</summary>
    public const int MaxImpactListed = 20;
}

/// <summary>Texts of the personal exceptions (one place, whole sentences with placeholders).</summary>
public static class PersonalAccessTexts
{
    public static string KindName(PersonalAccessKind kind) => kind == PersonalAccessKind.Allow ? "altijd toelaten" : "altijd weigeren";

    // Validation.
    public const string RemarkRequired = "Vul een opmerking in: waarom deze uitzondering?";
    public static string RemarkTooLong(int max) => $"De opmerking mag hooguit {max} tekens hebben en geen stuurtekens.";
    public const string UnknownKind = "Kies \"altijd toelaten\" of \"altijd weigeren\".";
    public const string NoPerson = "Kies een bekende gebruiker of vul een e-mailadres in.";
    public const string BadEmail = "Dit is geen geldig e-mailadres.";
    public const string UserNotFound = "Deze gebruiker bestaat niet.";
    public const string BadEndDate = "De einddatum is geen geldige datum.";
    public const string EndDateInPast = "De einddatum ligt in het verleden. Laat hem leeg of kies vandaag of later.";
    public const string Duplicate = "Er is al een uitzondering voor deze persoon bij deze dienst. Wijzig die in plaats van een tweede te maken.";
    public static string TooMany(int max) => $"Een dienst kan hooguit {max} persoonlijke uitzonderingen hebben.";
    public const string NotFound = "Deze uitzondering bestaat niet (meer).";
    public const string ServiceNotFound = "Deze dienst bestaat niet.";

    // Test this user. {0} = the remark.
    public const string TestAllowed = "Toegang: ja. Bepaald door een persoonlijke uitzondering: altijd toelaten ({0}). De regels tellen dan niet mee.";
    public const string TestDenied = "Toegang: nee. Bepaald door een persoonlijke uitzondering: altijd weigeren ({0}). De regels tellen dan niet mee.";

    // Audit: service, kind and the person only as an identification already in the system (user name, otherwise
    // e-mail address); never the remark.
    public const string WorkerError = "Het vastleggen van verlopen persoonlijke uitzonderingen is mislukt; de volgende poging is over een uur.";
}
