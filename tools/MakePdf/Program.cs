using Markdig;
using Microsoft.Playwright;

// Makes PDF versions of Markdown documents: Markdown -> HTML (Markdig) -> print with Microsoft Edge (Playwright),
// A4, with the file name and "Pagina X van Y" in the footer. Pictures with a relative path (docs/images) go into the
// PDF; a missing picture stops the run. Development only; see docs/TECHNISCHE-NASLAG.md (9.7).
//
// Usage, from the repository root:
//   dotnet run --project tools/MakePdf                      all documents in docs/ that already have a PDF
//   dotnet run --project tools/MakePdf -- docs/X.md ...     only these documents (the PDF goes next to them)
//   --preview <folder>                                      also save an image of the first page (for checking)
//
// First it writes docs/GEGEVENSOVERZICHT.md from the data inventory in DeskSlot.Core (DataInventory.Markdown),
// so the document and the admin page come from one source; the test DataInventoryTests checks that the
// file in Git is current.
//
// Nothing is loaded from the internet: colours come from src/DeskSlot.Web/wwwroot/css/tokens.css, the font
// is a system font, and Edge is the browser already installed on Windows.

var root = FindRoot();
var inventory = Path.Combine(root, "docs", "GEGEVENSOVERZICHT.md");
File.WriteAllText(inventory, DeskSlot.Core.DataInventory.Markdown(), new System.Text.UTF8Encoding(false));
Console.WriteLine($"Gemaakt: {Path.GetRelativePath(root, inventory)}");
var args2 = args.ToList();
string? previewDir = null;
var p = args2.IndexOf("--preview");
if (p >= 0)
{
    if (p + 1 >= args2.Count) { Console.WriteLine("Gebruik: --preview <map>"); return 1; }
    previewDir = Path.GetFullPath(args2[p + 1]);
    args2.RemoveRange(p, 2);
}

var inputs = args2.Count > 0
    ? args2.Select(Path.GetFullPath).ToList()
    : Directory.GetFiles(Path.Combine(root, "docs"), "*.pdf")
        .Select(pdf => Path.ChangeExtension(pdf, ".md"))
        .Where(File.Exists)
        .OrderBy(f => f)
        .ToList();
if (inputs.Count == 0) { Console.WriteLine("Geen documenten gevonden."); return 1; }

var tokens = File.ReadAllText(Path.Combine(root, "src", "DeskSlot.Web", "wwwroot", "css", "tokens.css"));
// Without GenericAttributes: that extension reads "{word}" outside code as an attribute block and drops it from the
// HTML, so the placeholders of the e-mail texts ({aanhef}, {dienst}, ...) disappeared from the PDFs. No document uses
// the attribute syntax ({#id} or {.class}).
var builder = new MarkdownPipelineBuilder().UseAdvancedExtensions();
builder.Extensions.TryRemove<Markdig.Extensions.GenericAttributes.GenericAttributesExtension>();
var pipeline = builder.Build();

using var pw = await Playwright.CreateAsync();
await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 794, Height = 1123 }, ColorScheme = ColorScheme.Light });

foreach (var md in inputs)
{
    if (!File.Exists(md)) { Console.WriteLine($"Niet gevonden: {md}"); return 1; }
    var title = Path.GetFileNameWithoutExtension(md);
    var pdf = Path.ChangeExtension(md, ".pdf");
    var source = File.ReadAllText(md);
    var body = Markdown.ToHtml(source, pipeline);
    // Every placeholder such as {aanhef} outside code must be in the HTML as often as in the Markdown; otherwise stop.
    var lost = Placeholders(OutsideMarkdownCode(source)).Where(p => p.Value > Placeholders(OutsideHtmlCode(body)).GetValueOrDefault(p.Key))
        .Select(p => p.Key).ToList();
    if (lost.Count > 0)
    {
        Console.WriteLine($"Invulplaats niet in de HTML van {Path.GetFileName(md)}: {string.Join(", ", lost)}");
        return 1;
    }
    // Pictures (the handbooks D and E): the page has no base address, so a relative path is not found. Every local
    // picture goes into the HTML as a data: address; a missing picture stops the run.
    var missing = new List<string>();
    body = System.Text.RegularExpressions.Regex.Replace(body, "<img src=\"([^\"]+)\"", m =>
    {
        var src = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value);
        if (src.Contains(':')) return m.Value;   // http:, data: (not used in the documents)
        var file = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(md)!, src));
        if (!File.Exists(file)) { missing.Add(src); return m.Value; }
        var type = Path.GetExtension(file).ToLowerInvariant() switch { ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", _ => "application/octet-stream" };
        return $"<img src=\"data:{type};base64,{Convert.ToBase64String(File.ReadAllBytes(file))}\"";
    });
    if (missing.Count > 0)
    {
        Console.WriteLine($"Afbeelding niet gevonden in {Path.GetFileName(md)}: {string.Join(", ", missing)}");
        return 1;
    }
    await page.SetContentAsync(Html(title, body, tokens));
    await page.WaitForFunctionAsync("() => [...document.images].every(i => i.complete)");
    await page.PdfAsync(new()
    {
        Path = pdf, Format = "A4", PrintBackground = true, PreferCSSPageSize = true, DisplayHeaderFooter = true,
        HeaderTemplate = "<span></span>",
        FooterTemplate = "<div style=\"font:8pt 'Segoe UI',Arial,sans-serif;width:100%;padding:0 16mm;display:flex;justify-content:space-between\">"
            + $"<span>{System.Net.WebUtility.HtmlEncode(title)}</span><span>Pagina <span class=\"pageNumber\"></span> van <span class=\"totalPages\"></span></span></div>"
    });
    if (previewDir != null)
    {
        Directory.CreateDirectory(previewDir);
        await page.ScreenshotAsync(new() { Path = Path.Combine(previewDir, title + ".png") });
    }
    Console.WriteLine($"Gemaakt: {Path.GetRelativePath(root, pdf)}");
}
return 0;

// Placeholders such as {aanhef} or {voornaam}: a word between braces, counted per name.
static Dictionary<string, int> Placeholders(string text) =>
    System.Text.RegularExpressions.Regex.Matches(text, @"\{[a-z][a-z0-9_-]*\}")
        .GroupBy(m => m.Value).ToDictionary(g => g.Key, g => g.Count());

// The Markdown without fenced code blocks and inline code (a placeholder in code is not checked).
static string OutsideMarkdownCode(string md)
{
    md = System.Text.RegularExpressions.Regex.Replace(md, @"(?ms)^\s*(```|~~~).*?^\s*\1[^\n]*$", "");
    return System.Text.RegularExpressions.Regex.Replace(md, @"(`+)[\s\S]*?\1", "");
}

// The HTML without code and pre elements, and with entities decoded.
static string OutsideHtmlCode(string html) => System.Net.WebUtility.HtmlDecode(
    System.Text.RegularExpressions.Regex.Replace(html, @"(?s)<(pre|code)\b.*?</\1>", ""));

// The repository root is the folder with DeskSlot.slnx, searched upwards from the current folder.
static string FindRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("Start dit vanuit de projectmap (de map met DeskSlot.slnx).");
}

// Styling with the app's colour tokens. The first table column (e.g. table names in the data model) never breaks mid-word;
// code and links in other cells (addresses, file names) only break mid-word when they do not fit at all.
static string Html(string title, string body, string tokens) => $$"""
<!doctype html><html lang="nl"><head><meta charset="utf-8"><title>{{System.Net.WebUtility.HtmlEncode(title)}}</title><style>
{{tokens}}
@page { size: A4; margin: 18mm 16mm 20mm 16mm; }
body { font: 10.5pt/1.45 "Segoe UI", Arial, sans-serif; color: var(--tx); background: var(--card); }
h1 { font-size: 20pt; color: var(--pri); margin: 0 0 8pt; }
h2 { font-size: 14.5pt; color: var(--pri); margin: 18pt 0 6pt; border-bottom: 1px solid var(--bd); padding-bottom: 3pt; page-break-after: avoid; }
h3 { font-size: 12pt; margin: 14pt 0 4pt; page-break-after: avoid; }
h4 { font-size: 11pt; margin: 12pt 0 4pt; page-break-after: avoid; }
table { border-collapse: collapse; width: 100%; margin: 6pt 0 10pt; font-size: 9.5pt; page-break-inside: auto; }
th, td { border: 1px solid var(--bd); padding: 4pt 6pt; text-align: left; vertical-align: top; overflow-wrap: break-word; hyphens: auto; }
th { background: var(--tint); }
td:first-child, th:first-child { hyphens: manual; overflow-wrap: normal; }
td:first-child code { white-space: nowrap; overflow-wrap: normal; }
td code, th code, td a, th a { overflow-wrap: break-word; hyphens: manual; }
tr { page-break-inside: avoid; }
code { font-family: Consolas, "Courier New", monospace; font-size: 9pt; background: var(--bg); padding: 0 2pt; border-radius: 3px; overflow-wrap: anywhere; }
pre { background: var(--bg); border: 1px solid var(--bd); border-radius: 4px; padding: 6pt 8pt; white-space: pre-wrap; overflow-wrap: anywhere; page-break-inside: avoid; }
pre code { background: none; padding: 0; }
blockquote { margin: 8pt 0; padding: 4pt 10pt; border-left: 4px solid var(--pri); background: var(--tint); }
hr { border: 0; border-top: 1px solid var(--bd); margin: 14pt 0; }
a { color: var(--pri); }
img { display: block; max-width: 100%; max-height: 200mm; width: auto; height: auto; margin: 6pt 0 10pt; border: 1px solid var(--bd); break-inside: avoid; page-break-inside: avoid; }
</style></head><body>{{body}}</body></html>
""";
