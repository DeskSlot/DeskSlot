using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace DeskSlot.Core;

/// <summary>
/// Cleaning and checking of the settings on the tab "Agenda en e-mail". The URL rules
/// guard the Kerberos-only design: an NTLM answer or a ticket should only ever go to a real, named internal server.
/// </summary>
public static partial class CalendarOptionsRules
{
    public const int MaxUrlLength = 300;
    public const int MaxMailboxLength = 254;
    public const int MaxDomains = 50;
    public const int MaxLocationLength = 200;
    public const int MaxCategoryLength = 100;

    [GeneratedRegex(@"^[^@\s]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$")]
    private static partial Regex MailboxPattern();

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+$")]
    private static partial Regex DomainPattern();

    public static CalendarOptions Clean(CalendarOptions o) => new()
    {
        Enabled = o.Enabled,
        Kind = o.Kind,
        ServiceUrl = (o.ServiceUrl ?? "").Trim(),
        Mailbox = (o.Mailbox ?? "").Trim().ToLowerInvariant(),
        KerberosOnly = o.KerberosOnly,
        AllowedDomains = (o.AllowedDomains ?? new List<string>())
            .Select(d => (d ?? "").Trim().TrimStart('@').ToLowerInvariant())
            .Where(d => d.Length > 0).Distinct().ToList(),
        Location = PlainText.Clean(o.Location),
        Category = PlainText.Clean(o.Category),
        DevEmailDomain = (o.DevEmailDomain ?? "").Trim().TrimStart('@').ToLowerInvariant(),
        AppointmentText = RichText.Clean(o.AppointmentText)
    };

    /// <summary>Null if the URL is acceptable, otherwise the Dutch reason.</summary>
    public static string? CheckUrl(string url)
    {
        if (url.Length > MaxUrlLength) return string.Format(CultureInfo.InvariantCulture, CalendarSettingsTexts.UrlTooLong, MaxUrlLength);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return CalendarSettingsTexts.UrlInvalid;
        if (u.Scheme != Uri.UriSchemeHttps) return CalendarSettingsTexts.UrlNotHttps;
        if (u.Port != 443) return CalendarSettingsTexts.UrlNotPort443;
        // .NET recognises every way of writing an address (192.168.3, 0xC0.0xA8.3.151, 3232236311, [::1]); no own pattern.
        if (u.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6 || IPAddress.TryParse(u.Host.Trim('[', ']'), out _)) return CalendarSettingsTexts.UrlIpAddress;
        if (u.HostNameType != UriHostNameType.Dns || !u.Host.Contains('.') || u.Host.EndsWith('.')) return CalendarSettingsTexts.UrlNoDot;
        if (!string.IsNullOrEmpty(u.UserInfo)) return CalendarSettingsTexts.UrlUserInfo;
        if (!string.IsNullOrEmpty(u.Query) || !string.IsNullOrEmpty(u.Fragment)) return CalendarSettingsTexts.UrlQuery;
        return null;
    }

    public static bool IsDomain(string domain) => domain.Length <= 253 && DomainPattern().IsMatch(domain);

    /// <summary>Is this address in one of the allowed recipient domains (exact domain, case-insensitive)?</summary>
    public static bool IsAllowedRecipient(string address, IEnumerable<string> allowedDomains)
    {
        var at = address.LastIndexOf('@');
        if (at <= 0 || at == address.Length - 1) return false;
        var domain = address[(at + 1)..].Trim().ToLowerInvariant();
        return allowedDomains.Any(d => string.Equals(d, domain, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsMailbox(string mailbox) => mailbox.Length <= MaxMailboxLength && MailboxPattern().IsMatch(mailbox);

    /// <summary>Errors in Dutch; empty if all is well. Expects cleaned options.</summary>
    public static List<string> Validate(CalendarOptions o)
    {
        var e = new List<string>();
        if (!Enum.IsDefined(o.Kind)) e.Add(CalendarSettingsTexts.KindUnknown);
        if (o.ServiceUrl.Length > 0 && CheckUrl(o.ServiceUrl) is { } urlError) e.Add(urlError);
        if (o.Mailbox.Length > 0 && !IsMailbox(o.Mailbox)) e.Add(CalendarSettingsTexts.MailboxInvalid);
        if (o.AllowedDomains.Count > MaxDomains) e.Add(string.Format(CultureInfo.InvariantCulture, CalendarSettingsTexts.TooManyDomains, MaxDomains));
        foreach (var d in o.AllowedDomains.Where(d => d.Length > 253 || !DomainPattern().IsMatch(d)).Take(3))
            e.Add(string.Format(CultureInfo.InvariantCulture, CalendarSettingsTexts.DomainInvalid, d));
        if (o.Location.Length > MaxLocationLength) e.Add(string.Format(CultureInfo.InvariantCulture, CalendarSettingsTexts.LocationTooLong, MaxLocationLength));
        if (o.Category.Length > MaxCategoryLength) e.Add(string.Format(CultureInfo.InvariantCulture, CalendarSettingsTexts.CategoryTooLong, MaxCategoryLength));
        if (o.DevEmailDomain.Length > 0 && !IsDomain(o.DevEmailDomain)) e.Add(string.Format(CultureInfo.InvariantCulture, CalendarSettingsTexts.DomainInvalid, o.DevEmailDomain));
        e.AddRange(RichTextLimits.Check(o.AppointmentText, AppointmentTexts.MaxVisible, AppointmentTexts.MaxHtml, AppointmentTexts.TextTooLong, AppointmentTexts.TextHtmlTooLong));
        if (o.Enabled)
        {
            if (o.ServiceUrl.Length == 0) e.Add(CalendarSettingsTexts.EnabledNeedsUrl);
            if (o.Mailbox.Length == 0) e.Add(CalendarSettingsTexts.EnabledNeedsMailbox);
            if (o.AllowedDomains.Count == 0) e.Add(CalendarSettingsTexts.EnabledNeedsDomains);
        }
        return e;
    }
}

/// <summary>Texts of the tab "Agenda en e-mail" on the server: validation and audit.</summary>
public static class CalendarSettingsTexts
{
    public const string KindLabel = "Exchange on-premises (EWS)";
    /// <summary>Shown in the help text of the URL field (sent by the server, so wwwroot holds no web address).</summary>
    public const string UrlExample = "https://mail.voorbeeld.nl/EWS/Exchange.asmx";
    public const string KindUnknown = "Deze soort koppeling bestaat niet.";
    public const string UrlTooLong = "De EWS-URL mag maximaal {0} tekens hebben.";
    public const string UrlInvalid = "De EWS-URL is geen geldig webadres.";
    public const string UrlNotHttps = "De EWS-URL moet met https:// beginnen.";
    public const string UrlNotPort443 = "De EWS-URL moet poort 443 gebruiken (de standaardpoort van https).";
    public const string UrlIpAddress = "Gebruik in de EWS-URL de naam van de server, geen IP-adres (Kerberos werkt met de naam).";
    public const string UrlNoDot = "Gebruik in de EWS-URL de volledige naam van de server, met punt (bijvoorbeeld mail.voorbeeld.nl).";
    public const string UrlUserInfo = "De EWS-URL mag geen gebruikersnaam of wachtwoord bevatten.";
    public const string UrlQuery = "De EWS-URL mag geen ? of # bevatten.";
    public const string MailboxInvalid = "Het adres van de balie-postbus is geen geldig e-mailadres.";
    public const string TooManyDomains = "Er zijn maximaal {0} toegestane ontvangstdomeinen.";
    public const string DomainInvalid = "'{0}' is geen geldig domein (bijvoorbeeld voorbeeld.nl).";
    public const string LocationTooLong = "De locatie mag maximaal {0} tekens hebben.";
    public const string CategoryTooLong = "De categorie mag maximaal {0} tekens hebben.";
    public const string EnabledNeedsUrl = "Vul de EWS-URL in voordat je de koppeling aanzet.";
    public const string EnabledNeedsMailbox = "Vul het adres van de balie-postbus in voordat je de koppeling aanzet.";
    public const string EnabledNeedsDomains = "Vul minstens één toegestaan ontvangstdomein in voordat je de koppeling aanzet.";

    public const string NoChanges = "geen wijzigingen";
}
