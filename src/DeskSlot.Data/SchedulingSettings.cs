using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using DeskSlot.Core;

namespace DeskSlot.Data;

/// <summary>
/// Rules for slots and capacity. On first start the initial values are stored once (from appsettings.json if still
/// present, otherwise neutral defaults); after that the database leads and changes apply without restart.
/// The time zone belongs here but is edited on the Settings tab (PortalSettings), so saving the rules keeps it.
/// </summary>
public class SchedulingSettings : ISchedulingOptionsProvider
{
    internal const string KeyName = "scheduling";
    private readonly IDbContextFactory<AppDbContext> _factory;
    private volatile SchedulingOptions _current;

    public SchedulingSettings(IDbContextFactory<AppDbContext> factory, IOptions<SchedulingOptions> defaults)
    {
        _factory = factory;
        _current = defaults.Value;
        Reload();
    }

    public SchedulingOptions Current => _current;

    public void Reload()
    {
        using var db = _factory.CreateDbContext();
        var o = Read(db.Settings.Find(KeyName));
        if (o != null) _current = o;
    }

    /// <summary>Stores the initial values once if nothing is stored yet. True if that happened now.</summary>
    public async Task<bool> EnsureStoredAsync(string source)
    {
        await using var db = await _factory.CreateDbContextAsync();
        if (await db.Settings.FindAsync(KeyName) != null) return false;
        db.Settings.Add(new Setting { Key = KeyName, Value = JsonSerializer.Serialize(_current) });
        Audit.Add(db, AuditWho.System, AuditEvents.RulesInitial(source, _current.TimeZoneId, _current.Capacity));
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<List<CapacityOverride>> GetOverridesAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.CapacityOverrides.AsNoTracking().OrderBy(o => o.Id).ToListAsync();
    }

    /// <summary>Saves rules and overrides in one go (all or nothing) with an audit line.</summary>
    public async Task SaveAsync(SchedulingOptions options, IEnumerable<CapacityOverride> overrides, string who)
    {
        var fresh = overrides.Select(o => new CapacityOverride
        {
            Date = o.Date, Weekday = o.Weekday, ValidFrom = o.ValidFrom, ValidUntil = o.ValidUntil,
            From = o.From, To = o.To, Places = o.Places, Reason = o.Reason
        }).ToList();

        await using var db = await _factory.CreateDbContextAsync();
        var s = await db.Settings.FindAsync(KeyName);
        var old = Read(s) ?? _current;
        options.TimeZoneId = old.TimeZoneId;   // the time zone is edited on the Settings tab
        var json = JsonSerializer.Serialize(options);
        if (s is null) db.Settings.Add(new Setting { Key = KeyName, Value = json });
        else s.Value = json;

        var before = await db.CapacityOverrides.OrderBy(o => o.Id).ToListAsync();
        db.CapacityOverrides.RemoveRange(before);
        db.CapacityOverrides.AddRange(fresh);
        // Only the changed fields with old and new; nothing changed: no audit line.
        var changes = SchedulingAudit.Describe(old, options, before, fresh);
        if (changes.Count > 0) Audit.Add(db, who, AuditEvents.RulesChanged(changes));
        await db.SaveChangesAsync();
        _current = options;
    }

    /// <summary>Sets the time zone within the caller's transaction; call Reload() afterwards.</summary>
    internal void StageTimeZone(AppDbContext db, Setting? row, string timeZoneId)
    {
        var o = Read(row) ?? Clone(_current);
        o.TimeZoneId = timeZoneId;
        var json = JsonSerializer.Serialize(o);
        if (row is null) db.Settings.Add(new Setting { Key = KeyName, Value = json });
        else row.Value = json;
    }

    private static SchedulingOptions? Read(Setting? s) => s is null ? null : JsonSerializer.Deserialize<SchedulingOptions>(s.Value);
    private static SchedulingOptions Clone(SchedulingOptions o) => JsonSerializer.Deserialize<SchedulingOptions>(JsonSerializer.Serialize(o))!;
}
