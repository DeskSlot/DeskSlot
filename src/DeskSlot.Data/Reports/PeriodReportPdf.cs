using System.Globalization;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using DeskSlot.Core;
using L = DeskSlot.Data.Reports.ReportPdfLayout;
using T = DeskSlot.Core.PeriodReportTexts;

namespace DeskSlot.Data.Reports;

/// <summary>
/// The PDFs of the extra reports (FO 8.3), with the layout of "Afspraken per dag" (ReportPdfLayout).
/// Made in memory only, never kept. A period without appointments says so in a sentence, never an empty page.
/// </summary>
public static class PeriodReportPdf
{
    private static string C(int n) => n.ToString(ReportTexts.Culture);

    // ---------- 1. week overview ----------
    public static byte[] Week(WeekReport r, DateTime printedLocal, ReportColors colors, ReportLogo? logo = null)
    {
        var title = T.WeekTitleOf(r.Monday);
        var (doc, section) = L.NewDocument(title);
        L.Header(section, title, ReportTexts.AllServices, printedLocal, colors, logo);
        L.Footer(section, colors);
        L.Lead(section, T.WeekLead, colors);
        // A week without appointments gives only the sentence, and the table only when a day has
        // something to show (closed, or a deviating number of places); never a table with only zeros.
        if (r.Empty)
        {
            L.Message(section, T.EmptyWeek);
            if (!r.HasDayNotes) return L.Save(doc);
        }

        // Day column, one column per service (at most what fits), total and occupancy.
        const double day = 4.6, total = 2.0, occupancy = 2.4;
        var services = r.Services.Count;
        var width = services == 0 ? 0 : (L.UsableWidthCm - day - total - occupancy) / services;
        var table = L.NewTable(section, colors, new[] { day }.Concat(Enumerable.Repeat(width, services)).Append(total).Append(occupancy).ToArray());
        L.HeaderRow(table, colors, new[] { T.ColDay }.Concat(r.Services.Select(s => s.Label)).Append(ReportTexts.Total).Append(T.ColOccupancy).ToArray());
        foreach (var d in r.Days)
        {
            var row = table.AddRow();
            row.Cells[0].AddParagraph(T.Long(d.Date));
            if (d.Closed)
            {
                row.Shading.Color = L.Pick(colors.Shade, Colors.White);
                var cell = row.Cells[1];
                cell.MergeRight = services + 1;
                var p = cell.AddParagraph(ReportTexts.ClosedText(d.ClosedReason) + (d.Total > 0 ? " " + string.Format(ReportTexts.Culture,
                    Plural.Pick(d.Total, ReportTexts.ServiceHeadingOne, ReportTexts.ServiceHeading), ReportTexts.Total, d.Total) : ""));
                p.Format.Font.Italic = true;
                continue;
            }
            for (var k = 0; k < services; k++) row.Cells[k + 1].AddParagraph(C(d.PerService[k]));
            row.Cells[services + 1].AddParagraph(C(d.Total));
            row.Cells[services + 2].AddParagraph(d.Percent is { } pct ? string.Format(ReportTexts.Culture, T.Percent, pct) : T.NoPlaces);
            if (d.Deviations.Count > 0)
            {
                var note = row.Cells[0].AddParagraph(string.Format(ReportTexts.Culture, T.DeviationsLine, string.Join("; ", d.Deviations)));
                note.Format.Font.Size = 7.5;
                note.Format.Font.Color = L.Pick(colors.Muted, Colors.Black);
            }
        }
        var tot = table.AddRow();
        tot.Format.Font.Bold = true;
        tot.Cells[0].AddParagraph(ReportTexts.Total);
        for (var k = 0; k < services; k++) tot.Cells[k + 1].AddParagraph(C(r.ServiceTotals[k]));
        tot.Cells[services + 1].AddParagraph(C(r.Total));
        return L.Save(doc);
    }

    // ---------- 2. occupancy and progress ----------
    public static byte[] Progress(ProgressReport r, DateTime printedLocal, ReportColors colors, ReportLogo? logo = null)
    {
        var title = string.Format(ReportTexts.Culture, T.ProgressTitle, T.Period(r.From, r.To));
        var (doc, section) = L.NewDocument(title);
        L.Header(section, title, ReportTexts.AllServices, printedLocal, colors, logo);
        L.Footer(section, colors);
        L.Lead(section, T.ProgressLead, colors);
        if (r.Empty) { L.Message(section, T.EmptyPeriod); return L.Save(doc); }
        // Ten columns on A4 landscape (26.7 cm together, as before); every header text fits its cell.
        var widths = new[] { 5.4, 2.3, 2.9, 2.2, 2.2, 2.3, 2.6, 2.6, 1.8, 2.4 };
        var table = L.NewTable(section, colors, widths);
        L.HeaderRow(table, colors, widths, T.ColService, T.ColBooked, T.ColToRegister, T.ColAttended, T.ColNoShow, T.ColUnregistered,
            T.ColCancelledByUser, T.ColCancelledByDesk, T.ColMoved, ReportTexts.Total);
        void Line(ProgressRow x, bool bold)
        {
            var row = L.AddRow(table, x.Label, C(x.Booked), C(x.ToRegister), C(x.Attended), C(x.NoShow), C(x.Unregistered), C(x.CancelledByUser), C(x.CancelledByDesk), C(x.Moved), C(x.Total));
            row.Format.Font.Bold = bold;
        }
        foreach (var x in r.Rows) Line(x, false);
        Line(r.Totals, true);
        return L.Save(doc);
    }

    // ---------- 3. no-shows ----------
    public static byte[] NoShows(NoShowReport r, DateTime printedLocal, ReportColors colors, ReportLogo? logo = null)
    {
        var title = string.Format(ReportTexts.Culture, T.NoShowTitle, T.Period(r.From, r.To));
        var (doc, section) = L.NewDocument(title);
        L.Header(section, title, ReportTexts.AllServices, printedLocal, colors, logo);
        L.Footer(section, colors);
        L.Lead(section, T.NoShowLead, colors);
        if (r.Empty) { L.Message(section, T.EmptyNoShow); return L.Save(doc); }
        var table = L.NewTable(section, colors, 2.4, 1.5, 4.8, 4.6, 4.0, 2.4, 4.0, 3.0);
        L.HeaderRow(table, colors, T.ColDate, ReportTexts.ColTime, T.ColService, ReportTexts.ColName, ReportTexts.ColOrganization, T.ColCount, T.ColInvitation, T.ColNewAppointment);
        foreach (var x in r.Lines)
            L.AddRow(table, x.Date.ToString("d", ReportTexts.Culture), x.Time, x.Service, x.Name, x.Organization,
                x.Count is { } n ? C(n) : "", x.Invitation, x.NewAppointment ? T.Yes : T.No);
        return L.Save(doc);
    }

    // ---------- 4. conflicts ----------
    public static byte[] Conflicts(ConflictReport r, DateTime printedLocal, ReportColors colors, ReportLogo? logo = null)
    {
        var title = string.Format(ReportTexts.Culture, T.ConflictTitle, T.Long(r.From));
        var (doc, section) = L.NewDocument(title);
        L.Header(section, title, ReportTexts.AllServices, printedLocal, colors, logo);
        L.Footer(section, colors);
        L.Lead(section, T.ConflictLead, colors);
        if (r.Empty) { L.Message(section, T.EmptyConflicts); return L.Save(doc); }
        var table = L.NewTable(section, colors, 2.4, 2.8, 5.2, 5.0, 4.3, 7.0);
        L.HeaderRow(table, colors, T.ColDate, ReportTexts.ColTime, T.ColService, ReportTexts.ColName, ReportTexts.ColOrganization, T.ColReason);
        foreach (var x in r.Lines)
            L.AddRow(table, x.Date.ToString("d", ReportTexts.Culture), x.Time, x.Service, x.Name, x.Organization,
                string.Join("; ", x.Kinds.Select(T.Kind)));
        return L.Save(doc);
    }
}
