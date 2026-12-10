using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Pdf.IO;

namespace DeskSlot.Tests;

/// <summary>
/// Reads the text of a PDF for the tests: per page, decoded with the ToUnicode table of each font (the embedded font
/// writes glyph numbers, not letters). Only for checking content; the app never reads PDFs.
/// </summary>
internal static class PdfText
{
    public static PdfDocument Open(byte[] pdf) => PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);

    /// <summary>The text of every page; pieces joined with a space.</summary>
    public static List<string> Pages(byte[] pdf)
    {
        var doc = Open(pdf);
        var pages = new List<string>();
        foreach (var page in doc.Pages)
        {
            var maps = new Dictionary<string, Dictionary<int, string>>();
            var fonts = page.Resources.Elements.GetDictionary("/Font");
            if (fonts != null)
                foreach (var key in fonts.Elements.Keys)
                {
                    var font = fonts.Elements.GetDictionary(key);
                    var cmap = font?.Elements.GetDictionary("/ToUnicode");
                    if (cmap?.Stream != null) maps[key] = ParseCmap(Encoding.ASCII.GetString(cmap.Stream.UnfilteredValue));
                }
            var text = new StringBuilder();
            var current = "";
            void Add(CString s)
            {
                // Without a ToUnicode table the font uses WinAnsiEncoding (one byte per letter); 0x80-0x9F differ from Latin-1.
                if (!maps.TryGetValue(current, out var map)) { text.Append(string.Concat(s.Value.Select(WinAnsi))).Append(' '); return; }
                var v = s.Value;
                for (var i = 0; i + 1 < v.Length; i += 2)
                    text.Append(map.TryGetValue((v[i] << 8) | v[i + 1], out var u) ? u : "?");
                text.Append(' ');
            }
            void Walk(CObject o)
            {
                if (o is CSequence seq) { foreach (var x in seq) Walk(x); return; }
                if (o is not COperator op) return;
                switch (op.OpCode.Name)
                {
                    case "Tf": current = ((CName)op.Operands[0]).Name; break;
                    case "Tj": case "'": if (op.Operands[^1] is CString s) Add(s); break;
                    case "TJ":
                        foreach (var e in (CArray)op.Operands[0]) if (e is CString t) Add(t);
                        break;
                }
            }
            Walk(ContentReader.ReadContent(page));
            pages.Add(Regex.Replace(text.ToString(), @"\s+", " "));
        }
        return pages;
    }

    /// <summary>A piece of text with where it starts on the page (points from the lower left) and its font size.</summary>
    public sealed record Word(double X, double Y, double Size, string Text);

    /// <summary>
    /// The pieces of text of the first page with their start position: BT starts at the origin, Td moves relative to the
    /// start of the line, Tm sets the position (PDFsharp writes one Tj per word). For checks on the layout.
    /// </summary>
    public static List<Word> Words(byte[] pdf) => Words(pdf, 0);

    /// <summary>The pieces of text of one page (0 = the first) with their start position.</summary>
    public static List<Word> Words(byte[] pdf, int pageIndex)
    {
        var page = Open(pdf).Pages[pageIndex];
        var maps = new Dictionary<string, Dictionary<int, string>>();
        var fonts = page.Resources.Elements.GetDictionary("/Font");
        if (fonts != null)
            foreach (var key in fonts.Elements.Keys)
            {
                var cmap = fonts.Elements.GetDictionary(key)?.Elements.GetDictionary("/ToUnicode");
                if (cmap?.Stream != null) maps[key] = ParseCmap(Encoding.ASCII.GetString(cmap.Stream.UnfilteredValue));
            }
        var words = new List<Word>();
        string font = "";
        double size = 0, x = 0, y = 0;
        static double N(CObject o) => o switch { CInteger i => i.Value, CReal r => r.Value, _ => 0 };
        void Walk(CObject o)
        {
            if (o is CSequence seq) { foreach (var s in seq) Walk(s); return; }
            if (o is not COperator op) return;
            switch (op.OpCode.Name)
            {
                case "BT": x = y = 0; break;
                case "Tf": font = ((CName)op.Operands[0]).Name; size = N(op.Operands[1]); break;
                case "Td": case "TD": x += N(op.Operands[0]); y += N(op.Operands[1]); break;
                case "Tm": x = N(op.Operands[4]); y = N(op.Operands[5]); break;
                case "Tj":
                    if (op.Operands[^1] is CString s)
                    {
                        var v = s.Value;
                        var text = maps.TryGetValue(font, out var map)
                            ? string.Concat(Enumerable.Range(0, v.Length / 2).Select(i => map.TryGetValue((v[2 * i] << 8) | v[2 * i + 1], out var u) ? u : "?"))
                            : string.Concat(v.Select(WinAnsi));
                        words.Add(new Word(x, y, size, text));
                    }
                    break;
            }
        }
        Walk(ContentReader.ReadContent(page));
        return words;
    }

    public static int PageCount(byte[] pdf) => Open(pdf).PageCount;

    /// <summary>All text, without any spaces: a name split over two pieces of text is still found.</summary>
    public static string Compact(byte[] pdf) => Squeeze(string.Join(" ", Pages(pdf)));

    public static string Squeeze(string s) => Regex.Replace(s, @"\s+", "");

    private static char WinAnsi(char c) => c switch
    {
        '\u0085' => '…', '\u0091' => '‘', '\u0092' => '’', '\u0093' => '“', '\u0094' => '”', '\u0096' => '–', '\u0097' => '—', '\u0080' => '€',
        _ => c
    };

    private static Dictionary<int, string> ParseCmap(string cmap)
    {
        var map = new Dictionary<int, string>();
        static int Hex(string h) => int.Parse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        static string Unicode(string h) => string.Concat(Enumerable.Range(0, h.Length / 4).Select(i => (char)Hex(h.Substring(i * 4, 4))));
        foreach (Match block in Regex.Matches(cmap, @"beginbfchar(?<b>.*?)endbfchar", RegexOptions.Singleline))
            foreach (Match m in Regex.Matches(block.Groups["b"].Value, @"<(?<g>[0-9A-Fa-f]+)>\s*<(?<u>[0-9A-Fa-f]+)>"))
                map[Hex(m.Groups["g"].Value)] = Unicode(m.Groups["u"].Value);
        foreach (Match block in Regex.Matches(cmap, @"beginbfrange(?<b>.*?)endbfrange", RegexOptions.Singleline))
            foreach (Match m in Regex.Matches(block.Groups["b"].Value, @"<(?<a>[0-9A-Fa-f]+)>\s*<(?<z>[0-9A-Fa-f]+)>\s*<(?<u>[0-9A-Fa-f]+)>"))
            {
                var (a, z, u) = (Hex(m.Groups["a"].Value), Hex(m.Groups["z"].Value), Hex(m.Groups["u"].Value));
                for (var g = a; g <= z; g++) map[g] = ((char)(u + g - a)).ToString();
            }
        return map;
    }
}
