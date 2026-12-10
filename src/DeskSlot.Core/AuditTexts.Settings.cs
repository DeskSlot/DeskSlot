using System.Text.Json.Nodes;

namespace DeskSlot.Core;

// The audit lines of the tab Instellingen, the IP commands and the tab Regels en capaciteit.

public static partial class AuditKeys
{
    public const string SettingsInitial = "settings.initial";
    public const string SettingsChanged = "settings.changed";
    public const string IpReset = "ip.reset";
    public const string IpSet = "ip.set";
    /// <summary>The web address of the app moved once from the calendar link to the general settings.</summary>
    public const string SettingsAppUrlMoved = "settings.app-url-moved";
    public const string RulesInitial = "rules.initial";
    public const string RulesChanged = "rules.changed";
}

/// <summary>Field codes of the settings and the rules.</summary>
public static class AuditSettingsFields
{
    public const string LocalLogin = "settings.local-login";
    public const string Ranges = "settings.ranges";
    public const string Organization = "settings.organization";
    public const string TimeZone = "settings.time-zone";
    public const string AppUrl = "settings.app-url";
    /// <summary>The new ranges exclude the admin's own address, confirmed (value: the address).</summary>
    public const string ExcludesSelf = "settings.excludes-self";

    public const string Capacity = "rules.capacity";
    public const string Margin = "rules.margin";
    public const string Opening = "rules.opening";
    public const string Closing = "rules.closing";
    public const string MinDays = "rules.min-days";
    public const string LeadTime = "rules.lead-time";
    public const string StartStep = "rules.start-step";
    public const string MaxWeeks = "rules.max-weeks";
    public const string Hold = "rules.hold";
    public const string Breaks = "rules.breaks";
    public const string Closed = "rules.closed";
    public const string Overrides = "rules.overrides";
    /// <summary>The same number of overrides, but they changed (count: the number).</summary>
    public const string OverridesChanged = "rules.overrides-changed";
}

/// <summary>Where the initial values came from.</summary>
public static class AuditSources
{
    public const string Defaults = "defaults";
    public const string AppSettings = "appsettings";
    /// <summary>Taken over from the settings of the calendar link.</summary>
    public const string Calendar = "calendar";
}

public static partial class AuditEvents
{
    public static AuditEvent SettingsInitial(string source, bool localLogin, IReadOnlyList<string> ranges, string organization) =>
        AuditEvent.Of(AuditKeys.SettingsInitial, ("source", source), ("localLogin", localLogin), ("ranges", ranges), ("organization", organization));
    public static AuditEvent SettingsChanged(AuditChanges changes) => AuditEvent.Of(AuditKeys.SettingsChanged, ("changes", changes.Node));
    public static AuditEvent IpReset(AuditChanges changes) => AuditEvent.Of(AuditKeys.IpReset, ("changes", changes.Node));
    public static AuditEvent IpSet(AuditChanges changes) => AuditEvent.Of(AuditKeys.IpSet, ("changes", changes.Node));
    public static AuditEvent SettingsAppUrlMoved(string source, string appUrl) => AuditEvent.Of(AuditKeys.SettingsAppUrlMoved, ("source", source), ("appUrl", appUrl));
    public static AuditEvent RulesInitial(string source, string timeZone, int capacity) =>
        AuditEvent.Of(AuditKeys.RulesInitial, ("source", source), ("timeZone", timeZone), ("capacity", capacity));
    public static AuditEvent RulesChanged(AuditChanges changes) => AuditEvent.Of(AuditKeys.RulesChanged, ("changes", changes.Node));
}

public static partial class AuditTexts
{
    public const string SettingsInitialText = "beginwaarden instellingen vastgelegd";
    public const string SettingsInitialDetails = "bron: {0}; lokale login={1}; IP-ranges={2}; organisatienaam='{3}'";
    public const string SettingsChangedText = "instellingen gewijzigd";
    public const string IpResetText = "IP-beperking opgeheven (noodcommando)";
    public const string IpSetText = "IP-beperking ingesteld (opdrachtregel)";
    public const string AppUrlMovedText = "webadres van de app verplaatst naar Instellingen";
    public const string AppUrlMovedDetails = "bron: {0}; webadres van de app: {1}";
    public const string SourceCalendar = "agendakoppeling";
    public const string RulesInitialText = "beginwaarden regels vastgelegd";
    public const string RulesInitialDetails = "bron: {0}; tijdzone={1}; plekken={2}";
    public const string RulesChangedText = "regels gewijzigd";
    public const string SourceDefaults = "standaardwaarden";
    public const string SourceAppSettings = "appsettings.json";
    public const string ExcludesSelf = "let op: sluit het eigen adres van de beheerder ({0}) uit, bevestigd";
    public const string NoneShort = "(geen)";
    public const string OverridesChangedOne = "afwijkingen: 1 gewijzigd";
    public const string OverridesChanged = "afwijkingen: {0} gewijzigd";
    /// <summary>The longest details of the line of the rules (as before: cut with "…").</summary>
    public const int RulesMaxLength = 4000;

    private static string Source(string code) => code switch { AuditSources.Defaults => SourceDefaults, AuditSources.AppSettings => SourceAppSettings, AuditSources.Calendar => SourceCalendar, _ => code };

    private static string RangesText(IReadOnlyList<string> r) => r.Count == 0 ? Empty : string.Join(", ", r);

    private static string ListOrNone(JsonNode? n) { var s = string.Join(", ", Strings(n)); return s.Length == 0 ? NoneShort : s; }

    private static void AreaSettings(Dictionary<string, Kind> d)
    {
        d[AuditKeys.SettingsInitial] = K(SettingsInitialText, p => F(SettingsInitialDetails, Source(p.S("source")), OnOff(p.B("localLogin")), RangesText(p.List("ranges")), p.S("organization")));
        d[AuditKeys.SettingsChanged] = K(SettingsChangedText, p => Changes(p.Array("changes")));
        d[AuditKeys.IpReset] = K(IpResetText, p => Changes(p.Array("changes")));
        d[AuditKeys.IpSet] = K(IpSetText, p => Changes(p.Array("changes")));
        d[AuditKeys.SettingsAppUrlMoved] = K(AppUrlMovedText, p => F(AppUrlMovedDetails, Source(p.S("source")), p.S("appUrl")));
        d[AuditKeys.RulesInitial] = K(RulesInitialText, p => F(RulesInitialDetails, Source(p.S("source")), p.S("timeZone"), p.I("capacity")));
        d[AuditKeys.RulesChanged] = K(RulesChangedText, p =>
        {
            var text = Changes(p.Array("changes"));
            return text.Length <= RulesMaxLength ? text : text[..(RulesMaxLength - 1)] + "…";
        });

        Field(AuditSettingsFields.LocalLogin, "lokale login: {0} → {1}", n => OnOff(Bool(n)));
        Field(AuditSettingsFields.Ranges, "IP-ranges: {0} → {1}", n => RangesText(Strings(n)));
        Field(AuditSettingsFields.Organization, "organisatienaam: '{0}' → '{1}'", Plain);
        Field(AuditSettingsFields.TimeZone, "tijdzone: {0} → {1}", Plain);
        Field(AuditSettingsFields.AppUrl, "webadres van de app: {0} → {1}", OrEmpty);
        Field(AuditSettingsFields.ExcludesSelf, o => F(ExcludesSelf, Plain(o["v"])));

        Field(AuditSettingsFields.Capacity, "aantal plekken: {0} → {1}", Plain);
        Field(AuditSettingsFields.Margin, "marge (min.): {0} → {1}", Plain);
        Field(AuditSettingsFields.Opening, "opening: {0} → {1}", Plain);
        Field(AuditSettingsFields.Closing, "sluiting: {0} → {1}", Plain);
        Field(AuditSettingsFields.MinDays, "minimaal dagen vooruit: {0} → {1}", Plain);
        Field(AuditSettingsFields.LeadTime, "minimale voorbereidingstijd (min.): {0} → {1}", Plain);
        Field(AuditSettingsFields.StartStep, "stap voor begintijden (min.): {0} → {1}", Plain);
        Field(AuditSettingsFields.MaxWeeks, "maximaal weken vooruit: {0} → {1}", Plain);
        Field(AuditSettingsFields.Hold, "vasthoudtijd (min.): {0} → {1}", Plain);
        Field(AuditSettingsFields.Breaks, "pauzes: {0} → {1}", ListOrNone);
        Field(AuditSettingsFields.Closed, "gesloten dagen: {0} → {1}", ListOrNone);
        Field(AuditSettingsFields.Overrides, "afwijkingen: {0} → {1}", Plain);
        Field(AuditSettingsFields.OverridesChanged, o => F(Plural.Pick(Int(o["c"]), OverridesChangedOne, OverridesChanged), Int(o["c"])));
    }
}
