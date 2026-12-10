using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>
/// The screens have no inline style attributes: a CSP with style-src 'self' would block them.
/// Styles go in css/site.css as classes, colours only as tokens. Setting element.style.x from script
/// (as Quill does) is not affected by a CSP and is not checked here.
/// </summary>
public class InlineStyleTests
{
    // Reviewed exceptions in third-party code; anything new fails the test and must be reviewed first.
    private static readonly (string File, string Text, string Reason)[] Allowed =
    {
        ("lib/quill/quill.js", "<table style=", "Quill's getSemanticHTML for tables; the table format is off and the app never calls it"),
    };

    private static readonly Regex InlineStyle = new(
        @"<[a-z][^<>]*?\sstyle\s*=|\bsetAttribute\(\s*[""'`]style[""'`]|\.style\s*=(?!=)|\.cssText\s*=",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] Checked = { ".html", ".htm", ".js", ".mjs", ".css", ".svg" };

    [Fact]
    public void Wwwroot_contains_no_inline_style_attributes()
    {
        var root = Path.Combine(RepoRoot(), "src", "DeskSlot.Web", "wwwroot");
        var found = new List<string>();
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            if (!Checked.Contains(Path.GetExtension(path).ToLowerInvariant())) continue;
            var rel = Path.GetRelativePath(root, path).Replace('\\', '/');
            var text = File.ReadAllText(path);
            foreach (Match m in InlineStyle.Matches(text))
            {
                if (Allowed.Any(a => a.File == rel && text.AsSpan(m.Index).StartsWith(a.Text, StringComparison.OrdinalIgnoreCase))) continue;
                var line = text.AsSpan(0, m.Index).Count('\n') + 1;
                found.Add($"{rel}:{line}: {m.Value}");
            }
        }
        Assert.True(found.Count == 0, "Inline stijlen in wwwroot (gebruik een klasse in css/site.css):\n" + string.Join("\n", found));
    }

    [Theory]
    [InlineData("<div class=\"row\" style=\"margin:0\">")]
    [InlineData("h += `<p style=\"color:var(--mut)\">`")]
    [InlineData("<td\n  style='white-space:nowrap'>")]
    [InlineData("el.setAttribute(\"style\", \"color:red\")")]
    [InlineData("el.style = \"color:red\"")]
    [InlineData("el.style.cssText = \"color:red\"")]
    public void The_check_recognises_inline_styles(string sample) => Assert.Matches(InlineStyle, sample);

    [Theory]
    [InlineData("<link rel=\"stylesheet\" href=\"css/site.css\">")]
    [InlineData("el.style.left = \"4px\"")]
    [InlineData("if (a.style === b) {}")]
    [InlineData("<div class=\"tile static\">")]
    public void The_check_allows_normal_code(string sample) => Assert.DoesNotMatch(InlineStyle, sample);

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Projectmap (met DeskSlot.slnx) niet gevonden.");
    }
}
