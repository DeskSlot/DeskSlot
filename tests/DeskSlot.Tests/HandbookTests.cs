using System.Text.RegularExpressions;
using DeskSlot.Core;

namespace DeskSlot.Tests;

/// <summary>
/// The handbooks: the installation, the network needs, the setup and handover, the functional
/// management and the desk.
/// They exist, their links and the headings they name are there, they hold no internal references (code files, paragraph numbers of FO or TO), every parameter and command they name exists in the script or the
/// app, every event number means the same as in the code, and there are no real data (addresses, SIDs, domains).
/// </summary>
public class HandbookTests
{
    public static readonly string[] Handbooks = ["HANDLEIDING-INSTALLATIE.md", "NETWERKBENODIGHEDEN.md", "HANDLEIDING-INRICHTING-EN-OVERDRACHT.md",
        "HANDLEIDING-FUNCTIONEEL-BEHEER.md", "HANDLEIDING-BALIE.md"];

    /// <summary>The handbooks with pictures and with the names of buttons in bold (D and E).</summary>
    public static readonly string[] ScreenHandbooks = ["HANDLEIDING-FUNCTIONEEL-BEHEER.md", "HANDLEIDING-BALIE.md"];

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }

    private static string Docs => Path.Combine(Root(), "docs");
    private static string Text(string file) => File.ReadAllText(Path.Combine(Docs, file));
    public static IEnumerable<object[]> Each() => Handbooks.Select(h => new object[] { h });

    /// <summary>The headings of a markdown file, without the "#" and without a leading number such as "8.3a".</summary>
    private static List<string> Headings(string path) => File.ReadAllLines(path)
        .Where(l => l.StartsWith('#'))
        .Select(l => Regex.Replace(l.TrimStart('#').Trim(), @"^\d+(\.\d+)*[a-z]?\.?\s+", ""))
        .ToList();

    /// <summary>A heading as an anchor, the way GitHub makes one.</summary>
    private static string Slug(string heading) =>
        Regex.Replace(Regex.Replace(heading.ToLowerInvariant(), @"[^\p{L}\p{Nd}\s-]", ""), @"\s", "-");

    [Fact]
    public void The_handbooks_exist_with_their_pdf_and_say_their_state()
    {
        foreach (var h in Handbooks)
        {
            Assert.True(File.Exists(Path.Combine(Docs, h)), h);
            Assert.True(File.Exists(Path.Combine(Docs, Path.ChangeExtension(h, ".pdf"))), h + " zonder PDF");
            var t = Text(h);
            Assert.Contains("**Stand:**", t);
            Assert.Contains("**Voor wie:**", t);
            Assert.Contains("**Duur:**", t);
            Assert.Contains("Gegevens die je nodig hebt", t);
        }
    }

    /// <summary>The pictures of a markdown file: alt text and path, as in ![alt](path).</summary>
    private static List<(string Alt, string Path)> Pictures(string file) =>
        Regex.Matches(Text(file), @"!\[([^\]]*)\]\(([^)\s]+)\)").Select(m => (m.Groups[1].Value, m.Groups[2].Value)).ToList();

    [Fact]
    public void Every_picture_exists_has_an_alt_text_and_fits_on_a_page()
    {
        // The pictures come from tools/Screenshots (docs/images), with an alt text that says what you see,
        // and at most 1366 x 1100 pixels, so they fit on A4 in the PDF.
        var problems = new List<string>();
        foreach (var h in ScreenHandbooks)
            foreach (var (alt, path) in Pictures(h))
            {
                if (!Regex.IsMatch(path, @"^images/[a-z0-9-]+\.png$")) { problems.Add($"{h}: niet uit docs/images: {path}"); continue; }
                var file = Path.Combine(Docs, path);
                if (!File.Exists(file)) { problems.Add($"{h}: bestaat niet: {path}"); continue; }
                if (alt.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 4) problems.Add($"{h}: alt-tekst te kort bij {path}");
                var b = File.ReadAllBytes(file);
                int Be(int o) => (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3];
                if (Be(16) > 1366 || Be(20) > 1100) problems.Add($"{h}: {path} is {Be(16)} x {Be(20)}, groter dan 1366 x 1100");
            }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void Every_picture_in_docs_images_is_used_and_only_d_and_e_have_pictures()
    {
        var used = ScreenHandbooks.SelectMany(Pictures).Select(p => Path.GetFileName(p.Path)).ToHashSet();
        foreach (var f in Directory.GetFiles(Path.Combine(Docs, "images"), "*.png"))
            Assert.True(used.Contains(Path.GetFileName(f)), $"{Path.GetFileName(f)} staat in docs/images, maar geen handleiding gebruikt hem.");
        foreach (var h in Handbooks.Except(ScreenHandbooks))
            Assert.Empty(Pictures(h));
    }

    /// <summary>Bold texts in D and E that are not a name on the screen (none yet; a lead-in that ends with ".", ":" or "?" is skipped).</summary>
    private static readonly string[] BoldExceptions = [];

    [Theory]
    [MemberData(nameof(EachScreenHandbook))]
    public void Every_bold_name_is_on_the_screen(string handbook)
    {
        // A button, tab, page or field in bold must exist as a text of the admin screens (admin.js), or of the data
        // inventory that the server shows (its button Afdrukken). A lead-in such as **Wie:** or **Gaat het mis?** is no name.
        var screen = File.ReadAllText(Path.Combine(Root(), "src", "DeskSlot.Web", "wwwroot", "admin", "admin.js"))
            + File.ReadAllText(Path.Combine(Root(), "src", "DeskSlot.Core", "DataInventory.cs"));
        var problems = Regex.Matches(Text(handbook), @"\*\*([^*]+)\*\*").Select(m => m.Groups[1].Value.Trim())
            .Where(b => !Regex.IsMatch(b, @"[.:?]$") && !BoldExceptions.Contains(b) && !screen.Contains(b, StringComparison.Ordinal))
            .Distinct().ToList();
        Assert.True(problems.Count == 0, handbook + ", niet in het beheer gevonden:\n" + string.Join("\n", problems));
    }

    public static IEnumerable<object[]> EachScreenHandbook() => ScreenHandbooks.Select(h => new object[] { h });

    [Theory]
    [MemberData(nameof(Each))]
    public void Every_link_and_named_heading_exists(string handbook)
    {
        var problems = new List<string>();
        foreach (var line in File.ReadAllLines(Path.Combine(Docs, handbook)))
        {
            var targets = Regex.Matches(line, @"\]\(([^)\s]+)\)").Select(m => m.Groups[1].Value).ToList();
            foreach (var target in targets)
            {
                if (target.StartsWith("http", StringComparison.Ordinal)) { problems.Add("externe link: " + target); continue; }
                var parts = target.Split('#', 2);
                var file = parts[0].Length == 0 ? Path.Combine(Docs, handbook) : Path.GetFullPath(Path.Combine(Docs, parts[0]));
                if (!File.Exists(file)) { problems.Add("bestaat niet: " + target); continue; }
                if (parts.Length == 2 && !Headings(file).Select(Slug).Contains(parts[1])) problems.Add("kopje bestaat niet: " + target);
            }
            // A heading named in words: kopje "…", in the document linked on the same line.
            foreach (Match m in Regex.Matches(line, "kopje \"([^\"]+)\""))
            {
                var doc = targets.LastOrDefault();
                if (doc is null) { problems.Add("kopje zonder document: " + m.Groups[1].Value); continue; }
                var file = Path.GetFullPath(Path.Combine(Docs, doc.Split('#')[0]));
                if (File.Exists(file) && !Headings(file).Contains(m.Groups[1].Value)) problems.Add($"kopje \"{m.Groups[1].Value}\" staat niet in {doc}");
            }
        }
        Assert.True(problems.Count == 0, handbook + ":\n" + string.Join("\n", problems));
    }

    [Theory]
    [MemberData(nameof(Each))]
    public void There_are_no_internal_references(string handbook)
    {
        // The shared patterns of internal references are checked for all public documents in
        // PublicDocumentTests; here only what the handbooks may not have and the other documents may.
        var forbidden = new (string Name, string Pattern)[]
        {
            ("paragraaf van FO of TO", @"\b(FO|TO)\s+\d"),
            ("paragraaf van een ander document", @"\b(INSTRUCTIES-[A-Z]+|TECHNISCHE-NASLAG|ONDERHOUD-EN-BEVEILIGING|README)\s+\d"),
            ("codebestand", @"\.(cs|js|csproj|slnx)\b"),
            ("klasse van de code", @"\b[A-Z][a-z]+[A-Z]\w*(Service|Store|Texts|Rules|Settings|Api|Worker|Provider|Inventory|Events)\b"),
        };
        var t = Text(handbook);
        var hits = forbidden.SelectMany(f => Regex.Matches(t, f.Pattern).Select(m => $"{f.Name}: \"{m.Value}\"")).ToList();
        Assert.True(hits.Count == 0, handbook + ":\n" + string.Join("\n", hits));
    }

    private static HashSet<string> ScriptParameters(string script)
    {
        var text = File.ReadAllText(Path.Combine(Root(), "tools", "Deploy", script));
        var block = text[text.IndexOf("param(", StringComparison.Ordinal)..];
        block = block[..block.IndexOf("\n)", StringComparison.Ordinal)];
        var names = Regex.Matches(block, @"\[(?:string|switch|int)\]\$(\w+)").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        names.UnionWith(["WhatIf", "Confirm"]);   // SupportsShouldProcess
        return names;
    }

    [Theory]
    [MemberData(nameof(Each))]
    public void Every_parameter_of_the_scripts_and_every_command_of_the_app_exists(string handbook)
    {
        var install = ScriptParameters("Install-DeskSlot.ps1");
        var publish = ScriptParameters("Publish-DeskSlot.ps1");
        var commands = new[] { CommandLine.CreateAdmin, CommandLine.ResetIpRestriction, CommandLine.SetIpRestriction, CommandLine.ShowIpRestriction, CommandLine.Help };
        var problems = new List<string>();
        foreach (var line in File.ReadAllLines(Path.Combine(Docs, handbook)))
        {
            foreach (var (script, known) in new[] { ("Install-DeskSlot.ps1", install), ("Publish-DeskSlot.ps1", publish) })
            {
                var at = line.IndexOf(script, StringComparison.Ordinal);
                if (at < 0) continue;
                foreach (Match m in Regex.Matches(line[(at + script.Length)..], @"(?<![\w-])-([A-Za-z]+)\b"))
                    if (!known.Contains(m.Groups[1].Value)) problems.Add($"{script} kent -{m.Groups[1].Value} niet");
            }
            // A parameter on its own in the text, such as `-Verify`: it must exist in one of the scripts.
            foreach (Match m in Regex.Matches(line, @"`-([A-Za-z]+)`"))
                if (!install.Contains(m.Groups[1].Value) && !publish.Contains(m.Groups[1].Value)) problems.Add($"onbekende parameter -{m.Groups[1].Value}");
            // A command of the app: on a line with DeskSlot.Web.exe (other programs, such as dotnet, have their own options).
            if (line.Contains("DeskSlot.Web.exe", StringComparison.Ordinal))
                foreach (Match m in Regex.Matches(line, @"(?<![\w-])--[a-z]+(-[a-z]+)*"))
                    if (!commands.Contains(m.Value)) problems.Add($"onbekend commando {m.Value}");
        }
        Assert.True(problems.Count == 0, handbook + ":\n" + string.Join("\n", problems));
    }

    [Theory]
    [MemberData(nameof(Each))]
    public void There_are_no_real_data(string handbook)
    {
        var t = Text(handbook);
        var problems = new List<string>();
        foreach (Match m in Regex.Matches(t, @"\b(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})\b"))
        {
            int a = int.Parse(m.Groups[1].Value), b = int.Parse(m.Groups[2].Value), c = int.Parse(m.Groups[3].Value);
            var documentation = (a == 192 && b == 0 && c == 2) || (a == 198 && b == 51 && c == 100) || (a == 203 && b == 0 && c == 113) || a == 127;
            if (!documentation) problems.Add("IP-adres buiten de documentatiebereiken: " + m.Value);
        }
        foreach (Match m in Regex.Matches(t, @"S-1-5-21-\d+"))
            if (!m.Value.StartsWith("S-1-5-21-1111111111", StringComparison.Ordinal)) problems.Add("SID: " + m.Value);
        // github.com: the public releases page of the project itself, not data of an organisation.
        var allowed = new[] { "example.nl", "voorbeeld.nl", "example.com", "login.microsoftonline.com", "github.com" };
        foreach (Match m in Regex.Matches(t, @"[A-Za-z0-9._%+-]+@([A-Za-z0-9.-]+\.[A-Za-z]{2,})"))
            if (!allowed.Any(d => m.Groups[1].Value.EndsWith(d, StringComparison.OrdinalIgnoreCase))) problems.Add("e-mailadres: " + m.Value);
        foreach (Match m in Regex.Matches(t, @"\b[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)*\.(nl|com|org|net|eu|local|lan|intra)\b"))
            if (!allowed.Any(d => m.Value.EndsWith(d, StringComparison.OrdinalIgnoreCase))) problems.Add("domein of hostnaam: " + m.Value);
        Assert.True(problems.Count == 0, handbook + ":\n" + string.Join("\n", problems));
    }

    /// <summary>The lines inside the code blocks of a markdown file (fences of three backticks, also indented).</summary>
    private static IEnumerable<(int Line, string Text)> CodeLines(string file)
    {
        var inside = false;
        var lines = File.ReadAllLines(Path.Combine(Docs, file));
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal)) { inside = !inside; continue; }
            if (inside) yield return (i + 1, lines[i]);
        }
    }

    /// <summary>Code lines that may be longer than 80 characters because they cannot be shorter (none yet).</summary>
    private static readonly string[] LongLineExceptions = [];

    [Theory]
    [MemberData(nameof(Each))]
    public void Every_command_can_be_copied_short_lines_and_plain_characters(string handbook)
    {
        // A long command breaks in the PDF and can lose a dash when pasted. A command longer than
        // about 80 characters becomes a fill-in block or splatting; typographic quotes and dashes do not work in PowerShell.
        var problems = new List<string>();
        foreach (var (line, text) in CodeLines(handbook))
        {
            if (text.TrimEnd().Length > 80 && !LongLineExceptions.Contains(text.Trim())) problems.Add($"regel {line}: {text.TrimEnd().Length} tekens");
            if (System.Text.RegularExpressions.Regex.IsMatch(text, "[\u2018\u2019\u201C\u201D\u2013\u2014\u2026]")) problems.Add($"regel {line}: typografisch teken");
        }
        Assert.True(problems.Count == 0, handbook + ":\n" + string.Join("\n", problems));
    }

    [Fact]
    public void The_installation_uses_a_release_and_names_no_fixed_version()
    {
        // The reader downloads a release; building a package is for developers (technical reference).
        var lines = File.ReadAllLines(Path.Combine(Docs, "HANDLEIDING-INSTALLATIE.md"));
        var text = string.Join("\n", lines.Where(l => !l.StartsWith("**Stand:**", StringComparison.Ordinal)));   // the stamp of the document itself
        Assert.DoesNotContain("Publish-DeskSlot", text);
        Assert.DoesNotContain("gh release", text);
        Assert.DoesNotMatch(@"\bv\d+\.\d+\.\d+\b", text);
        Assert.DoesNotMatch(@"(?<![\d.])0\.\d+\.\d+\b", text);
        foreach (var file in new[] { "Install-DeskSlot.ps1", "DeskSlot.Deploy.psm1", "Configure-AdfsDeskSlot.ps1", "DeskSlot.Adfs.psm1", "instellingen.voorbeeld.psd1", ".zip.sha256" })
            Assert.Contains(file, text);
    }

    [Fact]
    public void The_installation_names_the_settings_file_and_its_keys_exist()
    {
        // -SettingsFile with a .psd1 file; every name in the example of the handbook is a known key.
        var text = Text("HANDLEIDING-INSTALLATIE.md");
        Assert.Contains("-SettingsFile", text);
        var start = text.IndexOf("@{", text.IndexOf("Route 2", StringComparison.Ordinal), StringComparison.Ordinal);
        var block = text[start..text.IndexOf('}', start)];
        var script = File.ReadAllText(Path.Combine(Root(), "tools", "Deploy", "DeskSlot.Deploy.psm1"));
        var keys = Regex.Match(script, @"\$script:SettingsKeys = @\(([^)]*)\)", RegexOptions.Singleline).Groups[1].Value;
        foreach (Match m in Regex.Matches(block, @"^\s*(\w+)\s*=", RegexOptions.Multiline))
            Assert.Contains("'" + m.Groups[1].Value + "'", keys);
    }

    [Fact]
    public void Every_event_number_in_the_handover_means_what_it_means_in_the_code()
    {
        // A word that the meaning in the handbook and the text of the event in the code both contain.
        var keyword = new Dictionary<int, string>
        {
            [1001] = "back-up", [1002] = "opschoontaak", [1003] = "database", [1004] = "agendakoppeling", [1005] = "herinneringen",
            [1006] = "dagrapport", [1007] = "concept", [1008] = "TOPdesk", [1009] = "campagne", [1100] = "gestart", [1900] = "hersteld"
        };
        var level = new Dictionary<OperationalEventLevel, string>
        {
            [OperationalEventLevel.Error] = "Fout", [OperationalEventLevel.Warning] = "Waarschuwing", [OperationalEventLevel.Information] = "Informatie"
        };
        var rows = Regex.Matches(Text("HANDLEIDING-INRICHTING-EN-OVERDRACHT.md"), @"^\| (\d{4}) \| ([^|]+) \| ([^|]+) \|", RegexOptions.Multiline)
            .ToDictionary(m => int.Parse(m.Groups[1].Value), m => (Level: m.Groups[2].Value.Trim(), Meaning: m.Groups[3].Value));
        Assert.Equal(OperationalEvents.All.Select(e => e.Id).Order(), rows.Keys.Order());
        foreach (var (id, row) in rows)
        {
            var e = OperationalEvents.All.Single(x => x.Id == id);
            Assert.Equal(level[e.Level], row.Level);
            Assert.True(keyword.ContainsKey(id), $"{id}: voeg een kernwoord toe aan deze test");
            Assert.Contains(keyword[id], row.Meaning, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(keyword[id], e.Text, StringComparison.OrdinalIgnoreCase);
        }
    }
}

/// <summary>
/// Colours only in tokens.css: no hex colour or rgb() in the style sheet, the scripts and the
/// pages under wwwroot (the editor in lib is third-party), and no colour literal in the C# code (the PDFs and the mails
/// read the tokens). There are no known exceptions.
/// </summary>
public class ColourTokenTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }

    [Fact]
    public void Colours_are_only_in_the_tokens()
    {
        var root = Root();
        var wwwroot = Path.Combine(root, "src", "DeskSlot.Web", "wwwroot");
        var problems = new List<string>();
        foreach (var f in Directory.EnumerateFiles(wwwroot, "*", SearchOption.AllDirectories)
                     .Where(f => f.EndsWith(".css") || f.EndsWith(".js") || f.EndsWith(".html"))
                     .Where(f => !f.Contains(Path.DirectorySeparatorChar + "lib" + Path.DirectorySeparatorChar) && Path.GetFileName(f) != "tokens.css"))
        {
            var text = File.ReadAllText(f);
            var pattern = f.EndsWith(".css") ? @"#[0-9a-fA-F]{3,8}\b|rgba?\(|hsla?\(" : @"['""]#[0-9a-fA-F]{3,8}['""]|#[0-9a-fA-F]{6}\b|rgba?\(|hsla?\(";
            foreach (Match m in Regex.Matches(text, pattern)) problems.Add($"{Path.GetRelativePath(root, f)}: {m.Value}");
        }
        foreach (var f in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "Migrations" + Path.DirectorySeparatorChar)))
            foreach (Match m in Regex.Matches(File.ReadAllText(f), @"""#[0-9a-fA-F]{3,8}""|Color\.FromRgb|Color\.FromArgb"))
                problems.Add($"{Path.GetRelativePath(root, f)}: {m.Value}");
        Assert.True(problems.Count == 0, "Kleuren buiten tokens.css:\n" + string.Join("\n", problems));
    }
}
