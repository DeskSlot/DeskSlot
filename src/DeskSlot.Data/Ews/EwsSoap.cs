using System.Text;
using System.Xml;
using DeskSlot.Core;

namespace DeskSlot.Data.Ews;

/// <summary>What the app read from an EWS answer. Valid is false when the XML could not be read safely.</summary>
public sealed record EwsParsed(bool Valid, string? ResponseClass = null, string? ResponseCode = null, string? MessageText = null,
    string? FaultText = null, string? Problem = null, string? ItemId = null, string? ChangeKey = null,
    IReadOnlyList<EwsResolution>? Resolutions = null, int? BackOffMilliseconds = null, IReadOnlyList<string>? ItemIds = null)
{
    public bool IsFault => FaultText != null;
    public bool IsSuccess => Valid && !IsFault && ResponseClass == "Success" && ResponseCode == "NoError";
}

/// <summary>One result of ResolveNames: the mailbox address as Exchange gives it.</summary>
public sealed record EwsResolution(string EmailAddress, string? RoutingType, string? MailboxType);

/// <summary>
/// Builds EWS SOAP requests and reads the answers: own SOAP calls, no library. Requests are written with
/// XmlWriter (all values escaped). Answers are read with DTDs prohibited, no XmlResolver and a maximum size.
/// </summary>
public static class EwsSoap
{
    public const string ServerVersion = "Exchange2013_SP1";
    public const int MaxResponseBytes = 1024 * 1024;
    private const string Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private const string Types = "http://schemas.microsoft.com/exchange/services/2006/types";
    private const string Messages = "http://schemas.microsoft.com/exchange/services/2006/messages";

    /// <summary>GetFolder on the calendar of the desk mailbox, addressed by its SMTP address (delegate access, no impersonation).</summary>
    public static string GetCalendarFolder(string mailbox) => Envelope(w =>
    {
        w.WriteStartElement("m", "GetFolder", Messages);
        w.WriteStartElement("m", "FolderShape", Messages);
        w.WriteElementString("t", "BaseShape", Types, "IdOnly");
        w.WriteEndElement();
        w.WriteStartElement("m", "FolderIds", Messages);
        w.WriteStartElement("t", "DistinguishedFolderId", Types);
        w.WriteAttributeString("Id", "calendar");
        w.WriteStartElement("t", "Mailbox", Types);
        w.WriteElementString("t", "EmailAddress", Types, mailbox);
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    });

    /// <summary>Fixed property set of this app for the hidden extended property (never change: existing items carry it).</summary>
    public const string PropertySetId = "8f6b2c3e-5a71-4d2b-9c0e-7a3d1b5e4f20";
    // Fixed name: never change after the first installation (existing appointments would be created a second time).
    public const string ReservationProperty = "DeskSlotReservationId";
    /// <summary>The hidden property on a draft of this app with a fixed word (MailData.Marker); never personal data.</summary>
    // Fixed name: never change after the first installation (left-over drafts would no longer be found).
    public const string DraftProperty = "DeskSlotDraft";

    /// <summary>
    /// CreateItem of an appointment in the calendar of the desk mailbox (delegate access, no impersonation), with the
    /// colleague as required attendee by SMTP address, invitations sent and a copy saved. Times in UTC plus the time
    /// zone (Windows id), so Outlook shows the right local time also around the change to winter time. Elements in the
    /// order of the EWS schema.
    /// </summary>
    public static string CreateAppointment(AppointmentData a, string mailbox) => Envelope(w =>
    {
        w.WriteStartElement("m", "CreateItem", Messages);
        w.WriteAttributeString("SendMeetingInvitations", "SendToAllAndSaveCopy");
        w.WriteStartElement("m", "SavedItemFolderId", Messages);
        CalendarOf(w, mailbox);
        w.WriteEndElement();
        w.WriteStartElement("m", "Items", Messages);
        w.WriteStartElement("t", "CalendarItem", Types);
        w.WriteElementString("t", "Subject", Types, a.Subject);
        w.WriteStartElement("t", "Body", Types);
        w.WriteAttributeString("BodyType", "HTML");
        w.WriteString(a.Body);
        w.WriteEndElement();
        if (a.Category.Length > 0)
        {
            w.WriteStartElement("t", "Categories", Types);
            w.WriteElementString("t", "String", Types, a.Category);
            w.WriteEndElement();
        }
        w.WriteStartElement("t", "ExtendedProperty", Types);
        ReservationField(w);
        w.WriteElementString("t", "Value", Types, a.ReservationId.ToString("D"));
        w.WriteEndElement();
        w.WriteElementString("t", "Start", Types, Utc(a.StartUtc));
        w.WriteElementString("t", "End", Types, Utc(a.EndUtc));
        if (a.Location.Length > 0) w.WriteElementString("t", "Location", Types, a.Location);
        if (a.Attendee is { } at)
        {
            w.WriteStartElement("t", "RequiredAttendees", Types);
            w.WriteStartElement("t", "Attendee", Types);
            w.WriteStartElement("t", "Mailbox", Types);
            w.WriteElementString("t", "Name", Types, at.Name);
            w.WriteElementString("t", "EmailAddress", Types, at.Email);
            w.WriteElementString("t", "RoutingType", Types, "SMTP");
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndElement();
        }
        var zone = WindowsZoneId(a.TimeZoneId);
        w.WriteStartElement("t", "StartTimeZone", Types);
        w.WriteAttributeString("Id", zone);
        w.WriteEndElement();
        w.WriteStartElement("t", "EndTimeZone", Types);
        w.WriteAttributeString("Id", zone);
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    });

    /// <summary>
    /// UpdateItem for rescheduling: new start and end in UTC with the time zone (Windows id), and the text
    /// built anew (same function as when creating, so it names the new date and time). Subject, category, location,
    /// attendees and the hidden property stay as they are. AlwaysOverwrite: the app owns these items, so no change key is
    /// sent. The attendee gets the update only if there is one; otherwise SendToNone.
    /// </summary>
    public static string UpdateAppointment(string itemId, AppointmentData a) => Envelope(w =>
    {
        var zone = WindowsZoneId(a.TimeZoneId);
        w.WriteStartElement("m", "UpdateItem", Messages);
        w.WriteAttributeString("ConflictResolution", "AlwaysOverwrite");
        w.WriteAttributeString("SendMeetingInvitationsOrCancellations", a.Attendee is null ? "SendToNone" : "SendToAllAndSaveCopy");
        w.WriteStartElement("m", "ItemChanges", Messages);
        w.WriteStartElement("t", "ItemChange", Types);
        w.WriteStartElement("t", "ItemId", Types);
        w.WriteAttributeString("Id", itemId);
        w.WriteEndElement();
        w.WriteStartElement("t", "Updates", Types);
        SetField(w, "item:Body", () =>
        {
            w.WriteStartElement("t", "Body", Types);
            w.WriteAttributeString("BodyType", "HTML");
            w.WriteString(a.Body);
            w.WriteEndElement();
        });
        SetField(w, "calendar:Start", () => w.WriteElementString("t", "Start", Types, Utc(a.StartUtc)));
        SetField(w, "calendar:End", () => w.WriteElementString("t", "End", Types, Utc(a.EndUtc)));
        SetField(w, "calendar:StartTimeZone", () => Zone(w, "StartTimeZone", zone));
        SetField(w, "calendar:EndTimeZone", () => Zone(w, "EndTimeZone", zone));
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    });

    /// <summary>
    /// DeleteItem for cancelling: the desk's copy goes to Deleted Items of the desk mailbox (no hard delete),
    /// and the attendee gets a cancellation only if there is one; otherwise SendToNone.
    /// </summary>
    public static string DeleteAppointment(string itemId, bool notifyAttendee) => Envelope(w =>
    {
        w.WriteStartElement("m", "DeleteItem", Messages);
        w.WriteAttributeString("DeleteType", "MoveToDeletedItems");
        w.WriteAttributeString("SendMeetingCancellations", notifyAttendee ? "SendToAllAndSaveCopy" : "SendToNone");
        w.WriteStartElement("m", "ItemIds", Messages);
        w.WriteStartElement("t", "ItemId", Types);
        w.WriteAttributeString("Id", itemId);
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    });

    /// <summary>
    /// ResolveNames for one e-mail address. The entry is "SMTP:" plus the address, so Exchange matches an
    /// address exactly and never a name; only the address list of the organisation (ActiveDirectory, not the contacts of
    /// the service account) and no full contact data. The caller checks the address first (AddressRules.IsLookupAddress).
    /// </summary>
    public static string ResolveAddress(string email) => Envelope(w =>
    {
        w.WriteStartElement("m", "ResolveNames", Messages);
        w.WriteAttributeString("ReturnFullContactData", "false");
        w.WriteAttributeString("SearchScope", "ActiveDirectory");
        w.WriteElementString("m", "UnresolvedEntry", Messages, "SMTP:" + email);
        w.WriteEndElement();
    });

    /// <summary>
    /// The first step of a separate mail: CreateItem of a message as a draft in the Drafts folder of the
    /// desk mailbox (SaveOnly; CreateItem with SendOnly does not support delegate access), with the desk mailbox as From
    /// and the colleague as the only recipient by SMTP address. No Cc, no Bcc, no attachments. The body is HTML, written
    /// as text (escaped by XmlWriter). Elements in the order of the EWS schema: ToRecipients before From.
    /// </summary>
    public static string CreateDraft(MailData m, string mailbox) => Envelope(w =>
    {
        w.WriteStartElement("m", "CreateItem", Messages);
        w.WriteAttributeString("MessageDisposition", "SaveOnly");
        w.WriteStartElement("m", "SavedItemFolderId", Messages);
        w.WriteStartElement("t", "DistinguishedFolderId", Types);
        w.WriteAttributeString("Id", "drafts");
        w.WriteStartElement("t", "Mailbox", Types);
        w.WriteElementString("t", "EmailAddress", Types, mailbox);
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteStartElement("m", "Items", Messages);
        w.WriteStartElement("t", "Message", Types);
        w.WriteElementString("t", "Subject", Types, m.Subject);
        w.WriteStartElement("t", "Body", Types);
        w.WriteAttributeString("BodyType", "HTML");
        w.WriteString(m.HtmlBody);
        w.WriteEndElement();
        // The marker of the kind of draft (ExtendedProperty comes after Body and before ToRecipients in the schema).
        if (m.Marker is { Length: > 0 } marker)
        {
            w.WriteStartElement("t", "ExtendedProperty", Types);
            DraftField(w);
            w.WriteElementString("t", "Value", Types, marker);
            w.WriteEndElement();
        }
        w.WriteStartElement("t", "ToRecipients", Types);
        w.WriteStartElement("t", "Mailbox", Types);
        if (m.ToName.Length > 0) w.WriteElementString("t", "Name", Types, m.ToName);
        w.WriteElementString("t", "EmailAddress", Types, m.To);
        w.WriteElementString("t", "RoutingType", Types, "SMTP");
        w.WriteEndElement();
        // Further recipients of the day report, each as an SMTP address in To.
        foreach (var more in m.MoreTo ?? [])
        {
            w.WriteStartElement("t", "Mailbox", Types);
            w.WriteElementString("t", "EmailAddress", Types, more);
            w.WriteElementString("t", "RoutingType", Types, "SMTP");
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteStartElement("t", "From", Types);
        w.WriteStartElement("t", "Mailbox", Types);
        w.WriteElementString("t", "EmailAddress", Types, mailbox);
        w.WriteElementString("t", "RoutingType", Types, "SMTP");
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    });

    /// <summary>
    /// The second step: SendItem of the draft, without a copy (SaveItemToFolder false and no SavedItemFolderId), so
    /// Sent Items of the desk mailbox does not grow with every reminder. SendItem needs the Id and the
    /// ChangeKey of the draft: without the ChangeKey Exchange answers ErrorChangeKeyRequiredForWriteOperations.
    /// </summary>
    public static string SendDraft(string itemId, string changeKey) => Envelope(w =>
    {
        w.WriteStartElement("m", "SendItem", Messages);
        w.WriteAttributeString("SaveItemToFolder", "false");
        w.WriteStartElement("m", "ItemIds", Messages);
        w.WriteStartElement("t", "ItemId", Types);
        w.WriteAttributeString("Id", itemId);
        w.WriteAttributeString("ChangeKey", changeKey);
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    });

    /// <summary>
    /// A file attachment on a draft: CreateAttachment with the draft as parent, the content as base64. The
    /// draft gets a new ChangeKey by this, so the caller reads it again (GetItem) before SendItem.
    /// </summary>
    public static string CreateAttachment(string parentId, MailAttachment a) => Envelope(w =>
    {
        w.WriteStartElement("m", "CreateAttachment", Messages);
        w.WriteStartElement("m", "ParentItemId", Messages);
        w.WriteAttributeString("Id", parentId);
        w.WriteEndElement();
        w.WriteStartElement("m", "Attachments", Messages);
        w.WriteStartElement("t", "FileAttachment", Types);
        w.WriteElementString("t", "Name", Types, a.Name);
        w.WriteElementString("t", "ContentType", Types, a.ContentType);
        w.WriteElementString("t", "Content", Types, Convert.ToBase64String(a.Content));
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    });

    /// <summary>GetItem of only the id (IdOnly): the current ChangeKey of a kept draft, before it is sent again.</summary>
    public static string GetItemId(string itemId) => Envelope(w =>
    {
        w.WriteStartElement("m", "GetItem", Messages);
        w.WriteStartElement("m", "ItemShape", Messages);
        w.WriteElementString("t", "BaseShape", Types, "IdOnly");
        w.WriteEndElement();
        w.WriteStartElement("m", "ItemIds", Messages);
        w.WriteStartElement("t", "ItemId", Types);
        w.WriteAttributeString("Id", itemId);
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    });

    /// <summary>Removes a draft that will not be sent (HardDelete: it never was a mail, so no copy in Deleted Items).
    /// DeleteItem needs no ChangeKey.</summary>
    public static string DeleteDraft(string itemId) => Envelope(w =>
    {
        w.WriteStartElement("m", "DeleteItem", Messages);
        w.WriteAttributeString("DeleteType", "HardDelete");
        w.WriteStartElement("m", "ItemIds", Messages);
        w.WriteStartElement("t", "ItemId", Types);
        w.WriteAttributeString("Id", itemId);
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    });

    /// <summary>
    /// FindItem in Drafts of the desk mailbox: only drafts that carry this marker in the hidden property of
    /// this app and were made before the given moment. Other drafts of the desk can never match: the property set is
    /// the fixed one of this app. At most 20 per call (only ids).
    /// </summary>
    public static string FindDrafts(string marker, DateTime createdBeforeUtc, string mailbox) => Envelope(w =>
    {
        w.WriteStartElement("m", "FindItem", Messages);
        w.WriteAttributeString("Traversal", "Shallow");
        w.WriteStartElement("m", "ItemShape", Messages);
        w.WriteElementString("t", "BaseShape", Types, "IdOnly");
        w.WriteEndElement();
        w.WriteStartElement("m", "IndexedPageItemView", Messages);
        w.WriteAttributeString("MaxEntriesReturned", "20");
        w.WriteAttributeString("Offset", "0");
        w.WriteAttributeString("BasePoint", "Beginning");
        w.WriteEndElement();
        w.WriteStartElement("m", "Restriction", Messages);
        w.WriteStartElement("t", "And", Types);
        w.WriteStartElement("t", "IsEqualTo", Types);
        DraftField(w);
        w.WriteStartElement("t", "FieldURIOrConstant", Types);
        w.WriteStartElement("t", "Constant", Types);
        w.WriteAttributeString("Value", marker);
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteStartElement("t", "IsLessThan", Types);
        w.WriteStartElement("t", "FieldURI", Types);
        w.WriteAttributeString("FieldURI", "item:DateTimeCreated");
        w.WriteEndElement();
        w.WriteStartElement("t", "FieldURIOrConstant", Types);
        w.WriteStartElement("t", "Constant", Types);
        w.WriteAttributeString("Value", Utc(createdBeforeUtc));
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteStartElement("m", "ParentFolderIds", Messages);
        w.WriteStartElement("t", "DistinguishedFolderId", Types);
        w.WriteAttributeString("Id", "drafts");
        w.WriteStartElement("t", "Mailbox", Types);
        w.WriteElementString("t", "EmailAddress", Types, mailbox);
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    });

    private static void DraftField(XmlWriter w)
    {
        w.WriteStartElement("t", "ExtendedFieldURI", Types);
        w.WriteAttributeString("PropertySetId", PropertySetId);
        w.WriteAttributeString("PropertyName", DraftProperty);
        w.WriteAttributeString("PropertyType", "String");
        w.WriteEndElement();
    }

    private static void SetField(XmlWriter w, string fieldUri, Action value)
    {
        w.WriteStartElement("t", "SetItemField", Types);
        w.WriteStartElement("t", "FieldURI", Types);
        w.WriteAttributeString("FieldURI", fieldUri);
        w.WriteEndElement();
        w.WriteStartElement("t", "CalendarItem", Types);
        value();
        w.WriteEndElement();
        w.WriteEndElement();
    }

    private static void Zone(XmlWriter w, string element, string zone)
    {
        w.WriteStartElement("t", element, Types);
        w.WriteAttributeString("Id", zone);
        w.WriteEndElement();
    }

    /// <summary>FindItem on the hidden property: the appointment made for this reservation, if any (idempotency).</summary>
    public static string FindByReservation(Guid reservationId, string mailbox) => Envelope(w =>
    {
        w.WriteStartElement("m", "FindItem", Messages);
        w.WriteAttributeString("Traversal", "Shallow");
        w.WriteStartElement("m", "ItemShape", Messages);
        w.WriteElementString("t", "BaseShape", Types, "IdOnly");
        w.WriteEndElement();
        w.WriteStartElement("m", "IndexedPageItemView", Messages);
        w.WriteAttributeString("MaxEntriesReturned", "5");
        w.WriteAttributeString("Offset", "0");
        w.WriteAttributeString("BasePoint", "Beginning");
        w.WriteEndElement();
        w.WriteStartElement("m", "Restriction", Messages);
        w.WriteStartElement("t", "IsEqualTo", Types);
        ReservationField(w);
        w.WriteStartElement("t", "FieldURIOrConstant", Types);
        w.WriteStartElement("t", "Constant", Types);
        w.WriteAttributeString("Value", reservationId.ToString("D"));
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteStartElement("m", "ParentFolderIds", Messages);
        CalendarOf(w, mailbox);
        w.WriteEndElement();
        w.WriteEndElement();
    });

    private static void CalendarOf(XmlWriter w, string mailbox)
    {
        w.WriteStartElement("t", "DistinguishedFolderId", Types);
        w.WriteAttributeString("Id", "calendar");
        w.WriteStartElement("t", "Mailbox", Types);
        w.WriteElementString("t", "EmailAddress", Types, mailbox);
        w.WriteEndElement();
        w.WriteEndElement();
    }

    private static void ReservationField(XmlWriter w)
    {
        w.WriteStartElement("t", "ExtendedFieldURI", Types);
        w.WriteAttributeString("PropertySetId", PropertySetId);
        w.WriteAttributeString("PropertyName", ReservationProperty);
        w.WriteAttributeString("PropertyType", "String");
        w.WriteEndElement();
    }

    private static string Utc(DateTime t) =>
        DateTime.SpecifyKind(t, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>EWS wants a Windows time zone id; the setting may hold an IANA id (such as Europe/Amsterdam).</summary>
    public static string WindowsZoneId(string id) =>
        TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var windows) ? windows : id;

    private static string Envelope(Action<XmlWriter> body)
    {
        using var ms = new MemoryStream();
        // Line breaks in text (the body) always as CRLF, whatever platform the app runs on.
        using (var w = XmlWriter.Create(ms, new XmlWriterSettings
               { Encoding = new UTF8Encoding(false), Indent = false, NewLineChars = "\r\n", NewLineHandling = NewLineHandling.Replace }))
        {
            w.WriteStartDocument();
            w.WriteStartElement("soap", "Envelope", Soap);
            w.WriteAttributeString("xmlns", "t", null, Types);
            w.WriteAttributeString("xmlns", "m", null, Messages);
            w.WriteStartElement("soap", "Header", Soap);
            w.WriteStartElement("t", "RequestServerVersion", Types);
            w.WriteAttributeString("Version", ServerVersion);
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteStartElement("soap", "Body", Soap);
            body(w);
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndDocument();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>Reader settings for every EWS answer: no DTD, no external resolving, limited size.</summary>
    public static XmlReaderSettings SafeReaderSettings() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = MaxResponseBytes,
        MaxCharactersFromEntities = 1024,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true
    };

    /// <summary>Reads the first response message (ResponseClass, ResponseCode, MessageText) or a SOAP fault.</summary>
    public static EwsParsed Parse(string xml)
    {
        string? responseClass = null, code = null, text = null, fault = null, faultCode = null, itemId = null, changeKey = null;
        int? backOff = null;
        List<EwsResolution>? resolutions = null;
        List<string>? itemIds = null;
        try
        {
            using var r = XmlReader.Create(new StringReader(xml), SafeReaderSettings());
            r.Read();
            while (!r.EOF)
            {
                // ReadElementContentAsString already moves to the next node, so only Read() when nothing was consumed.
                if (r.NodeType != XmlNodeType.Element) { r.Read(); continue; }
                if (responseClass == null && r.NamespaceURI == Messages && r.LocalName.EndsWith("ResponseMessage", StringComparison.Ordinal)
                    && r.GetAttribute("ResponseClass") is { } rc)
                {
                    responseClass = rc;
                    r.Read();
                }
                else if (r.LocalName == "Resolution" && r.NamespaceURI == Types)
                {
                    (resolutions ??= new()).Add(ReadResolution(r));
                    r.Read();
                }
                else if (r.LocalName == "ItemId" && r.NamespaceURI == Types)
                {
                    if (r.GetAttribute("Id") is { Length: > 0 } each) (itemIds ??= new()).Add(each);
                    if (itemId == null)
                    {
                        itemId = r.GetAttribute("Id");
                        changeKey = r.GetAttribute("ChangeKey");
                    }
                    r.Read();
                }
                else if (r.LocalName == "ResponseCode" && code == null && faultCode == null)
                {
                    var value = r.ReadElementContentAsString().Trim();
                    if (fault != null || responseClass == null) faultCode = value; else code = value;
                }
                // "Message" of a SOAP fault, never t:Message (the item of a mail).
                else if ((r.LocalName == "MessageText" || (r.LocalName == "Message" && r.NamespaceURI != Types)) && text == null) text = r.ReadElementContentAsString().Trim();
                // ErrorServerBusy: <t:Value Name="BackOffMilliseconds"> in MessageXml.
                else if (r.LocalName == "Value" && r.GetAttribute("Name") == "BackOffMilliseconds" && backOff == null)
                    backOff = int.TryParse(r.ReadElementContentAsString().Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var ms) ? ms : null;
                else if (r.LocalName == "faultstring" && fault == null) fault = r.ReadElementContentAsString().Trim();
                else r.Read();
            }
        }
        catch (XmlException e)
        {
            return new EwsParsed(false, Problem: e.Message);
        }
        if (fault != null) return new EwsParsed(true, null, faultCode, text, fault, BackOffMilliseconds: backOff);
        if (responseClass == null) return new EwsParsed(false, Problem: "no response message");
        return new EwsParsed(true, responseClass, code ?? faultCode, text, ItemId: itemId, ChangeKey: changeKey, Resolutions: resolutions, BackOffMilliseconds: backOff,
            ItemIds: itemIds);
    }

    /// <summary>Reads one t:Resolution: only EmailAddress, RoutingType and MailboxType of its t:Mailbox. Leaves the reader on its end.</summary>
    private static EwsResolution ReadResolution(XmlReader outer)
    {
        string? email = null, routing = null, type = null;
        using var r = outer.ReadSubtree();
        var inMailbox = false;
        r.Read();
        while (!r.EOF)
        {
            if (r.NodeType == XmlNodeType.Element && r.NamespaceURI == Types && r.LocalName == "Mailbox") { inMailbox = true; r.Read(); }
            else if (r.NodeType == XmlNodeType.EndElement && r.NamespaceURI == Types && r.LocalName == "Mailbox") { inMailbox = false; r.Read(); }
            else if (inMailbox && r.NodeType == XmlNodeType.Element && r.NamespaceURI == Types && r.LocalName == "EmailAddress" && email == null)
                email = r.ReadElementContentAsString().Trim();
            else if (inMailbox && r.NodeType == XmlNodeType.Element && r.NamespaceURI == Types && r.LocalName == "RoutingType" && routing == null)
                routing = r.ReadElementContentAsString().Trim();
            else if (inMailbox && r.NodeType == XmlNodeType.Element && r.NamespaceURI == Types && r.LocalName == "MailboxType" && type == null)
                type = r.ReadElementContentAsString().Trim();
            else r.Read();
        }
        return new EwsResolution(email ?? "", routing, type);
    }
}
