using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>
/// Every pair of a foreground and a background token that the app really uses (site.css, app.js, admin.js, the
/// PDFs of ReportStyle and the mail frame) meets WCAG 2.1, in light and in dark: 4.5:1 for ordinary text (1.4.3),
/// 3:1 for large text and for the edges or shapes you need to recognise a control or its state (1.4.11).
/// Lines that are only decoration (table lines, the edge of a panel or a warning, the dashed edge of a preview)
/// are not in the list: WCAG asks no contrast for them, and each of those blocks carries its message in text.
/// </summary>
public class TokenContrastTests
{
    private const double Text = 4.5, Large = 3.0, Control = 3.0;

    /// <summary>A measured pair: the token in front, the token behind it, the colour behind a transparent background, the limit and why it counts.</summary>
    public sealed record Pair(string Fore, string Back, double Min, string Use, string? Behind = null)
    {
        public override string ToString() => $"{Fore} op {Back}";
    }

    public static readonly Pair[] Pairs =
    {
        // Text on the page and on cards, panels, dialogs and fields.
        new("--tx", "--bg", Text, "tekst op de pagina (body)"),
        new("--tx", "--card", Text, "tekst in tegels, blokken, panelen, dialogen, velden en tabellen; de tekst van de mails"),
        new("--mut", "--bg", Text, "uitleg en lead op de pagina (.lead, .hint, .muted)"),
        new("--mut", "--card", Text, "uitleg in blokken en panelen, de voettekst van de mails, grijze tekst in de PDF's"),
        new("--pri", "--bg", Text, "kop h1 en links op de pagina"),
        new("--pri", "--card", Text, "links, tijden (.slot), knoppen .btn.sec, gekozen tabblad, iconen in de lijst"),
        // Buttons and the header.
        new("--onbtn", "--btn", Text, "tekst op knoppen (.btn) en in de kopbalk, de kop van de mails"),
        new("--onbtn", "--badgebg", Text, "het label 'Ingelogd als' in de kopbalk (13 pixels), transparant op de kopbalk", "--btn"),
        new("--mark", "--markbg", Large, "de letter in het lettervakje van de kopbalk (20 pixels vet)"),
        new("--errbg", "--err", Text, "de knop Definitief verwijderen (.btn.danger)"),
        // Calendar and times.
        new("--gr", "--grbg", Text, "een vrije dag in de kalender (.d.on), ook de rand van een geslaagd blok (.box.ok)"),
        new("--card", "--gr", Text, "een vrije dag onder de muis (.d.on:hover)"),
        new("--card", "--pri", Text, "een tijd onder de muis (.slot:hover)"),
        new("--mut", "--offbg", Text, "een dag die je niet kunt kiezen (.d.off), de kopregel van de PDF's"),
        new("--tx", "--offbg", Text, "een tegel zonder toegang met de reden (.tile.no-access)"),
        new("--tx", "--grbg", Text, "de tekst van een geslaagd blok (.box.ok, de bevestiging)"),
        // Messages and tinted blocks.
        new("--err", "--errbg", Text, "een foutmelding (.msg)"),
        new("--warn", "--warnbg", Text, "een waarschuwing (.warn)"),
        new("--tx", "--tint", Text, "meldingen (.note), chips, een gekozen rij, een kader (aside), het gekozen menu-item"),
        new("--pri", "--tint", Text, "het gekozen menu-item en de actieve knop van de editor"),
        new("--mut", "--tint", Text, "de vervolgregel in het dagraster van de PDF"),
        // The announcement banner (also checked per level in AnnouncementTokenTests).
        new("--nt-info", "--nt-infobg", Text, "mededeling Info"),
        new("--nt-warn", "--nt-warnbg", Text, "mededeling Waarschuwing"),
        new("--nt-outage", "--nt-outagebg", Text, "mededeling Storing"),
        // Edges you need to recognise a control or its state (WCAG 1.4.11). Fields stand on cards, panels,
        // dialogs and the toolbar (--card) or directly on the page (--bg); the inside of a field is --card.
        new("--ctlbd", "--card", Control, "de onderrand van een veld (input, select, textarea, editor) op een blok of paneel"),
        new("--ctlbd", "--bg", Control, "de onderrand van een veld direct op de pagina (filters)"),
        new("--pri", "--card", Control, "de focusrand en de rand van een gekozen tabblad, icoon of tijd"),
        new("--pri", "--bg", Control, "de focusrand op de pagina"),
        new("--err", "--card", Control, "de rand van een veld met een fout ([aria-invalid])"),
        new("--gr", "--card", Control, "de rand van een vrije dag in de kalender"),
    };

    /// <summary>
    /// Pairs that may stay below their limit, only with a reason WCAG itself allows (for example a disabled control,
    /// WCAG 1.4.3), and only when the state is also recognisable without colour. Empty: no pair needs it.
    /// </summary>
    public static readonly Dictionary<string, string> Exceptions = new();

    private static string Key(Pair p, bool dark) => $"{p}|{(dark ? "donker" : "licht")}";

    public static IEnumerable<object[]> Themes() => new[] { new object[] { false }, new object[] { true } };

    [Theory]
    [MemberData(nameof(Themes))]
    public void Every_used_pair_meets_its_limit(bool dark)
    {
        var tokens = TokenContrast.Theme(TokenContrast.Css(), dark);
        var failed = new List<string>();
        foreach (var p in Pairs)
        {
            var ratio = TokenContrast.Contrast(TokenContrast.Color(tokens, p.Fore, p.Behind), TokenContrast.Color(tokens, p.Back, p.Behind));
            var ok = ratio >= p.Min;
            if (Exceptions.ContainsKey(Key(p, dark)))
            {
                if (ok) failed.Add($"{Key(p, dark)}: haalt de grens ({ratio:0.00}), de uitzondering is niet meer nodig");
                continue;
            }
            if (!ok) failed.Add($"{Key(p, dark)} ({p.Use}): {ratio:0.00}, nodig {p.Min:0.0}");
        }
        Assert.True(failed.Count == 0, string.Join("\n", failed));
    }

    [Fact]
    public void Every_exception_names_a_pair_in_the_list()
    {
        var keys = Pairs.SelectMany(p => new[] { Key(p, false), Key(p, true) }).ToHashSet();
        Assert.All(Exceptions.Keys, k => Assert.Contains(k, keys));
        Assert.All(Exceptions.Values, r => Assert.False(string.IsNullOrWhiteSpace(r)));
    }

    /// <summary>A token that colours text in site.css is measured: a new text colour has to come into the list.</summary>
    [Fact]
    public void Every_text_colour_in_the_style_sheet_is_measured()
    {
        var css = File.ReadAllText(Path.Combine(Path.GetDirectoryName(TokenContrast.CssPath())!, "site.css"));
        var used = Regex.Matches(css, @"(?<![-\w])color\s*:\s*var\((--[\w-]+)\)").Select(m => m.Groups[1].Value).ToHashSet();
        var measured = Pairs.Select(p => p.Fore).ToHashSet();
        Assert.Empty(used.Except(measured));
    }

    [Fact]
    public void Every_token_in_the_list_exists_in_light_and_dark()
    {
        var css = TokenContrast.Css();
        foreach (var dark in new[] { false, true })
        {
            var tokens = TokenContrast.Theme(css, dark);
            Assert.All(Pairs.SelectMany(p => new[] { p.Fore, p.Back }), t => Assert.True(tokens.ContainsKey(t), t));
        }
    }

    /// <summary>Printing from a dark screen gives exactly the light values of every token it sets.</summary>
    [Fact]
    public void Printing_from_a_dark_screen_uses_the_light_values()
    {
        var css = TokenContrast.Css();
        var light = TokenContrast.Block(css, TokenContrast.LightBlock);
        var print = TokenContrast.Block(css, TokenContrast.PrintBlock);
        Assert.All(print, kv => Assert.Equal(light[kv.Key], kv.Value));
        // Every colour the dark block changes is set back when printing.
        Assert.Empty(TokenContrast.Block(css, TokenContrast.DarkBlock).Keys.Where(k => !k.StartsWith("--nt-") && k != "--scrim").Except(print.Keys));
    }

    [Fact]
    public void The_contrast_formula_gives_the_known_values()
    {
        Assert.Equal(21.0, TokenContrast.Contrast("#000", "#fff"), 2);
        Assert.Equal(1.0, TokenContrast.Contrast("#777777", "#777777"), 2);
        Assert.Equal(4.48, TokenContrast.Contrast("#777777", "#ffffff"), 2);
    }
}
