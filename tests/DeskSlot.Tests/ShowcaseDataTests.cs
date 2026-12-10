using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>
/// The example data of the screenshots (tools/Screenshots): only made-up names, the organisations
/// "Organisatie A" to "C", addresses in voorbeeld.nl and host names in example.nl. The pictures
/// themselves cannot be read back; they show only what this data puts in the temporary database.
/// </summary>
public class ShowcaseDataTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Projectmap (met DeskSlot.slnx) niet gevonden.");
    }

    private static string ToolFolder => Path.Combine(RepoRoot(), "tools", "Screenshots");
    private static string AllSource() => string.Concat(Directory.GetFiles(ToolFolder, "*.cs").Order().Select(File.ReadAllText));

    /// <summary>The made-up names; a new name is a conscious choice here (no names of colleagues).</summary>
    private static readonly string[] AllowedNames =
    {
        "Jan Voorbeeld", "Petra de Vries", "Ahmed Bakker", "Sanne Jansen", "Kees Smit", "Fatima El Amrani", "Lisa de Boer",
        "Tom Visser", "Eva Mulder", "Daan Peters", "Noor Hendriks", "Bram Dekker", "Mila Vermeulen", "Sem van Dijk"
    };

    [Fact]
    public void The_example_users_are_exactly_the_allowed_made_up_names()
    {
        var data = File.ReadAllText(Path.Combine(ToolFolder, "ShowcaseData.cs"));
        var names = Regex.Matches(data, @"new Person\(Id\(\d+\), ""([^""]+)""").Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(AllowedNames, names);
    }

    [Fact]
    public void Addresses_host_names_and_organisations_are_examples_only()
    {
        var source = AllSource();
        foreach (Match m in Regex.Matches(source, @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}"))
            Assert.EndsWith("@voorbeeld.nl", m.Value);
        // The domain of e-mail addresses is a constant: everything after "@{" must be that constant.
        foreach (Match m in Regex.Matches(source, @"@\{([A-Za-z]+)\}")) Assert.Equal("Domain", m.Groups[1].Value);
        Assert.Contains(@"Domain = ""voorbeeld.nl""", source);
        foreach (Match m in Regex.Matches(source, @"https?://([A-Za-z0-9.-]+)"))
            // 127.0.0.1 and localhost: the app and the site on this pc; deskslot.nl: the own site (og:image).
            Assert.True(m.Groups[1].Value is "127.0.0.1" or "localhost" or "deskslot.nl" || m.Groups[1].Value.EndsWith(".example.nl") || m.Groups[1].Value == "example.nl",
                $"Een hostnaam die geen voorbeeld is: {m.Value}");
        foreach (Match m in Regex.Matches(source, @"\b\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}\b")) Assert.Equal("127.0.0.1", m.Value);
        foreach (Match m in Regex.Matches(source, @"Organisatie [A-Z]\b")) Assert.Matches("^Organisatie [ABC]$", m.Value);
        Assert.Contains(@"OrganizationName = ""Voorbeeldorganisatie""", source);
    }

    [Fact]
    public void Every_picture_in_docs_images_is_made_by_the_tool()
    {
        var shots = File.ReadAllText(Path.Combine(ToolFolder, "Shots.cs"));
        var pictures = Directory.GetFiles(Path.Combine(RepoRoot(), "docs", "images"), "*.png").Select(f => Path.GetFileNameWithoutExtension(f)).ToList();
        Assert.NotEmpty(pictures);
        foreach (var p in pictures)
        {
            Assert.Matches(@"^(user|desk|admin)-[a-z-]+-\d{3,4}-(light|dark)$", p);
            // Literally, or as the start of an interpolated name ($"desk-day-1366-{...}").
            Assert.True(shots.Contains($"\"{p}\"") || shots.Contains($"\"{p[..(p.LastIndexOf('-') + 1)]}{{"),
                $"{p}.png staat in docs/images, maar tools/Screenshots maakt hem niet.");
        }
    }

    /// <summary>
    /// The tool itself, twice: it runs without errors and gives byte for byte the same pictures (the fixed clock, data and
    /// version), also when the second run is built with another commit. Only on request, it takes a few minutes and needs Microsoft Edge: set DESKSLOT_SCREENSHOTS=1 and
    /// filter on Category=Schermafbeeldingen. Stop a running app first (the tool builds the web project).
    /// </summary>
    [ScreenshotFact]
    [Trait("Category", "Schermafbeeldingen")]
    public void The_tool_makes_the_same_pictures_twice()
    {
        var root = RepoRoot();
        var output = Path.Combine(root, "artifacts", "screenshots", "nl");
        Dictionary<string, string> Run(string extra = "")
        {
            var p = Process.Start(new ProcessStartInfo("dotnet", $"run --project tools/Screenshots {extra}") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true })!;
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            Assert.True(p.WaitForExit(TimeSpan.FromMinutes(20)), "De opdracht duurde langer dan 20 minuten.");
            Assert.True(p.ExitCode == 0, $"Afsluitcode {p.ExitCode}: {stderr.Result}\n{stdout.Result}");
            return Directory.GetFiles(output, "*.png").ToDictionary(f => Path.GetFileName(f), f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));
        }
        var first = Run();
        // The second run as after a new commit: the app is built with another commit in its version (the block Versie
        // on Instellingen showed it once; the pictures must not depend on it).
        var second = Run("-p:SourceRevisionId=0123456789abcdef0123456789abcdef01234567");
        Assert.True(first.Count >= 30, $"Maar {first.Count} afbeeldingen.");
        Assert.Equal(first, second);
    }
}

public class ShowcaseVideoTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Projectmap (met DeskSlot.slnx) niet gevonden.");
    }

    /// <summary>
    /// The command for the videos of the site: it runs without errors (the tool itself stops above 5 MB or
    /// 45 seconds per video and 50 MB for the site), and makes every video, poster, caption file and og:image. Only on
    /// request, like the pictures: it takes several minutes, needs Microsoft Edge and the ffmpeg of Playwright. Set
    /// DESKSLOT_SCREENSHOTS=1 and filter on Category=Schermafbeeldingen.
    /// </summary>
    [ScreenshotFact]
    [Trait("Category", "Schermafbeeldingen")]
    public void The_video_command_makes_the_media_of_the_site_within_the_limits()
    {
        var root = RepoRoot();
        var p = Process.Start(new ProcessStartInfo("dotnet", "run --project tools/Screenshots -- --videos") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        Assert.True(p.WaitForExit(TimeSpan.FromMinutes(30)), "De opdracht duurde langer dan 30 minuten.");
        Assert.True(p.ExitCode == 0, $"Afsluitcode {p.ExitCode}: {stderr.Result}\n{stdout.Result}");
        var media = Path.Combine(root, "site", "media");
        foreach (var id in new[] { "booking", "desk", "service" })
        {
            var video = new FileInfo(Path.Combine(media, $"video-{id}.webm"));
            Assert.True(video.Exists && video.Length is > 10_000 and <= 5L * 1024 * 1024, $"video-{id}.webm: {(video.Exists ? video.Length : 0)} bytes");
            Assert.StartsWith("WEBVTT", File.ReadAllText(Path.Combine(media, $"video-{id}.vtt")));
            Assert.True(File.Exists(Path.Combine(media, $"video-{id}-poster.png")));
        }
        Assert.True(File.Exists(Path.Combine(media, "og-image.png")));
        var total = Directory.EnumerateFiles(Path.Combine(root, "site"), "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        Assert.True(total <= 50L * 1024 * 1024, $"De site is {total} bytes.");
    }
}

public sealed class ScreenshotFactAttribute : FactAttribute
{
    public const string Variable = "DESKSLOT_SCREENSHOTS";

    public ScreenshotFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
            Skip = $"Alleen op verzoek: zet {Variable}=1 en filter op Category=Schermafbeeldingen.";
    }
}
