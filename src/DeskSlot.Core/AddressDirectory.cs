using System.Globalization;

namespace DeskSlot.Core;

// The current e-mail address of a colleague. Neutral like Calendar.cs: no EWS
// or Graph types, so another directory (Graph) can be added later behind the same interface.

/// <summary>
/// The last known address of a colleague, by user key (the same key as Reservation.Sam: neutral text, no assumption on
/// length or characters). Filled when booking (from the login) and after a successful lookup. No other personal data.
/// </summary>
public class Person
{
    public string Sam { get; set; } = "";
    public string Email { get; set; } = "";
    /// <summary>When the directory last answered for this address (found or not found); null if never.</summary>
    public DateTime? CheckedUtc { get; set; }
}

public enum AddressLookupOutcome
{
    Found,               // exactly one result: Address is its primary SMTP address
    NotFound,            // the directory does not know it (for example a colleague of another organisation)
    Ambiguous,           // more than one result: never guess
    Transient,           // try again later (time-out, server busy)
    Permanent,           // a lasting or unknown error (for example no right to search the address list)
    ConnectionProblem    // the whole link fails: pause everything
}

public sealed record AddressLookupResult(AddressLookupOutcome Outcome, string? Address = null, string? ErrorCode = null, string? ErrorText = null);

/// <summary>Looks up one e-mail address in the address list of the organisation. Never throws for expected failures.</summary>
public interface IAddressDirectory
{
    /// <summary>Only for a valid address (AddressRules.IsLookupAddress); anything else is refused without a call.</summary>
    Task<AddressLookupResult> LookupAsync(string email, CancellationToken ct);
}

/// <summary>Which input may be looked up: only a plain e-mail address of reasonable length, never a free name.</summary>
public static class AddressRules
{
    public const int MaxLength = 254;
    private const int MaxLocalLength = 64;
    private const int MaxLabelLength = 63;
    // RFC 5322 atext, ASCII only: no spaces, quotes, angle brackets, commas, semicolons, colons or backslashes.
    private const string LocalSpecials = "!#$%&'*+/=?^_`{|}~-";

    public static bool IsLookupAddress(string? address)
    {
        if (string.IsNullOrEmpty(address) || address.Length > MaxLength) return false;
        var at = address.IndexOf('@');
        if (at <= 0 || at != address.LastIndexOf('@') || at > MaxLocalLength) return false;
        var local = address[..at];
        var domain = address[(at + 1)..];
        if (local[0] == '.' || local[^1] == '.' || local.Contains("..", StringComparison.Ordinal)) return false;
        if (!local.All(c => IsAsciiLetterOrDigit(c) || c == '.' || LocalSpecials.Contains(c))) return false;
        var labels = domain.Split('.');
        if (labels.Length < 2) return false;
        return labels.All(l => l.Length is > 0 and <= MaxLabelLength && l[0] != '-' && l[^1] != '-'
            && l.All(c => IsAsciiLetterOrDigit(c) || c == '-'));
    }

    public static bool SameAddress(string? a, string? b) =>
        string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool IsAsciiLetterOrDigit(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9';
}

/// <summary>Texts about looking up addresses, in one place.</summary>
public static class AddressTexts
{
    public const string WarningAmbiguous = "Het adres is in Exchange niet eenduidig gevonden; het laatst bekende adres is gebruikt.";
    public const string WarningLookupFailed = "Het adres kon niet in Exchange worden opgezocht: {0}";
    public const string InvalidAddress = "Geen geldig e-mailadres; niet opgezocht.";
    public const string NoMailbox = "het serviceaccount heeft geen eigen postbus en Exchange staat opzoeken in de adreslijst dan niet toe (ErrorNameResolutionNoMailbox).";
    public const string AccessDenied = "het serviceaccount mag de adreslijst niet doorzoeken (ErrorAccessDenied).";
    public const string NotSmtp = "Exchange gaf geen SMTP-adres terug.";
    public const string Other = "Exchange antwoordde {0}. De details staan in het log van de app.";

    public static string LookupFailed(string? reason) =>
        string.Format(CultureInfo.InvariantCulture, WarningLookupFailed, string.IsNullOrWhiteSpace(reason) ? "?" : reason.Trim());
}
