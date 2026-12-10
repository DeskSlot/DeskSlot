using System.Text;
using System.Text.Json;

namespace DeskSlot.Core;

/// <summary>
/// One CSP violation as kept by the app: only the violated directive, what was blocked ("inline", "eval" or scheme
/// plus host) and the page as a fixed name. Everything else in a browser report (address of the user, cookies,
/// browser, referrer, code sample, full addresses) is never kept.
/// </summary>
public sealed record CspViolation(string Directive, string Blocked, string Page);

/// <summary>Reads the two report formats browsers send to the CSP report endpoint.</summary>
public static class CspReportParser
{
    public const string CspReportType = "application/csp-report";    // report-uri (older format, Firefox)
    public const string ReportsJsonType = "application/reports+json"; // report-to / Reporting API (Edge, Chrome)
    public const int MaxBytes = 8 * 1024;
    /// <summary>A request in the Reporting API format may contain several reports; more than this are ignored.</summary>
    public const int MaxReportsPerRequest = 20;

    private const int MaxDirectiveLength = 40;
    private const int MaxBlockedLength = 80;
    private const char LineSeparator = (char)0x2028, ParagraphSeparator = (char)0x2029;   // line breaks in some log viewers

    public static bool IsAccepted(string? mediaType) =>
        string.Equals(mediaType, CspReportType, StringComparison.OrdinalIgnoreCase)
        || string.Equals(mediaType, ReportsJsonType, StringComparison.OrdinalIgnoreCase);

    /// <summary>The violations in the body, or null if the body is not valid JSON in the expected shape.</summary>
    public static IReadOnlyList<CspViolation>? Parse(string body, string mediaType)
    {
        try
        {
            using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 8 });
            var root = doc.RootElement;
            if (string.Equals(mediaType, CspReportType, StringComparison.OrdinalIgnoreCase))
            {
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("csp-report", out var r) || r.ValueKind != JsonValueKind.Object)
                    return null;
                return new[]
                {
                    Make(Str(r, "effective-directive") ?? Str(r, "violated-directive"), Str(r, "blocked-uri"), Str(r, "document-uri"))
                };
            }
            if (root.ValueKind != JsonValueKind.Array) return null;
            var list = new List<CspViolation>();
            foreach (var item in root.EnumerateArray().Take(MaxReportsPerRequest))
            {
                if (item.ValueKind != JsonValueKind.Object || Str(item, "type") != "csp-violation") continue;
                if (!item.TryGetProperty("body", out var b) || b.ValueKind != JsonValueKind.Object) continue;
                list.Add(Make(Str(b, "effectiveDirective"), Str(b, "blockedURL"), Str(b, "documentURL") ?? Str(item, "url")));
            }
            return list;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static CspViolation Make(string? directive, string? blocked, string? document) =>
        new(Directive(directive), Blocked(blocked), Page(document));

    /// <summary>The directive name only (first word, lower case, letters and hyphens), otherwise "anders".</summary>
    public static string Directive(string? value)
    {
        var first = Clean(value, MaxDirectiveLength + 1).Trim().Split(' ')[0].ToLowerInvariant();
        return first.Length is > 0 and <= MaxDirectiveLength && first.All(c => c is >= 'a' and <= 'z' or '-') ? first : CspTexts.Other;
    }

    /// <summary>"inline", "eval", or scheme plus host (and port) of an address; never a path or query.</summary>
    public static string Blocked(string? value)
    {
        var v = Clean(value, 2048).Trim();
        if (v.Equals("inline", StringComparison.OrdinalIgnoreCase)) return "inline";
        if (v.Equals("eval", StringComparison.OrdinalIgnoreCase)) return "eval";
        if (Uri.TryCreate(v, UriKind.Absolute, out var uri))
        {
            if (uri.Scheme is "http" or "https" or "ws" or "wss")
                return Clean(uri.IsDefaultPort ? $"{uri.Scheme}://{uri.Host}" : $"{uri.Scheme}://{uri.Host}:{uri.Port}", MaxBlockedLength);
            if (uri.Scheme is "data" or "blob") return uri.Scheme + ":";
        }
        if (v is "data" or "blob") return v + ":";
        return CspTexts.Other;
    }

    /// <summary>The page as a fixed name; the change link /r/&lt;token&gt; becomes /r/… (the token is never kept).</summary>
    public static string Page(string? documentUrl)
    {
        var path = Uri.TryCreate(Clean(documentUrl, 2048), UriKind.Absolute, out var uri) ? uri.AbsolutePath : null;
        return path?.ToLowerInvariant() switch
        {
            "/" or "/index.html" => "/",
            "/admin" or "/admin/" or "/admin/index.html" => "/admin/",
            { } p when p.StartsWith("/r/", StringComparison.Ordinal) => "/r/…",
            _ => CspTexts.OtherPage
        };
    }

    /// <summary>Without control characters and at most maxLength characters (against log injection and growth).</summary>
    public static string Clean(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var sb = new StringBuilder(Math.Min(value.Length, maxLength));
        foreach (var c in value)
        {
            if (sb.Length >= maxLength) break;
            if (!char.IsControl(c) && c != LineSeparator && c != ParagraphSeparator) sb.Append(c);
        }
        return sb.ToString();
    }
}

/// <summary>
/// Keeps at most <see cref="MaxDistinct"/> different violations in memory and says when one should be logged: each
/// combination at most once per <see cref="Interval"/>, with the number of reports since the previous log line.
/// Thread-safe; after a restart it starts again.
/// </summary>
public sealed class CspReportLog
{
    public const int MaxDistinct = 100;
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    /// <summary>What to log: a violation with its count, or (Violation null) the number of reports that did not fit.</summary>
    public sealed record Item(CspViolation? Violation, int Count);

    private sealed class Entry { public DateTime? LastLogged; public DateTime LastSeen; public int Pending; }

    private readonly Dictionary<CspViolation, Entry> _entries = new();
    private readonly object _gate = new();
    private int _overflowPending;
    private DateTime? _overflowLogged;

    public int Count { get { lock (_gate) return _entries.Count; } }

    public Item? Record(CspViolation v, DateTime nowUtc)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(v, out var e))
            {
                if (_entries.Count >= MaxDistinct && !EvictIdle(nowUtc))
                {
                    _overflowPending++;
                    if (_overflowLogged is { } last && nowUtc - last < Interval) return null;
                    var n = _overflowPending;
                    _overflowPending = 0;
                    _overflowLogged = nowUtc;
                    return new Item(null, n);
                }
                e = new Entry();
                _entries[v] = e;
            }
            e.Pending++;
            e.LastSeen = nowUtc;
            if (e.LastLogged is { } logged && nowUtc - logged < Interval) return null;
            var count = e.Pending;
            e.Pending = 0;
            e.LastLogged = nowUtc;
            return new Item(v, count);
        }
    }

    // Makes room by removing the combination seen longest ago, if that was more than an interval ago.
    private bool EvictIdle(DateTime nowUtc)
    {
        var oldest = _entries.MinBy(kv => kv.Value.LastSeen);
        if (nowUtc - oldest.Value.LastSeen < Interval) return false;
        _entries.Remove(oldest.Key);
        return true;
    }
}

/// <summary>Texts of the CSP reports in the application log (one place).</summary>
public static class CspTexts
{
    public const string Other = "anders";
    public const string OtherPage = "(andere pagina)";

    // Message templates for ILogger: the {Name} parts are filled in by the logger.
    public const string ViolationLog =
        "CSP-melding (tegengehouden door de browser): regel {Directive}, geblokkeerd {Blocked}, pagina {Page}; {Count} keer sinds de vorige regel voor deze combinatie (hooguit één regel per uur).";
    public const string OverflowLog =
        "Meer dan {Max} verschillende CSP-meldingen tegelijk in het geheugen; {Count} meldingen niet apart bijgehouden (hooguit één regel per uur).";
}
