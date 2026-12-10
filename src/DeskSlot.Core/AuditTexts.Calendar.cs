namespace DeskSlot.Core;

// The audit lines of the calendar link (CalendarSettings, CalendarOutbox, the connection test).

public static partial class AuditKeys
{
    public const string CalendarTested = "calendar.tested";
    /// <summary>The one counter per minute of all loose mail (tab Verbinding). Older lines keep reminder.settings-changed.</summary>
    public const string MailPerMinuteChanged = "calendar.mail-per-minute-changed";
}

public static partial class AuditEvents
{
    public static AuditEvent CalendarTestOk(bool ntlm, bool directoryFailed) =>
        AuditEvent.Of(AuditKeys.CalendarTested, ("ok", true), ("ntlm", ntlm), ("directoryFailed", directoryFailed));
    /// <summary><paramref name="step"/>: the step name ("e. Kerberos-ticket"), stored as its letter; <paramref name="code"/>: a code.</summary>
    public static AuditEvent CalendarTestFailed(string step, string code, bool ntlm) =>
        AuditEvent.Of(AuditKeys.CalendarTested, ("ok", false), ("step", step[..1]), ("code", code), ("ntlm", ntlm));
    public static AuditEvent MailPerMinuteChanged(int from, int to) => AuditEvent.Of(AuditKeys.MailPerMinuteChanged, ("from", from), ("to", to));
}

public static partial class AuditTexts
{
    public const string CalendarTestedText = "verbinding agenda getest";
    /// <summary>The code of a test that stopped because the balie mailbox does not exist.</summary>
    public const string NoMailboxCode = "no-mailbox";
    public const string NoMailboxText = "geen postbus";
    public const string MailPerMinuteText = "maximumaantal mails gewijzigd";
    public const string MailPerMinuteDetails = "mails per minuut: {0} → {1}";

    private static string CalendarStep(string letter) => new[]
    {
        ConnectionTestTexts.StepUrl, ConnectionTestTexts.StepDns, ConnectionTestTexts.StepPort, ConnectionTestTexts.StepCertificate,
        ConnectionTestTexts.StepKerberos, ConnectionTestTexts.StepLogin, ConnectionTestTexts.StepMailbox, ConnectionTestTexts.StepDirectory
    }.FirstOrDefault(s => s.StartsWith(letter + ".", StringComparison.Ordinal)) ?? letter;

    private static void AreaCalendar(Dictionary<string, Kind> d)
    {
        d[AuditKeys.MailPerMinuteChanged] = K(MailPerMinuteText, p => F(MailPerMinuteDetails, p.S("from"), p.S("to")));
        d[AuditKeys.CalendarTested] = K(CalendarTestedText, p => p.B("ok")
            ? ConnectionTestTexts.Overall + (p.B("ntlm") ? ConnectionTestTexts.OverallNtlm : "") + (p.B("directoryFailed") ? ConnectionTestTexts.OverallDirectory : "")
            : F(ConnectionTestTexts.OverallFailed, CalendarStep(p.S("step")), p.S("code") == NoMailboxCode ? NoMailboxText : p.S("code"))
              + (p.B("ntlm") ? ConnectionTestTexts.OverallNtlm : ""));
    }
}
