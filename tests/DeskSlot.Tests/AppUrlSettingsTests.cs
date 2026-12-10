using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>
/// The web address of the app lives in the general settings (page Instellingen, tabblad
/// Algemeen). One source (IAppUrlProvider), a one-off move from the calendar link after the update (tested with a
/// database in the old format), the save with its check and audit line, the commands that keep it, and the warning when
/// the admin uses another host name.
/// </summary>
public class AppUrlSettingsTests
{
    private const string Url = "https://deskslot.example.nl/";
    private static readonly IPAddress Admin = IPAddress.Parse("192.0.2.10");

    private static PortalSettings Create(TestEnv e) =>
        new(e.Factory, new SchedulingSettings(e.Factory, Options.Create(SchedulingOptions.Standard())), new PortalOptions());

    /// <summary>The settings of the calendar link as older versions stored them, with the key AppUrl.</summary>
    private static void StoreOldCalendar(TestEnv e, string json)
    {
        using var db = e.Factory.CreateDbContext();
        db.Settings.Add(new Setting { Key = "calendar", Value = json });
        db.SaveChanges();
    }

    private const string OldCalendar =
        """{"Enabled":true,"Kind":"ExchangeOnPremises","ServiceUrl":"https://mail.voorbeeld.nl/EWS/Exchange.asmx","Mailbox":"balie@voorbeeld.nl","KerberosOnly":true,"AllowedDomains":["voorbeeld.nl"],"Location":"Balie","Category":"Reservering Servicedesk","DevEmailDomain":"","AppointmentText":"<p>Eigen tekst</p>","AppUrl":"https://DeskSlot.Example.nl"}""";

    private static string CalendarJson(TestEnv e)
    {
        using var db = e.Factory.CreateDbContext();
        return db.Settings.AsNoTracking().Single(s => s.Key == "calendar").Value;
    }

    private static List<AuditEntry> Lines(TestEnv e, string key)
    {
        using var db = e.Factory.CreateDbContext();
        return db.AuditLog.AsNoTracking().Where(a => a.Action == key).ToList();
    }

    [Fact]
    public async Task An_address_stored_with_the_calendar_link_moves_once_with_an_audit_line_with_its_source()
    {
        using var e = new TestEnv();
        var portal = Create(e);
        await portal.EnsureStoredAsync(AuditSources.Defaults);
        StoreOldCalendar(e, OldCalendar);

        Assert.Equal(Url, await portal.MoveAppUrlFromCalendarAsync());
        Assert.Equal(Url, await portal.GetAppUrlAsync());

        // The calendar settings keep everything else and no longer hold the address.
        var calendar = JsonNode.Parse(CalendarJson(e))!.AsObject();
        Assert.False(calendar.ContainsKey("AppUrl"));
        var read = await new CalendarSettings(e.Factory, e.Time).GetAsync();
        Assert.True(read.Enabled);
        Assert.Equal("balie@voorbeeld.nl", read.Mailbox);
        Assert.Equal("<p>Eigen tekst</p>", read.AppointmentText);

        var line = Assert.Single(Lines(e, AuditKeys.SettingsAppUrlMoved)).Shown();
        Assert.Equal(AuditWho.System, line.Who);
        Assert.Equal(AuditTexts.AppUrlMovedText, line.Action);
        Assert.Equal("bron: agendakoppeling; webadres van de app: " + Url, line.Details);

        // Once: a second start moves nothing and writes no second line.
        Assert.Null(await portal.MoveAppUrlFromCalendarAsync());
        Assert.Single(Lines(e, AuditKeys.SettingsAppUrlMoved));
        Assert.Equal(Url, await portal.GetAppUrlAsync());
    }

    [Fact]
    public async Task The_old_calendar_json_is_still_read_and_the_move_also_works_before_the_settings_are_stored()
    {
        using var e = new TestEnv();
        StoreOldCalendar(e, OldCalendar);
        Assert.Equal("Balie", (await new CalendarSettings(e.Factory, e.Time).GetAsync()).Location);   // the unknown key is ignored
        var portal = Create(e);
        Assert.Equal(Url, await portal.MoveAppUrlFromCalendarAsync());
        Assert.Equal(Url, await portal.GetAppUrlAsync());
        Assert.Equal(PortalOptions.DefaultOrganizationName, (await portal.GetAsync()).OrganizationName);
    }

    [Fact]
    public async Task An_address_already_in_the_settings_stays_and_an_empty_old_value_moves_nothing()
    {
        using var e = new TestEnv();
        var portal = Create(e);
        await portal.EnsureStoredAsync(AuditSources.Defaults);
        Assert.True((await portal.SaveAsync(new PortalOptions { AppUrl = "https://nieuw.example.nl/" }, portal.TimeZoneId, "beheerder", Admin, false, false)).Ok);
        StoreOldCalendar(e, OldCalendar);
        Assert.Null(await portal.MoveAppUrlFromCalendarAsync());
        Assert.Equal("https://nieuw.example.nl/", await portal.GetAppUrlAsync());
        Assert.False(JsonNode.Parse(CalendarJson(e))!.AsObject().ContainsKey("AppUrl"));
        Assert.Empty(Lines(e, AuditKeys.SettingsAppUrlMoved));

        using var empty = new TestEnv();
        var other = Create(empty);
        StoreOldCalendar(empty, """{"Enabled":false,"AppUrl":""}""");
        Assert.Null(await other.MoveAppUrlFromCalendarAsync());
        Assert.Equal("", await other.GetAppUrlAsync());
        Assert.Empty(Lines(empty, AuditKeys.SettingsAppUrlMoved));
    }

    [Fact]
    public async Task Without_calendar_settings_or_with_unreadable_ones_nothing_changes()
    {
        using var e = new TestEnv();
        var portal = Create(e);
        Assert.Null(await portal.MoveAppUrlFromCalendarAsync());
        StoreOldCalendar(e, "{niet te lezen");
        Assert.Null(await portal.MoveAppUrlFromCalendarAsync());
        Assert.Equal("{niet te lezen", CalendarJson(e));
    }

    [Fact]
    public async Task Saving_normalizes_checks_and_audits_the_address_and_the_commands_keep_it()
    {
        using var e = new TestEnv();
        var portal = Create(e);
        await portal.EnsureStoredAsync(AuditSources.Defaults);

        var refused = await portal.SaveAsync(new PortalOptions { AppUrl = "https://10.1.2.3/" }, portal.TimeZoneId, "beheerder", Admin, false, false);
        Assert.False(refused.Ok);
        Assert.Contains(AppointmentTexts.UrlIpAddress, refused.Errors);

        var saved = await portal.SaveAsync(new PortalOptions { AppUrl = " https://DeskSlot.Example.nl " }, portal.TimeZoneId, "beheerder", Admin, false, false);
        Assert.True(saved.Ok);
        Assert.Equal(Url, await portal.GetAppUrlAsync());
        Assert.Equal("webadres van de app: (leeg) → " + Url, saved.Changes);

        // The emergency commands change only the IP rules (Copy keeps the address).
        await portal.SetIpRestrictionAsync(new[] { "192.0.2.0/24" }, AuditWho.CommandLine);
        Assert.Equal(Url, await portal.GetAppUrlAsync());
        await portal.ResetIpRestrictionAsync(AuditWho.CommandLine);
        Assert.Equal(Url, await portal.GetAppUrlAsync());

        // Emptying it is allowed (then the sentence with the link is left out).
        Assert.True((await portal.SaveAsync(new PortalOptions(), portal.TimeZoneId, "beheerder", Admin, false, false)).Ok);
        Assert.Equal("", await portal.GetAppUrlAsync());
    }

    [Theory]
    [InlineData("https://deskslot.example.nl/", "deskslot.example.nl", false)]
    [InlineData("https://deskslot.example.nl/", "DESKSLOT.Example.NL", false)]   // case does not count
    [InlineData("https://deskslot.example.nl:8443/", "deskslot.example.nl", false)]   // the port does not count
    [InlineData("https://deskslot.example.nl/", "deskslot.example.nl.", false)]   // a trailing dot does not count
    [InlineData("https://a.voorbeeld.nl/", "b.voorbeeld.nl", true)]
    [InlineData("https://deskslot.example.nl/", "localhost", true)]
    [InlineData("", "localhost", false)]   // empty has its own message
    [InlineData("https://10.1.2.3/", "localhost", false)]   // not valid: its own message
    [InlineData("https://deskslot.example.nl/", "", false)]   // unknown host
    public void The_warning_compares_only_the_host_name(string appUrl, string host, bool warns)
    {
        var w = AppUrlRules.HostMismatch(appUrl, host);
        Assert.Equal(warns, w is not null);
        if (warns) Assert.Equal(string.Format(AppointmentTexts.AppUrlOtherHost, appUrl, host.ToLowerInvariant()), w);
    }

    [Fact]
    public void The_warning_has_the_sentence_of_the_assignment()
    {
        Assert.Equal("Het webadres van de app (https://a.voorbeeld.nl/) is niet de naam waarop je dit beheer gebruikt (b.voorbeeld.nl). De links in de e-mails en de aanmelding met SSO moeten dezelfde naam gebruiken.",
            AppUrlRules.HostMismatch("https://a.voorbeeld.nl", "b.voorbeeld.nl"));
    }
}
