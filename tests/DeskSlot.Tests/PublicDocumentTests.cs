using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>
/// The documents that become public (in the export of every release) hold nothing that points to the private history of
/// the project: no decision numbers, roadmap items, open points, hard rules or pitfalls (patterns shared with the
/// handbooks), no names of the private files, no "lab" or "labtest", no status markers, no branch names and no dates
/// with a year. Allowed: the date right after "Stand:" at the start of a line, and per document a few fixed forms (in
/// THIRD-PARTY.md the date on which a licence was checked). This test reads only the documents themselves, never a
/// private file, so it also runs in the public repository. The private files are those of <see cref="PrivateFiles"/>. The codes of open points are checked by the export script,
/// which runs in the private repository.
/// </summary>
public class PublicDocumentTests
{
    /// <summary>The public documents, relative to the repository root.</summary>
    public static readonly string[] Documents =
    [
        "README.md",
        "THIRD-PARTY.md",
        "SECURITY.md",
        "docs/FO-DeskSlot.md",
        "docs/TO-DeskSlot.md",
        "docs/GEGEVENSOVERZICHT.md",
        "docs/HANDLEIDING-INSTALLATIE.md",
        "docs/NETWERKBENODIGHEDEN.md",
        "docs/HANDLEIDING-INRICHTING-EN-OVERDRACHT.md",
        "docs/HANDLEIDING-FUNCTIONEEL-BEHEER.md",
        "docs/HANDLEIDING-BALIE.md",
        "docs/TECHNISCHE-NASLAG.md",
        "docs/INSTRUCTIES-ADFS.md",
        "docs/ONDERHOUD-EN-BEVEILIGING.md",
        "docs/REVIEWGIDS.md",
        "tests/DeskSlot.Tests/Samples/Ews/LEESMIJ.md",
        "tests/DeskSlot.Tests/Samples/Topdesk/README.md",
        "tools/Release/notities-voorbeeld.md",
    ];

    /// <summary>Folders that are not part of the sources: build output, test results, the package and the site media.</summary>
    private static readonly string[] SkippedFolders =
        ["bin", "obj", "node_modules", "artifacts", "publish", "TestResults", ".git", ".vs", "site/media"];

    private const string Months = "januari|februari|maart|april|mei|juni|juli|augustus|september|oktober|november|december";
    private const string Date = @"\b\d{1,2}\s+(" + Months + @")\s+\d{4}\b";

    private static readonly (string Name, string Pattern)[] Extra =
    [
        ("privébestand", @"CLAUDE\.md|GESCHIEDENIS|OPEN-PUNTEN|HERNOEMING-INVENTARIS|archief/"),
        ("lab of labtest", @"(?i)\blab(test)?\b"),
        ("statusmarkering", "[✅\U0001F536❓]"),
        ("branchnaam", @"(?i)\bbranch\s+`(?!main`)"),
        ("datum met jaartal", "(?i)" + Date),
    ];

    /// <summary>Per document the fixed forms that may hold a date; they are taken out before the line is checked.</summary>
    private static readonly Dictionary<string, string> AllowedDates = new()
    {
        ["THIRD-PARTY.md"] = @"(?i)\bgecontroleerd\s+op\s+" + Date,
    };

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }

    public static IEnumerable<object[]> Each() => Documents.Select(d => new object[] { d });

    /// <summary>All forbidden references of one line of a document.</summary>
    public static IEnumerable<string> Hits(string line, string document = "")
    {
        var checkedLine = Regex.Replace(line, @"^(\s*(\*\*)?Stand:(\*\*)?\s*)" + Date, "$1", RegexOptions.IgnoreCase);
        if (AllowedDates.TryGetValue(document, out var allowed)) checkedLine = Regex.Replace(checkedLine, allowed, "");
        return InternalReferences.Common.Concat(Extra)
            .SelectMany(f => Regex.Matches(checkedLine, f.Pattern).Select(m => $"{f.Name}: \"{m.Value}\""));
    }

    [Theory]
    [MemberData(nameof(Each))]
    public void There_are_no_internal_references(string document)
    {
        var lines = File.ReadAllLines(Path.Combine(Root(), document));
        var problems = lines.SelectMany((line, i) => Hits(line, document).Select(h => $"{document}, regel {i + 1}: {h} in \"{line.Trim()}\"")).ToList();
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void Every_markdown_file_is_public_or_private()
    {
        var root = Root();
        var skipped = SkippedFolders.Select(f => f.Replace('/', Path.DirectorySeparatorChar)).ToList();
        var files = Directory.EnumerateFiles(root, "*.md", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f))
            .Where(f => !skipped.Any(s => f.StartsWith(s + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || f.Contains(Path.DirectorySeparatorChar + s + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            .Select(f => f.Replace(Path.DirectorySeparatorChar, '/'))
            .ToList();
        var unknown = files.Except(Documents).Where(f => !PrivateFiles.IsPrivate(f)).ToList();
        Assert.True(unknown.Count == 0, "Markdown-bestand niet in Documents of PrivateFiles: " + string.Join(", ", unknown));
        Assert.All(Documents, d => Assert.True(File.Exists(Path.Combine(root, d)), d + " bestaat niet"));
    }

    [Theory]
    [InlineData("Zie besluit 47.", "besluitnummer")]
    [InlineData("Dit staat bij roadmap-punt 5.", "roadmap-punt")]
    [InlineData("Dat is een open punt.", "open punt")]
    [InlineData("Volgens harde regel 1.", "harde regel of valkuil")]
    [InlineData("Zie valkuil 10.", "harde regel of valkuil")]
    [InlineData("Lees CLAUDE.md.", "privébestand")]
    [InlineData("Zie GESCHIEDENIS, sectie 5.", "privébestand")]
    [InlineData("Zie OPEN-PUNTEN.", "privébestand")]
    [InlineData("In docs/archief/ staat het.", "privébestand")]
    [InlineData("In het lab getest.", "lab of labtest")]
    [InlineData("Na de labtest.", "lab of labtest")]
    [InlineData("Gebouwd ✅", "statusmarkering")]
    [InlineData("Gepland \U0001F536", "statusmarkering")]
    [InlineData("Open ❓", "statusmarkering")]
    [InlineData("Gebouwd in branch `uitrolscript`.", "branchnaam")]
    [InlineData("Op 7 december 2026 gebouwd.", "datum met jaartal")]
    [InlineData("**Stand:** 7 december 2026. Daarvoor: 6 december 2026.", "datum met jaartal")]
    [InlineData("Uit de stand van 7 december 2026.", "datum met jaartal")]
    public void Each_kind_of_reference_is_found(string line, string kind) =>
        Assert.Contains(Hits(line), h => h.StartsWith(kind + ":", StringComparison.Ordinal));

    [Theory]
    [InlineData("**Stand:** 7 december 2026")]
    [InlineData("**Stand:** 7 december 2026, versie 0.1.0.")]
    [InlineData("Het label van een knop.")]
    [InlineData("Collaborative en elaboraat.")]
    [InlineData("Op maandag 12 oktober om 10:00.")]
    [InlineData("Bewaard 12 maanden, de auditlog ook.")]
    [InlineData("De branch `main` gelijk aan `origin/main`.")]
    [InlineData("Plak geen harde regeleinden in de regels.")]
    public void Ordinary_text_is_not_a_reference(string line) => Assert.Empty(Hits(line));

    [Theory]
    [InlineData("MIT (gecontroleerd op 31 oktober 2026: `LICENSE`).", true)]
    [InlineData("Licenties gecontroleerd op 10 oktober 2026, in de catalogus.", true)]
    [InlineData("Gecontroleerd op 21 oktober 2026; gebouwd op 22 oktober 2026.", false)]
    [InlineData("Gebouwd op 22 oktober 2026.", false)]
    public void Third_party_may_name_the_date_of_a_licence_check_only(string line, bool clean)
    {
        Assert.Equal(clean, !Hits(line, "THIRD-PARTY.md").Any());
        Assert.NotEmpty(Hits(line, "README.md"));
    }
}
