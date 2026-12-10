namespace DeskSlot.Core;

// The export of the audit log. Only the period, the chosen kinds, the format and the number of rows; never
// the search text or the name filtered on, only whether there was one.

public static partial class AuditKeys
{
    public const string AuditLogExported = "auditlog.exported";
}

public static partial class AuditEvents
{
    /// <summary>Null period: all lines; null kinds: all kinds. <paramref name="who"/> and <paramref name="search"/>: only whether there was a filter.</summary>
    public static AuditEvent AuditLogExported(DateOnly? from, DateOnly? to, IReadOnlyList<string>? kinds, bool who, bool search, int rows, string format) =>
        AuditEvent.Of(AuditKeys.AuditLogExported, ("from", from), ("to", to), ("kinds", kinds), ("who", who), ("search", search), ("rows", rows), ("format", format));
}

public static partial class AuditTexts
{
    public const string AuditLogExportedText = "auditlog geëxporteerd";
    public const string AuditLogExportDetails = "periode: {0}; soorten: {1}{2}{3}; {4} regels; {5}";
    public const string AuditLogExportDetailsOne = "periode: {0}; soorten: {1}{2}{3}; 1 regel; {5}";
    public const string AuditLogExportAll = "alle regels";
    public const string AuditLogAllKinds = "alle soorten";
    public const string AuditLogWithWho = "; met filter op wie";

    private static void AreaAuditLog(Dictionary<string, Kind> d)
    {
        d[AuditKeys.AuditLogExported] = K(AuditLogExportedText, p => F(Plural.Pick(p.I("rows"), AuditLogExportDetailsOne, AuditLogExportDetails),
            p.Has("from") ? F(ExportPeriod, p.S("from"), p.S("to")) : AuditLogExportAll,
            p.Has("kinds") ? string.Join(", ", p.List("kinds")) : AuditLogAllKinds,
            p.B("who") ? AuditLogWithWho : "", p.B("search") ? ExportWithSearch : "", p.I("rows"), p.S("format") == "xlsx" ? ExportXlsx : ExportCsv));
    }
}
