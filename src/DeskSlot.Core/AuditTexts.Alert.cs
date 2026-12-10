namespace DeskSlot.Core;

// The audit lines of the alerts by e-mail. The number of the event, the moment (start, again, over), the
// number of recipients and for a failure the code and the sentence for the admin; never the addresses.

public static partial class AuditKeys
{
    public const string AlertSettingsChanged = "alert.settings-changed";
    public const string AlertSent = "alert.sent";
    public const string AlertFailed = "alert.failed";
    public const string AlertTestSent = "alert.test-sent";
    public const string AlertTestFailed = "alert.test-failed";
}

/// <summary>Field codes of the tab Meldingen.</summary>
public static class AuditAlertFields
{
    public const string Enabled = "alert.enabled";
    public const string Recipients = "alert.recipients";
    public const string RecipientsChanged = "alert.recipients-changed";
    /// <summary>The switch of one kind, by the number of its event.</summary>
    public static string Kind(int eventId) => "alert.kind-" + eventId.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

public static partial class AuditEvents
{
    public static AuditEvent AlertSettingsChanged(AuditChanges changes) => AuditEvent.Of(AuditKeys.AlertSettingsChanged, ("changes", changes.Node));
    public static AuditEvent AlertSent(int eventId, AlertPhase phase, int recipients) =>
        AuditEvent.Of(AuditKeys.AlertSent, ("event", eventId), ("phase", phase.ToString()), ("recipients", recipients));
    public static AuditEvent AlertFailed(int eventId, AlertPhase phase, int recipients, string code, string? reason) =>
        AuditEvent.Of(AuditKeys.AlertFailed, ("event", eventId), ("phase", phase.ToString()), ("recipients", recipients), ("code", code), ("reason", reason));
    public static AuditEvent AlertTestSent(int recipients) => AuditEvent.Of(AuditKeys.AlertTestSent, ("recipients", recipients));
    public static AuditEvent AlertTestFailed(int recipients, string code, string? reason) =>
        AuditEvent.Of(AuditKeys.AlertTestFailed, ("recipients", recipients), ("code", code), ("reason", reason));
}

public static partial class AuditTexts
{
    public const string AlertSettingsText = "meldingen per e-mail gewijzigd";
    public const string AlertSentText = "melding per e-mail verstuurd";
    public const string AlertFailedText = "melding per e-mail mislukt";
    public const string AlertTestSentText = "testmelding verstuurd";
    public const string AlertTestFailedText = "testmelding mislukt";
    /// <summary>{0} = the number of the event, {1} = the kind, {2} = the moment.</summary>
    public const string AlertDetails = "melding {0} ({1}), {2}; {3}";
    public const string AlertDetailsReason = "melding {0} ({1}), {2}; {3}; {4}";
    public const string AlertRecipientsOne = "1 ontvanger";
    public const string AlertRecipients = "{0} ontvangers";
    public const string AlertStarted = "begonnen";
    public const string AlertRepeated = "duurt nog";
    public const string AlertRecovered = "opgelost";

    private static string AlertRecipientCount(int n) => F(Plural.Pick(n, AlertRecipientsOne, AlertRecipients), n);

    private static string AlertPhaseText(string phase) => Enum.Parse<AlertPhase>(phase) switch
    {
        AlertPhase.Started => AlertStarted,
        AlertPhase.Repeated => AlertRepeated,
        _ => AlertRecovered
    };

    private static string AlertKindText(int id) => AlertKinds.Find(id)?.Label ?? F("melding {0}", id);

    private static string Alert(AuditParams p, string? reason)
    {
        var id = p.I("event");
        return reason is null
            ? F(AlertDetails, id, AlertKindText(id), AlertPhaseText(p.S("phase")), AlertRecipientCount(p.I("recipients")))
            : F(AlertDetailsReason, id, AlertKindText(id), AlertPhaseText(p.S("phase")), AlertRecipientCount(p.I("recipients")), reason);
    }

    private static void AreaAlert(Dictionary<string, Kind> d)
    {
        d[AuditKeys.AlertSettingsChanged] = K(AlertSettingsText, p => Changes(p.Array("changes")));
        d[AuditKeys.AlertSent] = K(AlertSentText, p => Alert(p, null));
        d[AuditKeys.AlertFailed] = K(AlertFailedText, p => Alert(p, MailFailure.Audit(p.S("code"), p.OptS("reason"))));
        d[AuditKeys.AlertTestSent] = K(AlertTestSentText, p => AlertRecipientCount(p.I("recipients")));
        d[AuditKeys.AlertTestFailed] = K(AlertTestFailedText, p => AlertRecipientCount(p.I("recipients")) + "; " + MailFailure.Audit(p.S("code"), p.OptS("reason")));

        Field(AuditAlertFields.Enabled, "meldingen per e-mail: {0} → {1}", n => OnOff(Bool(n)));
        Field(AuditAlertFields.Recipients, "ontvangers: {0} → {1}", Plain);
        Field(AuditAlertFields.RecipientsChanged, o => F(RecipientsChanged, Int(o["c"])));
        foreach (var k in AlertKinds.All)
            Field(AuditAlertFields.Kind(k.Event.Id), k.Label + ": {0} → {1}", n => OnOff(Bool(n)));
    }
}
