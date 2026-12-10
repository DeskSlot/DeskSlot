using System.Globalization;
using System.Text;
using System.Xml;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DeskSlot.Core;

namespace DeskSlot.Data.Reports;

/// <summary>
/// Writes a neutral table (column names, the kind per column, rows as text) as an Excel workbook (.xlsx),
/// the second writer next to CsvWriter, with the Open XML SDK of Microsoft (DocumentFormat.OpenXml, MIT, offline). One
/// sheet, the header in bold with an auto filter and frozen. Per kind: Date ("yyyy-MM-dd") as a real date shown as
/// yyyy-mm-dd, Time ("HH:mm") as a real time shown as hh:mm, Number as a whole number, the rest as text; a value that
/// does not fit its kind is written as text, so nothing is ever lost. Text is never a formula in a workbook (a formula
/// is a separate element); on top of that a value that CsvWriter.Neutralize would change (starting with =, +, - or @,
/// or a tab or line ending) gets the cell style "quote prefix" of Excel, so editing the cell keeps it text. Made in
/// memory and sent as the answer, never kept on the server.
/// </summary>
public static class XlsxWriter
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    /// <summary>The longest text in one Excel cell.</summary>
    public const int MaxCellText = 32_767;

    // Indexes of the cell formats in Styles(), in that order.
    public const uint StylePlain = 0, StyleDate = 1, StyleTime = 2, StyleQuoted = 3, StyleHeader = 4;
    public const uint DateFormatId = 164, TimeFormatId = 165;

    public static byte[] Write(IReadOnlyList<string> columns, IReadOnlyList<CellKind> kinds, IEnumerable<IReadOnlyList<string>> rows, string sheetName)
    {
        if (kinds.Count != columns.Count) throw new ArgumentException("One kind per column.", nameof(kinds));
        // The widths come before the rows in the file, so the rows are read first; the workbook is
        // made in memory anyway (at most 50,000 rows).
        var all = rows as IReadOnlyList<IReadOnlyList<string>> ?? rows.ToList();
        var widths = Widths(columns, all);
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var book = doc.AddWorkbookPart();
            book.Workbook = new Workbook();
            var styles = book.AddNewPart<WorkbookStylesPart>();
            styles.Stylesheet = Styles();
            var sheet = book.AddNewPart<WorksheetPart>();
            var last = 1;
            using (var w = OpenXmlWriter.Create(sheet))
            {
                w.WriteStartElement(new Worksheet());
                w.WriteElement(new SheetViews(new SheetView(new Pane
                {
                    VerticalSplit = 1, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen
                }) { WorkbookViewId = 0 }));
                w.WriteStartElement(new Columns());
                for (var i = 0; i < columns.Count; i++)
                    w.WriteElement(new Column { Min = (uint)i + 1, Max = (uint)i + 1, Width = widths[i], CustomWidth = true });
                w.WriteEndElement();

                w.WriteStartElement(new SheetData());
                w.WriteStartElement(new Row { RowIndex = 1 });
                for (var i = 0; i < columns.Count; i++) w.WriteElement(TextCell(Ref(i, 1), columns[i], StyleHeader));
                w.WriteEndElement();
                foreach (var row in all)
                {
                    last++;
                    w.WriteStartElement(new Row { RowIndex = (uint)last });
                    for (var i = 0; i < columns.Count; i++) w.WriteElement(Cell(Ref(i, last), i < row.Count ? row[i] ?? "" : "", kinds[i]));
                    w.WriteEndElement();
                }
                w.WriteEndElement();   // SheetData
                w.WriteElement(new AutoFilter { Reference = $"A1:{Column(columns.Count - 1)}{last}" });
                w.WriteEndElement();   // Worksheet
            }
            book.Workbook.AppendChild(new Sheets(new Sheet { Id = book.GetIdOfPart(sheet), SheetId = 1, Name = sheetName }));
            // Excel keeps the range of an auto filter in this hidden name; without it some versions repair the file.
            book.Workbook.AppendChild(new DefinedNames(new DefinedName($"'{sheetName}'!$A$1:${Column(columns.Count - 1)}${last}")
            {
                Name = "_xlnm._FilterDatabase", LocalSheetId = 0, Hidden = true
            }));
            book.Workbook.Save();
        }
        return ms.ToArray();
    }

    /// <summary>One cell of a row by its kind; anything that does not parse is text.</summary>
    public static Cell Cell(string reference, string value, CellKind kind)
    {
        switch (kind)
        {
            case CellKind.Date when DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d):
                return NumberCell(reference, d.ToDateTime(TimeOnly.MinValue).ToOADate(), StyleDate);
            case CellKind.Time when TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t):
                return NumberCell(reference, t.ToTimeSpan().TotalDays, StyleTime);
            case CellKind.Number when long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n):
                return NumberCell(reference, n, StylePlain);
            default:
                // The same rule as the apostrophe of the CSV (CsvWriter.Neutralize): such a value gets the quote prefix.
                return TextCell(reference, value, CsvWriter.Neutralize(value) != value ? StyleQuoted : StylePlain);
        }
    }

    private static Cell NumberCell(string reference, double value, uint style) =>
        new() { CellReference = reference, StyleIndex = style, CellValue = new CellValue(value.ToString("R", CultureInfo.InvariantCulture)) };

    private static Cell TextCell(string reference, string value, uint style) =>
        new(new InlineString(new Text(XmlSafe(value)) { Space = SpaceProcessingModeValues.Preserve }))
        {
            CellReference = reference, DataType = CellValues.InlineString, StyleIndex = style
        };

    /// <summary>Characters that XML does not allow (control characters from a claim, a lone surrogate) are left out; at most one cell long.</summary>
    public static string XmlSafe(string value)
    {
        var s = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1])) { s.Append(c).Append(value[++i]); continue; }
            if (XmlConvert.IsXmlChar(c)) s.Append(c);
        }
        return s.Length > MaxCellText ? s.ToString(0, MaxCellText) : s.ToString();
    }

    /// <summary>A1-style reference; column 0 = A.</summary>
    public static string Ref(int column, int row) => Column(column) + row.ToString(CultureInfo.InvariantCulture);

    public static string Column(int index)
    {
        var name = "";
        for (var n = index + 1; n > 0; n = (n - 1) / 26) name = (char)('A' + (n - 1) % 26) + name;
        return name;
    }

    /// <summary>Narrowest and widest column, in characters.</summary>
    public const int MinWidth = 8, MaxWidth = 60;

    /// <summary>
    /// The width of each column on its content: the longest value plus 2, or the header plus 4 (bold,
    /// and the button of the filter), between <see cref="MinWidth"/> and <see cref="MaxWidth"/> characters. A date is
    /// shown as yyyy-mm-dd and a time as hh:mm, so their text length is also their width.
    /// </summary>
    public static double[] Widths(IReadOnlyList<string> columns, IEnumerable<IReadOnlyList<string>> rows)
    {
        var longest = columns.Select(c => c.Length + 4).ToArray();
        foreach (var row in rows)
            for (var i = 0; i < columns.Count && i < row.Count; i++)
                longest[i] = Math.Max(longest[i], (row[i] ?? "").Length + 2);
        return longest.Select(w => (double)Math.Clamp(w, MinWidth, MaxWidth)).ToArray();
    }

    private static Stylesheet Styles()
    {
        Font NewFont(bool bold) => bold
            ? new Font(new Bold(), new FontSize { Val = 11 }, new FontName { Val = "Calibri" })
            : new Font(new FontSize { Val = 11 }, new FontName { Val = "Calibri" });
        return new Stylesheet(
            new NumberingFormats(
                new NumberingFormat { NumberFormatId = DateFormatId, FormatCode = "yyyy-mm-dd" },
                new NumberingFormat { NumberFormatId = TimeFormatId, FormatCode = "hh:mm" }) { Count = 2 },
            new Fonts(NewFont(false), NewFont(true)) { Count = 2 },
            new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 })) { Count = 2 },
            new Borders(new Border(new LeftBorder(), new RightBorder(), new TopBorder(), new BottomBorder(), new DiagonalBorder())) { Count = 1 },
            new CellStyleFormats(new CellFormat { NumberFormatId = 0, FontId = 0, FillId = 0, BorderId = 0 }) { Count = 1 },
            new CellFormats(
                new CellFormat { NumberFormatId = 0, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0 },
                new CellFormat { NumberFormatId = DateFormatId, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0, ApplyNumberFormat = true },
                new CellFormat { NumberFormatId = TimeFormatId, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0, ApplyNumberFormat = true },
                new CellFormat { NumberFormatId = 0, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0, QuotePrefix = true },
                new CellFormat { NumberFormatId = 0, FontId = 1, FillId = 0, BorderId = 0, FormatId = 0, ApplyFont = true }) { Count = 5 },
            new CellStyles(new CellStyle { Name = "Normal", FormatId = 0, BuiltinId = 0 }) { Count = 1 });
    }
}
