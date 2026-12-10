using System.Text;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace DeskSlot.Tests;

/// <summary>
/// Every value in a template literal that builds HTML in our own scripts is in a safe form.
/// HtmlSinkTests checks the places that write HTML into the page; this test checks the functions that build it.
///
/// Which templates: a template literal with a tag in its fixed text (`&lt;b`, `&lt;/`, `&lt;!`), and every template literal
/// that such a template puts out as a value (in a ternary, after &amp;&amp;, in .map(x =&gt; `...`).join(...)). A template inside
/// a function argument (esc(`...`)) is not output and is only checked when it has a tag itself.
///
/// Safe forms of a ${...} value (the kinds of the inventory):
///   a. esc(...) or encodeURIComponent(...): every character that has a meaning in HTML is replaced;
///   b. a number: a number literal, Number(...), Math.*(...), .length, .size, .toFixed(...), a comparison or !x
///      (true/false), and arithmetic of those;
///   c. a fixed text of the code: a string literal, or a constant object or lookup in capitals (MSG.x, SVC_TXT.save,
///      ROLE_LABELS[r]);
///   d. markup of another builder: a call of a function whose name ends in Html, or that is on <see cref="Builders"/>,
///      a nested template (checked on its own), or .map(arrow).join(...) whose arrow gives a safe form;
///   and the combinations c ? A : B, A || B, A ?? B, c &amp;&amp; A and A + B of safe forms.
///   e. anything else needs "/* html-safe: reason */" inside the ${...} and an entry in <see cref="Exceptions"/>.
///
/// Attributes: a value in an href, src, action or formaction must come after a fixed start of the address ("/", "#",
/// "?", "./", "mailto:" or "https://"), so it can never choose the scheme (javascript:). A value in an on... or style
/// attribute is never allowed (also not with the enforced CSP). A value right after = without quotes is only
/// allowed as a number or fixed text (esc() does not stop a space from starting a new attribute).
/// </summary>
public class HtmlBuildTests
{
    private readonly ITestOutputHelper _out;

    public HtmlBuildTests(ITestOutputHelper output) => _out = output;

    /// <summary>
    /// Functions that build markup and whose name does not end in Html. Each is itself made of templates that this test
    /// checks, so its result may be used as a value (reviewed 6 December 2026).
    /// </summary>
    internal static readonly string[] Builders =
    {
        "esc", "encodeURIComponent", "Icons.svg", "field", "timeField", "editorBox", "radio", "msgHere", "checkList",
        "checkCols", "checkbox", "toolbar", "tabs", "option", "options", "datePeriod", "periodFields", "svcLabel", "StartPage.html",
    };

    /// <summary>
    /// The reviewed exceptions: file and the value as written (without the comment). The reason is in the comment
    /// "/* html-safe: ... */" in the script itself.
    /// </summary>
    internal static readonly (string File, string Expression)[] Exceptions =
    {
        ("js/startpage.js", "t.body"),          // the body of the start page: cleaned on the server (RichText, HtmlSanitizer)
        ("admin/admin.js", "root.innerHTML"),   // editorHtml(): what the admin typed; only sent to the server, which cleans it
        ("js/app.js", "st.svc.instructions"),   // the instructions of a service: cleaned on the server (RichText, HtmlSanitizer)
    };

    private static readonly Regex NumberLiteral = new(@"^-?\d+(\.\d+)?$", RegexOptions.Compiled);
    private static readonly Regex Constant = new(@"^[A-Z][A-Z0-9_]*(\.[A-Za-z_$][\w$]*|\[[^\[\]]+\])*$", RegexOptions.Compiled);
    private static readonly Regex NumberValue = new(@"^(Number|Math\.\w+|parseInt|parseFloat)\(.*\)$|\.(length|size)$|\.toFixed\(\d*\)$", RegexOptions.Compiled | RegexOptions.Singleline);
    private static readonly Regex Tag = new(@"<[a-zA-Z/!]", RegexOptions.Compiled);
    private static readonly Regex SafeComment = new(@"/\*\s*html-safe:\s*(.{10,}?)\s*\*/", RegexOptions.Compiled | RegexOptions.Singleline);
    private static readonly Regex Comments = new(@"/\*.*?\*/", RegexOptions.Compiled | RegexOptions.Singleline);
    private static readonly string[] UrlAttributes = { "href", "src", "action", "formaction", "srcset", "poster", "xlink:href" };
    // esc(localUrl(...)): an address of the app itself (it starts with one "/"), checked in the script.
    private static readonly Regex LocalUrl = new(@"^esc\(localUrl\(.*\)\)$", RegexOptions.Compiled | RegexOptions.Singleline);
    private static readonly string[] FixedUrlStarts = { "/", "#", "?", "./", "mailto:", "https://" };

    internal static string Wwwroot() => Path.Combine(InlineStyleTests.RepoRoot(), "src", "DeskSlot.Web", "wwwroot");

    internal static IEnumerable<(string Rel, string Text)> OwnScripts()
    {
        var root = Wwwroot();
        foreach (var path in Directory.EnumerateFiles(root, "*.js", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var rel = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (rel.StartsWith("lib/", StringComparison.Ordinal)) continue;
            yield return (rel, File.ReadAllText(path));
        }
    }

    [Fact]
    public void Every_value_in_built_html_is_in_a_safe_form()
    {
        var problems = new List<string>();
        var exceptions = new List<string>();
        var values = 0;
        foreach (var (rel, text) in OwnScripts())
        {
            foreach (var v in Check(text))
            {
                values++;
                if (v.Kind == Kind.Exception) exceptions.Add($"{rel}: {v.Expression}");
                else if (v.Kind == Kind.Problem) problems.Add($"{rel}:{v.Line}: {v.Reason}: ${{{v.Expression}}}");
            }
        }
        Assert.True(values >= 500, $"te weinig waarden gevonden ({values}); klopt het zoeken nog?");
        Assert.True(problems.Count == 0, "Waarden in HTML die niet door esc() gaan en geen veilige vorm zijn:\n" + string.Join("\n", problems));
        Assert.Equal(Exceptions.Select(e => $"{e.File}: {e.Expression}").Order(StringComparer.Ordinal), exceptions.Order(StringComparer.Ordinal));
    }

    /// <summary>The inventory: per file the number of values per kind (written to the test output).</summary>
    [Fact]
    public void Inventory_per_file_and_kind()
    {
        foreach (var (rel, text) in OwnScripts())
        {
            var all = Check(text);
            if (all.Count == 0) continue;
            var counts = all.GroupBy(v => v.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key}: {g.Count()}");
            _out.WriteLine($"{rel}: {all.Count} waarden; {string.Join(", ", counts)}");
            foreach (var v in all.Where(v => v.Kind is Kind.Exception or Kind.Problem))
                _out.WriteLine($"  {v.Kind} {rel}:{v.Line}: {v.Reason}: ${{{v.Expression}}}");
        }
    }

    [Theory]
    [InlineData("const h = `<b>${name}</b>`;")]
    [InlineData("const h = `<b>${u.name}</b>`;")]
    [InlineData("const h = `<b>${fmt(T.x, u.name)}</b>`;")]
    [InlineData("const h = `<b>${esc(a) + b}</b>`;")]
    [InlineData("const h = `<b>${ok ? esc(a) : b}</b>`;")]
    [InlineData("const h = `<ul>${list.map(x => `<li>${x.name}</li>`).join(\"\")}</ul>`;")]
    [InlineData("const h = `<ul>${list.map(x => x.name).join(\"\")}</ul>`;")]
    [InlineData("const h = `<ul>${list.map(x => { return x.name; }).join(\"\")}</ul>`;")]
    [InlineData("const h = `<p>${x ? `<i>${y.text}</i>` : \"\"}</p>`;")]
    [InlineData("const h = `<a href=\"${esc(u.url)}\">x</a>`;")]
    [InlineData("const h = `<img src=\"${esc(u.src)}\">`;")]
    [InlineData("const h = `<a href='${encodeURIComponent(u)}'>x</a>`;")]
    [InlineData("const h = `<b onclick=\"go(${esc(id)})\">x</b>`;")]
    [InlineData("const h = `<b style=\"width:${n}px\">x</b>`;")]
    [InlineData("const h = `<input value=${esc(v)}>`;")]
    [InlineData("const h = `<b>${/* html-safe: */ name}</b>`;")]
    [InlineData("const h = `<b>${ROLE.x + name}</b>`;")]
    [InlineData("const h = `<b>${(name)}</b>`;")]
    [InlineData("const h = `<b>${name || \"\"}</b>`;")]
    [InlineData("const h = `<b>${unknownBuilder(x)}</b>`;")]
    public void Unsafe_values_are_found(string script) =>
        Assert.Contains(Check(script), v => v.Kind == Kind.Problem);

    [Theory]
    [InlineData("const h = `<b>${esc(name)}</b>`;")]
    [InlineData("const h = `<b>${esc(fmt(T.x, \"}\"))}</b>`;")]
    [InlineData("const h = `<b>${12}</b><i>${list.length}</i><u>${Number(x.id)}</u><s>${list.length + 1}</s>`;")]
    [InlineData("const h = `<b>${MSG.saved}</b><i>${ROLE_LABELS[r]}</i><u>${\"vast\"}</u>`;")]
    [InlineData("const h = `<div>${panelHtml(x)}${Icons.svg(k, 24)}${field(\"a\", \"b\", esc(c))}</div>`;")]
    [InlineData("const h = `<input ${on ? \"checked\" : \"\"} ${busy && \"disabled\"}>`;")]
    [InlineData("const h = `<ul>${list.map(x => `<li>${esc(x.name)}</li>`).join(\"\")}</ul>`;")]
    [InlineData("const h = `<ul>${list.map((x, i) => rowHtml(x, i)).join(\"\")}</ul>`;")]
    [InlineData("const h = `<ul>${list.map(rowHtml).join(\"\")}</ul>`;")]
    [InlineData("const h = `<p>${x ? `<i>${esc(y)}</i>` : \"\"}${MSG.a ?? \"\"}${(T.a)}</p>`;")]
    [InlineData("const h = `<a href=\"/admin/?id=${encodeURIComponent(id)}\">x</a><a href=\"#${esc(k)}\">y</a>`;")]
    [InlineData("const h = `<input value=\"${esc(v)}\" maxlength=${MAX} size=${n.length}>`;")]
    [InlineData("const h = `<b>${/* html-safe: cleaned by RichText on the server */ d.html}</b>`;")]
    [InlineData("const label = `${a} – ${b}`;")]
    [InlineData("const url = `/api/x/${id}`;")]
    [InlineData("const h = `<b>${esc(`${a} ${b}`)}</b>`;")]
    [InlineData("const h = `<b>${a === b}</b><i>${!x}</i><u>${(n * 100).toFixed(0)}</u>`;")]
    [InlineData("// const h = `<b>${name}</b>`;\nconst y = 1;")]
    [InlineData("const re = /`<b>${x}/; const h = `<b>${esc(x)}</b>`;")]
    public void Safe_values_pass(string script) =>
        Assert.All(Check(script), v => Assert.NotEqual(Kind.Problem, v.Kind));

    [Fact]
    public void A_reviewed_exception_is_recognised_with_its_reason()
    {
        var v = Assert.Single(Check("const y = `<b>${/* html-safe: cleaned by RichText on the server */ d.html}</b>`;"));
        Assert.Equal(Kind.Exception, v.Kind);
        Assert.Equal("d.html", v.Expression);
    }

    internal enum Kind { Escaped, Number, FixedText, Builder, Exception, Problem }

    internal sealed record Value(int Line, string Expression, Kind Kind, string Reason);

    private sealed class Template
    {
        public int Start;
        public int End;
        public readonly List<(int Start, int End)> Statics = new();
        public readonly List<Interp> Interps = new();
        public Interp? Parent;
    }

    private sealed class Interp
    {
        public int Start;
        public int End;
        public string Text = "";
        public Template Owner = null!;
        public int Index;
    }

    /// <summary>All values in built HTML of one script, with their kind.</summary>
    internal static List<Value> Check(string text)
    {
        var lexer = new Lexer(text);
        var templates = lexer.Run();
        var code = lexer.Mask;
        text = lexer.Clean;   // the same positions, without line comments (a // comment inside an expression)
        var results = new List<Value>();
        var queue = new Queue<Template>(templates.Where(t => Tag.IsMatch(StaticText(text, t))));
        var seen = new HashSet<Template>();

        void Judge(string raw, int at, Interp? ip, string? context)
        {
            var reason = SafeComment.Match(raw);
            var expr = Normalize(Comments.Replace(raw, " "));
            var line = text.AsSpan(0, at).Count('\n') + 1;
            var nested = new List<string>();
            var kind = Classify(expr, nested, out var why);
            var attr = ip is null ? null : AttributeProblem(text, ip, kind, expr);
            if (attr is not null) { kind = Kind.Problem; why = attr; }
            if (kind == Kind.Problem && reason.Success && attr is null) { kind = Kind.Exception; why = reason.Groups[1].Value; }
            if (context is not null && kind == Kind.Problem) why = $"{context}: {why}";
            results.Add(new Value(line, expr, kind, why));
            // Templates in an output position are built HTML as well.
            foreach (var nt in templates.Where(n => nested.Contains(Normalize(Comments.Replace(text[n.Start..n.End], " ")))))
                queue.Enqueue(nt);
        }

        // HTML variables (h, html and names ending in Html): every value they get is HTML and is checked.
        foreach (Match m in HtmlAssign.Matches(code))
        {
            var name = m.Groups[1].Value;
            if (m.Index > 0 && (code[m.Index - 1] == '.' || char.IsLetterOrDigit(code[m.Index - 1]) || code[m.Index - 1] is '_' or '$')) continue;
            var from = m.Index + m.Length;
            if (m.Groups[2].Value == ".push(")
            {
                var close = Close(text, from - 1);
                if (close < 0) continue;
                foreach (var a in SplitTop(text[from..close], ",")) Judge(a, from, null, $"{name}.push");
                continue;
            }
            var value = ReadStatement(text, code, from);
            var arrow = Arrow.Match(value);
            if (arrow.Success)
            {
                var body = value[arrow.Length..].Trim();
                if (!body.StartsWith('{')) Judge(body, from, null, $"{name} geeft");
                continue;
            }
            Judge(value, from, null, name);
        }

        // Builders with a block body: every return gives HTML.
        foreach (var f in Functions(text, code).Where(f => f.Block && IsBuilderName(f.Name)))
            foreach (Match rm in Return.Matches(code[f.BodyStart..f.BodyEnd]))
            {
                var from = f.BodyStart + rm.Index + rm.Length;
                Judge(ReadStatement(text, code, from), from, null, $"{f.Name} geeft");
            }

        // Calls of a function with parameters that take HTML (a name ending in Html): those arguments are checked.
        foreach (var f in Functions(text, code))
        {
            var htmlParams = f.Params.Select((p, i) => (p, i)).Where(x => HtmlName.IsMatch(x.p)).Select(x => x.i).ToList();
            if (htmlParams.Count == 0) continue;
            foreach (Match c in new Regex(@"(?<![\w$.])" + Regex.Escape(f.Name) + @"\b").Matches(code))
            {
                if (c.Index == f.NameIndex) continue;
                var after = c.Index + c.Length;
                while (after < code.Length && code[after] == ' ') after++;
                if (after >= code.Length || code[after] != '(')
                {
                    results.Add(new Value(text.AsSpan(0, c.Index).Count('\n') + 1, f.Name, Kind.Problem, "een functie met HTML-parameters als waarde doorgegeven"));
                    continue;
                }
                var close = Close(text, after);
                if (close < 0) continue;
                var args = SplitTop(text[(after + 1)..close], ",");
                foreach (var i in htmlParams.Where(i => i < args.Count)) Judge(args[i], after, null, $"{f.Name}({f.Params[i]})");
            }
        }

        while (queue.Count > 0)
        {
            var t = queue.Dequeue();
            if (!seen.Add(t)) continue;
            foreach (var ip in t.Interps) Judge(ip.Text, ip.Start, ip, null);
        }
        return results.OrderBy(r => r.Line).ToList();
    }

    private static readonly Regex HtmlAssign = new(@"\b(h|html|[A-Za-z_$][\w$]*Html)\s*(\+=|=(?![=>])|\.push\()", RegexOptions.Compiled);
    private static readonly Regex HtmlName = new(@"^(h|html|[A-Za-z_$][\w$]*Html)$", RegexOptions.Compiled);
    private static readonly Regex Arrow = new(@"^\s*(async\s+)?(\([^()]*\)|[\w$]+)\s*=>", RegexOptions.Compiled);
    private static readonly Regex Return = new(@"\breturn\b", RegexOptions.Compiled);
    private static readonly Regex FunctionDecl = new(@"\bfunction\s+([\w$]+)\s*\(", RegexOptions.Compiled);
    private static readonly Regex ArrowDecl = new(@"(?<![\w$.])([\w$]+)\s*=\s*(async\s+)?(\(|[\w$]+\s*=>)", RegexOptions.Compiled);

    private sealed record Function(string Name, int NameIndex, string[] Params, bool Block, int BodyStart, int BodyEnd);

    // Function declarations and arrow functions assigned to a name, with their parameters (defaults and destructuring
    // are reduced to the name; a destructured parameter is never an HTML parameter).
    private static List<Function> Functions(string text, string code)
    {
        var list = new List<Function>();
        void Add(string name, int nameIndex, int open)
        {
            var close = Close(text, open);
            if (close < 0) return;
            var ps = SplitTop(text[(open + 1)..close], ",").Select(p => p.Split('=')[0].Trim()).ToArray();
            var rest = code[(close + 1)..];
            var arrow = Regex.Match(rest, @"^\s*=>\s*");
            var bodyAt = close + 1 + (arrow.Success ? arrow.Length : rest.Length - rest.TrimStart().Length);
            var block = bodyAt < text.Length && text[bodyAt] == '{';
            var bodyEnd = block ? Close(text, bodyAt) : -1;
            list.Add(new Function(name, nameIndex, ps, block && bodyEnd > 0, bodyAt, Math.Max(bodyAt, bodyEnd)));
        }
        foreach (Match m in FunctionDecl.Matches(code)) Add(m.Groups[1].Value, m.Groups[1].Index, m.Index + m.Length - 1);
        foreach (Match m in ArrowDecl.Matches(code))
        {
            if (m.Groups[3].Value == "(")
            {
                var open = m.Index + m.Length - 1;
                var close = Close(text, open);
                if (close < 0 || !Regex.IsMatch(code[(close + 1)..Math.Min(code.Length, close + 8)], @"^\s*=>")) continue;
                Add(m.Groups[1].Value, m.Groups[1].Index, open);
            }
            else
            {
                var p = Regex.Match(m.Groups[3].Value, @"^[\w$]+").Value;
                var bodyAt = m.Index + m.Length;
                while (bodyAt < text.Length && char.IsWhiteSpace(text[bodyAt])) bodyAt++;
                var block = bodyAt < text.Length && text[bodyAt] == '{';
                var bodyEnd = block ? Close(text, bodyAt) : -1;
                list.Add(new Function(m.Groups[1].Value, m.Groups[1].Index, [p], block && bodyEnd > 0, bodyAt, Math.Max(bodyAt, bodyEnd)));
            }
        }
        return list;
    }

    // The expression from start up to the end of its statement: ';' or ',' at depth 0, or a line break at depth 0 that
    // is not followed or preceded by an operator. code is the text with strings, templates and comments blanked out.
    private static string ReadStatement(string text, string code, int start)
    {
        var depth = 0;
        for (var i = start; i < code.Length; i++)
        {
            var c = code[i];
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') { if (depth == 0) return text[start..i]; depth--; }
            else if (depth == 0 && c is ';' or ',') return text[start..i];
            else if (depth == 0 && c == '\n')
            {
                var before = code[start..i].TrimEnd();
                var next = code[(i + 1)..].TrimStart();
                if (before.Length == 0) continue;
                if ("+-*/?:|&(,=".Contains(before[^1]) || (next.Length > 0 && "+-*/?:|&.".Contains(next[0]))) continue;
                return text[start..i];
            }
        }
        return text[start..];
    }

    private static string StaticText(string text, Template t) =>
        string.Concat(t.Statics.Select(s => text[s.Start..s.End]));

    private static string Normalize(string s) => Regex.Replace(s, @"\s+", " ").Trim();

    // The kind of a value; nestedOutput gets the text of every whole template literal in an output position.
    private static Kind Classify(string expr, List<string> nestedOutput, out string why)
    {
        why = "";
        var e = expr.Trim();
        while (e.StartsWith('(') && Close(e, 0) == e.Length - 1) e = e[1..^1].Trim();
        if (e.Length == 0) { why = "leeg"; return Kind.Problem; }

        // c ? A : B (the condition does not reach the HTML)
        var q = TopLevel(e, "?");
        if (q >= 0)
        {
            var colon = TopLevel(e[(q + 1)..], ":");
            if (colon >= 0)
            {
                var a = e[(q + 1)..(q + 1 + colon)];
                var b = e[(q + 2 + colon)..];
                return Worst(Classify(a, nestedOutput, out var wa), wa, Classify(b, nestedOutput, out var wb), wb, out why);
            }
        }
        foreach (var op in new[] { "||", "??", "+" })
        {
            var parts = SplitTop(e, op);
            if (parts.Count > 1)
            {
                var k = Kind.Number; why = "";
                foreach (var p in parts) { k = Worst(k, why, Classify(p, nestedOutput, out var w), w, out why); }
                return k;
            }
        }
        var and = SplitTop(e, "&&");
        if (and.Count > 1) return Classify(and[^1], nestedOutput, out why);   // a falsy value carries no markup

        if (e[0] == '`' && LiteralEnd(e, 0) == e.Length - 1) { nestedOutput.Add(Normalize(e)); return Kind.Builder; }
        if ((e[0] == '"' || e[0] == '\'') && LiteralEnd(e, 0) == e.Length - 1) return Kind.FixedText;
        if (NumberLiteral.IsMatch(e) || e is "null" or "undefined" or "true" or "false") return Kind.Number;
        if (e.StartsWith('!') || Regex.IsMatch(e, @"^[^`""']*?(===|!==|<=|>=|==|!=|\s<\s|\s>\s)")) return Kind.Number;
        if (Constant.IsMatch(e)) return Kind.FixedText;
        if (NumberValue.IsMatch(e) && IsWholeCallOrMember(e)) return Kind.Number;
        foreach (var arith in new[] { "-", "*", "/", "%" })
            if (SplitTop(e, arith).Count > 1 && SplitTop(e, arith).All(p => Classify(p, nestedOutput, out _) == Kind.Number)) return Kind.Number;

        // .map(arrow or builder).join(...)
        var map = Regex.Match(e, @"\.map\(");
        if (map.Success && Regex.IsMatch(e, @"\)\.join\((""[^""]*""|'[^']*'|)\)$"))
        {
            var args = ReadArgs(e, map.Index + map.Length - 1);
            if (args is not null && e[(map.Index + 6 + args.Length)..].StartsWith(".join(", StringComparison.Ordinal))
            {
                var arg = args.Trim();
                var arrow = TopLevel(arg, "=>");
                if (arrow >= 0)
                {
                    var body = arg[(arrow + 2)..].Trim();
                    if (body.StartsWith('{')) { why = "map met een blok in plaats van een waarde"; return Kind.Problem; }
                    var k = Classify(body, nestedOutput, out why);
                    return k == Kind.Number ? Kind.FixedText : k;
                }
                if (IsBuilderName(arg)) return Kind.Builder;
                why = "map met een onbekende functie";
                return Kind.Problem;
            }
        }

        if (HtmlName.IsMatch(e) || Regex.IsMatch(e, @"^[A-Za-z_$][\w$]*Html(\.filter\(Boolean\))?(\.join\((""[^""]*""|'[^']*'|)\))?$")) return Kind.Builder;
        // A part of an HTML variable (h.slice(0, h.indexOf(...))): cut from markup that is checked itself.
        if (Regex.IsMatch(e, @"^(h|html|[A-Za-z_$][\w$]*Html)\.slice\(") && Close(e, e.IndexOf('(')) == e.Length - 1) return Kind.Builder;
        // [a, b, ...]: an array of safe forms (for a parameter that takes a list of HTML).
        if (e.StartsWith('[') && Close(e, 0) == e.Length - 1)
        {
            var k = Kind.Number; why = "";
            foreach (var item in SplitTop(e[1..^1], ",").Where(x => x.Trim().Length > 0)) k = Worst(k, why, Classify(item, nestedOutput, out var w), w, out why);
            return k == Kind.Number ? Kind.FixedText : k;
        }

        var open = e.IndexOf('(');
        if (open > 0 && e.EndsWith(')') && Close(e, open) == e.Length - 1)
        {
            var name = e[..open].Trim();
            if (name is "esc" or "encodeURIComponent") return Kind.Escaped;
            // fmt(text, ...) puts its arguments into the text; plural(n, one, other) gives one of two texts.
            if (name is "fmt" or "plural")
            {
                var args = SplitTop(e[(open + 1)..^1], ",");
                var k = Kind.Number; why = "";
                foreach (var a in name == "plural" ? args.Skip(1) : args) k = Worst(k, why, Classify(a, nestedOutput, out var w), w, out why);
                return k == Kind.Number ? Kind.FixedText : k;
            }
            if (IsBuilderName(name)) return Kind.Builder;
            why = $"de functie {name} maakt geen veilige HTML";
            return Kind.Problem;
        }
        why = $"geen esc() en geen veilige vorm ({(e.Length > 60 ? e[..60] + "…" : e)})";
        return Kind.Problem;
    }

    private static bool IsBuilderName(string name) =>
        Regex.IsMatch(name, @"^[A-Za-z_$][\w$]*Html$") || Builders.Contains(name);

    private static bool IsWholeCallOrMember(string e) => !Regex.IsMatch(e, @"[`]");

    private static Kind Worst(Kind a, string wa, Kind b, string wb, out string why)
    {
        if (a == Kind.Problem) { why = wa; return a; }
        if (b == Kind.Problem) { why = wb; return b; }
        why = "";
        return a == Kind.Number ? b : a;
    }

    // Attribute context of a value: the fixed text before it in its template (and, for a nested template, in the
    // templates around it), with every earlier value as "X".
    private static string? AttributeProblem(string text, Interp ip, Kind kind, string expr)
    {
        var before = new StringBuilder();
        for (var cur = ip; cur is not null; cur = cur.Owner.Parent)
            before.Insert(0, Preceding(text, cur));
        var s = before.ToString();
        var lt = s.LastIndexOf('<');
        if (lt < 0 || s.LastIndexOf('>') > lt) return null;   // not inside a tag
        var (name, isQuoted, valueSoFar) = OpenAttribute(s[lt..]);
        if (name is null) return null;
        var lower = name.ToLowerInvariant();
        if (lower.StartsWith("on", StringComparison.Ordinal) || lower == "style") return $"waarde in het attribuut {name}";
        if (!isQuoted && kind is not (Kind.Number or Kind.FixedText)) return $"waarde zonder aanhalingstekens in {name}";
        if (isQuoted && UrlAttributes.Contains(lower))
        {
            var start = valueSoFar;
            if (!FixedUrlStarts.Any(f => start.StartsWith(f, StringComparison.OrdinalIgnoreCase)) && kind != Kind.FixedText
                && !(start.Length == 0 && LocalUrl.IsMatch(expr)))
                return $"adres in {name} zonder vast begin";
        }
        return null;
    }

    // The attribute whose value is open at the end of the text of a tag (from its "<"): name, quoted or not, and the
    // value so far. No open value (between attributes, or in the tag name): name null.
    private static (string? Name, bool Quoted, string Value) OpenAttribute(string tag)
    {
        var i = 1;
        while (i < tag.Length && !char.IsWhiteSpace(tag[i])) i++;   // the tag name
        while (i < tag.Length)
        {
            while (i < tag.Length && (char.IsWhiteSpace(tag[i]) || tag[i] == '/')) i++;
            var nameStart = i;
            while (i < tag.Length && !char.IsWhiteSpace(tag[i]) && tag[i] != '=' && tag[i] != '/') i++;
            var name = tag[nameStart..i];
            while (i < tag.Length && char.IsWhiteSpace(tag[i])) i++;
            if (i >= tag.Length) return (null, false, "");
            if (tag[i] != '=') continue;
            i++;
            while (i < tag.Length && char.IsWhiteSpace(tag[i])) i++;
            if (i >= tag.Length) return (name, false, "");
            if (tag[i] is '"' or '\'')
            {
                var q = tag[i];
                var close = tag.IndexOf(q, i + 1);
                if (close < 0) return (name, true, tag[(i + 1)..]);
                i = close + 1;
                continue;
            }
            var valueStart = i;
            while (i < tag.Length && !char.IsWhiteSpace(tag[i])) i++;
            if (i >= tag.Length) return (name, false, tag[valueStart..]);
        }
        return (null, false, "");
    }

    private static string Preceding(string text, Interp ip)
    {
        var t = ip.Owner;
        var sb = new StringBuilder();
        for (var i = 0; i < ip.Index; i++) sb.Append(text[t.Statics[i].Start..t.Statics[i].End]).Append('X');
        sb.Append(text[t.Statics[ip.Index].Start..t.Statics[ip.Index].End]);
        return sb.ToString();
    }

    // ---- small helpers on expression text (strings, templates and brackets are skipped) ----

    private static int LiteralEnd(string s, int start)
    {
        var quote = s[start];
        var i = start + 1;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '\\') { i += 2; continue; }
            if (c == quote) return i;
            if (quote == '`' && c == '$' && i + 1 < s.Length && s[i + 1] == '{') { var close = Close(s, i + 1); if (close < 0) return -1; i = close + 1; continue; }
            i++;
        }
        return -1;
    }

    // Index of the bracket that closes the one at index open.
    private static int Close(string s, int open)
    {
        var depth = 0;
        for (var i = open; i < s.Length; i++)
        {
            var c = s[i];
            if (c is '"' or '\'' or '`') { var end = LiteralEnd(s, i); if (end < 0) return -1; i = end; continue; }
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') { depth--; if (depth == 0) return i; }
        }
        return -1;
    }

    private static string? ReadArgs(string s, int open)
    {
        var close = Close(s, open);
        return close < 0 ? null : s[(open + 1)..close];
    }

    // Position of op at depth 0 (not inside strings, templates or brackets); "?" skips ?. and ??.
    private static int TopLevel(string s, string op)
    {
        var depth = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c is '"' or '\'' or '`') { var end = LiteralEnd(s, i); if (end < 0) return -1; i = end; continue; }
            if (c is '(' or '[' or '{') { depth++; continue; }
            if (c is ')' or ']' or '}') { depth--; continue; }
            if (depth != 0 || string.CompareOrdinal(s, i, op, 0, op.Length) != 0) continue;
            if (op == "?" && i + 1 < s.Length && (s[i + 1] == '.' || s[i + 1] == '?')) { i++; continue; }
            if (op == "?" && i > 0 && s[i - 1] == '?') continue;
            return i;
        }
        return -1;
    }

    // Split at a binary operator at depth 0; "+" and "-" not when unary, "*" not as part of "**".
    private static List<string> SplitTop(string s, string op)
    {
        var parts = new List<string>();
        var depth = 0;
        var from = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c is '"' or '\'' or '`') { var end = LiteralEnd(s, i); if (end < 0) break; i = end; continue; }
            if (c is '(' or '[' or '{') { depth++; continue; }
            if (c is ')' or ']' or '}') { depth--; continue; }
            if (depth != 0 || string.CompareOrdinal(s, i, op, 0, op.Length) != 0) continue;
            if (op is "+" or "-")
            {
                if (i + 1 < s.Length && (s[i + 1] == op[0] || s[i + 1] == '=')) { i++; continue; }
                var prev = s[from..i].TrimEnd();
                if (prev.Length == 0 || "(,=:?!&|+-*/%<>".Contains(prev[^1])) continue;
            }
            if (op == "&&" || op == "||" || op == "??") { }
            else if (op is "*" or "/" or "%" && (i + 1 < s.Length && (s[i + 1] == '*' || s[i + 1] == '='))) continue;
            if (op == "&&" && i + 2 < s.Length && s[i + 2] == '=') continue;
            parts.Add(s[from..i]);
            from = i + op.Length;
            i += op.Length - 1;
        }
        parts.Add(s[from..]);
        return parts;
    }

    // ---- the lexer: template literals with their fixed parts and values, nested in each other ----

    private sealed class Lexer(string s)
    {
        private readonly List<Template> _templates = new();
        private readonly char[] _mask = s.ToCharArray();
        private readonly char[] _clean = s.ToCharArray();

        /// <summary>The script with every line comment (//) blanked out; everything else as written.</summary>
        public string Clean => new(_clean);

        /// <summary>The script with strings, the fixed parts of templates, comments and regex literals blanked out.</summary>
        public string Mask => new(_mask);

        // A line break stays, except in the fixed text of a template (there it does not end a statement).
        private void Blank(int from, int to, bool all = false)
        {
            for (var k = Math.Max(0, from); k < Math.Min(to, _mask.Length); k++) if (all || _mask[k] != '\n') _mask[k] = ' ';
        }
        private Interp? _current;

        public List<Template> Run()
        {
            Code(0, false);
            return _templates;
        }

        // Code up to the closing brace of an interpolation (or the end of the file). Returns the index of that brace.
        private int Code(int i, bool untilBrace)
        {
            var depth = 0;
            var prev = ';';   // last significant character, to tell a regex literal from a division
            var word = "";
            while (i < s.Length)
            {
                var c = s[i];
                if (c is '"' or '\'') { var e0 = SkipString(i); Blank(i, e0); i = e0; prev = 'a'; word = ""; continue; }
                if (c == '`') { i = TemplateAt(i); prev = 'a'; word = ""; continue; }
                if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { var nl = s.IndexOf('\n', i); var e1 = nl < 0 ? s.Length : nl; Blank(i, e1); for (var k = i; k < e1; k++) _clean[k] = ' '; i = e1; continue; }
                if (c == '/' && i + 1 < s.Length && s[i + 1] == '*') { var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal); var e2 = end < 0 ? s.Length : end + 2; Blank(i, e2); i = e2; continue; }
                if (c == '/' && ("(,=:[!&|?{};+-*%<>~^".Contains(prev) || word is "return" or "typeof" or "case" or "of" or "in"))
                {
                    var e3 = SkipRegex(i); Blank(i, e3); i = e3; prev = 'a'; word = ""; continue;
                }
                if (c is '(' or '[' or '{') depth++;
                else if (c is ')' or ']' or '}')
                {
                    if (depth == 0 && untilBrace && c == '}') return i;
                    depth--;
                }
                if (char.IsLetterOrDigit(c) || c is '_' or '$') { word = (prev == 'a' ? word : "") + c; prev = 'a'; }
                else if (!char.IsWhiteSpace(c)) { prev = c; word = ""; }
                i++;
            }
            return i;
        }

        private int TemplateAt(int start)
        {
            var t = new Template { Start = start, Parent = _current };
            _templates.Add(t);
            var i = start + 1;
            var staticStart = i;
            while (i < s.Length)
            {
                var c = s[i];
                if (c == '\\') { i += 2; continue; }
                if (c == '`') { t.Statics.Add((staticStart, i)); Blank(staticStart - (t.Statics.Count == 1 ? 1 : 0), i + 1, true); t.End = i + 1; return i + 1; }
                if (c == '$' && i + 1 < s.Length && s[i + 1] == '{')
                {
                    t.Statics.Add((staticStart, i));
                    Blank(staticStart - (t.Statics.Count == 1 ? 1 : 0), i + 2, true);
                    var ip = new Interp { Start = i, Owner = t, Index = t.Interps.Count };
                    t.Interps.Add(ip);
                    var outer = _current;
                    _current = ip;
                    var end = Code(i + 2, true);
                    _current = outer;
                    ip.End = end;
                    Blank(end, end + 1);   // the closing brace of ${...}; the code inside stays
                    ip.Text = new string(_clean, i + 2, Math.Min(end, s.Length) - (i + 2));
                    i = end + 1;
                    staticStart = i;
                    continue;
                }
                i++;
            }
            t.Statics.Add((staticStart, s.Length));
            t.End = s.Length;
            return s.Length;
        }

        private int SkipString(int i)
        {
            var q = s[i++];
            while (i < s.Length && s[i] != q && s[i] != '\n') i += s[i] == '\\' ? 2 : 1;
            return i + 1;
        }

        private int SkipRegex(int i)
        {
            i++;
            var cls = false;
            while (i < s.Length && s[i] != '\n')
            {
                var c = s[i];
                if (c == '\\') { i += 2; continue; }
                if (c == '[') cls = true;
                else if (c == ']') cls = false;
                else if (c == '/' && !cls) return i + 1;
                i++;
            }
            return i;
        }
    }
}
