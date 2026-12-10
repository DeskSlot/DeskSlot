using Microsoft.Playwright;

// Makes the screenshots of the app with example data:
//   dotnet run --project tools/Screenshots                    all pictures
//   dotnet run --project tools/Screenshots -- --only desk     only the pictures whose name contains "desk"
//   dotnet run --project tools/Screenshots -- --language nl   the language of the screens (now only nl; en after 5a)
//   dotnet run --project tools/Screenshots -- --videos        also the videos, posters, captions and og:image of the site
//   dotnet run --project tools/Screenshots -- --serve [port]  shows site/ on http://localhost:8080/ (only this pc)
// All pictures go to artifacts/screenshots/<language> (not in Git); the ones for the handbooks D and E also to
// docs/images (in Git). The app runs in this process with a temporary database (ShowcaseApp). Without --only the run
// also fills the site: the pictures of the slide shows in site/media (not in Git) and the generated
// blocks of site/index.html (in Git).

namespace DeskSlot.Screenshots;

/// <summary>The entry point (not called Program: WebApplicationFactory&lt;Program&gt; must find the Program of the app).</summary>
public static class ScreenshotsTool
{
    public static async Task<int> Main(string[] args)
    {
        try { return await RunAsync(args); }
        catch (CspViolationException e) { Console.Error.WriteLine(e.Message); return 1; }
    }

    private static async Task<int> RunAsync(string[] args)
    {
        string? Arg(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var root = FindRoot();
        var siteDir = Path.Combine(root, "site");
        if (args.Contains("--serve"))
        {
            var portText = Arg("--serve");
            var port = 8080;
            if (portText != null && !portText.StartsWith("--") && (!int.TryParse(portText, out port) || port is < 1024 or > 65535))
            {
                Console.Error.WriteLine($"Poort '{portText}' is geen getal van 1024 tot en met 65535.");
                return 2;
            }
            return await SiteServer.RunAsync(siteDir, port);
        }
        var videos = args.Contains("--videos");
        var language = Arg("--language") ?? "nl";
        if (language != "nl")
        {
            Console.Error.WriteLine($"Taal '{language}' bestaat nog niet: de schermen zijn alleen in het Nederlands (de Engelse gebruikerspagina is er nog niet).");
            return 2;
        }
        var only = Arg("--only");
        if (videos && only != null)
        {
            Console.Error.WriteLine("--videos en --only gaan niet samen: de site heeft alle afbeeldingen nodig.");
            return 2;
        }
        var outDir = Path.Combine(root, "artifacts", "screenshots", language);
        var docsDir = Path.Combine(root, "docs", "images");
        Directory.CreateDirectory(outDir);
        Directory.CreateDirectory(docsDir);

        using var app = new ShowcaseApp(root);
        _ = app.Services;   // builds and starts the app (with the migrations) on the port of Kestrel
        var devDb = Path.GetFullPath(Path.Combine(root, "src", "DeskSlot.Web", "data", "app.db"));
        if (string.Equals(Path.GetFullPath(app.DatabasePath), devDb, StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("Gestopt: het databasepad is de ontwikkeldatabase.");
            return 1;
        }
        Console.WriteLine($"Tijdelijke database: {app.DatabasePath}");
        Console.WriteLine($"De app draait op {app.BaseUrl}");
        await ShowcaseData.SeedAsync(app.Services);

        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var shots = new Shots(browser, app.BaseUrl, outDir, () => ShowcaseData.ShiftAuditLogAsync(app.Services),
            () => ShowcaseData.MarkCalendarDoneAsync(app.Services));
        var made = await shots.RunAllAsync(only);
        CspWatch.ThrowIfAny("de afbeeldingen");

        var failed = 0;
        Console.WriteLine();
        foreach (var s in made)
        {
            var file = Path.Combine(outDir, s.File);
            if (!File.Exists(file) || new FileInfo(file).Length == 0) { Console.Error.WriteLine($"Ontbreekt of leeg: {s.File}"); failed++; continue; }
            var size = new FileInfo(file).Length;
            if (s.Handbook != null)
            {
                var target = Path.Combine(docsDir, s.File);
                if (Shots.HandbookCrops.TryGetValue(s.File, out var crop)) await Site.CutAsync(browser, file, target, crop);
                else File.Copy(file, target, overwrite: true);
                var (w, h) = Site.PngSize(target);
                if (w > Shots.MaxHandbookWidth || h > Shots.MaxHandbookHeight)
                {
                    Console.Error.WriteLine($"Te groot voor een handleiding: {s.File} ({w} × {h}); geef hem een uitsnede in Shots.HandbookCrops.");
                    failed++;
                }
            }
            Console.WriteLine($"{s.File,-44} {size / 1024,6} KB{(s.Handbook != null ? $"  handleiding {s.Handbook}" : "")}");
        }
        Console.WriteLine($"\n{made.Count} afbeeldingen in {outDir}; die voor de handleidingen ook in {docsDir}.");
        if (failed > 0) return 1;
        if (only != null) return 0;

        // The site: the slide pictures, the generated blocks, and with --videos the rest of the media.
        var mediaDir = Path.Combine(siteDir, "media");
        Directory.CreateDirectory(mediaDir);
        Console.WriteLine();
        await Site.CutImagesAsync(browser, outDir, mediaDir);
        Site.WriteBlocks(Path.Combine(siteDir, "index.html"));
        var lengths = new Dictionary<string, TimeSpan>();
        if (videos)
        {
            await Site.OgImageAsync(browser, root, mediaDir);
            var recorder = new Videos(browser, root, mediaDir);
            await recorder.RecordAllAsync();
            lengths = recorder.Lengths;
        }
        Console.WriteLine();
        foreach (var f in Directory.GetFiles(mediaDir).Order())
            Console.WriteLine($"site/media/{Path.GetFileName(f),-32} {new FileInfo(f).Length / 1024,7} KB");
        var problems = Site.Check(siteDir, videos, lengths);
        foreach (var p in problems) Console.Error.WriteLine("Fout: " + p);
        return problems.Count == 0 ? 0 : 1;
    }

    private static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "DeskSlot.slnx"))) return d.FullName;
        throw new InvalidOperationException("De projectmap (met DeskSlot.slnx) is niet gevonden.");
    }
}
