using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json.Nodes;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>The version of the app and the .NET runtime on the tab Instellingen, only for admins.</summary>
[Collection(WebCollection.Name)]
public class VersionTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public VersionTests(DevelopmentApp app) => _app = app;

    [Fact]
    public async Task An_admin_sees_the_version_of_the_built_file_and_the_runtime()
    {
        var admin = await Desk.LoginAsync(_app, "versiebeheer", Roles.Admin);
        var settings = (await (await admin.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/settings", address: Desk.Address))).Content.ReadFromJsonAsync<JsonObject>())!;
        var version = settings["version"]!;
        var built = typeof(SettingsMapper).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        Assert.Equal(built.Split('+')[0], (string)version["app"]!);
        Assert.True(AppVersion.IsSemantic((string)version["app"]!));
        Assert.StartsWith(".NET ", (string)version["runtime"]!);
        var commit = (string?)version["commit"];
        Assert.True(commit is null || System.Text.RegularExpressions.Regex.IsMatch(commit, "^[0-9a-f]{7,64}$"), commit);
    }

    [Fact]
    public async Task A_desk_user_does_not_get_the_version()
    {
        var desk = await Desk.LoginAsync(_app, "versiebalie", Roles.Desk);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/settings", address: Desk.Address))).StatusCode);
        var me = await (await desk.SendAsync(Limits.Request(HttpMethod.Get, "/api/auth/me", address: Desk.Address))).Content.ReadAsStringAsync();
        var day = await (await desk.SendAsync(Limits.Request(HttpMethod.Get, "/api/desk/day", address: Desk.Address))).Content.ReadAsStringAsync();
        Assert.DoesNotContain("runtime", me + day, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(".NET ", me + day);
    }
}
