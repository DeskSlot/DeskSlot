using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeskSlot.Core;

/// <summary>
/// One asset of an appointment: the Soort (the name of the template in TOPdesk, as
/// stored with the service on the tab Middelen) and the asset id. Nothing else: no purchase date, no other fields.
/// </summary>
public sealed record BookedAsset(string Type, string Id);

/// <summary>
/// The assets stored with an appointment (column <c>Reservations.Assets</c>): at booking the assets that made the tile
/// fit, taken over when the appointment is moved, cleared at the anonymisation. Stored as a small JSON list; reading is
/// tolerant (anything that is not such a list counts as no assets). The sentences are in one place.
/// </summary>
public static class BookedAssets
{
    /// <summary>At most this many assets per appointment (a service has at most 10 Soorten, one asset each).</summary>
    public const int MaxCount = 10;
    /// <summary>At most this many characters per Soort and per asset id; longer is cut off.</summary>
    public const int MaxLength = 100;

    // Stored as [{"type":"Laptop","id":"W22007"}].
    private sealed record Row([property: JsonPropertyName("type")] string T, [property: JsonPropertyName("id")] string I);

    /// <summary>The value for the column; null when there are no assets.</summary>
    public static string? Serialize(IEnumerable<BookedAsset>? assets)
    {
        var list = Clean(assets);
        return list.Count == 0 ? null : JsonSerializer.Serialize(list.Select(a => new Row(a.Type, a.Id)));
    }

    /// <summary>The assets in the column; empty when there are none or the value is not readable.</summary>
    public static IReadOnlyList<BookedAsset> Parse(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return Array.Empty<BookedAsset>();
        try
        {
            var rows = JsonSerializer.Deserialize<List<Row>>(stored);
            return Clean(rows?.Where(r => r is not null).Select(r => new BookedAsset(r.T ?? "", r.I ?? "")));
        }
        catch (JsonException) { return Array.Empty<BookedAsset>(); }
    }

    private static List<BookedAsset> Clean(IEnumerable<BookedAsset>? assets) =>
        (assets ?? Array.Empty<BookedAsset>())
            .Select(a => new BookedAsset(Cut(a.Type), Cut(a.Id)))
            .Where(a => a.Id.Length > 0)
            .Take(MaxCount).ToList();

    private static string Cut(string? s)
    {
        var t = string.Concat((s ?? "").Where(c => !char.IsControl(c))).Trim();
        return t.Length > MaxLength ? t[..MaxLength] : t;
    }

    /// <summary>One asset: "Laptop W22007", or only the id without a Soort.</summary>
    public static string Item(BookedAsset a) => a.Type.Length > 0 ? string.Format(CalendarTexts.Culture, BookedAssetTexts.Item, a.Type, a.Id) : a.Id;

    /// <summary>The list for a column (desk page, PDF): "Laptop W22007, Smartphone G20005"; empty without assets.</summary>
    public static string List(IReadOnlyList<BookedAsset> assets) => string.Join(BookedAssetTexts.Separator, assets.Select(Item));

    /// <summary>
    /// The sentence of {middelen} and of the confirmation page: "Neem mee: Laptop W22007 en Smartphone G20005.";
    /// empty without assets (then the paragraph with {middelen} is left out, as with {link}).
    /// </summary>
    public static string Sentence(IReadOnlyList<BookedAsset> assets) =>
        assets.Count == 0 ? "" : string.Format(CalendarTexts.Culture, BookedAssetTexts.Bring, Enumeration(assets));

    /// <summary>
    /// The plain list "Laptop W22007 en Smartphone G20005" ({middelen} in the mails of a campaign, and the
    /// subject "Kies een tijd voor de vervanging van: {middelen}"); empty without assets.
    /// </summary>
    public static string Enumeration(IReadOnlyList<BookedAsset> assets)
    {
        var items = assets.Select(Item).ToList();
        return items.Count switch
        {
            0 => "",
            1 => items[0],
            _ => string.Format(CalendarTexts.Culture, BookedAssetTexts.LastTwo, string.Join(BookedAssetTexts.Separator, items.Take(items.Count - 1)), items[^1])
        };
    }
}

/// <summary>
/// The texts of the assets of an appointment, in one place. The Soort is the name of the template in
/// TOPdesk, as it is: the sentence is a list after "Neem mee:", so it reads well with any name ("AV-middelen AV1234",
/// "Mini-PC M22001"); the screen has the same sentence in TILE_TXT in app.js.
/// </summary>
public static class BookedAssetTexts
{
    /// <summary>{0} = the list of assets.</summary>
    public const string Bring = "Neem mee: {0}.";
    /// <summary>{0} = the Soort, {1} = the asset id.</summary>
    public const string Item = "{0} {1}";
    public const string Separator = ", ";
    /// <summary>{0} = all assets but the last, {1} = the last.</summary>
    public const string LastTwo = "{0} en {1}";
    /// <summary>Test data of the previews (made up, never a real asset).</summary>
    public static readonly IReadOnlyList<BookedAsset> Preview = [new("Laptop", "W22001"), new("Smartphone", "G21001")];
}
