using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

public class RichTextTests
{
    [Fact]
    public void Allowed_formatting_is_kept()
    {
        const string html = "<h2>Kop</h2><p><strong>vet</strong> <em>cursief</em> <u>onder</u></p><ul><li>een</li></ul><ol><li>twee</li></ol><aside>Let op</aside>";
        Assert.Equal(html, RichText.Clean(html));
    }

    [Theory]
    [InlineData("<p>a<script>alert(1)</script>b</p>", "<p>ab</p>")]
    [InlineData("<p>a<style>p{color:red}</style>b</p>", "<p>ab</p>")]
    [InlineData("<p onclick=\"alert(1)\">tekst</p>", "<p>tekst</p>")]
    [InlineData("<p style=\"color:red\" class=\"x\">tekst</p>", "<p>tekst</p>")]
    [InlineData("<p>a<img src=\"https://voorbeeld.nl/x.png\">b</p>", "<p>ab</p>")]
    [InlineData("<form><input value=\"x\"><p>tekst</p></form>", "<p>tekst</p>")]
    [InlineData("<iframe src=\"https://voorbeeld.nl\"></iframe><p>tekst</p>", "<p>tekst</p>")]
    public void Dangerous_content_is_removed(string input, string expected) => Assert.Equal(expected, RichText.Clean(input));

    [Fact]
    public void Other_heading_levels_and_unknown_tags_keep_only_their_text()
    {
        Assert.Equal("Groot", RichText.Clean("<h1>Groot</h1>"));
        Assert.Equal("<p>in een span</p>", RichText.Clean("<p><span>in een span</span></p>"));
    }

    [Fact]
    public void Https_and_mailto_links_are_kept_and_open_safely()
    {
        var https = RichText.Clean("<p><a href=\"https://voorbeeld.nl/info\">info</a></p>");
        Assert.Contains("href=\"https://voorbeeld.nl/info\"", https);
        Assert.Contains("rel=\"noopener noreferrer\"", https);
        Assert.Contains("href=\"mailto:servicedesk@voorbeeld.nl\"", RichText.Clean("<a href=\"mailto:servicedesk@voorbeeld.nl\">mail</a>"));
    }

    [Theory]
    [InlineData("<p><a href=\"javascript:alert(1)\">klik</a></p>")]
    [InlineData("<p><a href=\"http://voorbeeld.nl\">klik</a></p>")]
    [InlineData("<p><a href=\"/beheer/\">klik</a></p>")]
    [InlineData("<p><a href=\"data:text/html,x\">klik</a></p>")]
    public void Other_links_lose_the_link_but_keep_the_text(string input) => Assert.Equal("<p>klik</p>", RichText.Clean(input));

    [Fact] public void Empty_input_gives_empty_text() => Assert.Equal("", RichText.Clean(null));
}

public class StartPageTextTests
{
    [Fact] public void Standard_text_is_valid() => Assert.Empty(StartPageText.Validate(StartPageText.Clean(StartPageText.Standard)));

    [Fact]
    public void Title_is_required_and_lengths_are_limited()
    {
        Assert.NotEmpty(StartPageText.Validate(StartPageText.Clean(new("  ", "", ""))));
        Assert.NotEmpty(StartPageText.Validate(new(new string('x', StartPageText.MaxTitle + 1), "", "")));
        Assert.NotEmpty(StartPageText.Validate(new("Titel", new string('x', StartPageText.MaxSubtitle + 1), "")));
    }
}

public class StartPageSettingsTests
{
    [Fact]
    public async Task Without_saved_text_the_standard_text_is_shown()
    {
        using var e = new TestEnv();
        Assert.Equal(StartPageText.Standard, await new StartPageSettings(e.Factory, e.Time).GetCurrentAsync());
    }

    [Fact]
    public async Task Saving_cleans_the_text_and_writes_the_auditlog()
    {
        using var e = new TestEnv();
        var s = new StartPageSettings(e.Factory, e.Time);

        var (saved, errors) = await s.SaveAsync(new("  Nieuwe titel ", "Sub", "<p>Hallo<script>x()</script></p>"), "beheerder");

        Assert.Empty(errors);
        Assert.Equal(new StartPageText("Nieuwe titel", "Sub", "<p>Hallo</p>"), await s.GetCurrentAsync());
        Assert.Equal("beheerder", saved!.Who);
        using var db = e.Factory.CreateDbContext();
        Assert.Contains(db.AuditLog, a => a.Who == "beheerder" && a.ActionText().StartsWith("startpagina"));
    }

    [Fact]
    public async Task Invalid_text_is_not_saved()
    {
        using var e = new TestEnv();
        var s = new StartPageSettings(e.Factory, e.Time);
        var (saved, errors) = await s.SaveAsync(new("", "Sub", "<p>x</p>"), "t");
        Assert.Null(saved);
        Assert.NotEmpty(errors);
        Assert.Empty(await s.GetVersionsAsync());
    }

    [Fact]
    public async Task Only_the_current_text_and_ten_previous_versions_are_kept()
    {
        using var e = new TestEnv();
        var s = new StartPageSettings(e.Factory, e.Time);
        for (var i = 1; i <= 15; i++) await s.SaveAsync(new($"Titel {i}", "", ""), "t");

        var versions = await s.GetVersionsAsync();
        Assert.Equal(11, versions.Count);
        Assert.Equal(15, versions[0].Number);   // newest first
        Assert.Equal(5, versions[^1].Number);   // older ones are removed
        Assert.Equal("Titel 15", (await s.GetCurrentAsync()).Title);
    }

    [Fact]
    public async Task Restoring_an_old_version_makes_it_current_as_a_new_version()
    {
        using var e = new TestEnv();
        var s = new StartPageSettings(e.Factory, e.Time);
        var (first, _) = await s.SaveAsync(new("Eerste", "", "<p>een</p>"), "t");
        await s.SaveAsync(new("Tweede", "", "<p>twee</p>"), "t");

        var (restored, errors) = await s.RestoreAsync(first!.Number, "t");

        Assert.Empty(errors);
        Assert.Equal(3, restored!.Number);
        Assert.Equal(new StartPageText("Eerste", "", "<p>een</p>"), await s.GetCurrentAsync());
        Assert.Equal(3, (await s.GetVersionsAsync()).Count);   // the second version is still there
    }

    [Fact]
    public async Task Unknown_version_cannot_be_restored()
    {
        using var e = new TestEnv();
        var (saved, errors) = await new StartPageSettings(e.Factory, e.Time).RestoreAsync(42, "t");
        Assert.Null(saved);
        Assert.Equal(new[] { "NotFound" }, errors);
    }

    [Fact]
    public async Task Restoring_the_standard_text_is_a_new_version()
    {
        using var e = new TestEnv();
        var s = new StartPageSettings(e.Factory, e.Time);
        await s.SaveAsync(new("Eigen tekst", "", ""), "t");
        await s.RestoreStandardAsync("t");
        Assert.Equal(StartPageText.Standard, await s.GetCurrentAsync());
        Assert.Equal("Eigen tekst", (await s.GetVersionsAsync())[1].Title);
    }
}
