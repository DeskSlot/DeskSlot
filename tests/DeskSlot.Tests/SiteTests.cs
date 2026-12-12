using System.Net;
using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>
/// The site of DeskSlot in site/: nothing loaded from elsewhere, an alt text on every picture, colours
/// only in site/css/tokens.css, "IT service desk" and "DeskSlot" written right, only example values, and the blocks
/// that tools/Screenshots writes into index.html equal to its one list (SiteContent.cs). The media (site/media) are
/// not in Git and not checked here; the tool checks them (and ShowcaseDataTests, on request).
/// </summary>
public class SiteTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Projectmap (met DeskSlot.slnx) niet gevonden.");
    }

    private static string SiteDir => Path.Combine(RepoRoot(), "site");
    private static string Index => File.ReadAllText(Path.Combine(SiteDir, "index.html"));
    private static string ContentSource => File.ReadAllText(Path.Combine(RepoRoot(), "tools", "Screenshots", "SiteContent.cs"));

    /// <summary>The text files of the site in Git (not site/media), plus the pages of the tool that make site media.</summary>
    private static IEnumerable<string> SiteFiles() =>
        Directory.EnumerateFiles(SiteDir, "*", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(SiteDir, f).StartsWith("media", StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> TextFiles() =>
        SiteFiles().Concat(Directory.EnumerateFiles(Path.Combine(RepoRoot(), "tools", "Screenshots", "SitePages"), "*.html"))
            .Append(Path.Combine(RepoRoot(), "tools", "Screenshots", "SiteContent.cs"));

    private static readonly string[] AllowedHosts = { "deskslot.nl", "github.com" };

    /// <summary>
    /// The security section says honestly what has not been checked and points to the review guide, and the menu
    /// links to it; the line under "Not yet" and the link must not disappear quietly.
    /// </summary>
    [Fact]
    public void The_security_section_names_the_missing_review_and_links_the_review_guide()
    {
        var html = Index;
        Assert.Contains("<section id=\"security\" aria-labelledby=\"security-title\">", html);
        Assert.Contains("<li><a href=\"#security\">Security</a></li>", html);
        Assert.Contains("<li>No independent security review or penetration test yet.</li>", html);
        Assert.Contains("href=\"https://github.com/DeskSlot/DeskSlot/blob/main/docs/REVIEWGIDS.md\"", html);
        Assert.Contains("(in Dutch)</a>", html);
        Assert.Contains("Apache License 2.0", html);
        Assert.DoesNotContain("Licence to be announced", html);
    }

    /// <summary>
    /// The project is public: both buttons of the download section are real links to the repository (the latest
    /// release, which always points to the newest one, and the README), and nothing on the site is still "soon".
    /// </summary>
    [Fact]
    public void The_download_buttons_link_to_the_public_repository()
    {
        var html = Index;
        Assert.Contains("<a class=\"btn primary\" href=\"https://github.com/DeskSlot/DeskSlot/releases/latest\">Latest release on GitHub</a>", html);
        Assert.Contains("<a class=\"btn ghost\" href=\"https://github.com/DeskSlot/DeskSlot#readme\">Documentation</a>", html);
        Assert.Contains("<a href=\"https://github.com/DeskSlot/DeskSlot\">", html);
        Assert.Contains("Free and open source (Apache License 2.0).", html);
        Assert.DoesNotContain("aria-disabled", html);
        Assert.DoesNotContain("(soon)", html);
        Assert.DoesNotContain("made public", html);
        Assert.DoesNotContain("to be released as open source", html);
    }

    [Fact]
    public void The_site_has_only_html_css_and_js_files()
    {
        foreach (var f in SiteFiles())
            Assert.Contains(Path.GetExtension(f).ToLowerInvariant(), new[] { ".html", ".css", ".js" });
        Assert.True(File.Exists(Path.Combine(SiteDir, "css", "tokens.css")));
    }

    [Fact]
    public void Nothing_is_loaded_from_elsewhere()
    {
        var found = new List<string>();
        foreach (var f in SiteFiles())
        {
            var text = File.ReadAllText(f);
            // Anything the browser loads by itself: src, poster, a stylesheet, url(), @import. Only relative paths.
            foreach (Match m in Regex.Matches(text, @"\b(?:src|poster)\s*=\s*[""']([^""']+)[""']|<link\b[^>]*\bhref\s*=\s*[""']([^""']+)[""']|url\(\s*[""']?([^""')]+)|@import\s+[""']?([^""';\s]+)", RegexOptions.IgnoreCase))
            {
                var target = m.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value;
                if (Regex.IsMatch(target, @"^(https?:)?//|^data:", RegexOptions.IgnoreCase)) found.Add($"{Path.GetFileName(f)}: {target}");
            }
            // Links (and og:url and og:image for other sites) only to the own domain and GitHub.
            foreach (Match m in Regex.Matches(text, @"https?://([a-z0-9.-]+)", RegexOptions.IgnoreCase))
                if (!AllowedHosts.Contains(m.Groups[1].Value.ToLowerInvariant())) found.Add($"{Path.GetFileName(f)}: {m.Value}");
            if (Regex.IsMatch(text, @"<iframe|<embed|<object", RegexOptions.IgnoreCase)) found.Add($"{Path.GetFileName(f)}: ingesloten inhoud");
        }
        Assert.True(found.Count == 0, "Verwijzingen naar buiten in site/:\n" + string.Join("\n", found));
    }

    [Fact]
    public void Every_picture_has_an_alt_text_and_every_video_its_safeguards()
    {
        var html = Index;
        var images = Regex.Matches(html, @"<img\b[^>]*>").Select(m => m.Value).ToList();
        Assert.NotEmpty(images);
        foreach (var img in images) Assert.Matches(@"\balt=""[^""]{10,}""", img);
        var videos = Regex.Matches(html, @"<video\b[^>]*>.*?</video>", RegexOptions.Singleline).Select(m => m.Value).ToList();
        Assert.Equal(3, videos.Count);
        foreach (var v in videos)
        {
            Assert.Contains(" controls", v);
            Assert.Contains("preload=\"none\"", v);
            Assert.Matches(@"poster=""media/[^""]+\.png""", v);
            Assert.DoesNotContain("autoplay", v);
            Assert.Matches(@"<track kind=""captions"" srclang=""en""[^>]*src=""media/[^""]+\.vtt"" default>", v);
        }
        // One h1, and no level skipped.
        Assert.Single(Regex.Matches(html, "<h1[ >]"));
        var levels = Regex.Matches(html, "<h([1-6])[ >]").Select(m => int.Parse(m.Groups[1].Value)).ToList();
        for (var i = 1; i < levels.Count; i++) Assert.True(levels[i] <= levels[i - 1] + 1, $"Kop h{levels[i]} na h{levels[i - 1]}.");
    }

    [Fact]
    public void Colours_are_only_in_the_tokens()
    {
        var colour = new Regex(@"#[0-9a-fA-F]{3,8}\b(?![-\w])|\b(?:rgba?|hsla?|hwb|lab|lch|oklch|oklab)\(|\b(?:white|black|red|green|blue|gray|grey|silver|navy|orange)\b(?=\s*[;}!])", RegexOptions.IgnoreCase);
        foreach (var f in SiteFiles().Where(f => !f.EndsWith("tokens.css", StringComparison.OrdinalIgnoreCase)))
        {
            var text = File.ReadAllText(f);
            if (f.EndsWith(".html")) text = Regex.Replace(text, @"href=""#[^""]*""", "");   // anchors, not colours
            var hits = colour.Matches(text).Select(m => m.Value).ToList();
            Assert.True(hits.Count == 0, $"Kleur buiten tokens.css in {Path.GetFileName(f)}: {string.Join(", ", hits)}");
        }
    }

    [Fact]
    public void Service_desk_is_always_IT_service_desk_and_DeskSlot_has_a_capital_S()
    {
        foreach (var f in TextFiles())
        {
            var text = File.ReadAllText(f);
            var bare = Regex.Matches(text, @"(?<!\bIT )\bservice[ -]?desks?\b", RegexOptions.IgnoreCase).Select(m => m.Value).ToList();
            Assert.True(bare.Count == 0, $"{Path.GetFileName(f)}: \"service desk\" zonder \"IT\" ervoor ({bare.Count} keer).");
            var wrong = Regex.Matches(text, @"\bdeskslot\b(?![.-])", RegexOptions.IgnoreCase).Select(m => m.Value).Where(v => v != "DeskSlot").ToList();
            Assert.True(wrong.Count == 0, $"{Path.GetFileName(f)}: {string.Join(", ", wrong)} in plaats van DeskSlot.");
        }
    }

    [Fact]
    public void Only_example_values()
    {
        foreach (var f in TextFiles())
        {
            var text = File.ReadAllText(f);
            foreach (Match m in Regex.Matches(text, @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")) Assert.EndsWith("@voorbeeld.nl", m.Value);
            Assert.DoesNotMatch(@"(?<![\d.])(?:\d{1,3}\.){3}\d{1,3}(?![\d.])", text);
            foreach (Match m in Regex.Matches(text, @"Organisatie [A-Z]\b")) Assert.Matches("^Organisatie [ABC]$", m.Value);
            // Host names that look like a domain: only the own domain, GitHub and the documentation examples.
            foreach (Match m in Regex.Matches(text, @"\b(?:[a-z0-9-]+\.)+(?:nl|com|org|net|local|lan|corp)\b"))
                Assert.True(AllowedHosts.Contains(m.Value) || m.Value.EndsWith("voorbeeld.nl") || m.Value.EndsWith("example.nl"),
                    $"{Path.GetFileName(f)}: {m.Value} is geen voorbeeld.");
        }
    }

    /// <summary>
    /// Every text of the one list (alt texts, slide texts, video titles and steps) stands in index.html, and every
    /// picture and video file of the list is referred to: the blocks were written by the tool after the last change.
    /// </summary>
    [Fact]
    public void The_generated_blocks_follow_the_list_of_the_tool()
    {
        var html = Index;
        var source = ContentSource;
        // The string literals with a space, outside comments: the texts of the list.
        var code = string.Join("\n", source.Split('\n').Where(l => !l.TrimStart().StartsWith("//")));
        // Literal by literal from left to right (the texts in SiteContent.cs have no escaped quotes).
        var texts = Regex.Matches(code, @"(?<![@$])""([^""\r\n]*)""").Select(m => m.Groups[1].Value).Where(t => t.Contains(' ')).Distinct().ToList();
        Assert.True(texts.Count >= 30, $"Maar {texts.Count} teksten gevonden in SiteContent.cs.");
        foreach (var t in texts) Assert.True(html.Contains(WebUtility.HtmlEncode(t)), $"Niet in site/index.html: \"{t}\". Draai: dotnet run --project tools/Screenshots");
        foreach (Match m in Regex.Matches(source, @"new SiteImage\(""([^""]+)"""))
            Assert.Contains($"src=\"media/{m.Groups[1].Value}\"", html);
        Assert.Equal(3, Regex.Matches(source, @"SiteVideo \w+ = new\(""([a-z]+)""").Count);
        foreach (Match m in Regex.Matches(source, @"SiteVideo \w+ = new\(""([a-z]+)"""))
        {
            var id = m.Groups[1].Value;
            Assert.Contains($"src=\"media/video-{id}.webm\"", html);
            Assert.Contains($"src=\"media/video-{id}.vtt\"", html);
            Assert.Contains($"poster=\"media/video-{id}-poster.png\"", html);
        }
        // And nothing in media/ that the list does not know.
        var known = Regex.Matches(source, @"new SiteImage\(""([^""]+)""").Select(m => m.Groups[1].Value)
            .Concat(Regex.Matches(source, @"SiteVideo \w+ = new\(""([a-z]+)""").SelectMany(m => new[] { $"video-{m.Groups[1].Value}.webm", $"video-{m.Groups[1].Value}.vtt", $"video-{m.Groups[1].Value}-poster.png" }))
            .Append("og-image.png").ToHashSet();
        foreach (Match m in Regex.Matches(html, @"media/([^""]+)"""))
            Assert.True(known.Contains(m.Groups[1].Value), $"media/{m.Groups[1].Value} staat niet in de lijst van het programma.");
    }

    [Fact]
    public void The_slide_shows_work_without_JavaScript()
    {
        var html = Index;
        // The buttons are hidden until slides.js shows them; all slides are in the HTML.
        Assert.Equal(3, Regex.Matches(html, @"<div class=""slide-nav"" hidden>").Count);
        Assert.Equal(3, Regex.Matches(html, @"aria-live=""polite"">Slide 1 of \d</p>").Count);
        Assert.Equal(14, Regex.Matches(html, @"<li class=""slide").Count);
        Assert.Contains("<script src=\"js/slides.js\" defer></script>", html);
        var js = File.ReadAllText(Path.Combine(SiteDir, "js", "slides.js"));
        Assert.Contains("ArrowLeft", js);
        Assert.Contains("ArrowRight", js);
        Assert.DoesNotContain("innerHTML", js);
    }
}
