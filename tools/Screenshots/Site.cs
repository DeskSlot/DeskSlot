using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace DeskSlot.Screenshots;

/// <summary>
/// The site of DeskSlot in site/: the blocks in index.html between &lt;!-- generated:id --&gt; and
/// &lt;!-- /generated:id --&gt; come from <see cref="SiteContent"/>, the pictures in site/media are cut from the
/// screenshots, og:image is made from a small page of this tool, and <see cref="Check"/> enforces the limits.
/// </summary>
public static class Site
{
    private static string E(string s) => WebUtility.HtmlEncode(s);

    /// <summary>The HTML of every generated block, by id.</summary>
    public static IReadOnlyDictionary<string, string> Blocks()
    {
        var hero = SiteContent.Booking.Slides[1].Image;
        return new Dictionary<string, string>
        {
            ["og"] = $"""
<meta property="og:image" content="https://deskslot.nl/media/{SiteContent.OgImage}">
<meta property="og:image:width" content="1200">
<meta property="og:image:height" content="630">
<meta property="og:image:alt" content="{E(SiteContent.OgImageAlt)}">
""",
            ["hero"] = $"""
  <figure class="hero-shot"><span class="phone">{Img(hero, eager: true)}</span></figure>
""",
            ["slides-booking"] = SlideshowHtml(SiteContent.Booking),
            ["slides-desk"] = SlideshowHtml(SiteContent.Desk),
            ["slides-campaign"] = SlideshowHtml(SiteContent.Campaign),
            ["videos"] = VideosHtml()
        };
    }

    private static string Img(SiteImage i, bool eager = false) =>
        $"""<img src="media/{i.File}" width="{i.Width}" height="{i.Height}" alt="{E(i.Alt)}"{(eager ? "" : " loading=\"lazy\"")}>""";

    private static string SlideshowHtml(Slideshow s)
    {
        var b = new StringBuilder();
        var n = s.Slides.Count;
        b.Append($"""  <div class="slideshow" data-slideshow role="group" aria-roledescription="slide show" aria-label="{E(s.Label)}">""").Append('\n');
        b.Append($"""    <ol id="{s.Id}-slides" class="slides{(s.Kind == "phone" ? " phone-slides" : "")}">""").Append('\n');
        for (var i = 0; i < n; i++)
        {
            var sl = s.Slides[i];
            var frame = s.Kind == "phone" ? "phone" : "screen";
            b.Append($"""      <li class="slide{(i == 0 ? " current" : "")}" id="{s.Id}-{i + 1}" aria-roledescription="slide" aria-label="{i + 1} of {n}">""")
             .Append($"""<figure><span class="{frame}">{Img(sl.Image)}</span>""")
             .Append($"""<figcaption><span class="step">Step {i + 1}</span> {E(sl.Text)}</figcaption></figure></li>""").Append('\n');
        }
        b.Append("    </ol>\n");
        b.Append($"""    <div class="slide-nav" hidden><button type="button" class="btn ghost" data-prev aria-controls="{s.Id}-slides">Previous</button><p class="slide-status" aria-live="polite">Slide 1 of {n}</p><button type="button" class="btn ghost" data-next aria-controls="{s.Id}-slides">Next</button></div>""").Append('\n');
        b.Append("  </div>\n");
        return b.ToString();
    }

    private static string VideosHtml()
    {
        var b = new StringBuilder("  <div class=\"videos\">\n");
        foreach (var v in SiteContent.Videos)
        {
            b.Append($"""    <div class="video" id="video-{v.Id}">""").Append('\n')
             .Append($"""      <h3>{E(v.Title)}</h3>""").Append('\n')
             .Append("      <figure>\n")
             .Append($"""        <video controls preload="none" width="1280" height="720" poster="media/{v.Poster}" aria-label="{E(v.Title)}" aria-describedby="video-{v.Id}-transcript">""").Append('\n')
             .Append($"""          <source src="media/{v.File}" type="video/webm">""").Append('\n')
             .Append($"""          <track kind="captions" srclang="en" label="English" src="media/{v.Captions}" default>""").Append('\n')
             .Append("          <p>Your browser cannot play this video; the steps are listed below.</p>\n")
             .Append("        </video>\n")
             .Append($"""        <figcaption>{E(v.Text)}</figcaption>""").Append('\n')
             .Append("      </figure>\n")
             .Append($"""      <div class="transcript" id="video-{v.Id}-transcript"><p class="label">Transcript</p><ol>""")
             .Append(string.Concat(v.Steps.Select(s => $"<li>{E(s)}</li>"))).Append("</ol></div>\n")
             .Append("    </div>\n");
        }
        return b.Append("  </div>\n").ToString();
    }

    /// <summary>Writes the blocks into site/index.html (only between the markers; the rest stays as it is).</summary>
    public static void WriteBlocks(string indexPath)
    {
        var html = File.ReadAllText(indexPath);
        foreach (var (id, block) in Blocks())
        {
            var pattern = new Regex($@"(<!-- generated:{Regex.Escape(id)} -->\r?\n).*?(<!-- /generated:{Regex.Escape(id)} -->)", RegexOptions.Singleline);
            if (!pattern.IsMatch(html)) throw new InvalidOperationException($"De markering <!-- generated:{id} --> ontbreekt in {indexPath}.");
            html = pattern.Replace(html, m => m.Groups[1].Value + block + m.Groups[2].Value, 1);
        }
        File.WriteAllText(indexPath, html.Replace("\r\n", "\n"), new UTF8Encoding(false));
    }

    /// <summary>Width and height of a PNG, from its IHDR chunk.</summary>
    public static (int Width, int Height) PngSize(string file)
    {
        var b = new byte[24];
        using (var f = File.OpenRead(file)) f.ReadExactly(b);
        int Be(int o) => (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3];
        return (Be(16), Be(20));
    }

    /// <summary>Cuts the pictures of the slide shows from the screenshots, with the browser (no image library).</summary>
    public static async Task CutImagesAsync(IBrowser browser, string shotsDir, string mediaDir)
    {
        foreach (var img in SiteContent.Slideshows.SelectMany(s => s.Slides).Select(s => s.Image))
        {
            var source = Path.Combine(shotsDir, img.Source);
            if (!File.Exists(source)) throw new InvalidOperationException($"De afbeelding {img.Source} ontbreekt (nodig voor {img.File}).");
            var (w, h) = PngSize(source);
            if (img.X + img.Width > w || img.Y + img.Height > h)
                throw new InvalidOperationException($"{img.File}: het uitsnijden valt buiten {img.Source} ({w} × {h}).");
            await CutAsync(browser, source, Path.Combine(mediaDir, img.File), new Crop(img.X, img.Y, img.Width, img.Height));
            Console.WriteLine($"Site: {img.File}");
        }
    }

    /// <summary>Cuts a part of a picture into a new file, with the browser (no image library).</summary>
    public static async Task CutAsync(IBrowser browser, string source, string target, Crop crop)
    {
        var (w, h) = PngSize(source);
        if (crop.X + crop.Width > w || crop.Y + crop.Height > h)
            throw new InvalidOperationException($"{Path.GetFileName(target)}: het uitsnijden valt buiten {Path.GetFileName(source)} ({w} × {h}).");
        await using var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = crop.Width, Height = crop.Height } });
        var page = await context.NewPageAsync();
        var data = Convert.ToBase64String(await File.ReadAllBytesAsync(source));
        await page.SetContentAsync($"""<!doctype html><html><body style="margin:0;overflow:hidden"><img id="i" style="position:absolute;left:-{crop.X}px;top:-{crop.Y}px" src="data:image/png;base64,{data}"></body></html>""");
        await page.WaitForFunctionAsync("() => document.getElementById('i').complete");
        await page.ScreenshotAsync(new() { Path = target });
    }

    /// <summary>og:image, 1200 × 630, from SitePages/og-image.html with the colours of site/css/tokens.css.</summary>
    public static async Task OgImageAsync(IBrowser browser, string root, string mediaDir)
    {
        var page0 = Path.Combine(root, "tools", "Screenshots", "SitePages", "og-image.html");
        var phone = Path.Combine(mediaDir, SiteContent.Booking.Slides[0].Image.File);
        var html = File.ReadAllText(page0)
            .Replace("{{TOKENS}}", File.ReadAllText(Path.Combine(root, "site", "css", "tokens.css")))
            .Replace("{{PHONE}}", "data:image/png;base64," + Convert.ToBase64String(await File.ReadAllBytesAsync(phone)));
        await using var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 1200, Height = 630 }, ColorScheme = ColorScheme.Light });
        var page = await context.NewPageAsync();
        await page.SetContentAsync(html);
        await page.WaitForFunctionAsync("() => [...document.images].every(i => i.complete)");
        await page.ScreenshotAsync(new() { Path = Path.Combine(mediaDir, SiteContent.OgImage) });
        Console.WriteLine($"Site: {SiteContent.OgImage}");
    }

    /// <summary>
    /// The checks of the site: every file the page refers to exists; with the videos also every video, poster and
    /// caption file, each video at most 5 MB and 45 seconds; the site with its media at most 50 MB. Returns the problems.
    /// </summary>
    public static List<string> Check(string siteDir, bool videos, IReadOnlyDictionary<string, TimeSpan> lengths)
    {
        var problems = new List<string>();
        var html = File.ReadAllText(Path.Combine(siteDir, "index.html"));
        var referred = Regex.Matches(html, @"(?:src|href|poster)=""((?:css|js|media)/[^""]+)""").Select(m => m.Groups[1].Value).Distinct().ToList();
        foreach (var r in referred)
        {
            var isVideoFile = SiteContent.Videos.Any(v => r == $"media/{v.File}" || r == $"media/{v.Poster}" || r == $"media/{v.Captions}") || r == $"media/{SiteContent.OgImage}";
            if (isVideoFile && !videos) continue;
            if (!File.Exists(Path.Combine(siteDir, r))) problems.Add($"Ontbreekt: site/{r}");
        }
        if (videos)
        {
            if (!File.Exists(Path.Combine(siteDir, "media", SiteContent.OgImage))) problems.Add($"Ontbreekt: site/media/{SiteContent.OgImage}");
            foreach (var v in SiteContent.Videos)
            {
                var f = Path.Combine(siteDir, "media", v.File);
                if (!File.Exists(f)) continue;   // reported above
                var size = new FileInfo(f).Length;
                if (size > SiteContent.MaxVideoBytes) problems.Add($"{v.File} is {Mb(size)}, meer dan {Mb(SiteContent.MaxVideoBytes)}.");
                if (!lengths.TryGetValue(v.Id, out var len)) problems.Add($"De duur van {v.File} is onbekend.");
                else if (len > SiteContent.MaxVideoLength) problems.Add($"{v.File} duurt {len.TotalSeconds:0.0} s, langer dan {SiteContent.MaxVideoLength.TotalSeconds} s.");
            }
        }
        var total = Directory.EnumerateFiles(siteDir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        if (total > SiteContent.MaxSiteBytes) problems.Add($"De site met media is {Mb(total)}, meer dan {Mb(SiteContent.MaxSiteBytes)}.");
        Console.WriteLine($"De site met media: {Mb(total)} (grens {Mb(SiteContent.MaxSiteBytes)}).");
        return problems;
    }

    public static string Mb(long bytes) => $"{bytes / 1024.0 / 1024.0:0.00} MB";
}
