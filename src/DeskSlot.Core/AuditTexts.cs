using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DeskSlot.Core;

/// <summary>
/// The fixed keys of the audit log: stored in Action instead of a Dutch text. English, lower case,
/// "area.event". Every key has its text in <see cref="AuditTexts"/>; a test checks both ways.
/// </summary>
public static partial class AuditKeys
{
    private static readonly Regex Pattern = new(@"^[a-z][a-z0-9-]*(\.[a-z0-9-]+)+$", RegexOptions.Compiled);

    /// <summary>All keys (the constants of this class).</summary>
    public static IReadOnlyList<string> All { get; } = typeof(AuditKeys)
        .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
        .Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!).ToList();

    /// <summary>Looks like a key (old lines hold a Dutch text with spaces, never this form).</summary>
    public static bool LooksLikeKey(string action) => Pattern.IsMatch(action);

    public static bool IsKnown(string key) => AuditTexts.Kinds.ContainsKey(key);
}

/// <summary>
/// All Dutch texts of the audit log, in one place: per key the action and the details, made from
/// the stored parameters when a line is shown. Only here; the language file replaces this class.
/// </summary>
public static partial class AuditTexts
{
    public const string WhoSystem = "systeem";
    public const string WhoCommandLine = "opdrachtregel";
    public const string WhoSso = "SSO";
    public const string WhoUnknown = "onbekend";

    /// <summary>Log (not on the screen): {Count} = number of lines shown with their stored values.</summary>
    public const string LogNotShown = "Auditlog: {Count} regel(s) konden niet als tekst worden getoond (onbekende sleutel, onleesbare JSON of een ontbrekende waarde); ze staan er met de opgeslagen waarden.";

    public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public sealed record Kind(Func<AuditParams, string> Action, Func<AuditParams, string> Details);

    private static Kind K(string action, Func<AuditParams, string> details) => new(_ => action, details);
    private static Kind K(string action, string details = "") => new(_ => action, _ => details);
    private static string F(string format, params object?[] args) => string.Format(Inv, format, args);

    private static Dictionary<string, Func<JsonObject, string>>? _fields;
    private static Dictionary<string, Func<JsonObject, string>> FieldMap => _fields ??= new();
    private static readonly Lazy<Dictionary<string, Kind>> LazyKinds = new(Build);

    /// <summary>Key → texts. Filled per area by the methods Area… in the partial parts of this class.</summary>
    public static IReadOnlyDictionary<string, Kind> Kinds => LazyKinds.Value;

    private static Dictionary<string, Kind> Build()
    {
        var d = new Dictionary<string, Kind>();
        foreach (var m in typeof(AuditTexts).GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
                     .Where(m => m.Name.StartsWith("Area", StringComparison.Ordinal) && m.GetParameters().Length == 1))
            m.Invoke(null, new object[] { d });
        return d;
    }

    /// <summary>The texts of one line. Throws on an unknown key or a missing parameter (the caller shows the stored values).</summary>
    public static (string Action, string Details) Render(string key, AuditParams p) =>
        Kinds.TryGetValue(key, out var k) ? (k.Action(p), k.Details(p)) : throw new KeyNotFoundException(key);

    // ---- changed fields ("field: old → new"), shared by the settings ----

    private static void Field(string code, Func<JsonObject, string> text) => FieldMap[code] = text;

    /// <summary>"label: old → new" with the values formatted by <paramref name="value"/>.</summary>
    private static void Field(string code, string format, Func<JsonNode?, string> value) =>
        FieldMap[code] = o => F(format, value(o["o"]), value(o["n"]));

    /// <summary>The changed fields, joined with "; ".</summary>
    public static string Changes(JsonArray items) => string.Join("; ", items.Select(i =>
    {
        var o = i!.AsObject();
        var code = o["f"]!.GetValue<string>();
        return FieldMap.TryGetValue(code, out var t) ? t(o) : throw new AuditParamException("f=" + code);
    }));

    internal static string Plain(JsonNode? n) => n switch
    {
        null => "",
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonValue v when v.TryGetValue<bool>(out var b) => b ? "True" : "False",
        JsonValue v => v.ToJsonString(),
        _ => n.ToJsonString()
    };

    internal static IReadOnlyList<string> Strings(JsonNode? n) => n is JsonArray a ? a.Select(Plain).ToList() : new List<string>();

    internal static bool Bool(JsonNode? n) => n!.GetValue<bool>();

    internal static int Int(JsonNode? n) => n!.GetValue<int>();
}

/// <summary>
/// What the tab Auditlog shows of one audit line: Who, Action and Details as text. A line with a key is
/// made into Dutch here; an old line (Dutch text, from before the keys) is shown as it is. A line that cannot be shown
/// (unknown key, unreadable JSON, missing parameter) is shown with its stored values and reported as a problem.
/// </summary>
public static class AuditView
{
    public static (string Who, string Action, string Details) Show(AuditEntry e) => Show(e, out _);

    public static (string Who, string Action, string Details) Show(AuditEntry e, out bool problem)
    {
        problem = false;
        var who = AuditWho.Display(e.Who);
        if (!AuditKeys.LooksLikeKey(e.Action)) return (who, e.Action, e.Details);
        try
        {
            var p = e.Details.Length == 0 ? new JsonObject() : JsonNode.Parse(e.Details)!.AsObject();
            var (action, details) = AuditTexts.Render(e.Action, new AuditParams(p));
            return (who, action, details);
        }
        catch (Exception x) when (x is KeyNotFoundException or AuditParamException or JsonException or InvalidOperationException or FormatException or ArgumentException or NullReferenceException)
        {
            problem = true;
            return (who, e.Action, e.Details);
        }
    }
}
