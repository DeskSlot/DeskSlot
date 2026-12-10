namespace DeskSlot.Core;

// The audit lines of the invitation campaign. Only the name of the campaign and numbers; never a name or
// an address of a person.

public static partial class AuditKeys
{
    public const string CampaignCreated = "campaign.created";
    public const string CampaignChanged = "campaign.changed";
    public const string CampaignDeleted = "campaign.deleted";
    public const string CampaignPreviewed = "campaign.previewed";
    public const string CampaignStarted = "campaign.started";
    public const string CampaignPaused = "campaign.paused";
    public const string CampaignPausedSendAs = "campaign.paused-send-as";
    public const string CampaignResumed = "campaign.resumed";
    public const string CampaignEnded = "campaign.ended";
    public const string CampaignDaySent = "campaign.day-sent";
    public const string CampaignTestSent = "campaign.test-sent";
    public const string CampaignTestFailed = "campaign.test-failed";
    // Following a campaign.
    public const string CampaignNewSearched = "campaign.new-searched";
    public const string CampaignPeopleAdded = "campaign.people-added";
    public const string CampaignPeopleExported = "campaign.people-exported";
}

/// <summary>Field codes of a campaign; the labels are in <see cref="AuditTexts"/>.</summary>
public static class AuditCampaignFields
{
    public const string Name = "campaign.name";
    public const string Services = "campaign.services";
    public const string Start = "campaign.start";
    public const string Deadline = "campaign.deadline";
    public const string PerSendDay = "campaign.per-send-day";
    public const string SendDays = "campaign.send-days";
    public const string Window = "campaign.window";
    public const string ReminderEvery = "campaign.reminder-every";
    public const string MaxReminders = "campaign.max-reminders";
    public const string Prefix = "campaign.prefix";
    public const string InvitationSubject = "campaign.invitation-subject";
    public const string InvitationText = "campaign.invitation-text";
    public const string ReminderSubject = "campaign.reminder-subject";
    public const string ReminderText = "campaign.reminder-text";
}

public static partial class AuditEvents
{
    public static AuditEvent CampaignCreated(string name) => AuditEvent.Of(AuditKeys.CampaignCreated, ("name", name));
    public static AuditEvent CampaignChanged(string name, AuditChanges changes) => AuditEvent.Of(AuditKeys.CampaignChanged, ("name", name), ("changes", changes.Node));
    public static AuditEvent CampaignDeleted(string name) => AuditEvent.Of(AuditKeys.CampaignDeleted, ("name", name));
    /// <summary>An ended campaign deleted; only the name and the numbers, never a participant.</summary>
    public static AuditEvent CampaignDeleted(string name, int people, int mails) =>
        AuditEvent.Of(AuditKeys.CampaignDeleted, ("name", name), ("people", people), ("mails", mails));
    /// <summary>A preview: only numbers (persons read, invited, not invited).</summary>
    public static AuditEvent CampaignPreviewed(string name, int persons, int invited, int notInvited) =>
        AuditEvent.Of(AuditKeys.CampaignPreviewed, ("name", name), ("persons", persons), ("invited", invited), ("other", notInvited));
    /// <summary>Started: only numbers (the persons read and not invited are not kept).</summary>
    public static AuditEvent CampaignStarted(string name, int persons, int invited) =>
        AuditEvent.Of(AuditKeys.CampaignStarted, ("name", name), ("persons", persons), ("invited", invited));
    public static AuditEvent CampaignPaused(string name) => AuditEvent.Of(AuditKeys.CampaignPaused, ("name", name));
    public static AuditEvent CampaignPausedSendAs(string name) => AuditEvent.Of(AuditKeys.CampaignPausedSendAs, ("name", name));
    public static AuditEvent CampaignResumed(string name) => AuditEvent.Of(AuditKeys.CampaignResumed, ("name", name));
    /// <param name="bySelf">30 days after the deadline.</param>
    public static AuditEvent CampaignEnded(string name, bool bySelf) => AuditEvent.Of(AuditKeys.CampaignEnded, ("name", name), ("bySelf", bySelf));
    /// <summary>One line per campaign per send day, only numbers (16).</summary>
    public static AuditEvent CampaignDaySent(string name, DateOnly day, int invitations, int reminders, int failed, int dropped) =>
        AuditEvent.Of(AuditKeys.CampaignDaySent, ("name", name), ("day", day), ("invitations", invitations), ("reminders", reminders), ("failed", failed), ("dropped", dropped));
    /// <summary>A test mail: never the address; on failure the code and the Dutch sentence.</summary>
    public static AuditEvent CampaignTestSent(string name, CampaignMailKind kind) => AuditEvent.Of(AuditKeys.CampaignTestSent, ("name", name), ("kind", kind.ToString()));
    public static AuditEvent CampaignTestFailed(string name, CampaignMailKind kind, string code, string? reason) =>
        AuditEvent.Of(AuditKeys.CampaignTestFailed, ("name", name), ("kind", kind.ToString()), ("code", code), ("reason", reason));
    /// <summary>Nieuwe deelnemers zoeken: only numbers (persons read, new, dropped out earlier and fitting again).</summary>
    public static AuditEvent CampaignNewSearched(string name, int persons, int found, int previouslyDropped) =>
        AuditEvent.Of(AuditKeys.CampaignNewSearched, ("name", name), ("persons", persons), ("new", found), ("dropped", previouslyDropped));
    /// <summary>Toevoegen: only numbers.</summary>
    public static AuditEvent CampaignPeopleAdded(string name, int persons, int added, int previouslyDropped) =>
        AuditEvent.Of(AuditKeys.CampaignPeopleAdded, ("name", name), ("persons", persons), ("added", added), ("dropped", previouslyDropped));
    /// <summary>The export of the tab Deelnemers: the campaign, the filter, whether there was a search text (never the text), the rows and the format.</summary>
    public static AuditEvent CampaignPeopleExported(string name, string? filter, bool search, int rows, string format) =>
        AuditEvent.Of(AuditKeys.CampaignPeopleExported, ("name", name), ("filter", filter), ("search", search), ("rows", rows), ("format", format));
}

public static partial class AuditTexts
{
    public const string CampaignCreatedText = "campagne aangemaakt";
    public const string CampaignChangedText = "campagne gewijzigd";
    public const string CampaignDeletedText = "campagne verwijderd";
    public const string CampaignDeletedDetails = "{0}; deelnemers: {1}; mails: {2}";
    public const string CampaignPreviewedText = "voorbeeld van een campagne gemaakt";
    public const string CampaignChangedDetails = "{0}: {1}";
    public const string CampaignPreviewedDetails = "{0}: {1} personen gelezen, {2} uitgenodigd, {3} niet";
    public const string CampaignStartedText = "campagne gestart";
    // Singular and plural as whole sentences: one or more persons, one or more participants.
    public const string CampaignStartedDetails = "{0}: {1} personen gelezen, {2} deelnemers";
    public const string CampaignStartedDetailsOnePerson = "{0}: 1 persoon gelezen, {2} deelnemers";
    public const string CampaignStartedDetailsOneParticipant = "{0}: {1} personen gelezen, 1 deelnemer";
    public const string CampaignStartedDetailsOneEach = "{0}: 1 persoon gelezen, 1 deelnemer";
    private static string CampaignStartedTemplate(int persons, int invited) => persons == 1
        ? Plural.Pick(invited, CampaignStartedDetailsOneEach, CampaignStartedDetailsOnePerson)
        : Plural.Pick(invited, CampaignStartedDetailsOneParticipant, CampaignStartedDetails);
    public const string CampaignPausedText = "campagne gepauzeerd";
    public const string CampaignPausedSendAsText = "campagne vanzelf gepauzeerd (Send As ontbreekt)";
    public const string CampaignResumedText = "campagne hervat";
    public const string CampaignEndedText = "campagne beëindigd";
    public const string CampaignEndedBySelf = "{0} (vanzelf, 30 dagen na de uiterste datum)";
    public const string CampaignDaySentText = "campagne: mails van een verzenddag";
    public const string CampaignDaySentDetails = "{0}, {1}: {2} uitnodigingen, {3} herinneringen, {4} mislukt, {5} afgevallen";
    public const string CampaignTestSentText = "testmail campagne verstuurd";
    public const string CampaignTestFailedText = "testmail campagne mislukt";
    public const string CampaignInvitationKind = "uitnodiging";
    public const string CampaignReminderKind = "herinnering";
    public const string CampaignTestDetails = "{0}: {1}";
    public const string CampaignTestFailedDetails = "{0}: {1} ({2}: {3})";
    public const string CampaignTextChanged = "{0} gewijzigd";
    public const string CampaignNewSearchedText = "nieuwe deelnemers gezocht";
    public const string CampaignPeopleAddedText = "nieuwe deelnemers toegevoegd";
    public const string CampaignNewDetails = "{0}: {1} personen gelezen, {2} nieuw, {3} eerder afgevallen en nu weer passend";
    public const string CampaignAddedDetails = "{0}: {1} personen gelezen, {2} toegevoegd, {3} eerder afgevallen en nu weer passend";
    public const string CampaignPeopleExportedText = "deelnemers van een campagne geëxporteerd";
    public const string CampaignExportDetails = "{0}: stand: {1}{2}; {3} rijen; {4}";
    public const string CampaignExportDetailsOne = "{0}: stand: {1}{2}; 1 rij; {4}";

    private static void CampaignField(string code, string label) => Field(code, o =>
    {
        static string V(System.Text.Json.Nodes.JsonNode? n) { var s = Plain(n); return s.Length == 0 ? Empty : s; }
        return $"{label}: {V(o["o"])} → {V(o["n"])}";
    });

    private static void AreaCampaign(Dictionary<string, Kind> d)
    {
        d[AuditKeys.CampaignCreated] = K(CampaignCreatedText, p => p.S("name"));
        d[AuditKeys.CampaignChanged] = K(CampaignChangedText, p => F(CampaignChangedDetails, p.S("name"), Changes(p.Array("changes"))));
        d[AuditKeys.CampaignDeleted] = K(CampaignDeletedText, p => p.OptS("people") is { } people ? F(CampaignDeletedDetails, p.S("name"), people, p.S("mails")) : p.S("name"));
        d[AuditKeys.CampaignPreviewed] = K(CampaignPreviewedText, p => F(CampaignPreviewedDetails, p.S("name"), p.S("persons"), p.S("invited"), p.S("other")));
        d[AuditKeys.CampaignStarted] = K(CampaignStartedText, p => F(CampaignStartedTemplate(p.I("persons"), p.I("invited")), p.S("name"), p.S("persons"), p.S("invited")));
        d[AuditKeys.CampaignPaused] = K(CampaignPausedText, p => p.S("name"));
        d[AuditKeys.CampaignPausedSendAs] = K(CampaignPausedSendAsText, p => p.S("name"));
        d[AuditKeys.CampaignResumed] = K(CampaignResumedText, p => p.S("name"));
        d[AuditKeys.CampaignEnded] = K(CampaignEndedText, p => p.B("bySelf") ? F(CampaignEndedBySelf, p.S("name")) : p.S("name"));
        d[AuditKeys.CampaignDaySent] = K(CampaignDaySentText, p => F(CampaignDaySentDetails, p.S("name"), p.S("day"), p.S("invitations"), p.S("reminders"), p.S("failed"), p.S("dropped")));
        static string KindText(string k) => k == nameof(CampaignMailKind.Reminder) ? CampaignReminderKind : CampaignInvitationKind;
        d[AuditKeys.CampaignTestSent] = K(CampaignTestSentText, p => F(CampaignTestDetails, p.S("name"), KindText(p.S("kind"))));
        d[AuditKeys.CampaignTestFailed] = K(CampaignTestFailedText, p => F(CampaignTestFailedDetails, p.S("name"), KindText(p.S("kind")), p.S("code"), p.OptS("reason") ?? ""));
        d[AuditKeys.CampaignNewSearched] = K(CampaignNewSearchedText, p => F(CampaignNewDetails, p.S("name"), p.S("persons"), p.S("new"), p.S("dropped")));
        d[AuditKeys.CampaignPeopleAdded] = K(CampaignPeopleAddedText, p => F(CampaignAddedDetails, p.S("name"), p.S("persons"), p.S("added"), p.S("dropped")));
        d[AuditKeys.CampaignPeopleExported] = K(CampaignPeopleExportedText, p => F(Plural.Pick(p.I("rows"), CampaignExportDetailsOne, CampaignExportDetails),
            p.S("name"), CampaignFollowUpTexts.FilterLabel(p.OptS("filter")), p.B("search") ? ExportWithSearch : "", p.I("rows"), p.S("format") == "xlsx" ? ExportXlsx : ExportCsv));
        CampaignField(AuditCampaignFields.Name, "naam");
        CampaignField(AuditCampaignFields.Services, "diensten");
        CampaignField(AuditCampaignFields.Start, "startdatum");
        CampaignField(AuditCampaignFields.Deadline, "uiterste datum");
        CampaignField(AuditCampaignFields.PerSendDay, "maximaal aantal mails per verzenddag");
        CampaignField(AuditCampaignFields.SendDays, "verzenddagen");
        CampaignField(AuditCampaignFields.Window, "verzendvenster");
        CampaignField(AuditCampaignFields.ReminderEvery, "dagen tussen herinneringen");
        CampaignField(AuditCampaignFields.MaxReminders, "maximaal aantal herinneringen");
        CampaignField(AuditCampaignFields.Prefix, "voorvoegsel");
        CampaignField(AuditCampaignFields.InvitationSubject, "onderwerp uitnodiging");
        CampaignField(AuditCampaignFields.ReminderSubject, "onderwerp herinnering");
        Field(AuditCampaignFields.InvitationText, _ => F(CampaignTextChanged, "tekst uitnodiging"));
        Field(AuditCampaignFields.ReminderText, _ => F(CampaignTextChanged, "tekst herinnering"));
    }
}
