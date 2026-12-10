using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DeskSlot.Core;

/// <summary>
/// One audit line before it is stored: a fixed key (<see cref="AuditKeys"/>, stored in Action) and its
/// parameters (stored as JSON in Details). Only the values that the Dutch text used to contain; never more.
/// The text itself is made when the line is shown (<see cref="AuditTexts"/>).
/// </summary>
public sealed class AuditEvent
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public string Key { get; }
    public JsonObject Params { get; }

    public AuditEvent(string key, JsonObject? parameters = null)
    {
        if (!AuditKeys.IsKnown(key)) throw new ArgumentException($"Unknown audit key: {key}", nameof(key));
        Key = key;
        Params = parameters ?? new JsonObject();
    }

    public static AuditEvent Of(string key, params (string Name, object? Value)[] values)
    {
        var p = new JsonObject();
        foreach (var (name, value) in values) p[name] = Node(value);
        return new AuditEvent(key, p);
    }

    /// <summary>What is stored in Details: the parameters as JSON, or empty when there are none.</summary>
    public string Details => Params.Count == 0 ? "" : Params.ToJsonString(Json);

    /// <summary>The Dutch details, as the tab shows them (also for the result of a save or a command).</summary>
    public string Text => AuditTexts.Render(Key, new AuditParams(Params)).Details;

    public static JsonNode? Node(object? value) => value switch
    {
        null => null,
        JsonNode n => n.Parent is null ? n : n.DeepClone(),
        string s => JsonValue.Create(s),
        bool b => JsonValue.Create(b),
        int i => JsonValue.Create(i),
        long l => JsonValue.Create(l),
        double d => JsonValue.Create(d),
        Guid g => JsonValue.Create(g.ToString("D")),
        DateOnly d => JsonValue.Create(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        Enum e => JsonValue.Create(e.ToString()),
        IEnumerable<string> list => new JsonArray(list.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()),
        IEnumerable<int> list => new JsonArray(list.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()),
        IEnumerable<Guid> list => new JsonArray(list.Select(x => (JsonNode?)JsonValue.Create(x.ToString("D"))).ToArray()),
        _ => throw new ArgumentException($"Unsupported audit value: {value.GetType().Name}")
    };
}

/// <summary>A list of changed fields ("field: old → new"), stored as [{"f":…,"o":…,"n":…}].</summary>
public sealed class AuditChanges
{
    private readonly JsonArray _items = new();

    public int Count => _items.Count;
    public JsonArray Node => _items;

    /// <summary>Adds the change when old and new differ.</summary>
    public AuditChanges Set<T>(string field, T old, T @new)
    {
        if (!EqualityComparer<T>.Default.Equals(old, @new)) Change(field, old, @new);
        return this;
    }

    /// <summary>Adds the change without comparing (the caller compared, for example two lists).</summary>
    public AuditChanges Change(string field, object? old, object? @new)
    {
        _items.Add(new JsonObject { ["f"] = field, ["o"] = AuditEvent.Node(old), ["n"] = AuditEvent.Node(@new) });
        return this;
    }

    /// <summary>A field with one value instead of old and new (for example the address in a warning).</summary>
    public AuditChanges Value(string field, object? value)
    {
        _items.Add(new JsonObject { ["f"] = field, ["v"] = AuditEvent.Node(value) });
        return this;
    }

    /// <summary>A field that only says something happened, optionally with a number ("onderwerp: gewijzigd").</summary>
    public AuditChanges Note(string field, int? count = null)
    {
        var o = new JsonObject { ["f"] = field };
        if (count is { } c) o["c"] = c;
        _items.Add(o);
        return this;
    }
}

/// <summary>The parameters of a stored line, read for the text. A missing required value throws <see cref="AuditParamException"/>.</summary>
public sealed class AuditParams
{
    private readonly JsonObject _o;
    public AuditParams(JsonObject o) => _o = o;

    public bool Has(string name) => _o.ContainsKey(name) && _o[name] is not null;

    private JsonNode Need(string name) => _o.TryGetPropertyValue(name, out var n) && n is not null ? n : throw new AuditParamException(name);

    public string S(string name) => Need(name) is JsonValue v && v.TryGetValue<string>(out var s) ? s : Need(name).ToJsonString();
    public string? OptS(string name) => Has(name) ? S(name) : null;
    public int I(string name) => Need(name).GetValue<int>();
    public long L(string name) => Need(name).GetValue<long>();
    public double D(string name) => Need(name).GetValue<double>();
    public bool B(string name) => Need(name).GetValue<bool>();
    public IReadOnlyList<string> List(string name) => Need(name).AsArray().Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s : x?.ToJsonString() ?? "").ToList();
    public JsonArray Array(string name) => Need(name).AsArray();
    public JsonNode Node(string name) => Need(name);
}

public sealed class AuditParamException(string name) : Exception($"Missing audit parameter: {name}");
