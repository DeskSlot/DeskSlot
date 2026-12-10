using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>Logs in as an admin (password changed, so the admin APIs are allowed) from 127.0.0.1.</summary>
internal static class AdminSession
{
    public const string Address = "127.0.0.1";
    private const string Password = "Proef-wachtwoord-2026!";
    private const string NewPassword = "Nieuw-proef-wachtwoord-2026!";

    public static async Task<HttpClient> LoginAsync(AppFactory app, string name)
    {
        Assert.Null((await app.Services.GetRequiredService<LocalAccounts>().CreateOrResetAsync(name, name, "", Roles.Admin, Password)).Error);
        // https: outside Development the cookie is Secure and is only sent over https
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/login", new { username = name, password = Password }, Address))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Limits.Request(HttpMethod.Post, "/api/auth/password", new { old = Password, @new = NewPassword }, Address))).StatusCode);
        return client;
    }

    public static async Task<JsonObject> SettingsAsync(HttpClient client)
    {
        var response = await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/settings", address: Address));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonObject>())!;
    }
}

/// <summary>Outside Development the Settings tab warns when there is no IP restriction.</summary>
[Collection(WebCollection.Name)]
public class SettingsWarningOutsideDevelopmentTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;

    public SettingsWarningOutsideDevelopmentTests(ProductionApp app) => _app = app;

    [Fact]
    public async Task Without_ip_restriction_the_settings_warn_and_with_a_range_they_do_not()
    {
        var client = await AdminSession.LoginAsync(_app, "waarschuwing");
        var settings = await AdminSession.SettingsAsync(client);
        Assert.True((bool)settings["noRestriction"]!);
        Assert.True((bool)settings["warnNoRestriction"]!);

        var save = await client.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/settings", new
        {
            localLogin = true, ipRanges = new[] { AdminSession.Address }, organizationName = (string)settings["organizationName"]!,
            timeZone = (string)settings["timeZone"]!, confirmSelfExclusion = false
        }, AdminSession.Address));
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        var saved = (await save.Content.ReadFromJsonAsync<JsonObject>())!["settings"]!;
        Assert.False((bool)saved["noRestriction"]!);
        Assert.False((bool)saved["warnNoRestriction"]!);
        Assert.False((bool)(await AdminSession.SettingsAsync(client))["warnNoRestriction"]!);
    }
}

[Collection(WebCollection.Name)]
public class SettingsWarningInDevelopmentTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;

    public SettingsWarningInDevelopmentTests(DevelopmentApp app) => _app = app;

    [Fact]
    public async Task In_development_there_is_no_warning_only_the_note()
    {
        var settings = await AdminSession.SettingsAsync(await AdminSession.LoginAsync(_app, "ontwikkeling"));
        Assert.True((bool)settings["noRestriction"]!);
        Assert.False((bool)settings["warnNoRestriction"]!);
    }
}

/// <summary>The warning text is the agreed sentence, in the one place for texts of the Settings tab.</summary>
public class SettingsWarningTextTests
{
    [Fact]
    public void The_admin_screen_contains_the_agreed_warning()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DeskSlot.slnx"))) root = Path.GetDirectoryName(root)!;
        var admin = File.ReadAllText(Path.Combine(root, "src", "DeskSlot.Web", "wwwroot", "admin", "admin.js"));
        Assert.Contains("noRestrictionWarning: \"Let op: er is geen IP-beperking ingesteld. Lokaal inloggen is nu vanaf elk adres mogelijk. " +
            "Stel de IP-range van het beheernetwerk in voordat de applicatie in gebruik wordt genomen.\"", admin);
        Assert.Contains("s.warnNoRestriction ?", admin);
    }
}
