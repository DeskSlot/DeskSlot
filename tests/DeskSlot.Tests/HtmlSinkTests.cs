using System.Text;
using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>
/// Every place in our own scripts that writes HTML into the page (innerHTML and outerHTML,
/// also with +=, and insertAdjacentHTML) gets a value that cannot carry markup from data. Without a JavaScript parser the
/// rule is kept strict and simple; the written value must be one of:
/// - a plain string literal;
/// - a template literal in which every ${...} is esc(...), encodeURIComponent(...), a number, or a call of a function on
///   the list <see cref="SafeFunctions"/> below;
/// - a call of a function on that list.
/// Anything else (a variable, a concatenation, another call) needs a comment on the line above that starts with
/// "// html-safe:" and says why it is safe. Those exceptions are listed in <see cref="Exceptions"/> as well, so a new one
/// is a conscious change to this test. lib/quill (third party) is outside this check.
/// The values inside the templates of the functions that build the markup are checked by HtmlBuildTests.
/// </summary>
public class HtmlSinkTests
{
    /// <summary>Functions that only return markup in which every value goes through esc() (their
    /// templates are checked by HtmlBuildTests).</summary>
    internal static readonly string[] SafeFunctions = { "loginHtml", "pwHtml", "pxSuggestHtml", "msgHtml", "Icons.svg", "esc", "encodeURIComponent" };

    /// <summary>The reviewed exceptions: file, the written expression, and the reason (also in the comment in the script).</summary>
    internal static readonly (string File, string Expression)[] Exceptions =
    {
        ("admin/admin.js", "h"),      // render(): the whole tab, built only by the *Html functions of the tab
        ("admin/admin.js", "html"),   // updatePreview(): tileHtml(...), the same markup as the tile list
        ("admin/admin.js", "html"),   // updateComboPicker(): Icons.svg(pair, 64)
        ("js/app.js", "h"),           // render(): the step, built with esc() for every value
    };

    private static readonly Regex Sink = new(@"\.(?:innerHTML|outerHTML)\s*\+?=(?!=)|\.insertAdjacentHTML\s*\(", RegexOptions.Compiled);
    private static readonly Regex Number = new(@"^\d+(\.\d+)?$", RegexOptions.Compiled);

    [Fact]
    public void Every_html_sink_writes_escaped_or_reviewed_markup()
    {
        var root = Path.Combine(InlineStyleTests.RepoRoot(), "src", "DeskSlot.Web", "wwwroot");
        var problems = new List<string>();
        var exceptions = new List<(string, string)>();
        var sinks = 0;
        foreach (var path in Directory.EnumerateFiles(root, "*.js", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (rel.StartsWith("lib/", StringComparison.Ordinal)) continue;
            foreach (var s in Check(File.ReadAllText(path)))
            {
                sinks++;
                if (s.Problem is null) continue;
                if (s.Exception) { exceptions.Add((rel, s.Expression)); continue; }
                problems.Add($"{rel}:{s.Line}: {s.Problem} ({s.Expression})");
            }
        }
        Assert.True(sinks >= 10, $"te weinig plekken gevonden ({sinks}); klopt het zoeken nog?");
        Assert.True(problems.Count == 0, "HTML zonder esc() of zonder beoordeelde uitzondering:\n" + string.Join("\n", problems));
        Assert.Equal(Exceptions.OrderBy(e => e.File).ThenBy(e => e.Expression).Select(e => $"{e.File}: {e.Expression}"),
            exceptions.OrderBy(e => e.Item1).ThenBy(e => e.Item2).Select(e => $"{e.Item1}: {e.Item2}"));
    }

    [Theory]
    [InlineData("x.innerHTML = name;")]
    [InlineData("x.innerHTML += name;")]
    [InlineData("x.outerHTML = u.name;")]
    [InlineData("x.innerHTML = `<b>${name}</b>`;")]
    [InlineData("x.innerHTML = `<b>${esc(a)}</b><i>${b}</i>`;")]
    [InlineData("x.innerHTML = `<b>${esc(a) + b}</b>`;")]
    [InlineData("x.innerHTML = '<b>' + name + '</b>';")]
    [InlineData("x.innerHTML = otherHtml(u);")]
    [InlineData("x.insertAdjacentHTML(\"beforeend\", `<li>${u.name}</li>`);")]
    [InlineData("x.insertAdjacentHTML('afterend', name);")]
    [InlineData("// a normal comment\nx.innerHTML = name;")]
    [InlineData("// html-safe:\nx.innerHTML = name;")]
    public void Unescaped_values_are_found(string script) =>
        Assert.Contains(Check(script), s => s.Problem is not null && !s.Exception);

    [Theory]
    [InlineData("x.innerHTML = \"\";")]
    [InlineData("x.innerHTML = '<p>vast</p>';")]
    [InlineData("x.innerHTML = `<b>${esc(a)}</b>`;")]
    [InlineData("x.innerHTML = `<b>${esc(fmt(T.x, \"}\"))}</b><a href=\"/a?b=${encodeURIComponent(q)}\">${12}</a>`;")]
    [InlineData("x.innerHTML = loginHtml();")]
    [InlineData("x.innerHTML = Icons.svg(pair, 36);")]
    [InlineData("x.insertAdjacentHTML(\"afterend\", `<button>${esc(T.logout)}</button>`);")]
    [InlineData("if (x.innerHTML === y) z();")]
    [InlineData("return root.innerHTML;")]
    public void Escaped_or_fixed_values_pass(string script) =>
        Assert.All(Check(script), s => Assert.Null(s.Problem));

    [Fact]
    public void A_reviewed_exception_needs_a_reason_on_the_line_above()
    {
        var s = Assert.Single(Check("  // html-safe: built from esc() only\n  x.innerHTML = h;"));
        Assert.True(s.Exception);
        Assert.Equal("h", s.Expression);
    }

    internal sealed record SinkResult(int Line, string Expression, string? Problem, bool Exception);

    internal static List<SinkResult> Check(string text)
    {
        var results = new List<SinkResult>();
        foreach (Match m in Sink.Matches(text))
        {
            var line = text.AsSpan(0, m.Index).Count('\n') + 1;
            string expr;
            if (m.Value.StartsWith(".insertAdjacentHTML", StringComparison.Ordinal))
            {
                var args = SplitTopLevel(ReadUntil(text, m.Index + m.Length, ')'), ',');
                expr = args.Count >= 2 ? args[1].Trim() : "";
            }
            else expr = ReadUntil(text, m.Index + m.Length, ';').Trim();
            var problem = Judge(expr);
            var exception = problem is not null && HasReason(text, m.Index);
            results.Add(new SinkResult(line, expr, problem, exception));
        }
        return results;
    }

    // "// html-safe: <reason>" on the line directly above the line of the sink, with a reason.
    private static bool HasReason(string text, int index)
    {
        var start = text.LastIndexOf('\n', Math.Max(0, index - 1));
        if (start <= 0) return false;
        var prevStart = text.LastIndexOf('\n', start - 1) + 1;
        var prev = text[prevStart..start].Trim();
        const string marker = "// html-safe:";
        return prev.StartsWith(marker, StringComparison.Ordinal) && prev[marker.Length..].Trim().Length >= 10;
    }

    private static string? Judge(string expr)
    {
        if (expr.Length == 0) return "geen waarde gevonden";
        if (IsWhole(expr, '"') || IsWhole(expr, '\'')) return null;
        if (IsWhole(expr, '`'))
        {
            foreach (var part in Interpolations(expr))
                if (!IsSafeValue(part.Trim())) return $"${{{part.Trim()}}} gaat niet door esc()";
            return null;
        }
        return IsSafeCall(expr) ? null : "geen vaste tekst, geen esc() en geen veilige functie";
    }

    private static bool IsSafeValue(string v) => Number.IsMatch(v) || IsSafeCall(v);

    // name(...) with the closing parenthesis at the very end, and name on the list of safe functions.
    private static bool IsSafeCall(string v)
    {
        var open = v.IndexOf('(');
        if (open <= 0 || !v.EndsWith(')')) return false;
        var name = v[..open].Trim();
        if (!SafeFunctions.Contains(name)) return false;
        return ReadUntil(v, open + 1, ')').Length == v.Length - open - 2;
    }

    // The whole expression is one string or template literal that closes at its end.
    private static bool IsWhole(string expr, char quote)
    {
        if (expr.Length < 2 || expr[0] != quote || expr[^1] != quote) return false;
        return EndOfLiteral(expr, 0) == expr.Length - 1;
    }

    // The texts of the ${...} parts at the top level of a template literal.
    private static IEnumerable<string> Interpolations(string template)
    {
        var i = 1;
        while (i < template.Length - 1)
        {
            if (template[i] == '\\') { i += 2; continue; }
            if (template[i] == '$' && template[i + 1] == '{')
            {
                var body = ReadUntil(template, i + 2, '}');
                yield return body;
                i += 2 + body.Length + 1;
                continue;
            }
            i++;
        }
    }

    // Index of the closing quote of the literal that opens at index start (string or template, with nested ${...}).
    private static int EndOfLiteral(string s, int start)
    {
        var quote = s[start];
        var i = start + 1;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '\\') { i += 2; continue; }
            if (c == quote) return i;
            if (quote == '`' && c == '$' && i + 1 < s.Length && s[i + 1] == '{') { i += 2 + ReadUntil(s, i + 2, '}').Length + 1; continue; }
            if (quote != '`' && c == '\n') return -1;
            i++;
        }
        return -1;
    }

    // The text from start up to (not including) the stop character at depth 0, skipping strings, templates and brackets.
    // A line break at depth 0 also ends a statement (';' is optional in JavaScript).
    internal static string ReadUntil(string s, int start, char stop)
    {
        var depth = 0;
        var i = start;
        while (i < s.Length)
        {
            var c = s[i];
            if (c is '"' or '\'' or '`')
            {
                var end = EndOfLiteral(s, i);
                if (end < 0) return s[start..];
                i = end + 1;
                continue;
            }
            if (depth == 0 && (c == stop || (stop == ';' && c == '\n' && s[start..i].Trim().Length > 0))) return s[start..i];
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}')
            {
                if (depth == 0) return s[start..i];
                depth--;
            }
            i++;
        }
        return s[start..];
    }

    private static List<string> SplitTopLevel(string s, char separator)
    {
        var parts = new List<string>();
        var from = 0;
        while (from <= s.Length)
        {
            var part = ReadUntil(s, from, separator);
            parts.Add(part);
            from += part.Length + 1;
        }
        return parts;
    }
}
