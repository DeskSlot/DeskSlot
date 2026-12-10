using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>
/// Every time in the app is HH:mm in 24 hours. The native time input of the browser follows the browser language
/// (AM/PM in English), so the screens use timeField in admin.js (two selects) and never an input of type time.
/// </summary>
public class TimeFieldTests
{
    private static readonly Regex NativeTime = new(@"type\s*=\s*[""'`]?time\b|\.type\s*=\s*[""'`]time[""'`]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    [Fact]
    public void Wwwroot_has_no_native_time_input()
    {
        var root = Path.Combine(InlineStyleTests.RepoRoot(), "src", "DeskSlot.Web", "wwwroot");
        var found = new List<string>();
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            if (!new[] { ".html", ".htm", ".js", ".mjs" }.Contains(Path.GetExtension(path).ToLowerInvariant())) continue;
            var text = File.ReadAllText(path);
            foreach (Match m in NativeTime.Matches(text))
                found.Add($"{Path.GetRelativePath(root, path)}:{text.AsSpan(0, m.Index).Count('\n') + 1}: {m.Value}");
        }
        Assert.True(found.Count == 0, "Gebruik timeField in admin.js (altijd 24 uur):\n" + string.Join("\n", found));
    }
}
