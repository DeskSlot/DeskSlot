using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>Checks on the documentation (the Markdown files are also the source of the PDFs).</summary>
public class DocumentationTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Projectmap (met DeskSlot.slnx) niet gevonden.");
    }

    // The archive holds frozen copies that are no longer maintained; the documentation tests skip them.
    private static IEnumerable<string> MarkdownFiles(string root) =>
        Directory.EnumerateFiles(root, "*.md", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" or ".git" or "node_modules"))
            .Where(f => !Path.GetRelativePath(root, f).Replace('\\', '/').StartsWith(PrivateFiles.Archive, StringComparison.OrdinalIgnoreCase));

    // Control characters below 0x20 except tab, LF and CR. Example: "\a" in "data\app.db" once became BEL (0x07).
    private static bool IsForbidden(char c) => c < 0x20 && c is not ('\t' or '\n' or '\r');

    [Fact]
    public void Markdown_files_contain_no_control_characters()
    {
        var root = RepoRoot();
        var files = MarkdownFiles(root).ToList();
        Assert.NotEmpty(files);
        var problems = new List<string>();
        foreach (var file in files)
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
                foreach (var c in lines[i].Where(IsForbidden).Distinct())
                    problems.Add($"{Path.GetRelativePath(root, file)}:{i + 1}: teken 0x{(int)c:X2}");
        }
        Assert.True(problems.Count == 0, "Stuurtekens in documentatie:\n" + string.Join("\n", problems));
    }

    // Tag names that Markdig passes through as raw HTML. A placeholder such as <stap>, <hostnaam> or <versie> is not
    // in this list and stays allowed. Once "<code>" outside backticks in the TO opened a tag that was never closed, and
    // the PDF printed everything after it in the code font.
    private static readonly string[] HtmlTags =
    [
        "a", "b", "blockquote", "br", "code", "details", "div", "em", "h1", "h2", "h3", "h4", "h5", "h6", "hr", "i",
        "img", "kbd", "li", "ol", "p", "pre", "s", "script", "span", "strong", "style", "sub", "summary", "sup",
        "table", "tbody", "td", "th", "thead", "tr", "u", "ul",
    ];

    private static readonly Regex HtmlTag = new(
        @"</?(?:" + string.Join("|", HtmlTags) + @")(?:\s[^<>]*)?/?>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex InlineCode = new(@"(`+)(?:(?!\1).)+?\1", RegexOptions.CultureInvariant);

    private static readonly Regex Fence = new(@"^\s*(```|~~~)", RegexOptions.CultureInvariant);

    /// <summary>The HTML tags in Markdown text outside fenced code blocks and inline code, with their line number.</summary>
    internal static IEnumerable<(int Line, string Tag)> HtmlTagsOutsideCode(IReadOnlyList<string> lines)
    {
        string? fence = null;
        for (var i = 0; i < lines.Count; i++)
        {
            var m = Fence.Match(lines[i]);
            if (m.Success)
            {
                if (fence == null) { fence = m.Groups[1].Value; continue; }
                if (m.Groups[1].Value == fence) { fence = null; continue; }
            }
            if (fence != null) continue;
            foreach (Match tag in HtmlTag.Matches(InlineCode.Replace(lines[i], "")))
                yield return (i + 1, tag.Value);
        }
    }

    [Fact]
    public void Markdown_files_contain_no_html_tags_outside_code()
    {
        var root = RepoRoot();
        var problems = new List<string>();
        foreach (var file in MarkdownFiles(root))
            foreach (var (line, tag) in HtmlTagsOutsideCode(File.ReadAllLines(file)))
                problems.Add($"{Path.GetRelativePath(root, file)}:{line}: {tag}");
        Assert.True(problems.Count == 0,
            "HTML-tag buiten code in documentatie (zet hem tussen backticks):\n" + string.Join("\n", problems));
    }

    [Fact]
    public void Html_tag_check_finds_tags_and_allows_placeholders_and_code()
    {
        string[] lines =
        [
            "mislukt bij <stap>: <code>",
            "een `<code>` en ``a <b> c`` in inline code",
            "```",
            "<div>in een codeblok</div>",
            "```",
            "<hostnaam>, <versie> en <releasepagina>",
            "<Span class=\"x\">",
        ];
        var found = HtmlTagsOutsideCode(lines).ToList();
        Assert.Equal([(1, "<code>"), (7, "<Span class=\"x\">")], found);
    }

    [Fact]
    public void Control_character_check_recognises_bel_and_allows_tab()
    {
        Assert.True(IsForbidden('\a'));
        Assert.False(IsForbidden('\t'));
        Assert.False(IsForbidden(' '));
    }
}
