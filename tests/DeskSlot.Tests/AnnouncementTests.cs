using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>The rules of the announcement banner: active or not, validation, cleaning and the audit text.</summary>
public class AnnouncementRulesTests
{
    private static readonly DateOnly Today = new(2026, 11, 12);

    private static AnnouncementOptions On(DateOnly? from = null, DateOnly? until = null) =>
        new() { Enabled = true, Level = AnnouncementRules.Warning, Text = "De balie is gesloten.", From = from, Until = until };

    [Fact]
    public void Switched_on_without_dates_is_active() => Assert.True(AnnouncementRules.IsActive(On(), Today));

    [Fact]
    public void Switched_off_is_never_active()
    {
        var o = On(Today, Today);
        o.Enabled = false;
        Assert.False(AnnouncementRules.IsActive(o, Today));
    }

    [Fact]
    public void Before_the_first_day_it_is_not_active_and_on_the_first_day_it_is()
    {
        Assert.False(AnnouncementRules.IsActive(On(from: Today.AddDays(1)), Today));
        Assert.True(AnnouncementRules.IsActive(On(from: Today), Today));
    }

    [Fact]
    public void On_the_last_day_it_is_active_and_the_day_after_it_is_not()
    {
        Assert.True(AnnouncementRules.IsActive(On(until: Today), Today));
        Assert.False(AnnouncementRules.IsActive(On(until: Today.AddDays(-1)), Today));
    }

    [Fact]
    public void Without_text_or_with_an_unknown_level_it_is_not_active()
    {
        var o = On();
        o.Text = "";
        Assert.False(AnnouncementRules.IsActive(o, Today));
        o = On();
        o.Level = "Groen";
        Assert.False(AnnouncementRules.IsActive(o, Today));
    }

    [Fact]
    public void Today_is_the_day_of_the_app_not_of_the_utc_clock()
    {
        var zone = TimeZoneHelper.Find("Europe/Amsterdam");
        // 23:30 UTC on 11 November is 00:30 on 12 November in Amsterdam (winter time).
        Assert.Equal(new DateOnly(2026, 11, 12), AnnouncementRules.Today(new DateTimeOffset(2026, 11, 11, 23, 30, 0, TimeSpan.Zero), zone));
        // The last day ends at midnight local time: at 23:59 local the banner is still there.
        Assert.True(AnnouncementRules.IsActive(On(until: new DateOnly(2026, 11, 12)),
            AnnouncementRules.Today(new DateTimeOffset(2026, 11, 12, 22, 59, 0, TimeSpan.Zero), zone)));
        Assert.False(AnnouncementRules.IsActive(On(until: new DateOnly(2026, 11, 12)),
            AnnouncementRules.Today(new DateTimeOffset(2026, 11, 12, 23, 0, 0, TimeSpan.Zero), zone)));
    }

    [Fact]
    public void Validation_requires_text_when_switched_on_a_known_level_at_most_300_characters_and_until_not_before_from()
    {
        Assert.Empty(AnnouncementRules.Validate(On(Today, Today)));
        var empty = On(); empty.Text = "";
        Assert.Equal([AnnouncementTexts.TextRequired], AnnouncementRules.Validate(empty));
        empty.Enabled = false;
        Assert.Empty(AnnouncementRules.Validate(empty));   // off and empty may be saved
        var level = On(); level.Level = "Rood";
        Assert.Equal([AnnouncementTexts.UnknownLevel], AnnouncementRules.Validate(level));
        var max = On(); max.Text = new string('a', AnnouncementRules.MaxLength);
        Assert.Empty(AnnouncementRules.Validate(max));
        var tooLong = On(); tooLong.Text = new string('a', AnnouncementRules.MaxLength + 1);
        Assert.Equal([string.Format(AnnouncementTexts.TooLong, 300)], AnnouncementRules.Validate(tooLong));
        Assert.Equal([AnnouncementTexts.UntilBeforeFrom], AnnouncementRules.Validate(On(Today, Today.AddDays(-1))));
    }

    [Fact]
    public void Cleaning_trims_keeps_line_breaks_and_removes_other_control_characters()
    {
        var o = On();
        o.Text = "  Regel een\r\nRegel twee\rRegel drie\u0007\t \n";
        o.Level = " Outage ";
        var c = AnnouncementRules.Clean(o);
        Assert.Equal("Regel een\nRegel twee\nRegel drie", c.Text);
        Assert.Equal(AnnouncementRules.Outage, c.Level);
    }

    [Fact]
    public void Html_stays_text_after_cleaning()
    {
        var o = On();
        o.Text = "<b>Let op</b> <script>alert(1)</script>";
        Assert.Equal("<b>Let op</b> <script>alert(1)</script>", AnnouncementRules.Clean(o).Text);
    }

    [Fact]
    public void Changes_name_only_the_changed_fields_with_old_and_new()
    {
        var old = new AnnouncementOptions();
        var @new = On(from: Today);
        @new.Level = AnnouncementRules.Outage;
        Assert.Equal("tonen: uit → aan; niveau: Info → Storing; tekst: (leeg) → \"De balie is gesloten.\"; tonen vanaf: (leeg) → 2026-11-12",
            AuditEvents.AnnouncementChanged(AnnouncementRules.Changes(old, @new)).Text);
        Assert.Equal(0, AnnouncementRules.Changes(@new, @new.Copy()).Count);
    }
}

/// <summary>Saving and reading the announcement in the Settings table, with the audit line and the backup.</summary>
public class AnnouncementSettingsTests
{
    [Fact]
    public async Task Nothing_stored_means_off_and_no_active_announcement()
    {
        using var e = new TestEnv();
        var s = new AnnouncementSettings(e.Factory);
        Assert.False((await s.GetAsync()).Enabled);
        Assert.Null(await s.GetActiveAsync(new DateOnly(2026, 11, 12)));
    }

    [Fact]
    public async Task Saving_stores_the_clean_value_and_writes_one_audit_line_with_the_changed_fields()
    {
        using var e = new TestEnv();
        var s = new AnnouncementSettings(e.Factory);
        var r = await s.SaveAsync(new AnnouncementOptions { Enabled = true, Level = "Info", Text = "  Vandaag open tot 15:00  " }, "beheerder1");
        Assert.True(r.Ok);
        Assert.Equal("Vandaag open tot 15:00", (await s.GetActiveAsync(new DateOnly(2026, 11, 12)))!.Text);
        using (var db = e.Factory.CreateDbContext())
        {
            var line = Assert.Single(db.AuditLog.ToList().Where(a => a.ActionText() == AuditTexts.AnnouncementChangedText).Select(a => a.Shown()));
            Assert.Equal("beheerder1", line.Who);
            Assert.Equal("tonen: uit → aan; tekst: (leeg) → \"Vandaag open tot 15:00\"", line.Details);
        }
        // the same again: no change, no second line
        var again = await s.SaveAsync(new AnnouncementOptions { Enabled = true, Level = "Info", Text = "Vandaag open tot 15:00" }, "beheerder1");
        Assert.Equal(AnnouncementTexts.NoChanges, again.Changes);
        using (var db = e.Factory.CreateDbContext())
            Assert.Single(db.AuditLog.ToList().Where(a => a.ActionText() == AuditTexts.AnnouncementChangedText).Select(a => a.Shown()));
    }

    [Fact]
    public async Task An_invalid_announcement_is_not_saved()
    {
        using var e = new TestEnv();
        var s = new AnnouncementSettings(e.Factory);
        var r = await s.SaveAsync(new AnnouncementOptions { Enabled = true, Level = "Info", Text = " " }, "beheerder1");
        Assert.False(r.Ok);
        Assert.Equal([AnnouncementTexts.TextRequired], r.Errors);
        Assert.False((await s.GetAsync()).Enabled);
        using var db = e.Factory.CreateDbContext();
        Assert.DoesNotContain(db.AuditLog.ToList(), a => a.ActionText() == AuditTexts.AnnouncementChangedText);
    }

    [Fact]
    public async Task A_damaged_stored_value_shows_no_banner()
    {
        using var e = new TestEnv();
        using (var db = e.Factory.CreateDbContext())
        {
            db.Settings.Add(new Setting { Key = "announcement", Value = "{niet geldig" });
            db.SaveChanges();
        }
        Assert.Null(await new AnnouncementSettings(e.Factory).GetActiveAsync(new DateOnly(2026, 11, 12)));
    }

    [Fact]
    public async Task The_daily_backup_holds_the_announcement_and_a_restore_brings_it_back()
    {
        using var e = new BackupEnv();
        var s = new AnnouncementSettings(e.Factory);
        await s.SaveAsync(new AnnouncementOptions { Enabled = true, Level = "Outage", Text = "Storing in de agenda", Until = new DateOnly(2026, 11, 30) }, "beheerder1");
        var run = await e.Service.RunAsync("systeem");
        Assert.Equal(DeskSlot.Data.Backups.BackupRunStatus.Ok, run.Status);
        await s.SaveAsync(new AnnouncementOptions { Enabled = false, Level = "Info", Text = "" }, "beheerder1");

        // A restore (TECHNISCHE-NASLAG 8.9) puts the copy in place of the database; read the copy as that database.
        var restored = Path.Combine(e.Root, "hersteld.db");
        File.Copy(Path.Combine(e.Backup, run.File!), restored);
        var back = await new AnnouncementSettings(new TestFactory($"Data Source={restored}")).GetAsync();
        Assert.True(back.Enabled);
        Assert.Equal(AnnouncementRules.Outage, back.Level);
        Assert.Equal("Storing in de agenda", back.Text);
        Assert.Equal(new DateOnly(2026, 11, 30), back.Until);
        SqliteConnection.ClearAllPools();
    }
}

/// <summary>The colours of the banner are tokens with enough contrast, in light and dark (rule 6 and 9).</summary>
public class AnnouncementTokenTests
{
    private static string TokensCss() => TokenContrast.Css();
    private static Dictionary<string, string> Block(string css, string start) => TokenContrast.Block(css, start);
    private static double Contrast(string a, string b) => TokenContrast.Contrast(a, b);

    /// <summary>A continuing appointment in the PDF is --mut on --tint (the light values, as ReportStyle reads them).</summary>
    [Fact]
    public void The_continuation_in_the_day_grid_has_muted_text_on_the_tint_with_at_least_4_5_to_1()
    {
        var light = Block(TokensCss(), ":root {");
        Assert.True(Contrast(light["--mut"], light["--tint"]) >= 4.5, $"--mut op --tint: {Contrast(light["--mut"], light["--tint"]):F2}");
    }

    [Theory]
    [InlineData(":root {")]
    [InlineData("@media (prefers-color-scheme: dark)")]
    public void Every_level_has_text_and_background_with_at_least_4_5_to_1(string block)
    {
        var tokens = Block(TokensCss(), block);
        foreach (var level in new[] { "info", "warn", "outage" })
        {
            var ratio = Contrast(tokens[$"--nt-{level}"], tokens[$"--nt-{level}bg"]);
            Assert.True(ratio >= 4.5, $"{block} {level}: {ratio:0.00}");
        }
    }
}
