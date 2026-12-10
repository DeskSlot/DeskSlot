using System.Net;
using Microsoft.Extensions.Options;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

public class IpRangeValidationTests
{
    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("0.0.0.0/0")]
    [InlineData("192.0.2.10")]
    [InlineData("192.0.2.0/24")]
    [InlineData(" 198.51.100.0/24 ")]
    [InlineData("2001:db8::1")]
    [InlineData("2001:db8::/32")]
    public void Valid_entries_are_accepted(string entry) => Assert.Null(IpRange.ValidateEntry(entry));

    [Theory]
    [InlineData("")]
    [InlineData("192")]   // .NET would read this as 0.0.0.192
    [InlineData("192.0.2.010")]   // leading zero (octal)
    [InlineData("192.0.2")]
    [InlineData("192.0.2.256")]
    [InlineData("192.0.2.0/33")]
    [InlineData("192.0.2.0/-1")]
    [InlineData("192.0.2.0/24/8")]
    [InlineData("2001:db8::/129")]
    [InlineData("servicedesk.voorbeeld.nl")]
    public void Invalid_entries_are_refused(string entry) => Assert.NotNull(IpRange.ValidateEntry(entry));
}

public class PortalOptionsValidatorTests
{
    private static string Zone => TimeZoneHelper.Choices()[0].Id;
    private static PortalOptions Valid() => new() { AllowedRanges = new() { "192.0.2.0/24" }, OrganizationName = "Voorbeeldorganisatie" };

    [Fact] public void Valid_options_have_no_errors() => Assert.Empty(PortalOptionsValidator.Validate(Valid(), Zone, otherAdminLoginAvailable: false));

    [Fact]
    public void Error_names_the_wrong_line()
    {
        var o = Valid();
        o.AllowedRanges = new() { "192.0.2.0/24", "198.51.100.0/24", "192.0.2.300" };
        var e = Assert.Single(PortalOptionsValidator.Validate(o, Zone, false));
        Assert.StartsWith("IP-regel 3", e);
    }

    [Fact]
    public void Too_many_lines_are_refused()
    {
        var o = Valid();
        o.AllowedRanges = Enumerable.Range(1, PortalOptionsValidator.MaxRanges + 1).Select(i => $"192.0.2.{i}").ToList();
        Assert.Contains(PortalOptionsValidator.Validate(o, Zone, false), e => e.Contains("maximaal"));
    }

    [Fact]
    public void Switching_local_login_off_is_refused_while_there_is_no_other_admin_login()
    {
        var o = Valid();
        o.LocalLoginEnabled = false;
        Assert.Contains(PortalOptionsValidator.Validate(o, Zone, otherAdminLoginAvailable: false), e => e.StartsWith("Lokale login kan nu niet uit"));
        // Already prepared for ADFS admins later, but that path is not used yet.
        Assert.Null(PortalOptionsValidator.CheckLocalLoginOff(o, otherAdminLoginAvailable: true));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Organization_name_is_required(string name)
    {
        var o = Valid(); o.OrganizationName = PlainText.Clean(name);
        Assert.NotEmpty(PortalOptionsValidator.Validate(o, Zone, false));
    }

    [Fact]
    public void Organization_name_is_limited()
    {
        var o = Valid(); o.OrganizationName = new string('x', PortalOptionsValidator.MaxOrganizationName + 1);
        Assert.NotEmpty(PortalOptionsValidator.Validate(o, Zone, false));
    }

    [Theory]
    [InlineData("Mars/Olympus_Mons")]
    [InlineData("")]
    public void Unknown_time_zone_is_refused(string zone) => Assert.Contains(PortalOptionsValidator.Validate(Valid(), zone, false), e => e.Contains("tijdzone"));

    [Fact]
    public void Both_spellings_of_the_same_zone_are_recognised()
    {
        // Windows lists "W. Europe Standard Time", Linux "Europe/Amsterdam": the same zone.
        Assert.True(TimeZoneHelper.IsValidChoice("Europe/Amsterdam"));
        Assert.True(TimeZoneHelper.SameZone("Europe/Amsterdam", TimeZoneHelper.Canonical("Europe/Amsterdam")));
    }

    [Fact]
    public void Detects_that_the_ranges_exclude_the_admin()
    {
        var ranges = new[] { "192.0.2.0/24" };
        Assert.True(PortalOptionsValidator.ExcludesAddress(IPAddress.Parse("198.51.100.7"), ranges));
        Assert.False(PortalOptionsValidator.ExcludesAddress(IPAddress.Parse("192.0.2.7"), ranges));
        Assert.False(PortalOptionsValidator.ExcludesAddress(IPAddress.Parse("198.51.100.7"), new[] { "0.0.0.0" }));
    }

    [Theory]
    [InlineData("  Voorbeeld   organisatie ", "Voorbeeld organisatie")]
    [InlineData("Naam\twith\ntab", "Naam with tab")]
    [InlineData("A​b\u0007c", "Abc")]   // invisible and control characters are removed
    [InlineData("<b>Vet</b> & co", "<b>Vet</b> & co")]   // stays plain text; the screens show it as text
    public void Plain_text_is_cleaned(string input, string expected) => Assert.Equal(expected, PlainText.Clean(input));
}

public class AdminAccessTests
{
    private static System.Security.Claims.ClaimsPrincipal User(string? role, bool mustChange = false)
    {
        if (role is null) return new(new System.Security.Claims.ClaimsIdentity());   // not logged in
        var claims = new List<System.Security.Claims.Claim> { new(System.Security.Claims.ClaimTypes.Name, "iemand"), new(System.Security.Claims.ClaimTypes.Role, role) };
        if (mustChange) claims.Add(new("mustchange", "1"));
        return new(new System.Security.Claims.ClaimsIdentity(claims, "AdminCookie"));
    }

    [Fact] public void Admin_may_change_settings() => Assert.True(AdminAccess.IsAdmin(User(Roles.Admin)));
    [Fact] public void Desk_may_not_change_settings() => Assert.False(AdminAccess.IsAdmin(User(Roles.Desk)));
    [Fact] public void Not_logged_in_may_not_change_settings() => Assert.False(AdminAccess.IsAdmin(User(null)));
    [Fact] public void Admin_who_must_change_password_may_not_yet() => Assert.False(AdminAccess.IsAdmin(User(Roles.Admin, mustChange: true)));
    [Fact] public void Desk_has_desk_access() => Assert.True(AdminAccess.IsDesk(User(Roles.Desk)));
}

public class PortalSettingsTests
{
    private static readonly IPAddress Admin = IPAddress.Parse("192.0.2.10");

    private static (PortalSettings Portal, SchedulingSettings Scheduling) Create(TestEnv e, PortalOptions? initial = null)
    {
        var scheduling = new SchedulingSettings(e.Factory, Options.Create(SchedulingOptions.Standard()));
        return (new PortalSettings(e.Factory, scheduling, initial ?? new PortalOptions()), scheduling);
    }

    private static Task<PortalSaveResult> Save(PortalSettings p, PortalOptions o, string? zone = null, IPAddress? ip = null, bool confirm = false) =>
        p.SaveAsync(o, zone ?? p.TimeZoneId, "beheerder", ip ?? Admin, confirm, otherAdminLoginAvailable: false);

    private static PortalOptions With(string name = "Voorbeeldorganisatie", params string[] ranges) =>
        new() { OrganizationName = name, AllowedRanges = ranges.Length == 0 ? new() { "0.0.0.0" } : ranges.ToList() };

    [Fact]
    public async Task Initial_values_from_appsettings_are_taken_over_once_and_then_the_database_leads()
    {
        using var e = new TestEnv();
        var fromAppsettings = new PortalOptions { AllowedRanges = new() { "192.0.2.0/24" }, OrganizationName = "Uit appsettings" };
        var (p, _) = Create(e, fromAppsettings);

        Assert.Equal("Uit appsettings", (await p.GetAsync()).OrganizationName);   // nothing stored yet: initial value
        Assert.True(await p.EnsureStoredAsync("appsettings.json"));
        Assert.False(await p.EnsureStoredAsync("appsettings.json"));   // only once

        await Save(p, With("Nieuwe naam", "192.0.2.0/24"));
        var (again, _) = Create(e, fromAppsettings);   // restart with the same appsettings
        Assert.False(await again.EnsureStoredAsync("appsettings.json"));
        Assert.Equal("Nieuwe naam", (await again.GetAsync()).OrganizationName);   // the database leads

        using var db = e.Factory.CreateDbContext();
        Assert.Contains(db.AuditLog.ToList().Select(x => x.Shown()), a => a.Action == "beginwaarden instellingen vastgelegd" && a.Details.Contains("bron: appsettings.json"));
    }

    [Fact]
    public async Task A_new_ip_restriction_works_directly_for_local_login()
    {
        using var e = new TestEnv();
        var (p, _) = Create(e);
        Assert.Null(await p.CheckLocalLoginAsync(IPAddress.Parse("198.51.100.7")));   // default: no restriction

        var r = await Save(p, With(ranges: "192.0.2.0/24"));
        Assert.True(r.Ok);

        Assert.Equal("IpNotAllowed", await p.CheckLocalLoginAsync(IPAddress.Parse("198.51.100.7")));
        Assert.Null(await p.CheckLocalLoginAsync(IPAddress.Parse("192.0.2.55")));
        Assert.Null(await p.CheckLocalLoginAsync(IPAddress.Parse("192.0.2.55").MapToIPv6()));
        Assert.Equal("IpNotAllowed", await p.CheckLocalLoginAsync(null));
    }

    [Fact]
    public async Task Switching_local_login_off_is_refused_and_nothing_is_saved()
    {
        using var e = new TestEnv();
        var (p, _) = Create(e);
        var o = With(); o.LocalLoginEnabled = false;

        var r = await Save(p, o);

        Assert.False(r.Ok);
        Assert.Contains(r.Errors, x => x.StartsWith("Lokale login kan nu niet uit"));
        Assert.True((await p.GetAsync()).LocalLoginEnabled);
        Assert.Null(await p.CheckLocalLoginAsync(Admin));
    }

    [Fact]
    public async Task Excluding_your_own_address_needs_an_explicit_confirmation()
    {
        using var e = new TestEnv();
        var (p, _) = Create(e);
        var me = IPAddress.Parse("198.51.100.7");

        var first = await Save(p, With(ranges: "192.0.2.0/24"), ip: me, confirm: false);
        Assert.False(first.Ok);
        Assert.True(first.ExcludesSelf);
        Assert.Equal(new[] { "0.0.0.0" }, (await p.GetAsync()).AllowedRanges);   // not saved

        var second = await Save(p, With(ranges: "192.0.2.0/24"), ip: me, confirm: true);
        Assert.True(second.Ok);
        Assert.Equal(new[] { "192.0.2.0/24" }, (await p.GetAsync()).AllowedRanges);
        Assert.Contains("sluit het eigen adres van de beheerder (198.51.100.7) uit, bevestigd", second.Changes);
    }

    [Fact]
    public async Task Invalid_ranges_are_refused_with_the_line_number()
    {
        using var e = new TestEnv();
        var (p, _) = Create(e);
        var r = await Save(p, With(ranges: new[] { "192.0.2.0/24", "192.0.2.0/99" }));
        Assert.False(r.Ok);
        Assert.Contains(r.Errors, x => x.StartsWith("IP-regel 2"));
    }

    [Fact]
    public async Task The_auditlog_shows_who_and_the_old_and_new_values()
    {
        using var e = new TestEnv();
        var (p, _) = Create(e);
        await Save(p, With("Voorbeeldorganisatie", "192.0.2.0/24"));

        using var db = e.Factory.CreateDbContext();
        var a = Assert.Single(db.AuditLog.ToList().Select(x => x.Shown()), x => x.Action == "instellingen gewijzigd");
        Assert.Equal("beheerder", a.Who);
        Assert.Contains("IP-ranges: 0.0.0.0 → 192.0.2.0/24", a.Details);
        Assert.Contains($"organisatienaam: '{PortalOptions.DefaultOrganizationName}' → 'Voorbeeldorganisatie'", a.Details);
        Assert.DoesNotContain("lokale login", a.Details);   // unchanged, so not mentioned
    }

    [Fact]
    public async Task Saving_without_changes_writes_no_audit_line()
    {
        using var e = new TestEnv();
        var (p, _) = Create(e);
        var r = await Save(p, With(PortalOptions.DefaultOrganizationName));
        Assert.True(r.Ok);
        Assert.Equal("geen wijzigingen", r.Changes);
        using var db = e.Factory.CreateDbContext();
        Assert.DoesNotContain(db.AuditLog.ToList().Select(x => x.Shown()), x => x.Action == "instellingen gewijzigd");
    }

    [Fact]
    public async Task A_new_time_zone_works_directly_and_saving_the_rules_keeps_it()
    {
        using var e = new TestEnv();
        var (p, scheduling) = Create(e);
        var booking = new BookingService(e.Factory, scheduling, e.Time);
        var other = TimeZoneHelper.Choices().First(c => !TimeZoneHelper.SameZone(c.Id, scheduling.Current.TimeZoneId)
            && TimeZoneInfo.FindSystemTimeZoneById(c.Id).BaseUtcOffset != booking.Zone.BaseUtcOffset).Id;

        var r = await Save(p, With(PortalOptions.DefaultOrganizationName), zone: other);

        Assert.True(r.Ok);
        Assert.Contains("tijdzone:", r.Changes);
        Assert.Equal(other, scheduling.Current.TimeZoneId);
        Assert.True(TimeZoneHelper.SameZone(other, booking.Zone.Id));   // at once, without restart

        var rules = SchedulingOptions.Standard();   // a rules screen with an old time zone
        await scheduling.SaveAsync(rules, Array.Empty<CapacityOverride>(), "beheerder");
        Assert.Equal(other, scheduling.Current.TimeZoneId);
        Assert.Equal(other, new SchedulingSettings(e.Factory, Options.Create(SchedulingOptions.Standard())).Current.TimeZoneId);
    }

    [Fact]
    public async Task The_emergency_command_resets_the_restriction_and_writes_an_audit_line()
    {
        using var e = new TestEnv();
        var (p, _) = Create(e);
        await Save(p, With(ranges: "192.0.2.0/24"));
        Assert.Equal("IpNotAllowed", await p.CheckLocalLoginAsync(IPAddress.Parse("198.51.100.7")));

        var description = await p.ResetIpRestrictionAsync("opdrachtregel");

        var now = await p.GetAsync();
        Assert.Equal(new[] { "0.0.0.0" }, now.AllowedRanges);
        Assert.True(now.LocalLoginEnabled);
        Assert.Equal("Voorbeeldorganisatie", now.OrganizationName);   // the rest stays
        Assert.Null(await p.CheckLocalLoginAsync(IPAddress.Parse("198.51.100.7")));
        Assert.Contains("192.0.2.0/24 → 0.0.0.0", description);
        using var db = e.Factory.CreateDbContext();
        Assert.Contains(db.AuditLog.ToList().Select(x => x.Shown()), a => a.Who == "opdrachtregel" && a.Action == "IP-beperking opgeheven (noodcommando)");
    }

    [Fact]
    public async Task The_emergency_command_also_works_on_a_new_database()
    {
        using var e = new TestEnv();
        var (p, _) = Create(e);
        await p.ResetIpRestrictionAsync("opdrachtregel");
        Assert.Equal(new[] { "0.0.0.0" }, (await p.GetAsync()).AllowedRanges);
    }

    [Fact]
    public async Task Set_ip_restriction_works_directly_and_writes_an_audit_line()
    {
        using var e = new TestEnv();
        var (p, _) = Create(e);
        await p.EnsureStoredAsync("standaardwaarden");

        var r = await p.SetIpRestrictionAsync(new[] { "192.0.2.0/24", " 198.51.100.10 " }, "opdrachtregel");

        Assert.True(r.Ok);
        Assert.Equal(new[] { "192.0.2.0/24", "198.51.100.10" }, (await p.GetAsync()).AllowedRanges);
        Assert.Equal("IpNotAllowed", await p.CheckLocalLoginAsync(IPAddress.Parse("203.0.113.5")));
        Assert.Null(await p.CheckLocalLoginAsync(IPAddress.Parse("192.0.2.77")));
        Assert.False(IpRange.IsUnrestricted((await p.GetAsync()).AllowedRanges));   // the Settings tab no longer warns
        Assert.Equal(PortalOptions.DefaultOrganizationName, (await p.GetAsync()).OrganizationName);   // the rest stays
        using var db = e.Factory.CreateDbContext();
        var line = Assert.Single(db.AuditLog.ToList().Select(x => x.Shown()), a => a.Action == AuditTexts.IpSetText);
        Assert.Equal("opdrachtregel", line.Who);
        Assert.Equal("IP-ranges: 0.0.0.0 → 192.0.2.0/24, 198.51.100.10", line.Details);
    }

    [Fact]
    public async Task Set_ip_restriction_with_the_same_value_changes_nothing()
    {
        using var e = new TestEnv();
        var (p, _) = Create(e);
        Assert.True((await p.SetIpRestrictionAsync(new[] { "192.0.2.0/24" }, "opdrachtregel")).Ok);
        var again = await p.SetIpRestrictionAsync(new[] { "192.0.2.0/24" }, "opdrachtregel");
        Assert.True(again.Ok);
        Assert.Equal("", again.Changes);
        using var db = e.Factory.CreateDbContext();
        Assert.Single(db.AuditLog.ToList().Select(x => x.Shown()), a => a.Action == AuditTexts.IpSetText);   // a rerun of the script adds no line
    }

    [Theory]
    [InlineData("192.0.2.300")]
    [InlineData("servicedesk.voorbeeld.nl")]
    [InlineData("192.0.2.0/33")]
    public async Task Set_ip_restriction_refuses_what_the_settings_tab_refuses(string range)
    {
        using var e = new TestEnv();
        var (p, _) = Create(e);
        var r = await p.SetIpRestrictionAsync(new[] { "192.0.2.0/24", range }, "opdrachtregel");
        Assert.False(r.Ok);
        Assert.Equal(PortalOptionsValidator.ValidateRanges(new[] { "192.0.2.0/24", range }), r.Errors);
        Assert.StartsWith("IP-regel 2", Assert.Single(r.Errors));
        Assert.Equal(new[] { "0.0.0.0" }, (await p.GetAsync()).AllowedRanges);
        using var db = e.Factory.CreateDbContext();
        Assert.DoesNotContain(db.AuditLog.ToList().Select(x => x.Shown()), a => a.Action == AuditTexts.IpSetText);
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("0.0.0.0/0")]
    public async Task Set_ip_restriction_never_removes_the_restriction(string range)
    {
        using var e = new TestEnv();
        var (p, _) = Create(e);
        Assert.True((await p.SetIpRestrictionAsync(new[] { "192.0.2.0/24" }, "opdrachtregel")).Ok);
        var r = await p.SetIpRestrictionAsync(new[] { range, "192.0.2.0/24" }, "opdrachtregel");
        Assert.False(r.Ok);
        Assert.Equal(IpRestrictionTexts.Unrestricted, Assert.Single(r.Errors));
        Assert.Equal(new[] { "192.0.2.0/24" }, (await p.GetAsync()).AllowedRanges);
    }

    [Fact]
    public void Too_many_ranges_are_refused_like_on_the_tab() =>
        Assert.Contains(PortalOptionsValidator.ValidateRanges(Enumerable.Range(1, PortalOptionsValidator.MaxRanges + 1).Select(i => $"192.0.2.{i}").ToList()),
            x => x.Contains("maximaal"));
}
