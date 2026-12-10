namespace DeskSlot.Core;

// The audit lines of cancelling by the desk. Only ids, numbers and who; never the reason or names.

public static partial class AuditKeys
{
    public const string DeskCancelled = "desk-cancel.cancelled";
    public const string DeskCancelMailSent = "desk-cancel.mail-sent";
    public const string DeskCancelMailFailed = "desk-cancel.mail-failed";
    public const string DeskCancelMailSkipped = "desk-cancel.mail-skipped";
    public const string DeskCancelMailRetried = "desk-cancel.mail-retried";
    public const string DeskCancelSettingsChanged = "desk-cancel.settings-changed";
}

/// <summary>Field codes of the tab Annuleren door de balie.</summary>
public static class AuditCancelFields
{
    public const string Enabled = "desk-cancel.enabled";
    public const string Text = "desk-cancel.text";
}

/// <summary>What happens with the mail at a cancellation (stored as a code, shown as a sentence).</summary>
public static class AuditCancelMail
{
    public const string Pending = "pending";
    public const string Off = "off";
    public const string NotConfigured = "not-configured";

    public static string Of(string? noMail) => noMail switch { null => Pending, "Off" => Off, _ => NotConfigured };
}

public static partial class AuditEvents
{
    /// <summary>One line per action: one appointment or all of a day; <paramref name="mail"/> an <see cref="AuditCancelMail"/> code.</summary>
    public static AuditEvent DeskCancelled(IEnumerable<Guid> ids, string mail) =>
        AuditEvent.Of(AuditKeys.DeskCancelled, ("reservations", ids.ToList()), ("mail", mail));
    public static AuditEvent DeskCancelMailSent(Guid id) => AuditEvent.Of(AuditKeys.DeskCancelMailSent, ("reservation", id));
    public static AuditEvent DeskCancelMailFailed(Guid id, string? code) => AuditEvent.Of(AuditKeys.DeskCancelMailFailed, ("reservation", id), ("code", code));
    /// <summary><paramref name="reason"/>: the fixed sentence why the mail was not sent.</summary>
    public static AuditEvent DeskCancelMailSkipped(Guid id, string reason) => AuditEvent.Of(AuditKeys.DeskCancelMailSkipped, ("reservation", id), ("reason", reason));
    public static AuditEvent DeskCancelMailRetried(Guid id) => AuditEvent.Of(AuditKeys.DeskCancelMailRetried, ("reservation", id));
    public static AuditEvent DeskCancelSettingsChanged(AuditChanges changes) => AuditEvent.Of(AuditKeys.DeskCancelSettingsChanged, ("changes", changes.Node));
}

public static partial class AuditTexts
{
    public const string DeskCancelledText = "afspraak geannuleerd door de balie";
    public const string DeskCancelledOne = "1 afspraak, met reden; {1}; {2}";
    public const string DeskCancelledMany = "{0} afspraken, met reden; {1}; {2}";
    public const string DeskCancelMailPending = "e-mail aan de gebruiker wordt verstuurd";
    public const string DeskCancelMailOff = "geen e-mail: de e-mail bij annuleren staat uit";
    public const string DeskCancelMailNotConfigured = "geen e-mail: e-mail versturen is niet ingesteld";
    public const string DeskCancelMailSentText = "e-mail bij annuleren verstuurd";
    public const string DeskCancelMailFailedText = "e-mail bij annuleren mislukt";
    public const string DeskCancelMailSkippedText = "e-mail bij annuleren overgeslagen";
    public const string DeskCancelMailRetriedText = "e-mail bij annuleren opnieuw geprobeerd";
    public const string DeskCancelSettingsText = "e-mail bij annuleren gewijzigd";
    public const string DeskCancelDetails = "afspraak {0}";
    public const string DeskCancelDetailsReason = "afspraak {0}; {1}";

    private static string CancelMail(string code) => code switch
    {
        AuditCancelMail.Pending => DeskCancelMailPending,
        AuditCancelMail.Off => DeskCancelMailOff,
        AuditCancelMail.NotConfigured => DeskCancelMailNotConfigured,
        _ => throw new FormatException(code)
    };

    private static void AreaCancellation(Dictionary<string, Kind> d)
    {
        d[AuditKeys.DeskCancelled] = K(DeskCancelledText, p =>
        {
            var ids = p.List("reservations");
            return F(Plural.Pick(ids.Count, DeskCancelledOne, DeskCancelledMany), ids.Count, CancelMail(p.S("mail")), string.Join(", ", ids));
        });
        d[AuditKeys.DeskCancelMailSent] = K(DeskCancelMailSentText, p => F(DeskCancelDetails, p.S("reservation")));
        d[AuditKeys.DeskCancelMailFailed] = K(DeskCancelMailFailedText, p => F(DeskCancelDetailsReason, p.S("reservation"), p.OptS("code") ?? "-"));
        d[AuditKeys.DeskCancelMailSkipped] = K(DeskCancelMailSkippedText, p => F(DeskCancelDetailsReason, p.S("reservation"), p.S("reason")));
        d[AuditKeys.DeskCancelMailRetried] = K(DeskCancelMailRetriedText, p => F(DeskCancelDetails, p.S("reservation")));
        d[AuditKeys.DeskCancelSettingsChanged] = K(DeskCancelSettingsText, p => Changes(p.Array("changes")));

        Field(AuditCancelFields.Enabled, "e-mail bij annuleren: {0} → {1}", n => OnOff(Bool(n)));
        Field(AuditCancelFields.Text, _ => F(FieldChanged, "tekst"));
    }
}
