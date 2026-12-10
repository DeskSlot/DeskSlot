using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data.Topdesk;

namespace DeskSlot.Data;

/// <summary>A tile after the TOPdesk filter, with the assets that made it fit (empty when not filtered or without Soorten).</summary>
public sealed record FilteredTile(Service Service, AccessDecision Access, IReadOnlyList<MatchedAsset> Assets);

/// <param name="Applied">The filter was on and TOPdesk knew the user (Found): the tiles are the filtered ones.</param>
/// <param name="Filtered">The filter left out at least one tile.</param>
public sealed record TileList(List<FilteredTile> Tiles, bool Applied, bool Filtered);

public partial class BookingService
{
    /// <summary>
    /// The tiles of the start page with the TOPdesk filter: (1) open and access, as
    /// <see cref="GetTilesAsync"/>; (2) the filter only when the main switch is on and TOPdesk found the user (with
    /// "person unknown", "no answer" or "not configured" everything stays); a service without Soorten and a service with
    /// an active personal exception "altijd toelaten" always stay; (3) then the combinations (<see cref="AssetMatch"/>).
    /// Only the tiles: IsBookableAsync, availability, slots, hold and book do not change, and existing appointments
    /// always stay (my-reservations). <paramref name="lookup"/> null: no filter (the filter is off, or "?all=1").
    /// <paramref name="evenWhenOff"/>: "Test een gebruiker", so an admin can try the filter before switching it on.
    /// </summary>
    public async Task<TileList> GetFilteredTilesAsync(AccessSubject? who, AssetLookup? lookup, bool evenWhenOff = false)
    {
        var tiles = await GetTilesAsync(who);
        TileList All() => new(tiles.Select(t => new FilteredTile(t.Service, t.Access, Array.Empty<MatchedAsset>())).ToList(), false, false);
        if (lookup is not { Outcome: AssetLookupOutcome.Found }) return All();

        await using var db = await _factory.CreateDbContextAsync();
        var filter = await TopdeskSettings.ReadFilterAsync(db);
        if (!filter.Enabled && !evenWhenOff) return All();
        var ids = tiles.Select(t => t.Service.Id).ToList();
        var types = await db.ServiceAssetTypes.AsNoTracking().Where(t => ids.Contains(t.ServiceId)).ToListAsync();
        var now = NowUtc;
        var key = who?.UserKey ?? "";
        var running = key.Length == 0 ? new HashSet<int>()
            : (await db.Reservations.AsNoTracking().Where(r => r.Sam == key && r.Status == ReservationStatus.Booked && r.EndUtc > now)
                .Select(r => r.ServiceId).Distinct().ToListAsync()).ToHashSet();

        // The one decision of the tiles (TileDecision in Core, also used by the invitation campaign).
        var (kept, filtered) = TileDecision.Filter(tiles.Select(t => (t.Service, t.Access)).ToList(), types, lookup.Assets, running, Zone, filter.YearFallback);
        return new TileList(kept.Select(k => new FilteredTile(k.Service, k.Access, k.Assets)).ToList(), true, filtered);
    }

    /// <summary>
    /// The assets to store with a new appointment for this service: those of its tile after the filter, as
    /// Soort and asset id (<see cref="BookedAssets"/>); null when the filter is off, not applied or the tile has none.
    /// </summary>
    public async Task<string?> FittingAssetsAsync(int serviceId, AccessSubject? who, AssetLookup lookup)
    {
        var list = await GetFilteredTilesAsync(who, lookup);
        if (!list.Applied || list.Tiles.FirstOrDefault(t => t.Service.Id == serviceId) is not { } tile) return null;
        return BookedAssets.Serialize(tile.Assets.Select(a => new BookedAsset(a.TemplateName, a.Name)));
    }
}
