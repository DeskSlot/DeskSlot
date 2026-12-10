namespace DeskSlot.Core;

/// <summary>One tile after the TOPdesk filter: the service, its access, and the own assets that made it fit (empty without Soorten).</summary>
public sealed record TileChoice(Service Service, AccessDecision Access, IReadOnlyList<MatchedAsset> Assets);

/// <summary>
/// The one decision which tiles a person sees (39 and 99), without a database: the access per service,
/// which tiles are shown, and the TOPdesk filter on them. BookingService uses it for the start page (with the data of
/// one signed-in user) and the invitation campaign for many persons at once, with the data read once.
/// A change to the rules of the tiles is made here, so both stay the same.
/// </summary>
public static class TileDecision
{
    /// <summary>
    /// The access of these open services for one person: an active personal exception first, then the rules
    /// with the attributes. A service without rules and without exception is open to everyone.
    /// </summary>
    /// <param name="active">Per service id the active personal exception of this person, or null.</param>
    public static Dictionary<int, AccessDecision> Access(IReadOnlyCollection<Service> services, IReadOnlyList<ServiceAccessRule> rules,
        IReadOnlyDictionary<int, PersonalAccess?> active, IReadOnlyDictionary<string, AttributeValue> values, string separator)
    {
        var result = services.ToDictionary(s => s.Id, _ => AccessDecision.Everyone);
        foreach (var svc in services)
        {
            var own = rules.Where(r => r.ServiceId == svc.Id).ToList();
            var personal = active.TryGetValue(svc.Id, out var p) ? p : null;
            if (own.Count == 0 && personal is null) continue;
            result[svc.Id] = AccessEvaluator.Evaluate(own, personal, values, separator);
        }
        return result;
    }

    /// <summary>A tile is shown with access, when the service shows it without access, and always when undecided (the user learns why).</summary>
    public static bool IsShown(Service service, AccessDecision access) =>
        access.Allowed || service.ShowWithoutAccess || access.Reason == AccessReason.Undecided;

    /// <summary>
    /// The TOPdesk filter on the shown tiles (<see cref="AssetMatch"/>): which stay, with their own assets. Filtered: the
    /// filter left at least one tile out.
    /// </summary>
    /// <param name="running">The services with a running appointment of this person (Booked, not yet ended).</param>
    public static (List<TileChoice> Kept, bool Filtered) Filter(IReadOnlyList<(Service Service, AccessDecision Access)> tiles,
        IReadOnlyList<ServiceAssetType> types, IReadOnlyList<AssetItem> assets, IReadOnlySet<int> running, TimeZoneInfo zone, bool yearFallback)
    {
        var candidates = tiles.Select(t => new FilterCandidate(t.Service.Id,
            types.Where(x => x.ServiceId == t.Service.Id).OrderBy(x => x.SortOrder).ToList(), t.Service.ShowWhenCombined,
            t.Access.Reason == AccessReason.PersonalAllow, t.Access.Allowed)).ToList();
        var outcome = AssetMatch.Apply(candidates, assets, running, zone, yearFallback);
        var kept = tiles.Where(t => !outcome.Removed.Contains(t.Service.Id))
            .Select(t => new TileChoice(t.Service, t.Access, outcome.Assets.TryGetValue(t.Service.Id, out var a) ? a : Array.Empty<MatchedAsset>()))
            .ToList();
        return (kept, outcome.Removed.Count > 0);
    }
}
