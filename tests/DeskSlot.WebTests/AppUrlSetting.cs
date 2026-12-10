using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>Sets the web address of the app where it lives now, the general settings (PortalSettings).</summary>
internal static class AppUrlSetting
{
    public static async Task SetAsync(AppFactory app, string url)
    {
        var settings = app.Services.GetRequiredService<PortalSettings>();
        var o = await settings.GetAsync();
        o.AppUrl = url;
        // No admin address here; the IP ranges of the test app are not changed by this call.
        var r = await settings.SaveAsync(o, settings.TimeZoneId, "test", null, confirmSelfExclusion: true, otherAdminLoginAvailable: false);
        Assert.True(r.Ok, string.Join(" ", r.Errors));
    }
}
