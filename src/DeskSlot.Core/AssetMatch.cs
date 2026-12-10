using System.Text.RegularExpressions;

namespace DeskSlot.Core;

/// <summary>An asset that makes a Soort of a service fit: its id (as TOPdesk shows it), the template and the date that counted.</summary>
/// <param name="FromYear">True: the date is 31 December of the year in the asset id (no purchase date, the fallback is on).</param>
/// <param name="TemplateName">The name of the Soort as stored with the service (tab Middelen), for the appointment.</param>
public sealed record MatchedAsset(string Name, string TemplateId, DateOnly Date, bool FromYear, string TemplateName = "");

/// <summary>One tile before the filter: the service, its Soorten and what the filter needs to know about it.</summary>
/// <param name="AlwaysAllowed">An active personal exception "altijd toelaten": the filter never removes the tile.</param>
/// <param name="Allowed">The user has access (a tile without access is only shown with an explanation).</param>
public sealed record FilterCandidate(int ServiceId, IReadOnlyList<ServiceAssetType> Types, bool ShowWhenCombined, bool AlwaysAllowed, bool Allowed);

/// <summary>The outcome: the services whose tile goes away, and per fitting service the assets that made it fit.</summary>
public sealed record FilterOutcome(IReadOnlySet<int> Removed, IReadOnlyDictionary<int, IReadOnlyList<MatchedAsset>> Assets);

/// <summary>
/// The rules of the TOPdesk filter on the tiles, without a database or TOPdesk:
/// (1) per Soort the oldest asset of that template counts (the oldest date);
/// (2) the date is the purchase date, first converted from UTC to the time zone of the app (TOPdesk gives UTC
///     without a Z); without it, and with the fallback on, 31 December of the year in the asset id (the two digits after
///     the first letter); otherwise the asset does not count;
/// (3) a Soort fits when that date is from "from" (empty: no lower bound) up to and including "until";
/// (4) a combined service (two or more Soorten) fits only when every Soort fits;
/// (5) the most specific service wins: when a combined service fits, the services whose Soorten all are in it go away,
///     unless "Ook tonen als een gecombineerde dienst past" is on;
/// (6) with a running appointment for such a single service, the combined tile does not show;
/// (7) an active personal exception "altijd toelaten" goes before all of this: such a tile never goes
///     away (not when its Soorten do not fit, not because of a combination, not because of a running appointment).
/// A service without Soorten is never touched; a service with a running appointment of the user keeps its tile (the
/// appointment can still be moved or cancelled from it).
/// </summary>
public static partial class AssetMatch
{
    /// <summary>The year in an asset id: the two digits after the first letter (G22759 is 2022); null when not there.</summary>
    public static int? YearFromName(string name)
    {
        var m = IdYear().Match(name ?? "");
        return m.Success ? 2000 + int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    /// <summary>The date that counts for an asset (rule 2); null: the asset does not count.</summary>
    public static (DateOnly Date, bool FromYear)? DateOf(AssetItem asset, TimeZoneInfo zone, bool yearFallback)
    {
        if (asset.PurchasedUtc is { } utc)
            return (DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone)), false);
        if (yearFallback && YearFromName(asset.Name) is { } year) return (new DateOnly(year, 12, 31), true);
        return null;
    }

    /// <summary>The oldest asset of this template (rule 1); null when there is none with a date.</summary>
    public static MatchedAsset? Oldest(IEnumerable<AssetItem> assets, string templateId, TimeZoneInfo zone, bool yearFallback) =>
        assets.Where(a => string.Equals(a.TemplateId, templateId, StringComparison.OrdinalIgnoreCase))
            .Select(a => (Asset: a, Date: DateOf(a, zone, yearFallback)))
            .Where(x => x.Date is not null)
            .OrderBy(x => x.Date!.Value.Date).ThenBy(x => x.Asset.Name, StringComparer.Ordinal)
            .Select(x => new MatchedAsset(x.Asset.Name, x.Asset.TemplateId, x.Date!.Value.Date, x.Date.Value.FromYear))
            .FirstOrDefault();

    /// <summary>Rule 3: the date within from (or no lower bound) and until, both days included.</summary>
    public static bool Fits(ServiceAssetType type, DateOnly date) => (type.PurchasedFrom is not { } from || date >= from) && date <= type.PurchasedUntil;

    /// <summary>Rules 1 to 4 for one service: the assets that make every Soort fit, or null when one does not fit.</summary>
    public static IReadOnlyList<MatchedAsset>? Match(IReadOnlyList<ServiceAssetType> types, IReadOnlyList<AssetItem> assets, TimeZoneInfo zone, bool yearFallback)
    {
        var list = new List<MatchedAsset>();
        foreach (var t in types)
        {
            if (Oldest(assets, t.TemplateId, zone, yearFallback) is not { } a || !Fits(t, a.Date)) return null;
            list.Add(a with { TemplateName = t.TemplateName });
        }
        return list;
    }

    private static HashSet<string> Set(FilterCandidate c) => c.Types.Select(t => t.TemplateId).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>All rules for the tiles of one user. <paramref name="running"/>: services with an appointment that has not ended.</summary>
    public static FilterOutcome Apply(IReadOnlyList<FilterCandidate> tiles, IReadOnlyList<AssetItem> assets, IReadOnlySet<int> running, TimeZoneInfo zone, bool yearFallback)
    {
        var removed = new HashSet<int>();
        var matched = new Dictionary<int, IReadOnlyList<MatchedAsset>>();
        foreach (var t in tiles.Where(t => t.Types.Count > 0))
        {
            if (Match(t.Types, assets, zone, yearFallback) is { } m) matched[t.ServiceId] = m;
            // A running appointment keeps its tile: the user can still open it to move or cancel it (moving is allowed).
            else if (!t.AlwaysAllowed && !running.Contains(t.ServiceId)) removed.Add(t.ServiceId);
        }
        var sets = tiles.ToDictionary(t => t.ServiceId, Set);
        foreach (var c in tiles.Where(t => sets[t.ServiceId].Count >= 2 && t.Allowed && matched.ContainsKey(t.ServiceId)))
        {
            var mine = sets[c.ServiceId];
            var singles = tiles.Where(s => s.ServiceId != c.ServiceId && sets[s.ServiceId].Count > 0 && sets[s.ServiceId].Count < mine.Count && sets[s.ServiceId].IsSubsetOf(mine)).ToList();
            // Rule 6: with a running single appointment the combined tile does not show (and so removes nothing).
            if (singles.Any(s => running.Contains(s.ServiceId)))
            {
                if (!c.AlwaysAllowed) removed.Add(c.ServiceId);
                continue;
            }
            // Rule 5: the most specific service wins.
            foreach (var s in singles.Where(s => !s.ShowWhenCombined && !s.AlwaysAllowed && !running.Contains(s.ServiceId))) removed.Add(s.ServiceId);
        }
        foreach (var id in removed) matched.Remove(id);
        return new FilterOutcome(removed, matched);
    }

    [GeneratedRegex(@"^[A-Za-z]([0-9]{2})")]
    private static partial Regex IdYear();
}
