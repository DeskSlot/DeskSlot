using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>
/// BE3: the screens ask with the dialog of the app (js/dialog.js), never with a window of the browser.
/// A new confirm(), alert() or prompt() in the own scripts (outside lib) fails this test; use askConfirm() in the admin
/// pages or Dialog.ask() elsewhere. Comments are not code and are left out.
/// </summary>
public class BrowserDialogTests
{
    private static readonly Regex Window = new(@"\b(confirm|alert|prompt)\s*\(", RegexOptions.Compiled);
    // A comment: from // that does not belong to an address (https://) to the end of the line.
    private static readonly Regex LineComment = new(@"(^|[^:""'`\\])//.*$", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex BlockComment = new(@"/\*.*?\*/", RegexOptions.Singleline | RegexOptions.Compiled);

    [Fact]
    public void The_own_scripts_use_no_window_of_the_browser()
    {
        var root = Path.Combine(RepoRoot(), "src", "DeskSlot.Web", "wwwroot");
        var found = new List<string>();
        foreach (var path in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (rel.StartsWith("lib/") || !(rel.EndsWith(".js") || rel.EndsWith(".html"))) continue;
            var lines = File.ReadAllLines(path);
            for (var i = 0; i < lines.Length; i++)
            {
                var code = LineComment.Replace(BlockComment.Replace(lines[i], ""), "$1");
                foreach (Match m in Window.Matches(code)) found.Add($"{rel}:{i + 1}: {m.Value}");
            }
        }
        Assert.True(found.Count == 0, "Een venster van de browser in de eigen scripts (gebruik de dialoog van de app):\n" + string.Join("\n", found));
    }

    [Fact]
    public void The_check_itself_finds_a_window_and_leaves_comments_alone()
    {
        string Clean(string s) => LineComment.Replace(BlockComment.Replace(s, ""), "$1");
        Assert.Matches(Window, Clean("  if (!confirm(t)) return;"));
        Assert.Matches(Window, Clean("window.alert (x);"));
        Assert.DoesNotMatch(Window, Clean("const x = 1; // instead of confirm()"));
        Assert.DoesNotMatch(Window, Clean("/* prompt() */ go();"));
        Assert.DoesNotMatch(Window, Clean("await askConfirm({ title })"));
        Assert.Matches(Window, Clean("const u = \"https://x\"; prompt(u);"));
    }

    [Fact]
    public void Both_pages_load_the_dialog_before_their_own_script()
    {
        var root = Path.Combine(RepoRoot(), "src", "DeskSlot.Web", "wwwroot");
        foreach (var (page, script) in new[] { ("index.html", "js/app.js"), ("admin/index.html", "admin.js") })
        {
            var html = File.ReadAllText(Path.Combine(root, page));
            var dialog = html.IndexOf("js/dialog.js\"", StringComparison.Ordinal);
            var own = html.IndexOf($"src=\"{script}\"", StringComparison.Ordinal);
            Assert.True(dialog > 0, $"{page} laadt js/dialog.js niet");
            Assert.True(own > dialog, $"{page}: js/dialog.js staat niet vóór {script}");
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
