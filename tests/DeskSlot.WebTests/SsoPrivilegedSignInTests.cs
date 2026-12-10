using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>
/// An SSO sign-in of a user with the role Desk or Admin gives an audit line with the role,
/// the internal id (the column Gebruiker) and whether the rights count; an ordinary user gives none.
/// </summary>
[Collection(WebCollection.Name)]
public class SsoPrivilegedSignInTests : IClassFixture<SsoApp>
{
    private readonly SsoApp _app;
    public SsoPrivilegedSignInTests(SsoApp app) => _app = app;

    private async Task<HttpResponseMessage> SignInAgain(Dictionary<string, object> claims, string? address = UserAdmin.Address)
    {
        var client = SsoFlow.Client(_app);
        return await SsoFlow.RoundTripAsync(_app, client, claims, address: address);
    }

    private async Task<List<AuditEntry>> Lines(string id) =>
        (await UserAdmin.Audit(_app, AuditKeys.SsoPrivilegedSignIn)).Where(a => a.Who.Contains($"(id {id})")).ToList();

    [Fact]
    public async Task Desk_and_admin_get_a_line_an_ordinary_user_none()
    {
        var admin = await AdminSession.LoginAsync(_app, "arbeheer");
        var claimsUser = UserAdmin.Claims("ZZarUser0AAECAwQ=");
        var claimsDesk = UserAdmin.Claims("ZZarDesk0AAECAwQ=");
        var claimsAdmin = UserAdmin.Claims("ZZarAdmn0AAECAwQ=");
        var (_, user) = await UserAdmin.SsoUser(_app, claimsUser);
        var (_, desk) = await UserAdmin.SsoUser(_app, claimsDesk);
        var (_, adm) = await UserAdmin.SsoUser(_app, claimsAdmin);
        // The first sign-ins were as an ordinary user: no line yet.
        Assert.Empty(await Lines(desk));
        Assert.Empty(await Lines(adm));
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(admin, desk, Roles.Desk)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(admin, adm, Roles.Admin)).StatusCode);

        await SignInAgain(claimsUser);
        await SignInAgain(claimsDesk);
        await SignInAgain(claimsAdmin);

        Assert.Empty(await Lines(user));
        var d = Assert.Single(await Lines(desk));
        Assert.Equal($"sso:cZZar (id {desk})", d.Who);
        Assert.Equal(AuditTexts.SsoPrivilegedSignInText, d.Action);
        Assert.Equal("als Baliemedewerker; rechten actief", d.Details);
        var a = Assert.Single(await Lines(adm));
        Assert.Equal("als Beheerder; rechten actief", a.Details);
        // No address, e-mail or claim values in the stored parameters.
        var stored = (await AuditLines.RawAsync(_app, AuditKeys.SsoPrivilegedSignIn)).Single(x => x.Contains(adm));
        Assert.DoesNotContain("@", stored);
        Assert.DoesNotContain("127.0.0.1", stored);
        Assert.DoesNotContain(UserAdmin.Address, stored);

        // The page Auditlog: found with the filter Soort, the user in the column Gebruiker.
        var page = (await (await UserAdmin.Send(admin, HttpMethod.Post, "/api/admin/auditlog/search",
            new { all = true, kinds = new[] { AuditKeys.SsoPrivilegedSignIn } })).Content.ReadFromJsonAsync<JsonObject>())!;
        var rows = page["rows"]!.AsArray().Select(r => r!.AsArray().Select(x => (string)x!).ToList()).ToList();
        Assert.Contains(rows, r => r[4] == $"cZZar (id {adm[..8]})" && r[2] == AuditTexts.SsoPrivilegedSignInText);
        Assert.Contains(rows, r => r[4] == $"cZZar (id {desk[..8]})");
        Assert.All(rows, r => Assert.Equal(AuditTexts.SsoPrivilegedSignInText, r[2]));
    }

    [Fact]
    public async Task Outside_the_ip_restriction_the_line_says_the_rights_do_not_count()
    {
        var admin = await AdminSession.LoginAsync(_app, "arbuiten");
        var claims = UserAdmin.Claims("ZZarOut00AAECAwQ=");
        var (_, id) = await UserAdmin.SsoUser(_app, claims);
        Assert.Equal(HttpStatusCode.OK, (await UserAdmin.SetRole(admin, id, Roles.Admin)).StatusCode);

        var portal = _app.Services.GetRequiredService<PortalSettings>();
        var o = await portal.GetAsync();
        o.AllowedRanges = new List<string> { "192.0.2.0/24" };
        Assert.True((await portal.SaveAsync(o, portal.TimeZoneId, "test", null, confirmSelfExclusion: true, otherAdminLoginAvailable: false)).Ok);
        try
        {
            var client = SsoFlow.Client(_app);
            await SsoFlow.RoundTripAsync(_app, client, claims, address: "198.51.100.7");
            var line = Assert.Single(await Lines(id));
            Assert.Equal("als Beheerder; geen rechten (buiten de IP-beperking voor beheer)", line.Details);
            // and indeed no admin from that address
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/rules", address: "198.51.100.7"))).StatusCode);

            await SsoFlow.RoundTripAsync(_app, SsoFlow.Client(_app), claims, address: "192.0.2.10");
            Assert.Equal("als Beheerder; rechten actief", (await Lines(id)).Last().Details);
        }
        finally { await portal.ResetIpRestrictionAsync("test"); }
    }
}

internal static class AuditLines
{
    public static async Task<List<string>> RawAsync(AppFactory app, string key)
    {
        await using var db = await app.Services.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return db.AuditLog.Where(a => a.Action == key).Select(a => a.Details).ToList();
    }
}
