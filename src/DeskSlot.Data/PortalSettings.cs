using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data;

public record PortalSaveResult(bool Ok, List<string> Errors, bool ExcludesSelf = false, string Changes = "");

/// <summary>
/// Settings tab (local login, IP restriction, organisation name; time zone via SchedulingSettings), stored as JSON
/// under the Settings key "portal". Always read from the database, never cached, so a change applies at once,
/// also when it comes from outside the running app (the --reset-ip-restriction command).
/// </summary>
public class PortalSettings : IAppUrlProvider
{
    internal const string KeyName = "portal";
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly SchedulingSettings _scheduling;
    private readonly PortalOptions _initial;

    /// <param name="initial">Value until something is stored (from appsettings.json or the defaults).</param>
    public PortalSettings(IDbContextFactory<AppDbContext> factory, SchedulingSettings scheduling, PortalOptions initial)
    {
        _factory = factory;
        _scheduling = scheduling;
        _initial = initial;
    }

    public async Task<PortalOptions> GetAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return Read(await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == KeyName)) ?? _initial.Copy();
    }

    public string TimeZoneId => _scheduling.Current.TimeZoneId;

    /// <summary>The web address of the app, the one source for every mail and preview.</summary>
    public async Task<string> GetAppUrlAsync() => (await GetAsync()).AppUrl ?? "";

    /// <summary>
    /// Once after an update: a web address still stored in the settings of the calendar link (the key
    /// "AppUrl" in the JSON of Settings "calendar", in older versions) moves to these settings, with an audit line with
    /// its source. The key is removed from the calendar JSON in the same transaction, so this happens only once. Already
    /// a web address here: that one stays (the calendar value is only removed). Unreadable JSON is left alone. Returns
    /// the moved address, or null when nothing moved.
    /// </summary>
    public async Task<string?> MoveAppUrlFromCalendarAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        var calendar = await db.Settings.FindAsync(CalendarSettings.KeyName);
        if (calendar is null) return null;
        System.Text.Json.Nodes.JsonObject? json;
        try { json = System.Text.Json.Nodes.JsonNode.Parse(calendar.Value) as System.Text.Json.Nodes.JsonObject; }
        catch (JsonException) { return null; }
        if (json is null || !json.TryGetPropertyValue("AppUrl", out var node)) return null;

        var value = (node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : "").Trim();
        if (AppUrlRules.Check(value) is null) value = AppUrlRules.Normalize(value);
        json.Remove("AppUrl");
        calendar.Value = json.ToJsonString();

        var row = await db.Settings.FindAsync(KeyName);
        var current = Read(row) ?? _initial.Copy();
        string? moved = null;
        if (value.Length > 0 && string.IsNullOrEmpty(current.AppUrl))
        {
            current.AppUrl = value;
            var text = JsonSerializer.Serialize(current);
            if (row is null) db.Settings.Add(new Setting { Key = KeyName, Value = text });
            else row.Value = text;
            Audit.Add(db, AuditWho.System, AuditEvents.SettingsAppUrlMoved(AuditSources.Calendar, value));
            moved = value;
        }
        await db.SaveChangesAsync();
        return moved;
    }

    /// <summary>Stores the initial values once if nothing is stored yet. True if that happened now.</summary>
    public async Task<bool> EnsureStoredAsync(string source)
    {
        await using var db = await _factory.CreateDbContextAsync();
        if (await db.Settings.FindAsync(KeyName) != null) return false;
        db.Settings.Add(new Setting { Key = KeyName, Value = JsonSerializer.Serialize(_initial) });
        Audit.Add(db, AuditWho.System, AuditEvents.SettingsInitial(source, _initial.LocalLoginEnabled, _initial.AllowedRanges, _initial.OrganizationName));
        await db.SaveChangesAsync();
        return true;
    }

    /// <summary>
    /// May someone log in locally (or keep using a local session) from this address?
    /// Null if allowed, otherwise "LocalLoginDisabled" or "IpNotAllowed".
    /// </summary>
    public async Task<string?> CheckLocalLoginAsync(IPAddress? ip)
    {
        var o = await GetAsync();
        if (!o.LocalLoginEnabled) return "LocalLoginDisabled";
        return IpRange.IsAllowed(ip, o.AllowedRanges) ? null : "IpNotAllowed";
    }

    /// <summary>
    /// Cleans, validates and saves, with an audit line of old and new values. If the new ranges exclude the admin's own
    /// address, nothing is saved without <paramref name="confirmSelfExclusion"/>; ExcludesSelf is then true.
    /// </summary>
    /// <param name="otherAdminLoginAvailable">Can admins log in another way (ADFS)? Always false for now.</param>
    public async Task<PortalSaveResult> SaveAsync(PortalOptions input, string timeZoneId, string who, IPAddress? adminIp,
        bool confirmSelfExclusion, bool otherAdminLoginAvailable)
    {
        var clean = new PortalOptions
        {
            LocalLoginEnabled = input.LocalLoginEnabled,
            AllowedRanges = IpRange.Normalize(input.AllowedRanges),
            OrganizationName = PlainText.Clean(input.OrganizationName),
            AppUrl = AppUrlRules.Check(input.AppUrl) is null ? AppUrlRules.Normalize(input.AppUrl) : (input.AppUrl ?? "").Trim()
        };
        var errors = PortalOptionsValidator.Validate(clean, timeZoneId, otherAdminLoginAvailable);
        if (errors.Count > 0) return new PortalSaveResult(false, errors);

        var excludesSelf = PortalOptionsValidator.ExcludesAddress(adminIp, clean.AllowedRanges);
        if (excludesSelf && !confirmSelfExclusion) return new PortalSaveResult(false, new List<string>(), ExcludesSelf: true);

        await using var db = await _factory.CreateDbContextAsync();
        var row = await db.Settings.FindAsync(KeyName);
        var old = Read(row) ?? _initial.Copy();
        var oldZone = _scheduling.Current.TimeZoneId;
        var zoneChanged = !TimeZoneHelper.SameZone(oldZone, timeZoneId);

        var changes = new AuditChanges().Set(AuditSettingsFields.LocalLogin, old.LocalLoginEnabled, clean.LocalLoginEnabled);
        if (!old.AllowedRanges.SequenceEqual(clean.AllowedRanges)) changes.Change(AuditSettingsFields.Ranges, old.AllowedRanges, clean.AllowedRanges);
        changes.Set(AuditSettingsFields.Organization, old.OrganizationName, clean.OrganizationName);
        changes.Set(AuditSettingsFields.AppUrl, old.AppUrl, clean.AppUrl);
        if (zoneChanged) changes.Change(AuditSettingsFields.TimeZone, oldZone, TimeZoneHelper.Canonical(timeZoneId));
        if (changes.Count == 0) return new PortalSaveResult(true, new List<string>(), excludesSelf, "geen wijzigingen");

        var json = JsonSerializer.Serialize(clean);
        if (row is null) db.Settings.Add(new Setting { Key = KeyName, Value = json });
        else row.Value = json;
        if (zoneChanged) _scheduling.StageTimeZone(db, await db.Settings.FindAsync(SchedulingSettings.KeyName), TimeZoneHelper.Canonical(timeZoneId)!);

        if (excludesSelf) changes.Value(AuditSettingsFields.ExcludesSelf, adminIp?.ToString() ?? "");
        var e = AuditEvents.SettingsChanged(changes);
        var details = e.Text;
        Audit.Add(db, who, e);
        await db.SaveChangesAsync();
        if (zoneChanged) _scheduling.Reload();
        return new PortalSaveResult(true, new List<string>(), excludesSelf, details);
    }

    /// <summary>
    /// Emergency command: no IP restriction (0.0.0.0) and local login on. Works directly on the database, also while the
    /// app is running. Returns a (Dutch) description of the change.
    /// </summary>
    public async Task<string> ResetIpRestrictionAsync(string source)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var row = await db.Settings.FindAsync(KeyName);
        var old = Read(row) ?? _initial.Copy();
        var fresh = old.Copy();
        fresh.AllowedRanges = new List<string> { "0.0.0.0" };
        fresh.LocalLoginEnabled = true;

        var json = JsonSerializer.Serialize(fresh);
        if (row is null) db.Settings.Add(new Setting { Key = KeyName, Value = json });
        else row.Value = json;
        var e = AuditEvents.IpReset(new AuditChanges().Change(AuditSettingsFields.Ranges, old.AllowedRanges, fresh.AllowedRanges)
            .Set(AuditSettingsFields.LocalLogin, old.LocalLoginEnabled, true));
        var details = e.Text;
        Audit.Add(db, source, e);
        await db.SaveChangesAsync();
        return details;
    }

    /// <summary>
    /// Command --set-ip-restriction: sets the IP ranges for local login, checked like the Settings tab. Refuses a value
    /// without restriction (that is --reset-ip-restriction). An unchanged value writes no audit line. Errors in Dutch.
    /// </summary>
    public async Task<PortalSaveResult> SetIpRestrictionAsync(IReadOnlyList<string> ranges, string source)
    {
        var clean = IpRange.Normalize(ranges);
        var errors = PortalOptionsValidator.ValidateRanges(clean);
        if (errors.Count == 0 && IpRange.IsUnrestricted(clean)) errors.Add(IpRestrictionTexts.Unrestricted);
        if (errors.Count > 0) return new PortalSaveResult(false, errors);

        await using var db = await _factory.CreateDbContextAsync();
        var row = await db.Settings.FindAsync(KeyName);
        var old = Read(row) ?? _initial.Copy();
        if (old.AllowedRanges.SequenceEqual(clean)) return new PortalSaveResult(true, new List<string>(), Changes: "");

        var fresh = old.Copy();
        fresh.AllowedRanges = clean;
        var json = JsonSerializer.Serialize(fresh);
        if (row is null) db.Settings.Add(new Setting { Key = KeyName, Value = json });
        else row.Value = json;
        var e = AuditEvents.IpSet(new AuditChanges().Change(AuditSettingsFields.Ranges, old.AllowedRanges, clean));
        var details = e.Text;
        Audit.Add(db, source, e);
        await db.SaveChangesAsync();
        return new PortalSaveResult(true, new List<string>(), Changes: details);
    }

    /// <summary>Ranges as one line for the commands ("(geen, ...)" when empty).</summary>
    public static string RangesText(IReadOnlyList<string> ranges) =>
        ranges.Count == 0 ? IpRestrictionTexts.NoRanges : string.Join(", ", ranges);

    private static PortalOptions? Read(Setting? s) => s is null ? null : JsonSerializer.Deserialize<PortalOptions>(s.Value);
    private static string OnOff(bool b) => b ? "aan" : "uit";
    private static string Ranges(List<string> r) => r.Count == 0 ? "(leeg)" : string.Join(", ", r);
}
