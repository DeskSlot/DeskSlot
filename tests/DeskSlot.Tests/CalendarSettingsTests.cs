using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>Tab "Agenda en e-mail": the rules for URL and fields, and saving with audit.</summary>
public class CalendarOptionsRulesTests
{
    [Theory]
    [InlineData("https://mail.voorbeeld.nl/EWS/Exchange.asmx", null)]
    [InlineData("https://mail.voorbeeld.nl:443/EWS/Exchange.asmx", null)]
    [InlineData("http://mail.voorbeeld.nl/EWS/Exchange.asmx", CalendarSettingsTexts.UrlNotHttps)]
    [InlineData("https://mail.voorbeeld.nl:8443/EWS/Exchange.asmx", CalendarSettingsTexts.UrlNotPort443)]
    [InlineData("https://192.0.2.10/EWS/Exchange.asmx", CalendarSettingsTexts.UrlIpAddress)]
    [InlineData("https://[2001:db8::1]/EWS/Exchange.asmx", CalendarSettingsTexts.UrlIpAddress)]
    [InlineData("https://192.168.3/EWS/Exchange.asmx", CalendarSettingsTexts.UrlIpAddress)]   // short form
    [InlineData("https://192.0.2.151/EWS/Exchange.asmx", CalendarSettingsTexts.UrlIpAddress)]
    [InlineData("https://0xC0.0xA8.3.151/EWS/Exchange.asmx", CalendarSettingsTexts.UrlIpAddress)]   // hexadecimal
    [InlineData("https://0300.0250.3.151/EWS/Exchange.asmx", CalendarSettingsTexts.UrlIpAddress)]   // octal
    [InlineData("https://3232236311/EWS/Exchange.asmx", CalendarSettingsTexts.UrlIpAddress)]   // decimal
    [InlineData("https://0xC0A80397/EWS/Exchange.asmx", CalendarSettingsTexts.UrlIpAddress)]
    [InlineData("https://[::1]/EWS/Exchange.asmx", CalendarSettingsTexts.UrlIpAddress)]
    [InlineData("https://[::ffff:192.0.2.151]/EWS/Exchange.asmx", CalendarSettingsTexts.UrlIpAddress)]
    [InlineData("https://127.1/EWS/Exchange.asmx", CalendarSettingsTexts.UrlIpAddress)]
    [InlineData("https://exchange.voorbeeld.nl./EWS/Exchange.asmx", CalendarSettingsTexts.UrlNoDot)]   // dot at the end
    [InlineData("https://mail/EWS/Exchange.asmx", CalendarSettingsTexts.UrlNoDot)]
    [InlineData("https://mail.voorbeeld.nl./EWS/Exchange.asmx", CalendarSettingsTexts.UrlNoDot)]
    [InlineData("https://iemand:geheim@mail.voorbeeld.nl/EWS/Exchange.asmx", CalendarSettingsTexts.UrlUserInfo)]
    [InlineData("https://mail.voorbeeld.nl/EWS/Exchange.asmx?x=1", CalendarSettingsTexts.UrlQuery)]
    [InlineData("geen adres", CalendarSettingsTexts.UrlInvalid)]
    [InlineData("ftp://mail.voorbeeld.nl/", CalendarSettingsTexts.UrlNotHttps)]
    public void The_ews_url_must_be_https_on_443_with_a_full_name(string url, string? expected) =>
        Assert.Equal(expected, CalendarOptionsRules.CheckUrl(url));

    [Fact]
    public void Cleaning_trims_lowercases_and_removes_duplicate_domains()
    {
        var c = CalendarOptionsRules.Clean(new CalendarOptions
        {
            ServiceUrl = "  https://mail.voorbeeld.nl/EWS/Exchange.asmx ", Mailbox = " Balie@Voorbeeld.NL ",
            AllowedDomains = new() { "@Voorbeeld.NL", " ", "voorbeeld.nl", "example.nl" }, Location = " Balie\u0007 ", Category = "Reservering"
        });
        Assert.Equal("https://mail.voorbeeld.nl/EWS/Exchange.asmx", c.ServiceUrl);
        Assert.Equal("balie@voorbeeld.nl", c.Mailbox);
        Assert.Equal(new[] { "voorbeeld.nl", "example.nl" }, c.AllowedDomains);
        Assert.Equal("Balie", c.Location);
        Assert.Empty(CalendarOptionsRules.Validate(c));
    }

    [Fact]
    public void Switching_on_needs_url_mailbox_and_a_domain()
    {
        var errors = CalendarOptionsRules.Validate(CalendarOptionsRules.Clean(new CalendarOptions { Enabled = true }));
        Assert.Contains(CalendarSettingsTexts.EnabledNeedsUrl, errors);
        Assert.Contains(CalendarSettingsTexts.EnabledNeedsMailbox, errors);
        Assert.Contains(CalendarSettingsTexts.EnabledNeedsDomains, errors);
        Assert.Empty(CalendarOptionsRules.Validate(CalendarOptionsRules.Clean(new CalendarOptions())));   // off and empty is fine
    }

    [Theory]
    [InlineData("balie", null)]
    [InlineData("balie@voorbeeld", null)]
    [InlineData("balie voorbeeld.nl", null)]
    [InlineData(null, "voorbeeld")]
    [InlineData(null, "-voorbeeld.nl")]
    [InlineData(null, "voor beeld.nl")]
    public void Wrong_mailbox_or_domain_is_refused(string? mailbox, string? domain)
    {
        var o = CalendarOptionsRules.Clean(new CalendarOptions { Mailbox = mailbox ?? "", AllowedDomains = domain == null ? new() : new() { domain } });
        Assert.NotEmpty(CalendarOptionsRules.Validate(o));
    }

    [Fact]
    public void Kerberos_only_is_on_by_default()
    {
        Assert.True(new CalendarOptions().KerberosOnly);
        Assert.False(new CalendarOptions().Enabled);
        Assert.Equal(CalendarKind.ExchangeOnPremises, new CalendarOptions().Kind);
    }
}

public class CalendarSettingsSaveTests
{
    private static CalendarOptions Good(bool enabled = false) => new()
    {
        Enabled = enabled, ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl",
        AllowedDomains = new() { "voorbeeld.nl" }, Location = "Servicebalie", Category = "Reservering Servicedesk"
    };

    private static List<AuditEntry> Audit(TestEnv e)
    {
        using var db = e.Factory.CreateDbContext();
        return db.AuditLog.AsNoTracking().OrderBy(a => a.Id).ToList().Select(a => a.Shown()).ToList();
    }

    [Fact]
    public async Task Saving_stores_the_settings_with_an_audit_line_of_old_and_new()
    {
        using var e = new TestEnv();
        var s = new CalendarSettings(e.Factory, e.Time);
        var r = await s.SaveAsync(Good(), "beheerder1", false);
        Assert.True(r.Ok);

        var stored = await s.GetAsync();
        Assert.Equal("https://mail.voorbeeld.nl/EWS/Exchange.asmx", stored.ServiceUrl);
        Assert.Equal("balie@voorbeeld.nl", stored.Mailbox);
        Assert.True(stored.KerberosOnly);
        var line = Audit(e).Last();
        Assert.Equal(AuditTexts.CalendarChangedText, line.Action);
        Assert.Equal("beheerder1", line.Who);
        Assert.Contains("EWS-URL: (leeg) → https://mail.voorbeeld.nl/EWS/Exchange.asmx", line.Details);
        Assert.Contains("balie-postbus: (leeg) → balie@voorbeeld.nl", line.Details);

        var again = await s.SaveAsync(Good(), "beheerder1", false);
        Assert.Equal(CalendarSettingsTexts.NoChanges, again.Changes);
        Assert.Single(Audit(e), a => a.Action == AuditTexts.CalendarChangedText);

        var o = Good();
        o.KerberosOnly = false;
        await s.SaveAsync(o, "beheerder1", false);
        Assert.Contains("alleen Kerberos: aan → uit", Audit(e).Last().Details);
    }

    [Fact]
    public async Task Invalid_settings_are_not_saved()
    {
        using var e = new TestEnv();
        var s = new CalendarSettings(e.Factory, e.Time);
        var o = Good();
        o.ServiceUrl = "http://mail.voorbeeld.nl/EWS/Exchange.asmx";
        var r = await s.SaveAsync(o, "beheerder1", false);
        Assert.False(r.Ok);
        Assert.Contains(CalendarSettingsTexts.UrlNotHttps, r.Errors);
        Assert.Equal("", (await s.GetAsync()).ServiceUrl);
        Assert.Empty(Audit(e));
    }

    [Fact]
    public async Task Switching_on_asks_confirmation_with_the_number_of_future_appointments()
    {
        using var e = new TestEnv();
        var s = new CalendarSettings(e.Factory, e.Time);
        await s.SaveAsync(Good(), "beheerder1", false);
        Assert.True((await e.BookFor("ABCD", e.Slot(2))).Ok);
        Assert.True((await e.BookFor("EFGH", e.Slot(4))).Ok);
        var cancelled = await e.BookFor("IJKL", e.Slot(6));
        await e.Booking.CancelAsync(cancelled.Reservation!.Id, "IJKL");   // cancelled: not counted

        var ask = await s.SaveAsync(Good(enabled: true), "beheerder1", false);
        Assert.True(ask.NeedsConfirmation);
        Assert.Equal(2, ask.PendingFuture);
        Assert.False((await s.GetAsync()).Enabled);   // nothing saved yet

        var done = await s.SaveAsync(Good(enabled: true), "beheerder1", true);
        Assert.True(done.Ok);
        Assert.True((await s.GetAsync()).Enabled);
        var details = Audit(e).Last().Details;
        Assert.Contains("koppeling: uit → aan", details);
        Assert.Contains("2 toekomstige afspraken worden alsnog verstuurd", details);
    }

    [Fact]
    public async Task One_waiting_appointment_is_written_in_the_singular()
    {
        using var e = new TestEnv();
        var s = new CalendarSettings(e.Factory, e.Time);
        await s.SaveAsync(Good(), "beheerder1", false);
        Assert.True((await e.BookFor("ABCD", e.Slot(2))).Ok);
        await s.SaveAsync(Good(enabled: true), "beheerder1", true);
        Assert.Contains("1 toekomstige afspraak wordt alsnog verstuurd", Audit(e).Last().Details);
    }

    [Fact]
    public async Task Appointments_in_the_past_are_not_counted()
    {
        using var e = new TestEnv();
        var s = new CalendarSettings(e.Factory, e.Time);
        Assert.True((await e.BookFor("ABCD", e.Slot(2))).Ok);
        e.Time.Now = new DateTimeOffset(e.Slot(2).EndUtc.AddHours(1), TimeSpan.Zero);
        Assert.Equal(0, await s.CountPendingFutureAsync());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task A_changed_url_or_mailbox_switches_the_link_off(bool changeUrl, bool changeMailbox)
    {
        using var e = new TestEnv();
        var s = new CalendarSettings(e.Factory, e.Time);
        await s.SaveAsync(Good(), "beheerder1", false);
        await s.SaveAsync(Good(enabled: true), "beheerder1", true);
        Assert.True((await s.GetAsync()).Enabled);

        var o = Good(enabled: true);
        if (changeUrl) o.ServiceUrl = "https://exchange.voorbeeld.nl/EWS/Exchange.asmx";
        if (changeMailbox) o.Mailbox = "andere-balie@voorbeeld.nl";
        var r = await s.SaveAsync(o, "beheerder2", false);

        Assert.True(r.Ok);
        Assert.True(r.SwitchedOff);
        Assert.False((await s.GetAsync()).Enabled);
        var line = Audit(e).Last();
        Assert.Equal("beheerder2", line.Who);
        Assert.Contains(AuditTexts.CalendarSwitchedOff, line.Details);
        Assert.Contains("koppeling: aan → uit", line.Details);
        Assert.Contains(changeUrl ? "EWS-URL: https://mail.voorbeeld.nl/EWS/Exchange.asmx → https://exchange.voorbeeld.nl/EWS/Exchange.asmx"
            : "balie-postbus: balie@voorbeeld.nl → andere-balie@voorbeeld.nl", line.Details);
    }

    [Fact]
    public async Task Other_changes_keep_the_link_on()
    {
        using var e = new TestEnv();
        var s = new CalendarSettings(e.Factory, e.Time);
        await s.SaveAsync(Good(), "beheerder1", false);
        await s.SaveAsync(Good(enabled: true), "beheerder1", true);
        var o = Good(enabled: true);
        o.Location = "Balie, tweede verdieping";
        var r = await s.SaveAsync(o, "beheerder1", false);
        Assert.False(r.SwitchedOff);
        Assert.True((await s.GetAsync()).Enabled);
    }
}
