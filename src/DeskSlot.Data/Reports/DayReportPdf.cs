using System.Globalization;
using System.Reflection;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using DeskSlot.Core;

namespace DeskSlot.Data.Reports;

/// <summary>
/// Colours of the report, read from tokens.css by the web project (rule 6); null = black text, no shading. Tint is the
/// light background of a continuing appointment in the day grid.
/// </summary>
public sealed record ReportColors(string? Accent = null, string? Border = null, string? Shade = null, string? Muted = null, string? Tint = null);

/// <summary>
/// The PDF "Afspraken per dag" (FO 8.2): landscape A4, a header with the date written out and the
/// moment of printing on every page, the page number below; part 1 per service with an empty box for attendance,
/// part 2 the day grid (times as rows, services as columns, breaks and closed parts shaded, totals; header row and
/// time column repeated on every page). Made in memory only: nothing is written to disk, nothing is kept.
/// </summary>
public static class DayReportPdf
{
    /// <summary>Services per page in the grid; more go to a next page with the time column again.</summary>
    public const int GridColumnsPerPage = 6;
    private const double UsableWidthCm = ReportPdfLayout.UsableWidthCm;

    public static byte[] Render(DayOverview o, DateTime printedLocal, ReportColors colors, ReportLogo? logo = null)
    {
        var title = string.Format(ReportTexts.Culture, ReportTexts.Title, ReportTexts.LongDate(o.Date));
        var (doc, section) = ReportPdfLayout.NewDocument(title);
        ReportPdfLayout.Header(section, title, !o.Filtered ? ReportTexts.AllServices
            : string.Format(ReportTexts.Culture, ReportTexts.Filter, string.Join(", ", o.Shown.Select(s => s.Label))), printedLocal, colors, logo);
        ReportPdfLayout.Footer(section, colors);
        PartServices(section, o, printedLocal, colors);
        PartGrid(section, o, colors);
        return ReportPdfLayout.Save(doc);
    }

    private static void PartServices(Section section, DayOverview o, DateTime printedLocal, ReportColors colors)
    {
        ReportPdfLayout.Heading(section, ReportTexts.PartServices, colors, pageBreak: false);
        // A closed day says so (also with appointments made before it closed); a day without appointments says that.
        // Older than a year (or nearly): the fixed note; a day outside the year never says "no appointments".
        if (DayReportRules.ShowRetentionNote(o.Date, DateOnly.FromDateTime(printedLocal))) ReportPdfLayout.Message(section, ReportTexts.RetentionNote);
        if (!o.OutsideRetention)
        {
            if (o.Closed) ReportPdfLayout.Message(section, ReportTexts.ClosedText(o.ClosedReason));
            else if (o.Empty) ReportPdfLayout.Message(section, ReportTexts.Empty);
        }
        if (o.Empty) return;
        foreach (var block in o.Blocks)
        {
            var h = section.AddParagraph(string.Format(ReportTexts.Culture,
                Plural.Pick(block.Lines.Count, ReportTexts.ServiceHeadingOne, ReportTexts.ServiceHeading), block.Service.Label, block.Lines.Count));
            h.Format.Font.Bold = true;
            h.Format.Font.Size = 10.5;
            h.Format.SpaceBefore = Unit.FromPoint(10);
            h.Format.SpaceAfter = Unit.FromPoint(3);
            h.Format.KeepWithNext = true;
            if (block.Lines.Count == 0) { section.AddParagraph(ReportTexts.NoAppointmentsService); continue; }

            // A column Middelen only when an appointment of the day has assets (without TOPdesk nothing changes).
            // The widths add up to 26.7 cm, the usable width of A4 landscape.
            var withAssets = o.Lines.Any(l => l.Entry.Assets.Length > 0);
            double name = withAssets ? 6.0 : 7.5, organization = withAssets ? 4.5 : 6.0, assets = 5.0, status = withAssets ? 5.0 : 7.0;
            var table = withAssets
                ? ReportPdfLayout.NewTable(section, colors, 3.2, name, organization, assets, status, 3.0)
                : ReportPdfLayout.NewTable(section, colors, 3.2, name, organization, status, 3.0);
            if (withAssets)
                ReportPdfLayout.HeaderRow(table, colors, ReportTexts.ColTime, ReportTexts.ColName, ReportTexts.ColOrganization, ReportTexts.ColAssets, ReportTexts.ColStatus, ReportTexts.ColPresent);
            else
                ReportPdfLayout.HeaderRow(table, colors, ReportTexts.ColTime, ReportTexts.ColName, ReportTexts.ColOrganization, ReportTexts.ColStatus, ReportTexts.ColPresent);
            foreach (var l in block.Lines)
            {
                var row = table.AddRow();
                row.Cells[0].AddParagraph(l.Time);
                ReportPdfLayout.AddFitted(row.Cells[1].AddParagraph(), l.Entry.Name, name);
                ReportPdfLayout.AddFitted(row.Cells[2].AddParagraph(), l.Entry.Organization, organization);
                var next = 3;
                if (withAssets) ReportPdfLayout.AddFitted(row.Cells[next++].AddParagraph(), l.Entry.Assets, assets);
                row.Cells[next].AddParagraph(ReportTexts.StatusText(l.Entry.Status, l.Entry.Mark));
                // The last column (Aanwezig) stays empty: the box to tick by hand (FO 8.2); the result is in Status.
            }
        }
    }

    private static void PartGrid(Section section, DayOverview o, ReportColors colors)
    {
        if (o.Grid.Rows.Count == 0 || o.Shown.Count == 0) return;
        var chunks = o.Shown.Select((s, i) => (s, i)).GroupBy(x => x.i / GridColumnsPerPage).Select(g => g.Select(x => x.i).ToList()).ToList();
        for (var c = 0; c < chunks.Count; c++)
        {
            ReportPdfLayout.Heading(section, chunks.Count == 1 ? ReportTexts.PartGrid : string.Format(ReportTexts.Culture, ReportTexts.PartGridMore, c + 1, chunks.Count), colors, pageBreak: true);
            var cols = chunks[c];
            var table = ReportPdfLayout.NewTable(section, colors);
            const double time = 2.4, occupied = 2.3;
            table.AddColumn(Unit.FromCentimeter(time));
            var width = (UsableWidthCm - time - occupied) / cols.Count;
            foreach (var _ in cols) table.AddColumn(Unit.FromCentimeter(width));
            table.AddColumn(Unit.FromCentimeter(occupied));
            ReportPdfLayout.HeaderRow(table, colors, new[] { ReportTexts.ColTime }.Concat(cols.Select(i => o.Shown[i].Label)).Append(ReportTexts.ColOccupied).ToArray());

            foreach (var r in o.Grid.Rows)
            {
                var row = table.AddRow();
                row.Cells[0].AddParagraph(r.Time);
                if (r.Kind is GridRowKind.Pause or GridRowKind.Closed)
                {
                    row.Shading.Color = ReportPdfLayout.Pick(colors.Shade, Colors.White);
                    var cell = row.Cells[1];
                    cell.MergeRight = cols.Count - 1;
                    var p = cell.AddParagraph(r.Kind == GridRowKind.Pause ? ReportTexts.Pause : ReportTexts.Closed);
                    p.Format.Font.Italic = true;
                }
                else
                {
                    for (var k = 0; k < cols.Count; k++)
                    {
                        // First the appointments that continue from the row above (so the block reads on without a
                        // gap), then the ones that start now. A continuing one: the arrow, italic, muted, on the light tint,
                        // on one line (shortened with "…"; the whole name stands, broken within the cell, where it starts).
                        foreach (var name in r.Continued[cols[k]])
                        {
                            var p = row.Cells[k + 1].AddParagraph();
                            p.Format.Shading.Color = ReportPdfLayout.Pick(colors.Tint, Colors.White);
                            p.Format.Font.Color = ReportPdfLayout.Pick(colors.Muted, Colors.Black);
                            ReportPdfLayout.AddShortened(p, string.Format(ReportTexts.Culture, ReportTexts.Continued, name), width, italic: true);
                        }
                        foreach (var name in r.Cells[cols[k]]) ReportPdfLayout.AddFitted(row.Cells[k + 1].AddParagraph(), name, width);
                    }
                }
                if (r.Kind != GridRowKind.Pause)
                    row.Cells[cols.Count + 1].AddParagraph(string.Format(ReportTexts.Culture, ReportTexts.Occupied, r.Occupied, r.Places));
            }
            var total = table.AddRow();
            total.Format.Font.Bold = true;
            total.TopPadding = Unit.FromPoint(3);
            total.Cells[0].AddParagraph(ReportTexts.Total);
            for (var k = 0; k < cols.Count; k++) total.Cells[k + 1].AddParagraph(o.Grid.Totals[cols[k]].ToString(ReportTexts.Culture));
        }
    }
}

/// <summary>
/// Liberation Sans (SIL OFL 1.1), embedded in this assembly: the PDF looks the same on Windows Server, in Development
/// and in the tests, and nothing is installed or read from the system fonts. Every family maps to it.
/// </summary>
internal sealed class ReportFontResolver : IFontResolver
{
    public const string Family = "Liberation Sans";
    private const string Regular = "LiberationSans-Regular";
    private const string Bold = "LiberationSans-Bold";

    public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic) =>
        new(isBold ? Bold : Regular, false, isItalic);

    public byte[]? GetFont(string faceName)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream($"DeskSlot.Data.Reports.Fonts.{faceName}.ttf")
            ?? throw new InvalidOperationException($"Lettertype {faceName} ontbreekt in de app.");
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }
}
