using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>
/// The code that becomes public (src, tests, tools, site and the files in the root) holds no pointer to the private history of the project: no
/// decision numbers, roadmap items, open points, hard rules or pitfalls, no names of the private files, no "lab" or
/// "labtest" and no dates with a year. A comment says the reason itself, not where it is written down. The whole line
/// is checked, not only comments: that is simpler and stricter. Inside a string literal (double quotes or backticks)
/// "lab" and a date are allowed: those are test data, examples of a notation or screen texts, which have tests of their
/// own; the other references are found in strings too.
/// A few files need these words and are listed with their reason; a new file is always checked.
/// </summary>
public class CodeReferenceTests
{
    private static readonly string[] Folders = ["src", "tests", "tools", "site"];

    /// <summary>The files in the root of the repository that become public, apart from the documents.</summary>
    private static readonly string[] RootFiles =
        ["Directory.Build.props", ".gitignore", ".gitattributes", "dotnet-tools.json", "DeskSlot.slnx"];

    private static readonly string[] Extensions =
        [".cs", ".js", ".css", ".html", ".ps1", ".psm1", ".psd1", ".csproj", ".props", ".config", ".json"];

    /// <summary>Folders that are not sources of the project: build output, Quill, the test data and the media.</summary>
    private static readonly string[] SkippedFolders =
        ["bin", "obj", "node_modules", "TestResults", "wwwroot/lib", "Samples", "site/media"];

    /// <summary>Files that need these words, relative to the repository root, with the reason.</summary>
    public static readonly Dictionary<string, string> Exceptions = new()
    {
        ["tests/DeskSlot.Tests/PublicDocumentTests.cs"] = "names and finds these references in the public documents",
        ["tests/DeskSlot.Tests/VisibleTextReferenceTests.cs"] = "names and finds these references in the screen texts",
        ["tests/DeskSlot.Tests/InternalReferences.cs"] = "the shared patterns of the references",
        ["tests/DeskSlot.Tests/PrivateFiles.cs"] = "the list of the private files, to skip them",
        ["tests/DeskSlot.Tests/CodeReferenceTests.cs"] = "this test",
    };

    /// <summary>
    /// Private files that need these words: they stay in the private repository and are not in the public export, so they
    /// are absent there. Every key must be a private file (<see cref="PrivateFiles"/>); a test and the export script check that.
    /// </summary>
    public static readonly Dictionary<string, string> PrivateExceptions = new()
    {
        ["tests/DeskSlot.Tests/ClaudeMdTests.cs"] = "tests the private project notes; not in the export",
        ["tests/DeskSlot.Tests/ExportScriptTests.cs"] = "starts the tests of the export script; not in the export",
        ["tools/Export/Export-Public.ps1"] = "the export script names the private files to leave them out; not in the export",
        ["tools/Export/DeskSlot.Export.psm1"] = "the export script names the private files to leave them out; not in the export",
        ["tools/Export/tests/Export.Tests.ps1"] = "the tests of the export script; not in the export",
    };

    /// <summary>
    /// Single lines that may keep such a word, per file (none at the moment): texts that a script shows, which are not changed here (a
    /// change there is a change of behaviour). Each entry is a part of the line that must still be found.
    /// </summary>
    public static readonly Dictionary<string, string[]> LineExceptions = new()
    {
    };

    private const string Months =
        "januari|februari|maart|april|mei|juni|juli|augustus|september|oktober|november|december|" +
        "January|February|March|April|May|June|July|August|September|October|November|December";

    private static readonly (string Name, string Pattern)[] Extra =
    [
        ("besluitnummer", @"(?i)\bdecisions?\s+\d"),
        ("open punt", @"(?i)\bopen points?\b|\brest\s?points?\b|\brestpunt"),
        ("harde regel of valkuil", @"(?i)\bhard rules?\b|\bpitfalls?\b"),
        ("privébestand", @"CLAUDE\.md|GESCHIEDENIS|OPEN-PUNTEN|HERNOEMING-INVENTARIS"),
    ];

    private static readonly Regex Lab = new(@"(?i)\blab(test|\s+test)?\b");

    private static readonly Regex Date = new(
        @"(?i)\b\d{1,2}\s+(" + Months + @")\s+\d{4}\b|\b(" + Months + @")\s+\d{1,2},?\s+\d{4}\b");

    /// <summary>String literals in double quotes or backticks, without the escaped quotes inside.</summary>
    private static readonly Regex Literal = new("\"(?:[^\"\\\\]|\\\\.)*\"|`(?:[^`\\\\]|\\\\.)*`");

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }

    /// <summary>
    /// All source files under src, tests, tools and site, and the files in the root, relative to the root with forward
    /// slashes.
    /// </summary>
    public static IEnumerable<string> Files(string root)
    {
        foreach (var file in RootFiles)
            if (File.Exists(Path.Combine(root, file))) yield return file;
        foreach (var folder in Folders)
        {
            var start = Path.Combine(root, folder);
            if (!Directory.Exists(start)) continue;
            foreach (var path in Directory.EnumerateFiles(start, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, path).Replace('\\', '/');
                if (!Extensions.Contains(Path.GetExtension(rel).ToLowerInvariant())) continue;
                var dir = "/" + Path.GetDirectoryName(rel)!.Replace('\\', '/') + "/";
                if (SkippedFolders.Any(s => dir.Contains("/" + s + "/"))) continue;
                yield return rel;
            }
        }
    }

    /// <summary>
    /// In tests a date is test data: the fixed clock of a test, summer and winter time, the expected text. So are the
    /// moment and the campaign of the example data of the screenshots.
    /// </summary>
    public static bool DatesAllowed(string file) =>
        file.StartsWith("tests/") || file.Contains("/tests/") || file == "tools/Screenshots/ShowcaseData.cs";

    /// <summary>All forbidden references of one line of code.</summary>
    public static IEnumerable<string> Hits(string line, bool datesAllowed = false)
    {
        foreach (var (name, pattern) in InternalReferences.Common.Concat(Extra))
            foreach (Match m in Regex.Matches(line, pattern)) yield return $"{name}: \"{m.Value}\"";
        var code = Literal.Replace(line, "\"\"");
        foreach (Match m in Lab.Matches(code)) yield return $"lab of labtest: \"{m.Value}\"";
        if (datesAllowed) yield break;
        foreach (Match m in Date.Matches(code)) yield return $"datum met jaartal: \"{m.Value}\"";
    }

    [Fact]
    public void The_code_has_no_internal_references()
    {
        var root = Root();
        var found = new List<string>();
        foreach (var file in Files(root))
        {
            if (Exceptions.ContainsKey(file) || PrivateExceptions.ContainsKey(file)) continue;
            var lines = File.ReadAllLines(Path.Combine(root, file));
            var dates = DatesAllowed(file);
            var allowed = LineExceptions.GetValueOrDefault(file) ?? [];
            for (var i = 0; i < lines.Length; i++)
            {
                if (allowed.Any(lines[i].Contains)) continue;
                found.AddRange(Hits(lines[i], dates).Select(h => $"{file}:{i + 1}: {h}"));
            }
        }
        Assert.True(found.Count == 0,
            $"{found.Count} verwijzingen in de code (schrijf de reden zelf op, zonder besluit, open punt, lab of datum):\n"
            + string.Join("\n", found.Take(200)));
    }

    [Fact]
    public void The_root_files_and_the_site_are_checked()
    {
        var files = Files(Root()).ToList();
        Assert.Contains("Directory.Build.props", files);
        Assert.Contains(".gitignore", files);
        Assert.Contains("site/index.html", files);
        Assert.DoesNotContain(files, f => f.StartsWith("site/media/"));
    }

    [Fact]
    public void Every_exception_still_exists()
    {
        var root = Root();
        Assert.All(Exceptions.Keys, f => Assert.True(File.Exists(Path.Combine(root, f)), f));
        // A private file is absent in the export, so it is not required here; the export script checks in the private
        // repository that each one still exists.
        Assert.All(PrivateExceptions.Keys, f => Assert.True(PrivateFiles.IsPrivate(f), f + " is geen privébestand"));
        foreach (var (file, parts) in LineExceptions)
        {
            var text = File.ReadAllText(Path.Combine(root, file));
            Assert.All(parts, p => Assert.True(text.Contains(p), $"{file}: {p}"));
        }
    }

    [Theory]
    [InlineData("// The same rule (decision 84).")]
    [InlineData("/// <summary>Besluit 12: x</summary>")]
    [InlineData("# roadmap item 12b")]
    [InlineData("// open point CV")]
    [InlineData("// rest point u")]
    [InlineData("// hard rule 6")]
    [InlineData("// pitfall 12")]
    [InlineData("// see CLAUDE.md")]
    [InlineData("// in GESCHIEDENIS")]
    [InlineData("// lab: the 401 comes as text/html")]
    [InlineData("// after the labtest of branch 3")]
    [InlineData("// seen in the lab test")]
    [InlineData("// on 26 November 2026")]
    [InlineData("// op 5 december 2026")]
    [InlineData("// November 26, 2026")]
    public void Each_kind_of_reference_is_found(string line) => Assert.NotEmpty(Hits(line));

    [Theory]
    [InlineData("// The decision of the tiles is in TileDecision.")]
    [InlineData("var label = \"maandag 2 november 2026\";")]
    [InlineData("// for example \"donderdag 15 oktober 2026\"")]
    [InlineData("// Labels with a number; a label per step.")]
    [InlineData("var laboratory = 1; // collaboration")]
    [InlineData("// 26 November")]
    [InlineData("var domain = \"lab.voorbeeld.nl\";")]
    public void Ordinary_code_is_not_a_reference(string line) => Assert.Empty(Hits(line));
}
