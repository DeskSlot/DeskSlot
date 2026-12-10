using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DeskSlot.Core;

// Searching and exporting the audit log. Neutral (no database): the filter, the kinds per
// area with their Dutch names, the columns of the export and the texts. The reading is in AuditLogStore (Data).

/// <summary>
/// The selection of the audit log. From and To are local dates (both included); All: no period. Keys: the keys of the
/// chosen kinds (empty and no Old: every kind). Old: the lines from before the keys. WhoFixed: one of the
/// keys of <see cref="AuditWho"/>; WhoText and Search are compared in .NET with the text as shown.
/// </summary>
public sealed record AuditFilter(DateOnly? From, DateOnly? To, IReadOnlySet<string> Keys, bool Old, string? WhoFixed, string? WhoText, string? Search)
{
    public bool All => From is null;
    /// <summary>The kinds are filtered (some keys, or only the old lines).</summary>
    public bool KindFiltered => Keys.Count > 0 || Old;
    /// <summary>Needs every line of the selection in .NET (the shown text), not only the page.</summary>
    public bool InDotNet => WhoText is not null || Search is not null;
}

/// <summary>One kind in the list of the screen: a Dutch name with the keys it stands for (some names share keys).</summary>
public sealed record AuditKindOption(string Code, string Label, IReadOnlyList<string> Keys);

public sealed record AuditKindGroup(string Code, string Label, IReadOnlyList<AuditKindOption> Kinds);

/// <summary>
/// One line as the tab and the export show it. User: the user (of the table Users) the line is about, by user name
/// (else the name) with the short id. Appointment: service, date and time of the appointment it is about (or the day
/// and the number for several on one day), never a name.
/// </summary>
public sealed record AuditRow(string Time, string Who, string Action, string Details, string User, string Appointment);

public static class AuditSearchRules
{
    public const int PageSize = 50;
    /// <summary>At most this many rows in one export (like the bookings); more gives 422.</summary>
    public const int MaxExportRows = 50_000;
    public const int MaxSearchLength = 100;
    public const int MaxKinds = 300;
    /// <summary>The period when the tab opens: the last 30 days up to today.</summary>
    public const int DefaultDays = 30;
    /// <summary>The code of the option "Oudere regels" in the list of kinds.</summary>
    public const string OldCode = "old";

    public static readonly IReadOnlyList<string> Formats = ["csv", "xlsx"];

    /// <summary>The fixed values of "wie": the key and the code the screen sends.</summary>
    public static readonly IReadOnlyList<(string Code, string Key, string Label)> WhoFixed =
    [
        ("system", AuditWho.System, AuditTexts.WhoSystem),
        ("commandline", AuditWho.CommandLine, AuditTexts.WhoCommandLine),
        ("sso", AuditWho.Sso, AuditTexts.WhoSso),
        ("unknown", AuditWho.Unknown, AuditTexts.WhoUnknown)
    ];

    /// <summary>
    /// The stored values of a fixed "wie": the key and the Dutch word of the lines from before the keys
    /// ("systeem", "opdrachtregel"), in the spellings that were used.
    /// </summary>
    public static IReadOnlyList<string> StoredWho(string key)
    {
        var word = AuditWho.Display(key);
        return new[] { key, word, word.ToLowerInvariant(), word.ToUpperInvariant() }.Distinct(StringComparer.Ordinal).ToList();
    }

    // The areas, in the order of the screen: the first part of a key ("login.failed" → login) decides the area.
    private static readonly (string Code, string Label, string[] Prefixes)[] Areas =
    [
        ("login", "Inloggen en sessies", ["login", "session", "password", "account"]),
        ("sso", "SSO en gebruikers", ["sso", "user", "access"]),
        ("settings", "Instellingen en regels", ["settings", "ip", "rules"]),
        ("services", "Diensten en toegang", ["service", "exception"]),
        ("appointments", "Afspraken en aanwezigheid", ["booking", "attendance", "desk-cancel"]),
        ("mail", "Agenda en e-mail", ["calendar", "reminder", "invitation", "dayreport", "alert"]),
        ("topdesk", "TOPdesk", ["topdesk"]),
        ("campaigns", "Campagnes", ["campaign"]),
        ("reports", "Rapporten en export", ["report", "bookings", "auditlog"]),
        ("maintenance", "Onderhoud", ["backup", "retention"]),
        ("pages", "Startpagina, mededeling en logo", ["startpage", "announcement", "logo"])
    ];

    /// <summary>The area of a key, by its first part; null when no area knows it (a test keeps that from happening).</summary>
    public static string? AreaOf(string key)
    {
        var prefix = key.Split('.')[0];
        foreach (var a in Areas) if (a.Prefixes.Contains(prefix)) return a.Code;
        return null;
    }

    // A kind whose name needs a value: a name without the value.
    private static readonly Dictionary<string, string> FixedNames = new() { [AuditKeys.StartPageRestored] = "startpagina versie teruggezet" };

    /// <summary>The Dutch name of a kind, as the column Soort shows it (without values).</summary>
    public static string NameOf(string key)
    {
        if (FixedNames.TryGetValue(key, out var n)) return n;
        return AuditTexts.Kinds[key].Action(new AuditParams(new JsonObject()));
    }

    private static readonly Lazy<IReadOnlyList<AuditKindGroup>> LazyGroups = new(() =>
    {
        var list = new List<AuditKindGroup>();
        foreach (var (code, label, _) in Areas)
        {
            // One option per name: kinds with the same Dutch name (for example "te veel inlogpogingen") are one choice.
            var kinds = AuditKeys.All.Where(k => AuditTexts.Kinds.ContainsKey(k) && AreaOf(k) == code)
                .GroupBy(NameOf, StringComparer.Ordinal)
                .Select(g => new AuditKindOption(g.OrderBy(k => k, StringComparer.Ordinal).First(), g.Key, g.OrderBy(k => k, StringComparer.Ordinal).ToList()))
                .OrderBy(o => o.Label, StringComparer.Create(AuditListTexts.Culture, false)).ToList();
            if (kinds.Count > 0) list.Add(new AuditKindGroup(code, label, kinds));
        }
        list.Add(new AuditKindGroup(OldCode, AuditListTexts.OldGroup, [new AuditKindOption(OldCode, AuditListTexts.OldKind, [])]));
        return list;
    });

    /// <summary>The kinds of the screen, grouped per area, with "Oudere regels" at the end.</summary>
    public static IReadOnlyList<AuditKindGroup> Groups => LazyGroups.Value;

    private static readonly Lazy<Dictionary<string, AuditKindOption>> LazyOptions =
        new(() => Groups.SelectMany(g => g.Kinds).ToDictionary(o => o.Code, StringComparer.Ordinal));

    /// <summary>Checks and builds the filter; a Dutch error text when something is wrong (like BookingRules.Parse).</summary>
    public static (AuditFilter? Filter, string? Error) Parse(bool all, string? from, string? to, IEnumerable<string>? kinds, string? who, string? whoText, string? search)
    {
        DateOnly? f = null, t = null;
        if (!all)
        {
            if (!TryDate(from, out var fd) || !TryDate(to, out var td)) return (null, AuditListTexts.BadPeriod);
            if (fd > td) return (null, BookingListTexts.FromAfterTo);
            (f, t) = (fd, td);
        }
        var codes = (kinds ?? []).ToList();
        if (codes.Count > MaxKinds) return (null, AuditListTexts.BadKinds);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var old = false;
        foreach (var c in codes)
        {
            if (!LazyOptions.Value.TryGetValue(c ?? "", out var o)) return (null, AuditListTexts.BadKinds);
            if (o.Code == OldCode) old = true;
            else keys.UnionWith(o.Keys);
        }
        string? fixedWho = null;
        if (!string.IsNullOrEmpty(who))
        {
            var match = WhoFixed.Where(w => w.Code == who).Select(w => w.Key).FirstOrDefault();
            if (match is null) return (null, AuditListTexts.BadWho);
            fixedWho = match;
        }
        var wt = (whoText ?? "").Trim();
        var q = (search ?? "").Trim();
        if (wt.Length > MaxSearchLength || q.Length > MaxSearchLength) return (null, string.Format(AuditListTexts.Culture, AuditListTexts.SearchTooLong, MaxSearchLength));
        return (new AuditFilter(f, t, keys, old, fixedWho, wt.Length == 0 ? null : wt, q.Length == 0 ? null : q), null);
    }

    private static bool TryDate(string? s, out DateOnly d) =>
        DateOnly.TryParseExact(s ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

    /// <summary>The start and end (exclusive) in UTC of the local period, or nulls for all.</summary>
    public static (DateTime? FromUtc, DateTime? ToUtc) UtcRange(AuditFilter f, TimeZoneInfo zone) =>
        (f.From is { } a ? TimeZoneInfo.ConvertTimeToUtc(a.ToDateTime(TimeOnly.MinValue), zone) : null,
         f.To is { } b ? TimeZoneInfo.ConvertTimeToUtc(b.AddDays(1).ToDateTime(TimeOnly.MinValue), zone) : null);

    /// <summary>Does the shown line pass the filters on "wie" (text) and the search text? Not case sensitive, also with accents.</summary>
    public static bool Matches(AuditFilter f, AuditRow r)
    {
        bool Has(string field, string term) => field.Contains(term, StringComparison.CurrentCultureIgnoreCase);
        if (f.WhoText is { } w && !Has(r.Who, w)) return false;
        if (f.Search is { } s && !(Has(r.Who, s) || Has(r.Action, s) || Has(r.Details, s) || Has(r.User, s) || Has(r.Appointment, s))) return false;
        return true;
    }

    /// <summary>
    /// The keys whose parameter "user" is the internal id of a user in the table Users (SSO). Other keys with "user"
    /// (a local account) hold a name already. A test calls every event with a parameter userId and checks this list.
    /// </summary>
    public static readonly IReadOnlySet<string> UserIdKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        AuditKeys.SsoUserCreated, AuditKeys.SsoRefused, AuditKeys.SsoPrivilegedSignIn, AuditKeys.UserRoleChanged, AuditKeys.UserBlocked, AuditKeys.UserUnblocked
    };

    private static JsonObject? Params(AuditEntry e)
    {
        if (!AuditKeys.LooksLikeKey(e.Action) || e.Details.Length == 0) return null;
        try { return JsonNode.Parse(e.Details) as JsonObject; }
        catch (JsonException) { return null; }
    }

    /// <summary>The internal id of the user a line is about (see <see cref="UserIdKeys"/>), or null.</summary>
    public static string? UserOf(AuditEntry e)
    {
        if (!UserIdKeys.Contains(e.Action) || !e.Details.Contains("\"user\"", StringComparison.Ordinal)) return null;
        return Params(e)?["user"] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;
    }

    /// <summary>
    /// The appointments a line is about: the parameter "reservation" (one) or "reservations" when it is a list of ids
    /// (cancelled by the desk, Alles verschenen, not registered). A number under that name (a count) is no list. An
    /// old line or a line without them: empty.
    /// </summary>
    public static IReadOnlyList<Guid> ReservationsOf(AuditEntry e)
    {
        if (!e.Details.Contains("\"reservation", StringComparison.Ordinal) || Params(e) is not { } o) return [];
        if (o["reservation"] is JsonValue v && v.TryGetValue<string>(out var s) && Guid.TryParse(s, out var g)) return [g];
        if (o["reservations"] is not JsonArray list) return [];
        var ids = new List<Guid>();
        foreach (var x in list)
        {
            if (x is not JsonValue xv || !xv.TryGetValue<string>(out var xs) || !Guid.TryParse(xs, out var xg)) return [];
            ids.Add(xg);
        }
        return ids.Distinct().ToList();
    }

    public const int ShortIdLength = 8;

    /// <summary>The column Gebruiker: the user name, else the name, with the first 8 characters of the id.</summary>
    public static string UserText(string? username, string displayName, string id) =>
        string.Format(AuditListTexts.Culture, AuditListTexts.User, string.IsNullOrWhiteSpace(username) ? displayName : username,
            id.Length > ShortIdLength ? id[..ShortIdLength] : id);

    /// <summary>
    /// The column Afspraak for the appointments of one line, from what was found (id: service and start). One: the
    /// appointment. Several, all found and on the same local day: that day with the number. None found: gone. Else empty.
    /// </summary>
    public static string AppointmentsText(IReadOnlyList<Guid> ids, IReadOnlyDictionary<Guid, (string Service, DateTime StartUtc)> found, TimeZoneInfo zone)
    {
        if (ids.Count == 0) return "";
        var hits = ids.Where(found.ContainsKey).Select(i => found[i]).ToList();
        if (hits.Count == 0) return AuditListTexts.AppointmentGone;
        if (ids.Count == 1) return AppointmentText(hits[0].Service, hits[0].StartUtc, zone);
        if (hits.Count < ids.Count) return "";
        var days = hits.Select(h => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(h.StartUtc, DateTimeKind.Utc), zone))).Distinct().ToList();
        return days.Count == 1
            ? string.Format(AuditListTexts.Culture, AuditListTexts.AppointmentsOnDay, days[0].ToString(CalendarTexts.DateFormat, AuditListTexts.Culture), ids.Count)
            : "";
    }

    /// <summary>The column Afspraak: "dienst, dag datum tijd" in the time zone of the app; never a name.</summary>
    public static string AppointmentText(string service, DateTime startUtc, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(startUtc, DateTimeKind.Utc), zone);
        return string.Format(AuditListTexts.Culture, AuditListTexts.Appointment, service,
            local.ToString(CalendarTexts.DateFormat, AuditListTexts.Culture), local.ToString("HH:mm", CultureInfo.InvariantCulture));
    }

    /// <summary>The file name of an export: dates only, never personal data.</summary>
    public static string FileName(AuditFilter f, string extension = "csv") =>
        f.All ? "deskslot-auditlog-alle." + extension
        : string.Format(CultureInfo.InvariantCulture, "deskslot-auditlog-{0:yyyy-MM-dd}-{1:yyyy-MM-dd}.{2}", f.From, f.To, extension);
}

/// <summary>The table of the export (the same writers as the bookings): what the tab shows, all as text.</summary>
public static class AuditTable
{
    public static readonly IReadOnlyList<string> Columns = ["Tijdstip", "Wie", "Soort", "Details", "Gebruiker", "Afspraak"];
    public static readonly IReadOnlyList<CellKind> Kinds = [CellKind.Text, CellKind.Text, CellKind.Text, CellKind.Text, CellKind.Text, CellKind.Text];
    public static IReadOnlyList<string> Values(AuditRow r) => [r.Time, r.Who, r.Action, r.Details, r.User, r.Appointment];
}

/// <summary>The texts of the server for the page Auditlog; the screen has its own list (AUD_TXT in admin.js).</summary>
public static class AuditListTexts
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("nl-NL");
    public const string BadPeriod = "Kies een geldige periode: een datum van en tot (jjjj-mm-dd), of alles.";
    public const string BadKinds = "De keuze van soorten is niet geldig.";
    public const string BadWho = "De keuze bij 'Wie' is niet geldig.";
    public const string SearchTooLong = "De zoekterm is te lang (hooguit {0} tekens).";
    public const string BadPage = "Deze pagina bestaat niet.";
    /// <summary>{0} = number of rows, {1} = the maximum.</summary>
    public const string TooManyRows = "Deze selectie heeft {0} regels; een export kan er hooguit {1} bevatten. Kies een kortere periode of minder soorten.";
    public const string BadFormat = "Kies CSV of Excel als bestandsformaat.";
    public const string SheetName = "Auditlog";
    public const string OldGroup = "Oudere regels";
    public const string OldKind = "Oudere regels (van vóór de vaste soorten)";
    /// <summary>{0} = the service, {1} = the day written out, {2} = the time.</summary>
    public const string Appointment = "{0}, {1} {2}";
    public const string AppointmentGone = "(bestaat niet meer)";
    /// <summary>{0} = the day written out, {1} = the number of appointments (always more than one).</summary>
    public const string AppointmentsOnDay = "{0}, {1} afspraken";
    /// <summary>{0} = the user name (else the name), {1} = the short id.</summary>
    public const string User = "{0} (id {1})";
    public const string UserGone = "(bestaat niet meer)";
}
