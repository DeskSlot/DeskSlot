using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>
/// The label at the top right (#who) is empty in the pages themselves: before signing in
/// there is no label in any environment, also not in production. The scripts fill it only after signing in.
/// </summary>
public class SignedInLabelTests
{
    private static readonly Regex Who = new(
        @"<(?<tag>[a-z][a-z0-9]*)\b[^<>]*\bid\s*=\s*[""']who[""'][^<>]*>(?<content>.*?)</\k<tag>\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    [Fact]
    public void The_label_who_has_no_fixed_text_in_any_page()
    {
        var root = Path.Combine(InlineStyleTests.RepoRoot(), "src", "DeskSlot.Web", "wwwroot");
        var pages = Directory.EnumerateFiles(root, "*.html", SearchOption.AllDirectories)
            .Where(p => !p.Contains(Path.DirectorySeparatorChar + "lib" + Path.DirectorySeparatorChar)).ToList();
        var found = 0;
        foreach (var path in pages)
        {
            foreach (Match m in Who.Matches(File.ReadAllText(path)))
            {
                found++;
                Assert.True(m.Groups["content"].Value.Trim().Length == 0,
                    $"{Path.GetRelativePath(root, path)}: #who bevat een vaste tekst: \"{m.Groups["content"].Value}\"");
            }
        }
        Assert.True(found >= 2, "De gebruikerspagina en het beheer hebben elk een #who.");
    }
}
