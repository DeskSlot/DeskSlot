using System.Text;
using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>
/// No internal references in texts a user, an admin or the Windows event log sees. The test
/// reads every string literal (not the comments) in src/**/*.cs (without Migrations) and in our own scripts and pages
/// under wwwroot (without lib), and fails on a decision number, a roadmap item, a "harde regel", a paragraph of FO or TO,
/// the names of the developer documents (INSTRUCTIES-…, TECHNISCHE-NASLAG, README) and a file name of the code in a sentence. A string
/// without a space (a path, a file name, a key) is code, not a text, and may name a file. The one exception: the field
/// Basis ("Technische bron") of DataInventory names classes and files on purpose, for an auditor, but no numbers.
/// </summary>
public class VisibleTextReferenceTests
{
    private static readonly (Regex Pattern, string Name)[] Forbidden =
    {
        (new Regex(@"\b[Bb]esluit(en)? \d"), "besluitnummer"),
        (new Regex(@"\b[Rr]oadmap"), "roadmap"),
        (new Regex(@"\b[Hh]arde regel"), "harde regel"),
        (new Regex(@"INSTRUCTIES-|TECHNISCHE-NASLAG"), "INSTRUCTIES- of TECHNISCHE-NASLAG"),
        (new Regex(@"\bREADME\b"), "README"),
        (new Regex(@"\bFO \d"), "paragraaf van het FO"),
        (new Regex(@"\bTO \d"), "paragraaf van het TO"),
    };
    private static readonly Regex FileName = new(@"\b[\w.-]+\.(cs|js|ps1|psm1)\b");

    [Fact]
    public void Visible_texts_have_no_internal_references()
    {
        var root = InlineStyleTests.RepoRoot();
        var src = Path.Combine(root, "src");
        var problems = new List<string>();
        var count = 0;
        foreach (var path in Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(src, path).Replace('\\', '/');
            if (rel.Contains("/bin/") || rel.Contains("/obj/") || rel.Contains("/Migrations/") || rel.Contains("/wwwroot/lib/")) continue;
            IEnumerable<Literal> literals = path.EndsWith(".cs", StringComparison.Ordinal) ? CSharpStrings(File.ReadAllText(path))
                : path.EndsWith(".js", StringComparison.Ordinal) && rel.Contains("/wwwroot/") ? ScriptStrings(File.ReadAllText(path))
                : path.EndsWith(".html", StringComparison.Ordinal) && rel.Contains("/wwwroot/") ? [new Literal(HtmlText(File.ReadAllText(path)), 1, false)]
                : [];
            foreach (var s in literals)
            {
                count++;
                problems.AddRange(Check(s.Text, s.IsBasis && rel.EndsWith("DataInventory.cs", StringComparison.Ordinal)).Select(p => $"{rel}:{s.Line}: {p}"));
            }
        }
        Assert.True(count > 1000, $"te weinig teksten gevonden ({count}); klopt het lezen nog?");
        Assert.True(problems.Count == 0, "Interne verwijzingen in zichtbare teksten:\n" + string.Join("\n", problems));
    }

    /// <summary>The problems in one text; basis: the field Technische bron, which may name files.</summary>
    internal static IEnumerable<string> Check(string text, bool basis = false)
    {
        foreach (var (pattern, name) in Forbidden)
            if (pattern.Match(text) is { Success: true } m) yield return $"{name}: \"{Around(text, m.Index)}\"";
        // The address of a script or stylesheet in markup is code, not a text.
        var words = Regex.Replace(text, @"\b(src|href)=""[^""]*""", " ");
        if (!basis && words.Contains(' ') && FileName.Match(words) is { Success: true } f) yield return $"bestandsnaam: \"{Around(words, f.Index)}\"";
    }

    private static string Around(string text, int at) => text.Substring(Math.Max(0, at - 40), Math.Min(text.Length - Math.Max(0, at - 40), 100)).ReplaceLineEndings(" ");

    [Theory]
    [InlineData("Zie TECHNISCHE-NASLAG 8.7.")]
    [InlineData("Zie besluit 61.")]
    [InlineData("Zie roadmap-punt 17c.")]
    [InlineData("(harde regel 5, FO 6.10)")]
    [InlineData("Zie TO 10.3.")]
    [InlineData("(zie README)")]
    [InlineData("staat in DataInventory.cs en admin.js")]
    public void Each_kind_of_reference_is_found(string text) => Assert.NotEmpty(Check(text));

    [Theory]
    [InlineData("zie de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange")]
    [InlineData("js/notice.js")]
    [InlineData("Tot 10 minuten en de FOTO 1")]
    public void Ordinary_texts_pass(string text) => Assert.Empty(Check(text));

    [Fact]
    public void Comments_are_not_read_and_strings_are()
    {
        var cs = CSharpStrings("// besluit 1\n/* besluit 2 */ var a = \"tekst\"; var b = @\"a \"\"b\"\"\"; var c = '\"'; var d = $\"x {(y ? \"z\" : \"w\")}\";\n/// besluit 3");
        Assert.DoesNotContain(cs, s => s.Text.Contains("besluit"));
        Assert.Contains(cs, s => s.Text == "tekst");
        Assert.Contains(cs, s => s.Text == "a \"b\"");
        var js = ScriptStrings("// besluit 1\nconst r = /[\"']/g; const t = `a ${x ? `b` : \"c\"} d`; /* besluit 2 */ const s = 'e';");
        Assert.DoesNotContain(js, s => s.Text.Contains("besluit"));
        Assert.Contains(js, s => s.Text == "e");
        Assert.Contains(js, s => s.Text == "b");
        Assert.Contains(js, s => s.Text == "c");
    }

    [Fact]
    public void The_handbook_headings_named_in_texts_exist()
    {
        // The headings that visible texts point to: they must exist in the handbooks.
        var docs = Path.Combine(InlineStyleTests.RepoRoot(), "docs");
        var headings = new Dictionary<string, string[]>
        {
            ["HANDLEIDING-INSTALLATIE.md"] = ["6. Installeren", "Meest voorkomende fouten", "3a. De verbinding met TOPdesk"],
            ["HANDLEIDING-INRICHTING-EN-OVERDRACHT.md"] = ["4a. De rechten in Exchange"],
        };
        foreach (var (file, names) in headings)
        {
            var lines = File.ReadAllLines(Path.Combine(docs, file)).Where(l => l.StartsWith('#')).Select(l => l.TrimStart('#').Trim()).ToHashSet();
            foreach (var n in names) Assert.True(lines.Contains(n), $"kopje \"{n}\" staat niet in {file}");
        }
        // The emergency command for a lock-out stands in the table of common errors.
        var install = File.ReadAllText(Path.Combine(docs, "HANDLEIDING-INSTALLATIE.md"));
        var errors = install[install.IndexOf("## Meest voorkomende fouten", StringComparison.Ordinal)..];
        errors = errors[..errors.IndexOf("\n## ", 5, StringComparison.Ordinal)];
        Assert.Contains("--reset-ip-restriction", errors);
    }

    internal sealed record Literal(string Text, int Line, bool IsBasis);

    /// <summary>The string literals of a C# file (regular, verbatim, interpolated, raw), without comments and char literals.</summary>
    internal static List<Literal> CSharpStrings(string s)
    {
        var list = new List<Literal>();
        var i = 0;
        int Line(int at) => 1 + s.AsSpan(0, at).Count('\n');
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { i = NextLine(s, i); continue; }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '*') { var e = s.IndexOf("*/", i + 2, StringComparison.Ordinal); i = e < 0 ? s.Length : e + 2; continue; }
            if (c == '\'')
            {
                i++;
                while (i < s.Length && s[i] != '\'') i += s[i] == '\\' ? 2 : 1;
                i++; continue;
            }
            // Prefixes: @, $, $$, @$, $@.
            var p = i;
            var verbatim = false;
            while (p < s.Length && (s[p] == '@' || s[p] == '$')) { verbatim |= s[p] == '@'; p++; }
            if (p < s.Length && s[p] == '"' && (p == i || !char.IsLetterOrDigit(i > 0 ? s[i - 1] : ' ')))
            {
                var start = p;
                var basis = Regex.IsMatch(s[Math.Max(0, i - 20)..i], @"Basis:\s*$");
                var quotes = 0;
                while (p + quotes < s.Length && s[p + quotes] == '"') quotes++;
                var sb = new StringBuilder();
                if (quotes >= 3)
                {
                    var end = s.IndexOf(new string('"', quotes), p + quotes, StringComparison.Ordinal);
                    if (end < 0) end = s.Length;
                    sb.Append(s, p + quotes, end - p - quotes);
                    p = end + quotes;
                }
                else
                {
                    p++;
                    while (p < s.Length)
                    {
                        if (verbatim && s[p] == '"' && p + 1 < s.Length && s[p + 1] == '"') { sb.Append('"'); p += 2; continue; }
                        if (s[p] == '"') { p++; break; }
                        if (!verbatim && s[p] == '\\' && p + 1 < s.Length) { sb.Append(s[p + 1] == '"' ? '"' : ' '); p += 2; continue; }
                        sb.Append(s[p]); p++;
                    }
                }
                list.Add(new Literal(sb.ToString(), Line(start), basis));
                i = p; continue;
            }
            i++;
        }
        return list;
    }

    /// <summary>The string literals of a script ('…', "…" and template literals, also nested in ${…}), without comments and regular expressions.</summary>
    internal static List<Literal> ScriptStrings(string s)
    {
        var list = new List<Literal>();
        var i = 0;
        int Line(int at) => 1 + s.AsSpan(0, at).Count('\n');
        // Code until a closing brace at depth 0 (inside ${…}) or the end.
        void Code(bool inTemplate)
        {
            var depth = 0;
            var last = '(';   // the last character that is not a space: decides whether a / starts a regular expression
            while (i < s.Length)
            {
                var c = s[i];
                if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { i = NextLine(s, i); continue; }
                if (c == '/' && i + 1 < s.Length && s[i + 1] == '*') { var e = s.IndexOf("*/", i + 2, StringComparison.Ordinal); i = e < 0 ? s.Length : e + 2; continue; }
                if (c == '/' && "(,=:[!&|?{};+-*%<>~^".Contains(last))
                {
                    i++;
                    var cls = false;
                    while (i < s.Length && (s[i] != '/' || cls) && s[i] != '\n')
                    {
                        if (s[i] == '\\') { i += 2; continue; }
                        if (s[i] == '[') cls = true; else if (s[i] == ']') cls = false;
                        i++;
                    }
                    i++;
                    while (i < s.Length && char.IsLetter(s[i])) i++;
                    last = 'x'; continue;
                }
                if (c == '\'' || c == '"')
                {
                    var start = i++;
                    var sb = new StringBuilder();
                    while (i < s.Length && s[i] != c && s[i] != '\n') { if (s[i] == '\\' && i + 1 < s.Length) { sb.Append(s[i + 1] == c ? c : ' '); i += 2; } else sb.Append(s[i++]); }
                    i++;
                    list.Add(new Literal(sb.ToString(), Line(start), false));
                    last = 'x'; continue;
                }
                if (c == '`') { Template(); last = 'x'; continue; }
                if (c == '{') depth++;
                if (c == '}') { if (depth == 0 && inTemplate) { i++; return; } depth--; }
                if (!char.IsWhiteSpace(c)) last = char.IsLetterOrDigit(c) || c == '_' || c == '$' || c == ')' || c == ']' ? 'x' : c;
                i++;
            }
        }
        // A template literal: the text parts are one literal each; ${…} is code again.
        void Template()
        {
            var start = i++;
            var sb = new StringBuilder();
            while (i < s.Length && s[i] != '`')
            {
                if (s[i] == '\\' && i + 1 < s.Length) { sb.Append(' '); i += 2; continue; }
                if (s[i] == '$' && i + 1 < s.Length && s[i + 1] == '{')
                {
                    list.Add(new Literal(sb.ToString(), Line(start), false)); sb.Clear();
                    i += 2; Code(true); start = i; continue;
                }
                sb.Append(s[i++]);
            }
            i++;
            list.Add(new Literal(sb.ToString(), Line(start), false));
        }
        Code(false);
        return list;
    }

    /// <summary>The text of a page without its comments.</summary>
    internal static string HtmlText(string html) => Regex.Replace(html, "<!--.*?-->", " ", RegexOptions.Singleline);

    private static int NextLine(string s, int i) { var e = s.IndexOf('\n', i); return e < 0 ? s.Length : e + 1; }
}

/// <summary>
/// Typos of the kind "begonnnen": no word in a visible text has the same letter three
/// times in a row. Date and time formats (yyyy, MMMM, dddd, jjjj) are not words of a sentence and are left out.
/// </summary>
public class TripleLetterTests
{
    private static readonly System.Text.RegularExpressions.Regex Triple = new(@"\p{L}*(\p{L})\1\1\p{L}*");
    private static readonly System.Text.RegularExpressions.Regex Format = new(@"^[yMdHhmsjf]+$");

    internal static IEnumerable<string> Check(string text) =>
        Triple.Matches(text).Select(m => m.Value).Where(w => !Format.IsMatch(w));

    [Fact]
    public void Visible_texts_have_no_letter_three_times_in_a_row()
    {
        var src = Path.Combine(InlineStyleTests.RepoRoot(), "src");
        var problems = new List<string>();
        foreach (var path in Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(src, path).Replace('\\', '/');
            if (rel.Contains("/bin/") || rel.Contains("/obj/") || rel.Contains("/Migrations/") || rel.Contains("/wwwroot/lib/")) continue;
            var literals = path.EndsWith(".cs", StringComparison.Ordinal) ? VisibleTextReferenceTests.CSharpStrings(File.ReadAllText(path))
                : path.EndsWith(".js", StringComparison.Ordinal) && rel.Contains("/wwwroot/") ? VisibleTextReferenceTests.ScriptStrings(File.ReadAllText(path))
                : [];
            foreach (var s in literals.Where(s => s.Text.Contains(' ')))
                problems.AddRange(Check(s.Text).Select(w => $"{rel}:{s.Line}: {w}"));
        }
        Assert.True(problems.Count == 0, "Een letter drie keer achter elkaar:\n" + string.Join("\n", problems));
    }

    [Theory]
    [InlineData("geen begonnnen afspraken", true)]
    [InlineData("geen begonnen afspraken", false)]
    [InlineData("datum (jjjj-mm-dd) en dddd d MMMM yyyy", false)]
    public void A_triple_letter_is_found(string text, bool found) => Assert.Equal(found, Check(text).Any());
}
