using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>No internet needed in production. Fails on an external reference in wwwroot.</summary>
public class OfflineTests
{
    // Strings that look like addresses but are never fetched. Each one was reviewed; anything new after an update
    // fails the test and must be reviewed first (see docs/ONDERHOUD-EN-BEVEILIGING.md).
    private static readonly (string File, string Text, string Reason)[] Allowed =
    {
        ("lib/quill/quill.js", "https://quilljs.com", "placeholder text in an input of the Snow/Bubble themes (not used)"),
        ("lib/quill/quill.js", "//www.youtube.com/embed/", "video URL conversion; the video format is off and the server removes iframes"),
        ("lib/quill/quill.js", "//player.vimeo.com/video/", "same as above"),
    };

    private static readonly Regex External = new(
        @"(?<url>(https?:)?//[a-z0-9-]+(\.[a-z0-9-]+)+[^\s""'`)<>]*)|(?<import>@import)|(?<font>fonts\.(googleapis|gstatic)\.com)|(?<cdn>\b(cdn|unpkg|jsdelivr|cdnjs)\.[a-z]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] TextExtensions = { ".html", ".htm", ".css", ".js", ".mjs", ".json", ".svg", ".txt", ".xml", ".webmanifest", "" };

    [Fact]
    public void Wwwroot_contains_no_external_references()
    {
        var root = Path.Combine(RepoRoot(), "src", "DeskSlot.Web", "wwwroot");
        var found = new List<string>();

        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (!TextExtensions.Contains(ext))
            {
                found.Add($"{Rel(root, path)}: onbekend bestandstype '{ext}', controleer het en voeg het toe aan de test");
                continue;
            }
            var rel = Rel(root, path);
            foreach (Match m in External.Matches(File.ReadAllText(path)))
            {
                if (Allowed.Any(a => a.File == rel && m.Value.StartsWith(a.Text, StringComparison.OrdinalIgnoreCase))) continue;
                found.Add($"{rel}: {m.Value}");
            }
        }

        Assert.True(found.Count == 0, "Externe verwijzingen in wwwroot (geen internet nodig in productie):\n" + string.Join("\n", found));
    }

    [Fact]
    public void Every_allowed_exception_still_exists()
    {
        // Prevents the exception list from outliving a Quill update or removal.
        var root = Path.Combine(RepoRoot(), "src", "DeskSlot.Web", "wwwroot");
        foreach (var (file, text, _) in Allowed)
            Assert.Contains(text, File.ReadAllText(Path.Combine(root, file)));
    }

    private static string Rel(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Projectmap (met DeskSlot.slnx) niet gevonden.");
    }
}
