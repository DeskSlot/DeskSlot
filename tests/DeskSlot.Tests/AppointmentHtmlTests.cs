using AngleSharp.Html.Parser;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>The text of the appointment as HTML from a template.</summary>
public class AppointmentHtmlTests
{
    private const string Url = "https://deskslot.example.nl/";
    private static readonly MailColors Colors = new("#f4f7fb", "#ffffff", "#1b2430", "#556070", "#0b4a8f", "#ffffff", "#cfd9e6", "#e6eef9", "'Segoe UI', Arial, sans-serif");

    private static AppointmentValues Values(string name = "Naam ABCD", string instructions = "<p>Neem je laptop mee.</p>", string url = Url) =>
        new(name, "Laptop vervangen", "maandag 2 november 2026", "09:00", instructions, url, Assets: Array.Empty<BookedAsset>());

    private static string Fill(string template, AppointmentValues? v = null) => AppointmentHtml.Content(template, v ?? Values(), Colors);

    [Fact]
    public void All_placeholders_are_filled_in()
    {
        var html = Fill("<p>{naam} | {dienst} | {datum} | {tijd}</p><p>{instructies}</p><p>Link: {link}</p>");
        Assert.Equal("Naam ABCD | Laptop vervangen | maandag 2 november 2026 | 09:00\n\nNeem je laptop mee.\n\nLink: " + AppointmentTexts.LinkText, MailText.Of(html));
        var a = new HtmlParser().ParseDocument(html).QuerySelector("a")!;
        Assert.Equal(Url, a.GetAttribute("href"));
        Assert.Null(a.GetAttribute("target"));
    }

    [Fact]
    public void The_text_of_the_service_wins_then_the_default_text_then_the_text_in_the_code()
    {
        Assert.Equal("<p>Eigen</p>", AppointmentHtml.ChooseTemplate("<p>Eigen</p>", "<p>Standaard</p>"));
        Assert.Equal("<p>Standaard</p>", AppointmentHtml.ChooseTemplate("", "<p>Standaard</p>"));
        Assert.Equal("<p>Standaard</p>", AppointmentHtml.ChooseTemplate("<p> </p>", "<p>Standaard</p>"));   // an empty editor
        Assert.Equal(RichText.CleanForMail(AppointmentTexts.DefaultTemplate), AppointmentHtml.ChooseTemplate(null, ""));
    }

    [Fact]
    public void The_text_in_the_code_keeps_the_former_opening_sentence()
    {
        var html = Fill(AppointmentHtml.ChooseTemplate("", ""));
        Assert.StartsWith("Beste Naam ABCD, je hebt een afspraak voor Laptop vervangen op maandag 2 november 2026 om 09:00.\n\nNeem je laptop mee.\n\nWil je de afspraak wijzigen of annuleren? Gebruik deze link: ", MailText.Of(html));
    }

    [Fact]
    public void Without_a_web_address_the_paragraph_with_the_link_is_left_out()
    {
        var html = Fill(AppointmentHtml.ChooseTemplate("", ""), Values(url: ""));
        Assert.DoesNotContain("wijzigen of annuleren", html);
        Assert.DoesNotContain("<a", html);
        Assert.DoesNotContain("{link}", html);
        // Also in a list item.
        Assert.Equal("Eén", MailText.Of(Fill("<ul><li>Eén</li><li>Link: {link}</li></ul>", Values(url: ""))));
    }

    [Fact]
    public void Without_instructions_their_paragraph_is_left_out()
    {
        var html = Fill("<p>Start</p><p>{instructies}</p><p>Eind</p>", Values(instructions: ""));
        Assert.Equal("Start\n\nEind", MailText.Of(html));
    }

    [Fact]
    public void Instructions_with_a_list_take_the_place_of_their_paragraph()
    {
        var html = Fill("<p>{instructies}</p>", Values(instructions: "<p>Neem mee:</p><ul><li>laptop</li><li>lader</li></ul>"));
        Assert.DoesNotContain("<p><p>", html);
        Assert.Equal("Neem mee:\n\nlaptop\n\nlader", MailText.Of(html));
        // Plain text (as before the migration) becomes a paragraph of its own.
        Assert.StartsWith("<p", Fill("<p>{instructies}</p>", Values(instructions: "Neem je pas mee.")));
    }

    [Fact]
    public void An_unknown_placeholder_stays_as_typed()
    {
        Assert.Equal("Hallo {voornaam} en {Naam}", MailText.Of(Fill("<p>Hallo {voornaam} en {Naam}</p>")));
    }

    [Theory]
    [InlineData("{link}")]
    [InlineData("{instructies}")]
    [InlineData("{naam}")]
    public void A_name_with_a_placeholder_is_not_filled_in_again(string name)
    {
        var html = Fill("<p>Beste {naam}, zie {link}</p><p>{instructies}</p>", Values(name: name));
        Assert.StartsWith("Beste " + name + ", zie ", MailText.Of(html));
        Assert.Single(new HtmlParser().ParseDocument(html).QuerySelectorAll("a"));
    }

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<b>Vet</b>")]
    [InlineData("Jan \"de\" O'Brien & <i>co</i>")]
    [InlineData("Regel 1\nRegel 2")]
    public void Values_are_encoded_and_never_become_markup(string name)
    {
        var html = Fill("<p>Beste {naam}.</p>", Values(name: name));
        var doc = new HtmlParser().ParseDocument(html);
        Assert.Empty(doc.QuerySelectorAll("script,b,i"));
        Assert.Equal("Beste " + name + ".", doc.QuerySelector("p")!.TextContent);
    }

    [Fact]
    public void A_very_long_name_is_filled_in_as_text()
    {
        var name = new string('x', 5000);
        Assert.Contains(name, MailText.Of(Fill("<p>{naam}</p>", Values(name: name))));
    }

    [Fact]
    public void The_template_is_cleaned_before_it_is_filled_in()
    {
        var html = Fill("<p onclick=\"x()\">Hoi {naam}</p><script>alert(1)</script><img src=\"https://example.nl/a.png\" onerror=\"x()\"><iframe src=\"https://example.nl\"></iframe>");
        Assert.DoesNotContain("onclick", html);
        Assert.DoesNotContain("onerror", html);
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("<iframe", html);
        Assert.Equal("Hoi Naam ABCD", MailText.Of(html));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("/r/relatief")]
    [InlineData("http://example.nl")]
    public void Only_https_and_mailto_links_stay(string href)
    {
        var html = Fill($"<p><a href=\"{href}\">klik</a></p>");
        Assert.DoesNotContain("<a", html);
        Assert.Equal("klik", MailText.Of(html));
    }

    [Fact]
    public void Https_and_mailto_links_stay_without_target()
    {
        var doc = new HtmlParser().ParseDocument(Fill("<p><a href=\"https://example.nl/info\">info</a> <a href=\"mailto:balie@example.nl\">mail</a></p>"));
        Assert.Equal(new[] { "https://example.nl/info", "mailto:balie@example.nl" }, doc.QuerySelectorAll("a").Select(a => a.GetAttribute("href")));
        Assert.All(doc.QuerySelectorAll("a"), a => { Assert.Null(a.GetAttribute("target")); Assert.Null(a.GetAttribute("rel")); });
    }

    [Fact]
    public void A_placeholder_in_an_address_is_never_replaced()
    {
        var html = Fill("<p><a href=\"https://example.nl/{naam}\">x</a></p>", Values(name: "\"><script>"));
        Assert.Contains("https://example.nl/{naam}", new HtmlParser().ParseDocument(html).QuerySelector("a")!.GetAttribute("href"));
    }

    [Fact]
    public void The_frame_is_a_table_of_at_most_600_pixels_with_explicit_colours_and_no_outside_sources()
    {
        var html = AppointmentHtml.Build(new MailFrame("Gemeente <Voorbeeld>", Colors), "<p>Tekst</p>", Values());
        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Contains("max-width:600px", html);
        Assert.Contains("Gemeente &lt;Voorbeeld&gt;", html);
        foreach (var forbidden in new[] { "<img", "<link", "<style", "<script", "flex", "grid", "url(", "http://" })
            Assert.DoesNotContain(forbidden, html);
        // Background and text colour explicit in the content cell: readable when a mail program switches to dark mode.
        Assert.Contains("background-color:#ffffff;color:#1b2430", html);
        Assert.Contains("background-color:#0b4a8f;color:#ffffff", html);
        Assert.Contains("name=\"color-scheme\" content=\"light\"", html);
    }

    [Fact]
    public void Without_colours_the_frame_still_works()
    {
        var html = AppointmentHtml.Build(MailFrame.Default, "<p>Tekst {naam}</p>", Values());
        Assert.Contains(PortalOptions.DefaultOrganizationName, html);
        Assert.Contains("Tekst Naam ABCD", html);
        Assert.DoesNotContain("color:;", html);
    }

    [Fact]
    public void The_mail_colours_are_read_from_tokens_css_and_cannot_drift_apart()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DeskSlot.slnx"))) root = Path.GetDirectoryName(root)!;
        var css = File.ReadAllText(Path.Combine(root, "src/DeskSlot.Web/wwwroot/css/tokens.css"));
        var c = MailColors.FromTokens(css);
        // Every colour of the frame comes from the light :root block; none is missing.
        foreach (var v in new[] { c.Page, c.Card, c.Text, c.Muted, c.Accent, c.OnAccent, c.Border, c.Tint })
            Assert.Matches("^#[0-9a-f]{3}([0-9a-f]{3})?$", v);
        Assert.NotNull(c.Font);
        Assert.DoesNotContain("\"", c.Font);
        // The light values, not the dark ones.
        Assert.Equal(new MailColors("#f4f7fb", "#fff", "#1b2430", "#556070", "#0b4a8f", "#fff", "#cfd9e6", "#e6eef9", "'Segoe UI', 'Helvetica Neue', Arial, sans-serif"),
            MailColors.FromTokens(":root { --font: \"Segoe UI\", \"Helvetica Neue\", Arial, sans-serif; --bg: #f4f7fb; --card: #fff; --tx: #1b2430; --mut: #556070; --pri: #0b4a8f; --tint: #e6eef9; --bd: #cfd9e6; --onbtn: #fff; }\n@media (prefers-color-scheme: dark) { :root { --bg: #0f1722; } }"));
        Assert.Equal(new MailColors(), MailColors.FromTokens(""));
        // No colour in the code of the frame: the only colours in the HTML are the ones handed in.
        var html = AppointmentHtml.Build(new MailFrame("X", c), AppointmentTexts.DefaultTemplate, Values());
        var used = System.Text.RegularExpressions.Regex.Matches(html, "#[0-9a-fA-F]{3,6}\\b").Select(m => m.Value.ToLowerInvariant()).Distinct();
        Assert.All(used, u => Assert.Contains(u, new[] { c.Page, c.Card, c.Text, c.Muted, c.Accent, c.OnAccent, c.Border, c.Tint }));
    }
}

/// <summary>The web address of the app behind {link}.</summary>
public class AppUrlRulesTests
{
    [Theory]
    [InlineData("")]
    [InlineData("https://deskslot.example.nl")]
    [InlineData("https://deskslot.example.nl/")]
    [InlineData("https://deskslot.example.nl:8443/")]
    public void Acceptable_addresses(string url) => Assert.Null(AppUrlRules.Check(url));

    [Theory]
    [InlineData("http://deskslot.example.nl/", AppointmentTexts.UrlNotHttps)]
    [InlineData("https://192.168.1.10/", AppointmentTexts.UrlIpAddress)]
    [InlineData("https://[::1]/", AppointmentTexts.UrlIpAddress)]
    [InlineData("https://deskslot/", AppointmentTexts.UrlNoDot)]
    [InlineData("https://deskslot.example.nl/admin/", AppointmentTexts.UrlPath)]
    [InlineData("https://deskslot.example.nl/?a=1", AppointmentTexts.UrlPath)]
    [InlineData("https://deskslot.example.nl/#x", AppointmentTexts.UrlPath)]
    [InlineData("https://gebruiker:geheim@deskslot.example.nl/", AppointmentTexts.UrlUserInfo)]
    [InlineData("deskslot.example.nl", AppointmentTexts.UrlInvalid)]
    [InlineData("javascript:alert(1)", AppointmentTexts.UrlNotHttps)]
    public void Refused_addresses(string url, string reason) => Assert.Equal(reason, AppUrlRules.Check(url));

    [Fact]
    public void An_address_is_stored_as_the_start_with_a_slash()
    {
        Assert.Equal("https://deskslot.example.nl/", AppUrlRules.Normalize(" https://DeskSlot.Example.nl "));
        Assert.Equal("", AppUrlRules.Normalize(""));
        // The settings of the page Instellingen check the address (the save normalizes it, see AppUrlSettingsTests).
        Assert.Contains(AppointmentTexts.UrlNoDot, PortalOptionsValidator.Validate(new PortalOptions { AppUrl = "https://localhost/" }, "Europe/Amsterdam", false));
        Assert.Empty(PortalOptionsValidator.Validate(new PortalOptions { AppUrl = "https://deskslot.example.nl/" }, "Europe/Amsterdam", false));
    }
}

/// <summary>The instructions and the texts are edited text: limits on the visible text and on the HTML.</summary>
public class EditedTextLimitTests
{
    private static Service Svc(string instructions = "", string appointmentText = "") =>
        new() { Name = "Laptop", Icon = "laptop", Instructions = instructions, AppointmentText = appointmentText };

    [Fact]
    public void The_limit_of_the_instructions_counts_the_visible_text()
    {
        Assert.Empty(ServiceValidator.Validate(Svc("<p><strong>" + new string('a', 1000) + "</strong></p>")));
        Assert.Contains("De instructies mogen maximaal 1000 tekens hebben.", ServiceValidator.Validate(Svc("<p>" + new string('a', 1001) + "</p>")));
    }

    [Fact]
    public void Too_much_markup_gives_its_own_message()
    {
        var html = string.Concat(Enumerable.Repeat("<p><strong><em><u>a</u></em></strong></p>", 400));   // 400 visible, over 10000 HTML
        Assert.True(html.Length > ServiceTexts.MaxInstructionsHtml);
        Assert.Contains(ServiceValidator.Validate(Svc(html)), m => m.StartsWith("De instructies hebben te veel opmaak"));
        Assert.Contains(ServiceValidator.Validate(Svc("", "<p>" + new string('a', AppointmentTexts.MaxVisible + 1) + "</p>")), m => m.StartsWith("De tekst van de afspraak mag maximaal"));
        Assert.Contains(CalendarOptionsRules.Validate(CalendarOptionsRules.Clean(new CalendarOptions { AppointmentText = "<p>" + new string('a', AppointmentTexts.MaxVisible + 1) + "</p>" })),
            m => m.StartsWith("De tekst van de afspraak mag maximaal"));
    }

    [Fact]
    public void Plain_text_becomes_html_with_the_same_visible_text()
    {
        const string plain = "Neem je laptop <en> lader mee & je pas.\r\nTweede regel";
        var html = RichText.FromPlainText(plain);
        Assert.Equal("<p>Neem je laptop &lt;en&gt; lader mee &amp; je pas.<br>Tweede regel</p>", html);
        // Cleaning does not change it: no text is lost or altered.
        Assert.Equal(html, RichText.Clean(html));
        Assert.Equal("Neem je laptop <en> lader mee & je pas.Tweede regel", new HtmlParser().ParseDocument(html).Body!.TextContent);
        Assert.Equal("", RichText.FromPlainText(""));
    }
}

/// <summary>The migration InstructionsAsHtml on a copy of an existing database: the data stays, plain instructions become HTML.</summary>
public class InstructionsAsHtmlMigrationTests
{
    [Fact]
    public void Existing_services_keep_their_data_and_their_visible_instructions()
    {
        const string plain = "Neem je laptop <en> lader mee & je pas.\nTweede regel";
        using var t = new TempDatabase();
        using (var db = t.Context())
        {
            var all = db.Database.GetMigrations().ToList();
            var previous = all[all.IndexOf(all.Single(m => m.EndsWith("_InstructionsAsHtml"))) - 1];
            db.GetService<IMigrator>().Migrate(previous);
            db.Database.ExecuteSql($"INSERT INTO Services (Name, Subtitle, Icon, Description, Instructions, SlotMinutes, ChangeDeadlineHours, ReminderDays, Active, SortOrder, ShowWithoutAccess) VALUES ('Laptop vervangen', 'Uitgifte 2021', 'laptop', 'Omschrijving', {plain}, 25, 24, 1, 1, 1, 0)");
            db.Database.ExecuteSqlRaw("INSERT INTO Services (Name, Subtitle, Icon, Description, Instructions, SlotMinutes, ChangeDeadlineHours, ReminderDays, Active, SortOrder, ShowWithoutAccess) VALUES ('Pas', '', 'general', '', '', 30, 48, 2, 0, 2, 1)");
        }
        using (var db = t.Context())
        {
            var outcome = DatabaseMigrator.Migrate(db, new DateTime(2026, 11, 1, 12, 0, 0));
            Assert.Equal(MigrationStatus.Ready, outcome.Status);
            Assert.NotNull(outcome.BackupPath);   // the usual copy before migrating
            Assert.Contains(outcome.Applied!, m => m.EndsWith("_InstructionsAsHtml"));
            var laptop = db.Services.Single(s => s.Name == "Laptop vervangen");
            Assert.Equal(RichText.FromPlainText(plain), laptop.Instructions);   // the SQL does what the code does
            Assert.Equal(laptop.Instructions, RichText.Clean(laptop.Instructions));
            Assert.Equal(("Uitgifte 2021", "laptop", "Omschrijving", 25, ""), (laptop.Subtitle, laptop.Icon, laptop.Description, laptop.SlotMinutes, laptop.AppointmentText));
            var pas = db.Services.Single(s => s.Name == "Pas");
            Assert.Equal(("", 30, 48, 2, false, true, ""), (pas.Instructions, pas.SlotMinutes, pas.ChangeDeadlineHours, pas.ReminderDays, pas.Active, pas.ShowWithoutAccess, pas.AppointmentText));
        }
        SqliteConnection.ClearAllPools();
    }
}
