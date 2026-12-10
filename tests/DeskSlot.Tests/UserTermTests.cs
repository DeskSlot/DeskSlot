using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>
/// An end user is called "gebruiker" (plural "gebruikers") in every visible text, never "collega" or
/// "klant": the service desk also helps people of other organisations, the app is reusable for other organisations, and
/// the role and the page are already called Gebruiker and Gebruikers. The test reads the same texts as
/// <see cref="VisibleTextReferenceTests"/> (the string literals of src/**/*.cs without Migrations, and our own scripts and
/// pages under wwwroot without lib; not the comments) and fails on the word, also as the start of a word ("klanten").
/// </summary>
public class UserTermTests
{
    internal static readonly Regex Forbidden = new(@"\b(collega|klant)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // An exception needs a reason here: "<file>:<the text in which the word may stay>".
    private static readonly Dictionary<string, string> Exceptions = new();

    [Fact]
    public void Visible_texts_call_an_end_user_gebruiker()
    {
        var src = Path.Combine(InlineStyleTests.RepoRoot(), "src");
        var problems = new List<string>();
        var count = 0;
        foreach (var path in Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(src, path).Replace('\\', '/');
            if (rel.Contains("/bin/") || rel.Contains("/obj/") || rel.Contains("/Migrations/") || rel.Contains("/wwwroot/lib/")) continue;
            IEnumerable<VisibleTextReferenceTests.Literal> literals = path.EndsWith(".cs", StringComparison.Ordinal) ? VisibleTextReferenceTests.CSharpStrings(File.ReadAllText(path))
                : path.EndsWith(".js", StringComparison.Ordinal) && rel.Contains("/wwwroot/") ? VisibleTextReferenceTests.ScriptStrings(File.ReadAllText(path))
                : path.EndsWith(".html", StringComparison.Ordinal) && rel.Contains("/wwwroot/") ? [new VisibleTextReferenceTests.Literal(VisibleTextReferenceTests.HtmlText(File.ReadAllText(path)), 1, false)]
                : [];
            foreach (var s in literals)
            {
                count++;
                if (Forbidden.Match(s.Text) is not { Success: true } m) continue;
                if (Exceptions.Any(e => rel.EndsWith(e.Key.Split(':')[0], StringComparison.Ordinal) && s.Text.Contains(e.Key[(e.Key.IndexOf(':') + 1)..], StringComparison.Ordinal))) continue;
                problems.Add($"{rel}:{s.Line}: \"{s.Text.Substring(Math.Max(0, m.Index - 40), Math.Min(s.Text.Length - Math.Max(0, m.Index - 40), 100)).ReplaceLineEndings(" ")}\"");
            }
        }
        Assert.True(count > 1000, $"te weinig teksten gevonden ({count}); klopt het lezen nog?");
        Assert.True(problems.Count == 0, "Gebruik \"gebruiker\" in plaats van \"collega\" of \"klant\":\n" + string.Join("\n", problems));
    }

    [Theory]
    [InlineData("De collega krijgt een e-mail.")]
    [InlineData("Collega's die zich hebben aangemeld")]
    [InlineData("collega’s blijven aangemeld")]
    [InlineData("Per klant alleen naam")]
    [InlineData("Klanten van de balie")]
    public void The_words_are_found(string text) => Assert.Matches(Forbidden, text);

    [Theory]
    [InlineData("De gebruiker krijgt een e-mail.")]
    [InlineData("Afspraak van de deelnemer")]
    public void Other_texts_pass(string text) => Assert.DoesNotMatch(Forbidden, text);
}
