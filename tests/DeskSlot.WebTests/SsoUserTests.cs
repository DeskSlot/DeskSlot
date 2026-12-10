using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>Signing in with SSO as a user of the app: users, identities, session, signing out.</summary>
[Collection(WebCollection.Name)]
public class SsoUserTests : IClassFixture<SsoApp>
{
    private readonly SsoApp _app;
    public SsoUserTests(SsoApp app) => _app = app;

    private static Dictionary<string, object> Claims(string key, string email = "collega@voorbeeld.nl", string department = "AB/CD")
    {
        var c = new Dictionary<string, object>
        {
            ["sub"] = "pairwise-" + key, ["objectguid"] = key, ["name"] = "Collega " + key, ["company"] = "Voorbeeldorganisatie",
            ["samaccountname"] = "coll" + key[..2], ["upn"] = key + "@voorbeeld.nl", ["primarysid"] = "S-1-5-21-1111111111-2222222222-3333333333-1001"
        };
        if (email != "") c["email"] = email;
        if (department != "") c["department"] = department;
        return c;
    }

    private async Task<(HttpClient Client, HttpResponseMessage Callback)> SignIn(Dictionary<string, object> claims)
    {
        var client = SsoFlow.Client(_app);
        return (client, await SsoFlow.RoundTripAsync(_app, client, claims));
    }

    private static async Task<JsonObject?> Me(HttpClient client)
    {
        var r = await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/me"));
        return r.StatusCode == HttpStatusCode.OK ? await r.Content.ReadFromJsonAsync<JsonObject>() : null;
    }

    private async Task<T> Db<T>(Func<AppDbContext, Task<T>> read)
    {
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return await read(db);
    }

    [Fact]
    public async Task A_first_sign_in_creates_a_user_with_an_internal_id_and_starts_a_session()
    {
        const string key = "AAECAwQFBgcICQoLDA0OAQ==";
        var (client, callback) = await SignIn(Claims(key));
        Assert.Equal("/", callback.Headers.Location!.OriginalString);
        var cookie = Assert.Single(callback.Headers.GetValues("Set-Cookie"), c => c.StartsWith(UserSession.CookieName + "="));
        Assert.Contains("secure", cookie);
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=lax", cookie);
        Assert.DoesNotContain("expires=", cookie);   // not persistent

        var me = (await Me(client))!;
        Assert.Equal(UserInfo.SsoSource, (string)me["source"]!);
        var id = (string)me["sam"]!;
        Assert.True(Guid.TryParse(id, out _));   // the internal id, not the external key
        Assert.Equal("Collega " + key, (string)me["name"]!);
        Assert.Equal("collega@voorbeeld.nl", (string)me["email"]!);
        Assert.Equal("Voorbeeldorganisatie", (string)me["organization"]!);
        Assert.Equal("collAA", (string)me["username"]!);

        var user = await Db(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id));
        Assert.Equal(Roles.User, user.Role);
        Assert.Equal("AB/CD", user.Department);
        var identity = await Db(db => db.UserIdentities.AsNoTracking().SingleAsync(i => i.UserId == id));
        Assert.Equal(FakeIdentityProvider.Issuer, identity.Provider);
        Assert.Equal(key, identity.Value);   // opaque text, not converted
        // People: the last known address for invitations.
        Assert.Equal("collega@voorbeeld.nl", await Db(db => db.People.AsNoTracking().Where(p => p.Sam == id).Select(p => p.Email).SingleAsync()));

        var audit = (await Db(db => db.AuditLog.AsNoTracking().ToListAsync())).Select(a => a.Shown()).Where(a => a.Action == AuditTexts.SsoUserCreatedText).ToList();
        var line = Assert.Single(audit, a => a.Details == string.Format(AuditTexts.User, id));
        Assert.DoesNotContain(key, line.Details + line.Who);
        Assert.DoesNotContain("voorbeeld.nl", line.Details);
    }

    [Fact]
    public async Task A_second_sign_in_finds_the_same_user_and_updates_the_details()
    {
        const string key = "AAECAwQFBgcICQoLDA0OAg==";
        var (first, _) = await SignIn(Claims(key));
        var id = (string)(await Me(first))!["sam"]!;
        var created = await Db(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id));

        _app.Clock.Now = _app.Clock.Now.AddMinutes(5);
        var (second, _) = await SignIn(Claims(key, email: "collega.nieuw@voorbeeld.nl", department: "EF/GH"));
        var me = (await Me(second))!;
        Assert.Equal(id, (string)me["sam"]!);
        Assert.Equal("collega.nieuw@voorbeeld.nl", (string)me["email"]!);

        var users = await Db(db => db.UserIdentities.AsNoTracking().Where(i => i.Value == key).Select(i => i.UserId).ToListAsync());
        Assert.Equal(new[] { id }, users);   // no second user
        var updated = await Db(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id));
        Assert.Equal("EF/GH", updated.Department);
        Assert.Equal(created.FirstLoginUtc, updated.FirstLoginUtc);
        Assert.True(updated.LastLoginUtc > created.LastLoginUtc);
        Assert.Single((await Db(db => db.AuditLog.AsNoTracking().ToListAsync())).Select(a => a.Shown()), a => a.Details == string.Format(AuditTexts.User, id));
        Assert.Equal("collega.nieuw@voorbeeld.nl", await Db(db => db.People.AsNoTracking().Where(p => p.Sam == id).Select(p => p.Email).SingleAsync()));
    }

    [Fact]
    public async Task Without_the_key_claim_nobody_is_signed_in_and_an_audit_line_is_written()
    {
        var claims = Claims("AAECAwQFBgcICQoLDA0OAw==");
        claims.Remove("objectguid");
        var before = await Db(db => db.Users.CountAsync());
        var (client, callback) = await SignIn(claims);
        Assert.Equal(Sso.RefusedUri(SsoRefusal.NoKey), callback.Headers.Location!.OriginalString);
        Assert.DoesNotContain(callback.Headers.GetValues("Set-Cookie"), c => c.StartsWith(UserSession.CookieName + "="));
        Assert.Null(await Me(client));
        Assert.Equal(before, await Db(db => db.Users.CountAsync()));

        var page = await client.GetAsync(Sso.RefusedUri(SsoRefusal.NoKey));
        Assert.Equal(HttpStatusCode.Forbidden, page.StatusCode);
        Assert.Contains(OidcTexts.RefusedTitle, await page.Content.ReadAsStringAsync());

        var line = (await Db(db => db.AuditLog.AsNoTracking().OrderBy(a => a.Id).ToListAsync())).Select(a => a.Shown()).Last(a => a.Action == AuditTexts.SsoRefusedText);
        Assert.Equal(string.Format(AuditTexts.RefusedNoKey, "objectguid"), line.Details);
        Assert.DoesNotContain("voorbeeld.nl", line.Details);
    }

    [Fact]
    public async Task With_RequireEmail_on_a_sign_in_without_email_is_refused_and_audited()
    {
        var before = await Db(db => db.Users.CountAsync());
        var (client, callback) = await SignIn(Claims("AAECAwQFBgcICQoLDA0OBA==", email: ""));
        Assert.Equal(Sso.RefusedUri(SsoRefusal.NoEmail), callback.Headers.Location!.OriginalString);
        Assert.Null(await Me(client));
        Assert.Equal(before, await Db(db => db.Users.CountAsync()));   // not created
        var page = await client.GetAsync(Sso.RefusedUri(SsoRefusal.NoEmail));
        Assert.Contains("er is geen e-mailadres bekend voor je account", await page.Content.ReadAsStringAsync());
        var line = (await Db(db => db.AuditLog.AsNoTracking().OrderBy(a => a.Id).ToListAsync())).Select(a => a.Shown()).Last(a => a.Action == AuditTexts.SsoRefusedText);
        Assert.Equal(string.Format(AuditTexts.RefusedNoEmail, "email"), line.Details);
    }

    [Fact]
    public async Task Without_an_organisation_the_user_is_created_and_can_book()
    {
        var claims = Claims("AAECAwQFBgcICQoLDA0OEQ==");
        claims.Remove("company");
        var (client, _) = await SignIn(claims);
        var me = (await Me(client))!;
        Assert.Equal("", (string)me["organization"]!);
        var id = (string)me["sam"]!;

        var services = await UserBooking.Tiles(client, sam: null!);
        var reservation = await UserBooking.Book(client, (int)services.AsArray()[0]!["id"]!, sam: null!, lastDay: true);
        var r = await Db(db => db.Reservations.AsNoTracking().SingleAsync(x => x.Id == reservation));
        Assert.Equal(id, r.Sam);   // the internal id is the user key in reservations
        Assert.Equal("", r.Organization);
    }

    [Fact]
    public async Task A_sso_sign_in_never_gives_admin_or_desk_rights()
    {
        var (client, _) = await SignIn(Claims("AAECAwQFBgcICQoLDA0OBQ==") .Concat(new Dictionary<string, object> { ["role"] = Roles.Admin }).ToDictionary());
        Assert.NotNull(await Me(client));
        foreach (var path in new[] { "/api/admin/rules", "/api/admin/settings", "/api/admin/privacy", "/api/auth/me" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Limits.Request(HttpMethod.Get, path, address: AdminSession.Address))).StatusCode);
    }

    [Fact]
    public async Task Signing_out_ends_the_session_and_shows_the_choice_screen()
    {
        var (client, _) = await SignIn(Claims("AAECAwQFBgcICQoLDA0OBg=="));
        Assert.NotNull(await Me(client));
        var options = await (await client.GetAsync("/api/sign-in-options")).Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((bool)options!["sso"]!);
        Assert.True((bool)options["local"]!);   // Development: the test users
        Assert.False((bool)options["signedOut"]!);

        // Without the own header the CSRF check refuses it.
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/sso/logout", null)).StatusCode);
        var logout = await client.SendAsync(Limits.Request(HttpMethod.Post, "/api/sso/logout", new { }));
        Assert.Equal(HttpStatusCode.OK, logout.StatusCode);
        Assert.Null(await Me(client));
        options = await (await client.GetAsync("/api/sign-in-options")).Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((bool)options!["signedOut"]!);
    }

    [Fact]
    public async Task An_old_session_or_a_removed_user_is_refused_on_the_next_request()
    {
        var (client, _) = await SignIn(Claims("AAECAwQFBgcICQoLDA0OBw=="));
        Assert.NotNull(await Me(client));
        _app.Clock.Now = _app.Clock.Now.AddHours(OidcSettings.DefaultSessionHours).AddMinutes(1);
        Assert.Null(await Me(client));
        _app.Clock.Now = DateTimeOffset.UtcNow;

        var (other, _) = await SignIn(Claims("AAECAwQFBgcICQoLDA0OCA=="));
        var id = (string)(await Me(other))!["sam"]!;
        await Db(async db =>
        {
            db.UserIdentities.RemoveRange(db.UserIdentities.Where(i => i.UserId == id));
            db.People.RemoveRange(db.People.Where(p => p.Sam == id));
            db.Users.RemoveRange(db.Users.Where(u => u.Id == id));
            return await db.SaveChangesAsync();
        });
        Assert.Null(await Me(other));
    }

    [Fact]
    public async Task Test_users_still_work_and_without_a_choice_there_is_no_session()
    {
        var client = SsoFlow.Client(_app);
        // With SSO on, no test user is chosen automatically: the page shows the choice screen.
        Assert.Null(await Me(client));
        var me = await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/me", sam: "user1"));
        Assert.Equal("user1", (string)(await me.Content.ReadFromJsonAsync<JsonObject>())!["sam"]!);   // the cookie as set (/api/dev/login uses upper case)
    }

    [Fact]
    public async Task The_claims_page_shows_the_user_name_and_the_department()
    {
        var (_, _, page) = await SsoFlow.SignInAsync(_app, Claims("AAECAwQFBgcICQoLDA0OCQ=="));
        Assert.Contains("<td>Gebruikersnaam (alleen weergave)</td><td class=\"raw\">samaccountname</td><td class=\"raw\">collAA</td>", page);
        Assert.Contains("<td>Afdeling</td><td class=\"raw\">department</td><td class=\"raw\">AB/CD</td>", page);
    }

    [Fact]
    public async Task Only_the_needed_details_are_stored()
    {
        var (client, _) = await SignIn(Claims("AAECAwQFBgcICQoLDA0OCg=="));
        var id = (string)(await Me(client))!["sam"]!;
        var columns = typeof(AppUser).GetProperties().Select(p => p.Name).Order().ToArray();
        Assert.Equal(new[] { "Blocked", "Department", "DisplayName", "Email", "FirstLoginUtc", "GivenName", "Id", "LastLoginUtc", "Organization", "Role", "Username" }, columns);
        var user = await Db(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id));
        Assert.DoesNotContain("S-1-5-21", string.Join("|", user.DisplayName, user.Email, user.Organization, user.Department, user.Username, user.GivenName));
    }

    [Fact]
    public async Task The_given_name_is_stored_with_the_user_and_updated_at_every_sign_in()
    {
        // The claim set on the page SSO (here given_name); kept only in Users, never per appointment.
        const string key = "AAECAwQFBgcICQoLDA0OCw==";
        var claims = Claims(key);
        claims["given_name"] = "  Jan  ";
        var (first, _) = await SignIn(claims);
        var id = (string)(await Me(first))!["sam"]!;
        Assert.Equal("Jan", (await Db(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id))).GivenName);

        claims["given_name"] = "Johan";
        await SignIn(claims);
        Assert.Equal("Johan", (await Db(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id))).GivenName);

        // The provider stops sending it: empty again, like the other details.
        claims.Remove("given_name");
        await SignIn(claims);
        Assert.Equal("", (await Db(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id))).GivenName);
    }

    [Fact]
    public async Task The_claims_page_shows_the_given_name()
    {
        var claims = Claims("AAECAwQFBgcICQoLDA0ODA==");
        claims["given_name"] = "Jan";
        var (_, _, page) = await SsoFlow.SignInAsync(_app, claims);
        Assert.Contains("<td>Voornaam (aanhef)</td><td class=\"raw\">given_name</td><td class=\"raw\">Jan</td>", page);
    }
}

/// <summary>Oidc:SignInMode Automatisch: a page visit without session goes straight to SSO; API calls get 401.</summary>
public sealed class SsoAutomaticApp : SsoApp
{
    protected override Dictionary<string, string> More => new() { ["Oidc__SignInMode"] = "Automatisch" };
}

[Collection(WebCollection.Name)]
public class SsoAutomaticTests : IClassFixture<SsoAutomaticApp>
{
    private readonly SsoAutomaticApp _app;
    public SsoAutomaticTests(SsoAutomaticApp app) => _app = app;

    private static HttpRequestMessage Page(string path = "/")
    {
        var r = new HttpRequestMessage(HttpMethod.Get, path);
        r.Headers.Accept.ParseAdd("text/html");
        return r;
    }

    [Fact]
    public async Task A_page_visit_without_session_goes_to_sso_but_an_api_call_gets_401()
    {
        var client = SsoFlow.Client(_app);
        var page = await client.SendAsync(Page());
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.Equal("/sso/login?returnUrl=%2F", page.Headers.Location!.OriginalString);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/me"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/css/site.css")).StatusCode);
    }

    [Fact]
    public async Task After_signing_out_the_choice_screen_shows_instead_of_signing_in_again()
    {
        var client = SsoFlow.Client(_app);
        await SsoFlow.RoundTripAsync(_app, client, new Dictionary<string, object> { ["sub"] = "x", ["objectguid"] = "AAECAwQFBgcICQoLDA0OCw==", ["email"] = "auto@voorbeeld.nl" });
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Page())).StatusCode);   // with a session: the page itself
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Limits.Request(HttpMethod.Post, "/api/sso/logout", new { }))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Page())).StatusCode);   // signed out: no redirect
    }

    [Fact]
    public async Task A_test_user_counts_as_a_session()
    {
        var client = SsoFlow.Client(_app);
        var request = Page();
        request.Headers.Add("Cookie", $"{DevUserProvider.Cookie}=USER1");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
    }
}

/// <summary>Oidc:RequireEmail false: the user is created without e-mail (no invitation then).</summary>
public sealed class SsoEmailOptionalApp : SsoApp
{
    protected override Dictionary<string, string> More => new() { ["Oidc__RequireEmail"] = "false" };
}

[Collection(WebCollection.Name)]
public class SsoEmailOptionalTests : IClassFixture<SsoEmailOptionalApp>
{
    private readonly SsoEmailOptionalApp _app;
    public SsoEmailOptionalTests(SsoEmailOptionalApp app) => _app = app;

    [Fact]
    public async Task With_RequireEmail_off_a_user_without_email_is_created_and_can_book()
    {
        var client = SsoFlow.Client(_app);
        var callback = await SsoFlow.RoundTripAsync(_app, client, new Dictionary<string, object> { ["sub"] = "y", ["objectguid"] = "AAECAwQFBgcICQoLDA0OEg==", ["name"] = "Zonder Adres" });
        Assert.Equal("/", callback.Headers.Location!.OriginalString);
        var me = (await (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/me"))).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("", (string)me["email"]!);
        var services = await UserBooking.Tiles(client, sam: null!);
        var reservation = await UserBooking.Book(client, (int)services.AsArray()[0]!["id"]!, sam: null!, lastDay: true);
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        Assert.Equal("", (await db.Reservations.AsNoTracking().SingleAsync(x => x.Id == reservation)).Email);
    }
}
