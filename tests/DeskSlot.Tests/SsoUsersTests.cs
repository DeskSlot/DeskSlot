using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>Users who sign in with SSO: profile from the claims, settings and the user store.</summary>
public class SsoUsersTests
{
    private static readonly OidcClaimMap Map = new()
    {
        Key = "objectguid", Email = "email", DisplayName = "unique_name", Organisation = "company", Username = "samaccountname", Department = "department"
    };

    private static SsoProfile P(string key, string email = "collega1@voorbeeld.nl", string department = "AB/CD") =>
        new(key, "Collega Een", email, "Voorbeeldorganisatie", department, "collega1");

    [Fact]
    public void The_profile_takes_only_the_mapped_claims_and_keeps_the_key_as_it_is()
    {
        var p = Map.Profile(new[]
        {
            ("objectguid", "AAECAwQFBgcICQoLDA0ODw=="), ("unique_name", " Collega Een "), ("email", "collega1@voorbeeld.nl"),
            ("company", "Voorbeeldorganisatie"), ("department", "AB/CD"), ("samaccountname", "collega1"), ("upn", "x@voorbeeld.nl")
        })!;
        Assert.Equal(new SsoProfile("AAECAwQFBgcICQoLDA0ODw==", "Collega Een", "collega1@voorbeeld.nl", "Voorbeeldorganisatie", "AB/CD", "collega1"), p);
    }

    [Fact]
    public void Without_a_key_there_is_no_profile()
    {
        Assert.Null(Map.Profile(new[] { ("email", "collega1@voorbeeld.nl") }));
        Assert.Null(Map.Profile(new[] { ("objectguid", "  "), ("email", "collega1@voorbeeld.nl") }));
    }

    [Fact]
    public void Missing_optional_claims_give_empty_details_and_no_user_name()
    {
        var p = new OidcClaimMap().Profile(new[] { ("sub", "abc") })!;
        Assert.Equal(new SsoProfile("abc", "", "", "", "", null), p);
    }

    [Theory]
    [InlineData(null, SignInMode.Choice)]
    [InlineData("Keuzescherm", SignInMode.Choice)]
    [InlineData("Automatisch", SignInMode.Automatic)]
    [InlineData("automatic", SignInMode.Automatic)]
    [InlineData("iets anders", SignInMode.Choice)]
    public void The_sign_in_mode_is_read_with_the_choice_screen_as_default(string? text, SignInMode expected) =>
        Assert.Equal(expected, OidcSettings.ParseSignInMode(text));

    [Theory]
    [InlineData(null, 8)]
    [InlineData("4", 4)]
    [InlineData("24", 24)]
    [InlineData("0", 8)]
    [InlineData("25", 8)]
    [InlineData("acht", 8)]
    public void The_session_length_is_one_to_24_hours_with_8_as_default(string? text, int expected)
    {
        var values = new Dictionary<string, string?> { ["SessionHours"] = text };
        Assert.Equal(expected, OidcSettings.From(k => values.TryGetValue(k, out var v) ? v : null).SessionHours);
    }

    [Fact]
    public void Username_and_department_are_optional_settings_with_an_empty_default()
    {
        var map = OidcClaimMap.From(_ => null);
        Assert.Equal(("", ""), (map.Username, map.Department));
        var set = new Dictionary<string, string?> { ["Username"] = "samaccountname", ["Department"] = "department" };
        var custom = OidcClaimMap.From(k => set.TryGetValue(k, out var v) ? v : null);
        Assert.Equal(("samaccountname", "department"), (custom.Username, custom.Department));
    }

    [Fact]
    public async Task First_sign_in_creates_and_the_next_finds_the_same_user()
    {
        using var e = new TestEnv();
        var users = new SsoUsers(e.Factory, e.Time);
        var first = (await users.SignInAsync("https://idp.voorbeeld.nl/adfs", P("AAECAwQFBgcICQoLDA0ODw==")))!;
        Assert.True(first.Created);
        var again = (await users.SignInAsync("https://idp.voorbeeld.nl/adfs", P("AAECAwQFBgcICQoLDA0ODw==", "nieuw@voorbeeld.nl", "EF/GH")))!;
        Assert.False(again.Created);
        Assert.Equal(first.User!.Id, again.User!.Id);
        using var db = e.Factory.CreateDbContext();
        var user = db.Users.Single();
        Assert.Equal(("nieuw@voorbeeld.nl", "EF/GH", Roles.User), (user.Email, user.Department, user.Role));
        Assert.Single(db.AuditLog.Where(a => a.Action == AuditKeys.SsoUserCreated));
    }

    [Fact]
    public async Task The_same_value_at_another_provider_is_another_user()
    {
        using var e = new TestEnv();
        var users = new SsoUsers(e.Factory, e.Time);
        var a = (await users.SignInAsync("https://idp.voorbeeld.nl/adfs", P("waarde")))!;
        var b = (await users.SignInAsync("https://login.voorbeeld.nl/tenant/v2.0", P("waarde")))!;
        Assert.NotEqual(a.User!.Id, b.User!.Id);
        // Case matters: the key is opaque text (base64 is case sensitive).
        var c = (await users.SignInAsync("https://idp.voorbeeld.nl/adfs", P("WAARDE")))!;
        Assert.NotEqual(a.User!.Id, c.User!.Id);
    }

    [Fact]
    public void Provider_and_value_are_unique_in_the_database()
    {
        using var e = new TestEnv();
        using var db = e.Factory.CreateDbContext();
        db.Users.AddRange(new AppUser { Id = "u1" }, new AppUser { Id = "u2" });
        db.UserIdentities.Add(new UserIdentity { UserId = "u1", Provider = "https://idp.voorbeeld.nl/adfs", Value = "waarde" });
        db.SaveChanges();
        db.UserIdentities.Add(new UserIdentity { UserId = "u2", Provider = "https://idp.voorbeeld.nl/adfs", Value = "waarde" });
        Assert.Throws<DbUpdateException>(() => db.SaveChanges());
    }

    [Fact]
    public async Task Two_first_sign_ins_at_once_make_one_user()
    {
        using var e = new TestEnv();
        var users = new SsoUsers(e.Factory, e.Time);
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => users.SignInAsync("https://idp.voorbeeld.nl/adfs", P("tegelijk"))));
        Assert.Single(results.Select(r => r.User!.Id).Distinct());
        using var db = e.Factory.CreateDbContext();
        Assert.Equal(1, db.Users.Count());
    }

    [Fact]
    public async Task A_removed_user_is_not_found_for_a_session()
    {
        using var e = new TestEnv();
        var users = new SsoUsers(e.Factory, e.Time);
        var id = (await users.SignInAsync("https://idp.voorbeeld.nl/adfs", P("weg"))).User!.Id;
        Assert.NotNull(await users.FindActiveAsync(id));
        Assert.Null(await users.FindActiveAsync(Guid.NewGuid().ToString("D")));
    }

    [Fact]
    public async Task Refused_and_failed_sign_ins_are_audited_without_values_and_limited()
    {
        using var e = new TestEnv();
        var users = new SsoUsers(e.Factory, e.Time);
        await users.LogRefusedAsync(SsoRefusal.NoKey, new OidcClaimMap { Key = "objectguid" });
        for (var i = 0; i < SsoUsers.FailureLinesPerMinute + 5; i++) await users.LogFailedAsync();
        using var db = e.Factory.CreateDbContext();
        var lines = db.AuditLog.AsNoTracking().ToList();
        Assert.Equal("de sleutelclaim objectguid ontbreekt of is leeg", lines.Single(a => a.Action == AuditKeys.SsoRefused).Text());
        Assert.Equal(SsoUsers.FailureLinesPerMinute - 1, lines.Count(a => a.Action == AuditKeys.SsoFailed));
        Assert.Single(lines, a => a.Action == AuditKeys.SsoAuditLimit);
    }

    [Fact]
    public void A_user_id_never_looks_like_a_test_name_so_the_test_mail_domain_is_not_used()
    {
        var o = new CalendarOptions { DevEmailDomain = "lab.voorbeeld.nl" };
        var sso = new Reservation { Sam = Guid.NewGuid().ToString("D"), Email = "collega1@voorbeeld.nl" };
        Assert.False(TestUsers.IsTestName(sso.Sam));
        Assert.Equal("collega1@voorbeeld.nl", AttendeeAddress.For(sso, o, development: true));
        Assert.Equal("user1@lab.voorbeeld.nl", AttendeeAddress.For(new Reservation { Sam = "USER1", Email = "x@voorbeeld.nl" }, o, development: true));
    }

    // ---------------- e-mail required, organisations, roles and blocking ----------------

    [Theory]
    [InlineData(null, true)]
    [InlineData("false", false)]
    [InlineData("true", true)]
    [InlineData("nee", true)]
    public void RequireEmail_is_on_unless_switched_off(string? text, bool expected)
    {
        var values = new Dictionary<string, string?> { ["RequireEmail"] = text };
        Assert.Equal(expected, OidcSettings.From(k => values.TryGetValue(k, out var v) ? v : null).RequireEmail);
    }

    [Theory]
    [InlineData(null, null, 8)]
    [InlineData("2", null, 2)]
    [InlineData("12", "4", 4)]   // never longer than the session itself
    [InlineData("30", null, 8)]
    public void The_privileged_session_is_never_longer_than_the_session(string? privileged, string? session, int expected)
    {
        var values = new Dictionary<string, string?> { ["PrivilegedSessionHours"] = privileged, ["SessionHours"] = session };
        Assert.Equal(expected, OidcSettings.From(k => values.TryGetValue(k, out var v) ? v : null).EffectivePrivilegedHours);
    }

    [Theory]
    [InlineData(new string[0], "Organisatie A", true)]
    [InlineData(new string[0], "", true)]
    [InlineData(new[] { "Organisatie A" }, "organisatie a", true)]
    [InlineData(new[] { "Organisatie A" }, " Organisatie A ", true)]
    [InlineData(new[] { "Organisatie A" }, "Organisatie A2", false)]
    [InlineData(new[] { "Organisatie A" }, "Organisatie", false)]
    [InlineData(new[] { "Organisatie A" }, "", false)]
    [InlineData(new[] { "Organisatie A" }, null, false)]
    public void Organisations_match_exactly_ignoring_case(string[] allowed, string? organisation, bool expected) =>
        Assert.Equal(expected, AccessRules.IsOrganizationAllowed(allowed, organisation));

    [Fact]
    public void The_list_is_cleaned_and_checked()
    {
        Assert.Equal(new[] { "Organisatie A", "Organisatie B" }, AccessRules.Normalize(new[] { " Organisatie A", "organisatie a", "", "Organisatie B" }));
        Assert.Empty(AccessRules.Validate(new[] { "Organisatie A" }));
        Assert.NotEmpty(AccessRules.Validate(new[] { "A\tB" }));
        Assert.NotEmpty(AccessRules.Validate(Enumerable.Range(0, AccessRules.MaxOrganizations + 1).Select(i => $"Organisatie {i}").ToList()));
    }

    [Theory]
    // role before, blocked before, new role, new blocked, local admins, sso admins (including this one), refused?
    [InlineData(Roles.Admin, false, Roles.User, false, 0, 1, true)]    // the last admin cannot be demoted
    [InlineData(Roles.Admin, false, Roles.Admin, true, 0, 1, true)]    // ... or blocked
    [InlineData(Roles.Admin, false, Roles.Desk, false, 1, 1, false)]   // a local admin remains
    [InlineData(Roles.Admin, false, Roles.User, false, 0, 2, false)]   // another sso admin remains
    [InlineData(Roles.User, false, Roles.Admin, false, 0, 0, false)]   // giving rights is always possible
    [InlineData(Roles.Admin, true, Roles.User, true, 0, 0, false)]     // a blocked admin did not count
    public void Never_without_an_admin(string role, bool blocked, string newRole, bool newBlocked, int local, int sso, bool refused) =>
        Assert.Equal(refused, AppUserRules.LeavesNoAdmin(new AppUser { Role = role, Blocked = blocked }, newRole, newBlocked, local, sso));

    [Fact]
    public async Task RequireEmail_and_the_organisation_list_refuse_before_anything_is_created()
    {
        using var e = new TestEnv();
        var users = new SsoUsers(e.Factory, e.Time);
        Assert.Equal(SsoRefusal.NoEmail, (await users.SignInAsync("https://idp.voorbeeld.nl/adfs", P("zonder", email: ""), requireEmail: true)).Refusal);
        Assert.Equal(SsoRefusal.Organization, (await users.SignInAsync("https://idp.voorbeeld.nl/adfs", P("andere"), false, new[] { "Organisatie A" })).Refusal);
        using (var db = e.Factory.CreateDbContext()) Assert.Equal(0, db.Users.Count());
        Assert.Equal(SsoRefusal.None, (await users.SignInAsync("https://idp.voorbeeld.nl/adfs", P("zonder", email: ""), requireEmail: false)).Refusal);
        Assert.Equal(SsoRefusal.None, (await users.SignInAsync("https://idp.voorbeeld.nl/adfs", P("toegestaan"), false, new[] { "voorbeeldorganisatie" })).Refusal);
    }

    [Fact]
    public async Task Roles_and_blocks_by_the_admin_keep_one_admin_and_are_audited()
    {
        using var e = new TestEnv();   // no local accounts
        var users = new SsoUsers(e.Factory, e.Time);
        var a = (await users.SignInAsync("https://idp.voorbeeld.nl/adfs", P("eerste"))).User!.Id;
        var b = (await users.SignInAsync("https://idp.voorbeeld.nl/adfs", P("tweede"))).User!.Id;
        Assert.Null(await users.SetRoleAsync(a, Roles.Admin, "beheer"));
        Assert.Equal(AccessTexts.LastAdmin, await users.SetRoleAsync(a, Roles.User, "beheer"));
        Assert.Equal(AccessTexts.LastAdmin, await users.SetBlockedAsync(a, true, "beheer", selfId: null));
        Assert.Equal(AccessTexts.NotYourself, await users.SetBlockedAsync(a, true, "sso:eerste", selfId: a));
        Assert.Null(await users.SetRoleAsync(b, Roles.Admin, "beheer"));
        Assert.Null(await users.SetRoleAsync(a, Roles.Desk, "beheer"));   // b is admin now
        Assert.Null(await users.SetBlockedAsync(a, true, "beheer", selfId: null));
        Assert.Null(await users.FindActiveAsync(a));                       // blocked: no session
        Assert.Equal(SsoRefusal.Blocked, (await users.SignInAsync("https://idp.voorbeeld.nl/adfs", P("eerste"))).Refusal);
        Assert.Null(await users.SetBlockedAsync(a, false, "beheer", selfId: null));
        Assert.NotNull(await users.FindActiveAsync(a));
        Assert.Equal(AccessTexts.UnknownRole, await users.SetRoleAsync(a, "Superuser", "beheer"));
        Assert.Equal(AccessTexts.UserNotFound, await users.SetRoleAsync("bestaat-niet", Roles.User, "beheer"));

        using var db = e.Factory.CreateDbContext();
        var lines = db.AuditLog.AsNoTracking().Where(x => x.Who == "beheer").ToList().Select(x => x.ActionText() + ": " + x.Text()).ToList();
        Assert.Equal(new[]
        {
            $"rol van gebruiker gewijzigd: gebruiker {a}: Gebruiker → Beheerder",
            $"rol van gebruiker gewijzigd: gebruiker {b}: Gebruiker → Beheerder",
            $"rol van gebruiker gewijzigd: gebruiker {a}: Beheerder → Baliemedewerker",
            $"gebruiker geblokkeerd: gebruiker {a}",
            $"gebruiker gedeblokkeerd: gebruiker {a}"
        }, lines);
    }

    [Fact]
    public async Task The_admin_list_searches_and_counts_identities()
    {
        using var e = new TestEnv();
        var users = new SsoUsers(e.Factory, e.Time);
        await users.SignInAsync("https://idp.voorbeeld.nl/adfs", P("een") with { DisplayName = "Anna Voorbeeld", Department = "AB/CD" });
        await users.SignInAsync("https://idp.voorbeeld.nl/adfs", P("twee") with { DisplayName = "Bert Voorbeeld", Department = "EF/GH", Organisation = "Organisatie B" });
        var all = await users.ListAsync(null, null, null);
        Assert.Equal(new[] { "Anna Voorbeeld", "Bert Voorbeeld" }, all.Users.Select(u => u.User.DisplayName));
        Assert.All(all.Users, u => Assert.Equal(1, u.Identities));
        Assert.Equal(new[] { "Organisatie B", "Voorbeeldorganisatie" }, all.Organizations);
        Assert.Equal(new[] { "AB/CD", "EF/GH" }, all.Departments);
        Assert.Equal("Bert Voorbeeld", Assert.Single((await users.ListAsync("bert", null, null)).Users).User.DisplayName);
        Assert.Equal("Anna Voorbeeld", Assert.Single((await users.ListAsync(null, null, "ab/cd")).Users).User.DisplayName);
        Assert.Equal("Bert Voorbeeld", Assert.Single((await users.ListAsync(null, "organisatie b", null)).Users).User.DisplayName);
        // The internal id (the audit log shows its first characters) is found by the same search field.
        var bert = all.Users.Single(u => u.User.DisplayName == "Bert Voorbeeld").User.Id;
        Assert.Equal(bert, Assert.Single((await users.ListAsync(bert[..8].ToUpperInvariant(), null, null)).Users).User.Id);
    }
    /// <summary>The filter on role is exact and works together with the search text, organisation and
    /// department; the total counts the filtered users, the lists of organisations and departments stay over all users.</summary>
    [Fact]
    public async Task The_admin_list_filters_on_role_together_with_the_other_filters()
    {
        using var e = new TestEnv();
        var users = new SsoUsers(e.Factory, e.Time);
        const string idp = "https://idp.voorbeeld.nl/adfs";
        await users.SignInAsync(idp, P("een") with { DisplayName = "Anna Beheer", Department = "AB/CD" });
        await users.SignInAsync(idp, P("twee") with { DisplayName = "Bert Balie", Department = "EF/GH", Organisation = "Organisatie B" });
        await users.SignInAsync(idp, P("drie") with { DisplayName = "Cor Balie", Department = "AB/CD" });
        await users.SignInAsync(idp, P("vier") with { DisplayName = "Dirk Gebruiker", Department = "EF/GH", Organisation = "Organisatie B" });
        var ids = (await users.ListAsync(null, null, null)).Users.ToDictionary(u => u.User.DisplayName, u => u.User.Id);
        Assert.Null(await users.SetRoleAsync(ids["Anna Beheer"], Roles.Admin, "test"));
        Assert.Null(await users.SetRoleAsync(ids["Bert Balie"], Roles.Desk, "test"));
        Assert.Null(await users.SetRoleAsync(ids["Cor Balie"], Roles.Desk, "test"));

        static string[] Names(SsoUsers.UserList l) => l.Users.Select(u => u.User.DisplayName).ToArray();
        Assert.Equal(new[] { "Anna Beheer" }, Names(await users.ListAsync(null, null, null, Roles.Admin)));
        Assert.Equal(new[] { "Bert Balie", "Cor Balie" }, Names(await users.ListAsync(null, null, null, Roles.Desk)));
        Assert.Equal(new[] { "Dirk Gebruiker" }, Names(await users.ListAsync(null, null, null, Roles.User)));
        Assert.Equal(4, (await users.ListAsync(null, null, null, "")).Total);
        Assert.Equal(4, (await users.ListAsync(null, null, null, null)).Total);

        var deskB = await users.ListAsync(null, "organisatie b", null, Roles.Desk);
        Assert.Equal(new[] { "Bert Balie" }, Names(deskB));
        Assert.Equal(1, deskB.Total);
        Assert.Equal(new[] { "Organisatie B", "Voorbeeldorganisatie" }, deskB.Organizations);   // over all users
        Assert.Equal(new[] { "AB/CD", "EF/GH" }, deskB.Departments);
        Assert.Equal(new[] { "Cor Balie" }, Names(await users.ListAsync(null, null, "ab/cd", Roles.Desk)));
        Assert.Equal(new[] { "Cor Balie" }, Names(await users.ListAsync("cor", null, null, Roles.Desk)));
        Assert.Empty(Names(await users.ListAsync("cor", null, null, Roles.Admin)));
        // Exact: the role code, not the Dutch name or another case.
        Assert.Empty(Names(await users.ListAsync(null, null, null, "admin")));
    }
}
