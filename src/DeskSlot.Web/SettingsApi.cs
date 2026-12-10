using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using DeskSlot.Core;

namespace DeskSlot.Web;

public record SettingsDto(bool LocalLogin, List<string>? IpRanges, string? OrganizationName, string? TimeZone, bool ConfirmSelfExclusion,
    string? AppUrl = null);

/// <summary>The version of this build and the running .NET runtime, read once from the assembly.</summary>
public static class AppVersionInfo
{
    public static AppVersion Current { get; } = AppVersion.From(
        typeof(AppVersionInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
        RuntimeInformation.FrameworkDescription);
}

/// <summary>Converts Settings tab data between screen and storage.</summary>
public static class SettingsMapper
{
    public static PortalOptions Parse(SettingsDto d) => new()
    {
        LocalLoginEnabled = d.LocalLogin,
        AllowedRanges = d.IpRanges ?? new List<string>(),
        OrganizationName = d.OrganizationName ?? "",
        AppUrl = d.AppUrl ?? ""
    };

    /// <param name="development">In Development no warning about a missing IP restriction (a VM or test setup).</param>
    /// <param name="requestHost">The host name the admin uses now, for the warning about another host name.</param>
    public static object ToDto(PortalOptions o, string timeZoneId, IPAddress? clientIp, bool development, string? requestHost) => new
    {
        localLogin = o.LocalLoginEnabled,
        // switching off requires another admin login method (ADFS); not available yet
        canDisableLocalLogin = false,
        ipRanges = o.AllowedRanges,
        noRestriction = IpRange.IsUnrestricted(o.AllowedRanges),
        // outside Development a clear warning: before going live the IP range of the admin network must be set
        warnNoRestriction = !development && IpRange.IsUnrestricted(o.AllowedRanges),
        organizationName = o.OrganizationName,
        timeZone = TimeZoneHelper.Canonical(timeZoneId) ?? timeZoneId,
        timeZones = TimeZoneHelper.Choices().Select(z => new { id = z.Id, name = z.Label }),
        clientIp = clientIp?.ToString(),
        clientIpAllowed = IpRange.IsAllowed(clientIp, o.AllowedRanges),
        maxRanges = PortalOptionsValidator.MaxRanges,
        maxNameLength = PortalOptionsValidator.MaxOrganizationName,
        // The web address of the app, with its example, the note when empty and the warning for another host.
        appUrl = o.AppUrl,
        appUrlExample = AppointmentTexts.AppUrlExample,
        appUrlMax = AppUrlRules.MaxLength,
        appUrlEmpty = o.AppUrl.Length == 0 ? AppointmentTexts.NoAppUrl : null,
        appUrlWarning = AppUrlRules.HostMismatch(o.AppUrl, requestHost),
        // only on this tab, so only for admins (the /api/admin group); from the built files, never from the internet
        version = new { app = AppVersionInfo.Current.Version, commit = AppVersionInfo.Current.Commit, runtime = AppVersionInfo.Current.Runtime }
    };
}
