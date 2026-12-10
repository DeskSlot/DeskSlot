using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Backups;
using DeskSlot.Data.Retention;

namespace DeskSlot.Web;

/// <summary>
/// The page "Gegevensoverzicht" in admin: the data inventory from DataInventory with the
/// values of the settings at this moment. Admins only (the /api/admin group); reads nothing from the tables with personal
/// data, only settings.
/// </summary>
public static class PrivacyApi
{
    public static void Map(RouteGroupBuilder admin)
    {
        admin.MapGet("/privacy", async (RetentionSettings retention, BackupSettings backup, CalendarSettings calendar,
            SchedulingSettings scheduling, SsoRuntime sso) => Results.Ok(DataInventory.Build(await ValuesAsync(retention, backup, calendar, scheduling, sso))));
    }

    public static async Task<InventoryValues> ValuesAsync(RetentionSettings retention, BackupSettings backup, CalendarSettings calendar,
        SchedulingSettings scheduling, SsoRuntime sso)
    {
        var r = await retention.GetAsync();
        var b = await backup.GetAsync();
        var c = await calendar.GetAsync();
        var s = sso.Settings;
        return new InventoryValues(r.Months, r.AuditMonths, r.Enabled, r.Time, b.DailyRetentionDays, b.CopyRetentionDays, b.Enabled,
            s.SessionHours, s.EffectivePrivilegedHours, s.IdleMinutes, scheduling.Current.HoldMinutes, c.Enabled, RetentionRules.CampaignPeriod(r));
    }
}
