using System.Globalization;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Shapes;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using DeskSlot.Core;

namespace DeskSlot.Data.Reports;

/// <summary>
/// The logo of the organisation for the PDFs: PNG or JPEG bytes as checked by LogoRules, with the size in
/// pixels, so the PDF can fit it in its fixed space with the same proportions.
/// </summary>
public sealed record ReportLogo(byte[] Data, int Width, int Height);

/// <summary>
/// The layout all PDF reports share: landscape A4, Liberation Sans, colours from the tokens, a header
/// with the title and the moment of printing, "Pagina X van Y" below, tables with a repeated header row, and the logo of
/// the organisation in a fixed space at the top right of every page when there is one. Without a logo
/// the page is exactly as before.
/// </summary>
internal static class ReportPdfLayout
{
    public const double UsableWidthCm = 26.7;   // A4 landscape (29.7 cm) minus 1.5 cm on both sides
    /// <summary>The fixed space of the logo, top right: at most 4 cm wide and 1.1 cm high, proportions kept.</summary>
    public const double LogoWidthCm = 4.0, LogoHeightCm = 1.1;
    private const double LogoGapCm = 0.4;
    /// <summary>
    /// The header is a table without borders: the title wraps in its own column, then at least
    /// TitleGapCm, then the moment of printing in a column of PrintedWidthCm, right-aligned, left of the logo. So a long
    /// title never runs into "Afgedrukt op …" or the logo, with and without a logo.
    /// </summary>
    public const double PrintedWidthCm = 5.8, TitleGapCm = 0.6;
    public const double TitleSizePt = 13;
    /// <summary>The top margin for a title on one line; every further line of the title adds TitleLineCm.</summary>
    public const double TopMarginCm = 2.4, TitleLineCm = 0.55;

    private static readonly object FontLock = new();

    public static (Document Doc, Section Section) NewDocument(string title)
    {
        EnsureFonts();
        var doc = new Document();
        doc.Info.Title = title;
        var normal = doc.Styles[StyleNames.Normal]!;
        normal.Font.Name = ReportFontResolver.Family;
        normal.Font.Size = 9;

        var section = doc.AddSection();
        var page = section.PageSetup;
        page.PageFormat = PageFormat.A4;
        page.Orientation = Orientation.Landscape;
        page.LeftMargin = page.RightMargin = Unit.FromCentimeter(1.5);
        page.TopMargin = Unit.FromCentimeter(TopMarginCm);
        page.BottomMargin = Unit.FromCentimeter(1.8);
        page.HeaderDistance = Unit.FromCentimeter(1.0);
        page.FooterDistance = Unit.FromCentimeter(0.8);
        return (doc, section);
    }

    public static byte[] Save(Document doc)
    {
        var renderer = new PdfDocumentRenderer { Document = doc };
        renderer.RenderDocument();
        using var stream = new MemoryStream();
        renderer.PdfDocument.Save(stream, false);
        return stream.ToArray();
    }

    /// <summary>The width of the title column: what is left of the page (minus the logo) after the gap and the moment of printing.</summary>
    public static double TitleWidthCm(bool withLogo) =>
        (withLogo ? UsableWidthCm - LogoWidthCm - LogoGapCm : UsableWidthCm) - PrintedWidthCm - TitleGapCm;

    /// <summary>
    /// The header of every page: the title in its own column (it wraps there), the moment of printing right-aligned in
    /// a column of its own left of the logo, and a second line with a border. A title over more lines makes the top
    /// margin larger by the same amount, so the header never runs into the content.
    /// </summary>
    public static void Header(Section section, string title, string subline, DateTime printedLocal, ReportColors colors, ReportLogo? logo)
    {
        var header = section.Headers.Primary;
        if (logo is not null) Logo(header, logo);
        var titleWidth = TitleWidthCm(logo is not null);
        var table = header.AddTable();
        table.Borders.Visible = false;
        table.LeftPadding = table.RightPadding = table.TopPadding = table.BottomPadding = Unit.Zero;
        table.AddColumn(Unit.FromCentimeter(titleWidth));
        table.AddColumn(Unit.FromCentimeter(TitleGapCm));
        table.AddColumn(Unit.FromCentimeter(PrintedWidthCm));
        var row = table.AddRow();
        var p = row.Cells[0].AddParagraph();
        var t = p.AddFormattedText(title, TextFormat.Bold);
        t.Size = TitleSizePt;
        t.Color = Pick(colors.Accent, Colors.Black);
        var q = row.Cells[2].AddParagraph();
        q.Format.Alignment = ParagraphAlignment.Right;
        q.Format.SpaceBefore = Unit.FromPoint(4);   // on the line of the first line of the title
        var printed = q.AddFormattedText(string.Format(ReportTexts.Culture, ReportTexts.Printed,
            printedLocal.ToString("d MMMM yyyy", ReportTexts.Culture), ReportTexts.Time(printedLocal)));
        printed.Size = 8;
        printed.Color = Pick(colors.Muted, Colors.Black);
        var lines = TitleLines(title, titleWidth);
        if (lines > 1) section.PageSetup.TopMargin = Unit.FromCentimeter(TopMarginCm + (lines - 1) * TitleLineCm);
        var sub = header.AddParagraph(subline);
        sub.Format.Font.Size = 8;
        sub.Format.Font.Color = Pick(colors.Muted, Colors.Black);
        sub.Format.Borders.Bottom.Width = 0.5;
        sub.Format.Borders.Bottom.Color = Pick(colors.Border, Colors.Black);
    }

    /// <summary>
    /// How many lines the title takes in a column of this width: words placed one after the other as MigraDoc does,
    /// measured with the embedded font. A single word wider than the column counts as one line.
    /// </summary>
    public static int TitleLines(string title, double widthCm)
    {
        EnsureFonts();
        var font = new XFont(ReportFontResolver.Family, TitleSizePt, XFontStyleEx.Bold);
        var gfx = XGraphics.CreateMeasureContext(new XSize(2000, 2000), XGraphicsUnit.Point, XPageDirection.Downwards);
        var max = widthCm / 2.54 * 72;
        var lines = 1;
        var line = "";
        foreach (var word in title.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var next = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && gfx.MeasureString(next, font).Width > max) { lines++; line = word; }
            else line = next;
        }
        return lines;
    }

    /// <summary>The padding left and right in every table cell (NewTable).</summary>
    public const double CellPaddingPt = 3;

    /// <summary>
    /// Adds a text to a paragraph in a table cell so it never runs over the edge. MigraDoc wraps at
    /// spaces but places a single word that is wider than the cell over its edge; such a word is broken here into parts
    /// that fit, measured with the embedded font (never a fixed number of characters), preferably after a hyphen, with a
    /// line break between the parts. Nothing is left out: the whole name stays readable.
    /// </summary>
    public static void AddFitted(Paragraph p, string text, double cellWidthCm, double sizePt = 9, bool bold = false, bool italic = false)
    {
        EnsureFonts();
        var font = new XFont(ReportFontResolver.Family, sizePt, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);
        var gfx = XGraphics.CreateMeasureContext(new XSize(2000, 2000), XGraphicsUnit.Point, XPageDirection.Downwards);
        // The room in the cell, with half a point to spare for rounding; italic is simulated, so its widths are the regular ones.
        var max = cellWidthCm / 2.54 * 72 - 2 * CellPaddingPt - 0.5;
        var words = text.Split(' ');
        for (var w = 0; w < words.Length; w++)
        {
            if (w > 0) Add(p, " ", bold, italic);
            var parts = Split(words[w], max, s => gfx.MeasureString(s, font).Width);
            for (var i = 0; i < parts.Count; i++)
            {
                if (i > 0) p.AddLineBreak();
                Add(p, parts[i], bold, italic);
            }
        }

        static void Add(Paragraph p, string t, bool bold, bool italic)
        {
            if (!bold && !italic) { p.AddText(t); return; }
            var f = p.AddFormattedText(t);
            f.Bold = bold;
            f.Italic = italic;
        }
    }

    /// <summary>
    /// A text on one line of a table cell, shortened with "…" when it does not fit, measured with the
    /// embedded font. For a continuing appointment in the day grid: the whole name stands in the row where it starts.
    /// </summary>
    public static void AddShortened(Paragraph p, string text, double cellWidthCm, double sizePt = 9, bool italic = false)
    {
        EnsureFonts();
        var font = new XFont(ReportFontResolver.Family, sizePt, XFontStyleEx.Regular);
        var gfx = XGraphics.CreateMeasureContext(new XSize(2000, 2000), XGraphicsUnit.Point, XPageDirection.Downwards);
        // A little more room than in AddFitted: the slant of the simulated italic reaches past the last letter.
        var max = cellWidthCm / 2.54 * 72 - 2 * CellPaddingPt - 2;
        var f = p.AddFormattedText(Shorten(text, max, t => gfx.MeasureString(t, font).Width));
        f.Italic = italic;
    }

    public const string Ellipsis = "…";

    /// <summary>The text, or its longest beginning with "…" that fits in the width.</summary>
    public static string Shorten(string text, double max, Func<string, double> measure)
    {
        if (measure(text) <= max) return text;
        var n = text.Length - 1;
        while (n > 0 && measure(text[..n].TrimEnd() + Ellipsis) > max) n--;
        return text[..n].TrimEnd() + Ellipsis;
    }

    /// <summary>A word in parts that each fit in the width (a word that fits is one part); a cut after a hyphen when there is one.</summary>
    public static List<string> Split(string word, double max, Func<string, double> measure)
    {
        var parts = new List<string>();
        var rest = word;
        while (rest.Length > 0 && measure(rest) > max)
        {
            var n = 1;
            while (n < rest.Length && measure(rest[..(n + 1)]) <= max) n++;
            var hyphen = rest.LastIndexOf('-', n - 1);
            var cut = hyphen > 0 ? hyphen + 1 : n;
            parts.Add(rest[..cut]);
            rest = rest[cut..];
        }
        if (rest.Length > 0 || parts.Count == 0) parts.Add(rest);
        return parts;
    }

    /// <summary>The logo in its fixed space, right-aligned at the top of the page above the header line, proportions kept.</summary>
    private static void Logo(HeaderFooter header, ReportLogo logo)
    {
        var (w, h) = LogoRules.Fit(logo.Width, logo.Height, LogoWidthCm, LogoHeightCm);
        var image = header.AddImage("base64:" + Convert.ToBase64String(logo.Data));
        image.LockAspectRatio = true;
        image.Width = Unit.FromCentimeter(w);
        image.Height = Unit.FromCentimeter(h);
        image.RelativeHorizontal = RelativeHorizontal.Margin;
        image.RelativeVertical = RelativeVertical.Page;
        image.Left = ShapePosition.Right;
        image.Top = Unit.FromCentimeter(0.45 + (LogoHeightCm - h) / 2);
        image.WrapFormat.Style = WrapStyle.Through;
    }

    public static void Footer(Section section, ReportColors colors)
    {
        var p = section.Footers.Primary.AddParagraph();
        p.Format.Alignment = ParagraphAlignment.Center;
        p.Format.Font.Size = 8;
        p.Format.Font.Color = Pick(colors.Muted, Colors.Black);
        // A whole sentence with placeholders: the page fields go where {0} and {1} stand.
        var parts = ReportTexts.Page.Split(new[] { "{0}", "{1}" }, StringSplitOptions.None);
        var order = ReportTexts.Page.IndexOf("{0}", StringComparison.Ordinal) < ReportTexts.Page.IndexOf("{1}", StringComparison.Ordinal);
        p.AddText(parts[0]);
        if (order) p.AddPageField(); else p.AddNumPagesField();
        p.AddText(parts[1]);
        if (order) p.AddNumPagesField(); else p.AddPageField();
        if (parts.Length > 2) p.AddText(parts[2]);
    }

    public static void Heading(Section section, string text, ReportColors colors, bool pageBreak)
    {
        var p = section.AddParagraph(text);
        p.Format.Font.Size = 11.5;
        p.Format.Font.Bold = true;
        p.Format.Font.Color = Pick(colors.Accent, Colors.Black);
        p.Format.SpaceAfter = Unit.FromPoint(4);
        p.Format.PageBreakBefore = pageBreak;
        p.Format.KeepWithNext = true;
    }

    /// <summary>A sentence instead of a table (an empty week or period, a closed day): the size and margin of the other text.</summary>
    public static void Message(Section section, string text)
    {
        var p = section.AddParagraph(text);
        p.Format.SpaceAfter = Unit.FromPoint(6);
    }

    public static void Lead(Section section, string text, ReportColors colors)
    {
        var p = section.AddParagraph(text);
        p.Format.Font.Size = 8.5;
        p.Format.Font.Color = Pick(colors.Muted, Colors.Black);
        p.Format.SpaceAfter = Unit.FromPoint(6);
    }

    public static Table NewTable(Section section, ReportColors colors, params double[] widthsCm)
    {
        var table = section.AddTable();
        table.Borders.Width = 0.5;
        table.Borders.Color = Pick(colors.Border, Colors.Black);
        table.LeftPadding = table.RightPadding = Unit.FromPoint(CellPaddingPt);
        table.TopPadding = table.BottomPadding = Unit.FromPoint(2);
        foreach (var w in widthsCm) table.AddColumn(Unit.FromCentimeter(w));
        return table;
    }

    /// <summary>The header row, repeated at the top of every page the table runs over.</summary>
    public static void HeaderRow(Table table, ReportColors colors, params string[] titles)
    {
        var row = table.AddRow();
        row.HeadingFormat = true;
        row.Format.Font.Bold = true;
        row.Shading.Color = Pick(colors.Shade, Colors.White);
        for (var i = 0; i < titles.Length; i++) row.Cells[i].AddParagraph(titles[i]);
    }

    /// <summary>The header row with every title fitted to its cell (AddFitted, bold): no word over the edge of a narrow column.</summary>
    public static void HeaderRow(Table table, ReportColors colors, double[] widthsCm, params string[] titles)
    {
        var row = table.AddRow();
        row.HeadingFormat = true;
        row.Format.Font.Bold = true;
        row.Shading.Color = Pick(colors.Shade, Colors.White);
        for (var i = 0; i < titles.Length; i++) AddFitted(row.Cells[i].AddParagraph(), titles[i], widthsCm[i], bold: true);
    }

    public static Row AddRow(Table table, params string[] cells)
    {
        var row = table.AddRow();
        for (var i = 0; i < cells.Length; i++) row.Cells[i].AddParagraph(cells[i]);
        return row;
    }

    /// <summary>A colour "#rrggbb" from the tokens, or the fallback.</summary>
    public static Color Pick(string? hex, Color fallback)
    {
        if (hex is { Length: 7 } && hex[0] == '#' && int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v))
            return new Color((byte)(v >> 16), (byte)(v >> 8 & 0xFF), (byte)(v & 0xFF));
        return fallback;
    }

    private static void EnsureFonts()
    {
        lock (FontLock)
            if (GlobalFontSettings.FontResolver is not ReportFontResolver) GlobalFontSettings.FontResolver = new ReportFontResolver();
    }
}
