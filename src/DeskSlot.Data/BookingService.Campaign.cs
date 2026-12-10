using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data;

/// <summary>
/// The invitation campaign: everything the selection needs, read once from the database, with the same
/// meaning as for the tiles (open services, rules, Soorten, personal exceptions, running appointments, the users).
/// </summary>
public partial class BookingService
{
    /// <summary>The services that may be in a campaign: active and with Soorten (tab Middelen).</summary>
    public async Task<HashSet<int>> GetCampaignServiceIdsAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        var withTypes = await db.ServiceAssetTypes.AsNoTracking().Select(t => t.ServiceId).Distinct().ToListAsync();
        return (await db.Services.AsNoTracking().Where(s => s.Active && withTypes.Contains(s.Id)).Select(s => s.Id).ToListAsync()).ToHashSet();
    }

    /// <summary>The closed days of the desk (for the forecast of the send days).</summary>
    public IReadOnlySet<DateOnly> ClosedDates => Opt.GetClosedDates();

    public async Task<SelectionContext> GetSelectionContextAsync(IReadOnlySet<int> campaignServices, TopdeskFilterOptions filter, IReadOnlyCollection<string> allowedDomains)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var open = (await db.Services.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync()).Where(IsOpen).ToList();
        var ids = open.Select(s => s.Id).ToList();
        var rules = await db.ServiceAccessRules.AsNoTracking().Include(r => r.Conditions).Where(r => ids.Contains(r.ServiceId)).ToListAsync();
        var types = await db.ServiceAssetTypes.AsNoTracking().Where(t => ids.Contains(t.ServiceId)).ToListAsync();
        var personal = await db.PersonalAccess.AsNoTracking().Where(p => ids.Contains(p.ServiceId)).ToListAsync();
        var now = NowUtc;
        var running = (await db.Reservations.AsNoTracking().Where(r => r.Status == ReservationStatus.Booked && r.EndUtc > now)
                .Select(r => new { r.Sam, r.ServiceId }).ToListAsync())
            .GroupBy(r => r.Sam).ToDictionary(g => g.Key, g => (IReadOnlySet<int>)g.Select(x => x.ServiceId).ToHashSet());
        var users = await db.Users.AsNoTracking()
            .Select(u => new KnownUser(u.Id, u.Username, u.Email, u.Organization, u.Department, u.Blocked)).ToListAsync();
        var allowed = (await AccessSettings.ReadAllowedAsync(db));
        var separator = await AccessSettings.ReadSeparatorAsync(db);
        var fieldsSet = filter.OrganizationField.Length > 0 || filter.DepartmentField.Length > 0;
        return new SelectionContext(open, rules, types, personal, running, users, allowed, separator, campaignServices, allowedDomains,
            Zone, filter.YearFallback, Today, fieldsSet);
    }

    /// <summary>
    /// The outlook of the free places of a campaign: about how many appointments still fit up
    /// to the deadline (<see cref="CampaignRoom"/>), with the existing appointments of all services (they share the
    /// places) and the duration of each service weighted by <paramref name="perService"/> (service id → invited
    /// without an appointment).
    /// </summary>
    public async Task<int> GetCampaignRoomAsync(DateOnly deadline, IReadOnlyDictionary<int, int> perService)
    {
        if (CampaignRoom.Period(Today, deadline, Opt) is not { } period) return 0;
        await using var db = await _factory.CreateDbContextAsync();
        var from = StartOfDayUtc(period.From) - TimeSpan.FromMinutes(Math.Max(0, Opt.MarginMinutes));
        var to = StartOfDayUtc(period.To.AddDays(1));
        var occupied = (await db.Reservations.AsNoTracking()
                .Where(r => (r.Status == ReservationStatus.Booked || r.Status == ReservationStatus.Attended) && r.StartUtc < to && r.EndUtc > from)
                .Select(r => new { r.StartUtc, r.EndUtc }).ToListAsync())
            .Select(r => new Interval(r.StartUtc, r.EndUtc)).ToList();
        var ids = perService.Keys.ToList();
        var minutes = await db.Services.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.SlotMinutes);
        var weights = perService.Where(x => minutes.ContainsKey(x.Key)).Select(x => new RoomWeight(minutes[x.Key], x.Value)).ToList();
        return CampaignRoom.Estimate(Today, deadline, Opt, Zone, await LoadOverridesAsync(db), occupied, weights);
    }
}
