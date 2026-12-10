using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>
/// The claim rules in INSTRUCTIES-ADFS.md, section 10 ("Alles in PowerShell"), are pasted by an ADFS administrator.
/// ADFS refuses a rule set with a '$' in it (POLICY0002, error token $), and the Web API is then not created. This test
/// checks the example text the way PowerShell builds it: after filling in $ns no '$' is left, there are seven rules,
/// each ends with ';', every rule that queries Active Directory passes c.Value, and the section tells the reader to check
/// the same before using it.
/// </summary>
public class AdfsInstructionTests
{
    private const string Namespace = "http://schemas.voorbeeld.nl/claims";

    private static string Section10()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "INSTRUCTIES-ADFS.md")).Replace("\r\n", "\n");
        var start = text.IndexOf("\n## 10.", StringComparison.Ordinal);
        Assert.True(start >= 0, "INSTRUCTIES-ADFS.md heeft geen sectie 10");
        return text[start..];
    }

    private static string Rules(string section)
    {
        // $regels = @" ... "@ : the opening must be the last characters of its line, the closing at the start of a line
        var m = Regex.Match(section, "^\\$regels = @\"\\n(?<body>.*?)\\n\"@$", RegexOptions.Multiline | RegexOptions.Singleline);
        Assert.True(m.Success, "Geen here-string $regels = @\" … \"@ gevonden (met @\" als laatste teken en \"@ vooraan op een eigen regel)");
        return m.Groups["body"].Value.Replace("$ns", Namespace);
    }

    [Fact]
    public void The_example_claim_rules_are_valid_after_filling_in_the_namespace()
    {
        var rules = Rules(Section10());
        Assert.DoesNotContain("$", rules);
        var blocks = rules.Split("@RuleName", StringSplitOptions.RemoveEmptyEntries).Select(b => b.Trim()).Where(b => b.Length > 0).ToList();
        Assert.Equal(8, blocks.Count);
        foreach (var b in blocks) Assert.True(b.EndsWith(';'), $"Regel eindigt niet op ';': {b.Split('\n')[0]}");
        var queries = Regex.Matches(rules, @"query\s*=").Count;
        Assert.True(queries > 0);
        Assert.Equal(queries, Regex.Matches(rules, @"param\s*=\s*c\.Value\b").Count);
        foreach (var line in rules.Split('\n').Where(l => l.TrimStart().StartsWith("c:[") || l.TrimStart().StartsWith("=>")))
            Assert.True(line.Contains(']') || line.TrimStart().StartsWith("=>"), $"Voorwaarde over meer regels verdeeld: {line}");
    }

    [Fact]
    public void Section_10_tells_the_reader_to_check_the_rules_before_using_them()
    {
        var section = Section10();
        Assert.Contains("$regels -match '\\$'", section);
        Assert.Contains("([regex]::Matches($regels,'@RuleName')).Count", section);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root (with DeskSlot.slnx) not found.");
    }
}
