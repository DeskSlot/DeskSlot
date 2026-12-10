using System.Globalization;
using System.Text;

namespace DeskSlot.Core;

/// <summary>
/// The filter of the bookings overview and its export (part). From and To are local dates
/// (the time zone of the organisation), both included; both empty = all appointments. No services or statuses = all.
/// The search text is matched against name, e-mail address and code (contains, not case sensitive).
/// </summary>
public sealed record BookingFilter(DateOnly? From, DateOnly? To, IReadOnlySet<int> Services, IReadOnlySet<ReservationStatus> Statuses, string? Search)
{
    public bool All => From is null && To is null;
    public bool HasSearch => !string.IsNullOrEmpty(Search);
}

/// <summary>
/// One row of the overview and the export: text only, already formatted (local date and time, status text). NoShows:
/// how many appointments of this person have the status Niet verschenen (only counted, no consequence),
/// empty for an anonymous row. CancelledBy: who cancelled (Gebruiker, Balie or Verzet), empty when the
/// appointment is not cancelled; it stays for an anonymous row.
/// </summary>
public sealed record BookingRow(string Date, string Time, string Service, string Code, string Name, string Email, string Organization, string Status, string NoShows = "", string CancelledBy = "");

public static class BookingRules
{
    public const int PageSize = 50;
    /// <summary>At most this many rows in one export; more gives 422 with <see cref="BookingListTexts.TooManyRows"/>.</summary>
    public const int MaxExportRows = 50_000;
    public const int MaxSearchLength = 100;
    public const int MaxServices = 200;

    /// <summary>The statuses that can be chosen, in the order of the screen (the existing statuses).</summary>
    public static readonly IReadOnlyList<ReservationStatus> Statuses =
        [ReservationStatus.Booked, ReservationStatus.Attended, ReservationStatus.NoShow, ReservationStatus.Cancelled, ReservationStatus.Unregistered];

    /// <summary>
    /// Checks and builds the filter from the request; an error text (Dutch) when something is wrong. A day is From = To;
    /// "all" leaves both empty; a period needs both dates, From not after To.
    /// </summary>
    public static (BookingFilter? Filter, string? Error) Parse(bool all, string? from, string? to, IEnumerable<int>? services, IEnumerable<string>? statuses, string? search)
    {
        DateOnly? f = null, t = null;
        if (!all)
        {
            if (!TryDate(from, out var fd) || !TryDate(to, out var td)) return (null, BookingListTexts.BadPeriod);
            if (fd > td) return (null, BookingListTexts.FromAfterTo);
            (f, t) = (fd, td);
        }
        var svc = (services ?? []).ToHashSet();
        if (svc.Count > MaxServices) return (null, BookingListTexts.BadServices);
        var st = new HashSet<ReservationStatus>();
        foreach (var s in statuses ?? [])
        {
            if (!Enum.TryParse<ReservationStatus>(s, ignoreCase: false, out var v) || !Statuses.Contains(v)) return (null, BookingListTexts.BadStatus);
            st.Add(v);
        }
        var q = (search ?? "").Trim();
        if (q.Length > MaxSearchLength) return (null, string.Format(BookingListTexts.Culture, BookingListTexts.SearchTooLong, MaxSearchLength));
        return (new BookingFilter(f, t, svc, st, q.Length == 0 ? null : q), null);
    }

    private static bool TryDate(string? s, out DateOnly d) =>
        DateOnly.TryParseExact(s ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

    /// <summary>The start and end (exclusive) in UTC of the local period, or nulls for all.</summary>
    public static (DateTime? FromUtc, DateTime? ToUtc) UtcRange(BookingFilter f, TimeZoneInfo zone) =>
        (f.From is { } a ? TimeZoneInfo.ConvertTimeToUtc(a.ToDateTime(TimeOnly.MinValue), zone) : null,
         f.To is { } b ? TimeZoneInfo.ConvertTimeToUtc(b.AddDays(1).ToDateTime(TimeOnly.MinValue), zone) : null);

    /// <summary>The file name of an export: dates only, never personal data. Extension "csv" or "xlsx".</summary>
    public static string FileName(BookingFilter f, string extension = "csv") =>
        f.All ? "deskslot-afspraken-alle." + extension
        : string.Format(CultureInfo.InvariantCulture, "deskslot-afspraken-{0:yyyy-MM-dd}-{1:yyyy-MM-dd}.{2}", f.From, f.To, extension);

    /// <summary>The formats of the export: CSV and Excel.</summary>
    public static readonly IReadOnlyList<string> Formats = ["csv", "xlsx"];
}

/// <summary>What a column holds, for a writer that can store more than text (.xlsx): a real date or time, or a number.</summary>
public enum CellKind { Text, Date, Time, Number }

/// <summary>
/// The neutral table of the export: column names, the kind of each column and rows as text. The writers (CSV and
/// .xlsx) only write it; they know nothing about appointments, so both files always have the same
/// columns and content.
/// </summary>
public static class BookingTable
{
    public static readonly IReadOnlyList<string> Columns = ["Datum", "Tijd", "Dienst", "Gebruikersnaam", "Naam", "E-mailadres", "Organisatie", "Status", BookingListTexts.ColCancelledBy, "Keer niet verschenen"];

    /// <summary>Date as yyyy-MM-dd, time as HH:mm, the number of no-shows as a whole number; the rest is text.</summary>
    public static readonly IReadOnlyList<CellKind> Kinds =
        [CellKind.Date, CellKind.Time, CellKind.Text, CellKind.Text, CellKind.Text, CellKind.Text, CellKind.Text, CellKind.Text, CellKind.Text, CellKind.Number];

    public static IReadOnlyList<string> Values(BookingRow r) => [r.Date, r.Time, r.Service, r.Code, r.Name, r.Email, r.Organization, r.Status, r.CancelledBy, r.NoShows];
}

/// <summary>
/// Writes a table as CSV for Excel in a Dutch environment: UTF-8 with a BOM, semicolon as separator,
/// CRLF line endings, a value in double quotes when it holds a semicolon, a double quote or a line ending (the quote
/// doubled). Against formula injection a value whose first character that is not a space is =, +, - or @, or that
/// starts with a tab or a line ending, gets an apostrophe in front, so Excel shows it as text (OWASP: CSV injection).
/// </summary>
public static class CsvWriter
{
    public const char Separator = ';';
    public const string NewLine = "\r\n";
    public const char Bom = '﻿';

    public static async Task WriteAsync(TextWriter w, IReadOnlyList<string> columns, IAsyncEnumerable<IReadOnlyList<string>> rows, CancellationToken ct = default)
    {
        await w.WriteAsync(Bom);
        await w.WriteAsync(Line(columns));
        await foreach (var row in rows.WithCancellation(ct)) await w.WriteAsync(Line(row));
        await w.FlushAsync(ct);
    }

    /// <summary>One line with its CRLF.</summary>
    public static string Line(IEnumerable<string> values) => string.Join(Separator, values.Select(Field)) + NewLine;

    public static string Field(string? value)
    {
        var v = Neutralize(value ?? "");
        return v.IndexOfAny([Separator, '"', '\r', '\n']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }

    /// <summary>The apostrophe against formula injection (see the class).</summary>
    public static string Neutralize(string v)
    {
        if (v.Length == 0) return v;
        // The first character that is not a space; also a tab or line break after spaces
        // (such as " \t=1+1").
        var first = v.TrimStart(' ');
        return first.Length > 0 && first[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n' ? "'" + v : v;
    }

    /// <summary>The whole file in memory (for small tables and tests); the export itself streams.</summary>
    public static string ToText(IReadOnlyList<string> columns, IEnumerable<IReadOnlyList<string>> rows)
    {
        var s = new StringBuilder().Append(Bom).Append(Line(columns));
        foreach (var r in rows) s.Append(Line(r));
        return s.ToString();
    }
}

/// <summary>Texts of the bookings overview and export.</summary>
public static class BookingListTexts
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("nl-NL");
    public const string BadPeriod = "Kies een geldige periode: een datum van en tot (jjjj-mm-dd), of alle afspraken.";
    public const string FromAfterTo = "De datum 'van' ligt na de datum 'tot'.";
    public const string BadServices = "De keuze van diensten is niet geldig.";
    public const string BadStatus = "De keuze van statussen is niet geldig.";
    public const string SearchTooLong = "De zoekterm is te lang (hooguit {0} tekens).";
    public const string BadPage = "Deze pagina bestaat niet.";
    /// <summary>{0} = number of rows, {1} = the maximum.</summary>
    public const string TooManyRows = "Deze selectie heeft {0} afspraken; een export kan er hooguit {1} bevatten. Kies een kortere periode of minder diensten of statussen.";

    public const string BadFormat = "Kies CSV of Excel als bestandsformaat.";
    /// <summary>The name of the sheet in the Excel file.</summary>
    public const string SheetName = "Afspraken";

    // ---- who cancelled ----
    public const string ColCancelledBy = "Geannuleerd door";
    public const string CancelledByUser = "Gebruiker";
    public const string CancelledByDesk = "Balie";
    public const string CancelledByMoved = "Verzet";

    /// <summary>The text of the column Geannuleerd door; empty when the appointment is not cancelled.</summary>
    public static string CancelledByText(ReservationStatus status, CancelledBy by) => status != ReservationStatus.Cancelled ? "" : by switch
    {
        DeskSlot.Core.CancelledBy.Desk => CancelledByDesk,
        DeskSlot.Core.CancelledBy.Moved => CancelledByMoved,
        _ => CancelledByUser
    };
}
