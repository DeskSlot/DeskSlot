using System.Text.Json.Nodes;

namespace DeskSlot.Core;

// The audit lines of services, their access rules and personal exceptions.

public static partial class AuditKeys
{
    public const string ServiceCreated = "service.created";
    public const string ServiceChanged = "service.changed";
    public const string ServiceCopied = "service.copied";
    public const string ServiceTextsChanged = "service.texts-changed";
    public const string ServiceArchived = "service.archived";
    public const string ServiceRestored = "service.restored";
    public const string ServiceDeleted = "service.deleted";
    public const string ServiceOrderChanged = "service.order-changed";
    public const string ServiceAccessChanged = "service.access-changed";
    public const string ServiceAssetTypesChanged = "service.asset-types-changed";
    public const string AccessUndecided = "access.undecided";
    public const string ExceptionAdded = "exception.added";
    public const string ExceptionChanged = "exception.changed";
    public const string ExceptionDeleted = "exception.deleted";
    public const string ExceptionExpired = "exception.expired";
    public const string ExceptionLinked = "exception.linked";
}

/// <summary>Which texts of a service changed.</summary>
public static class AuditServiceTexts
{
    public const string Instructions = "instructions";
    public const string AppointmentText = "appointment-text";
}

public static partial class AuditEvents
{
    /// <summary>The largest stored access rules of one line: above it only the numbers of rules.</summary>
    public const int MaxRulesJson = 8 * 1024;

    private static (string, object?)[] Service(string label, bool active, DateOnly? from, DateOnly? until) =>
        new (string, object?)[] { ("service", label), ("active", active), ("from", from), ("until", until) };

    public static AuditEvent ServiceCreated(string label, bool active, DateOnly? from, DateOnly? until) =>
        AuditEvent.Of(AuditKeys.ServiceCreated, Service(label, active, from, until));
    public static AuditEvent ServiceChanged(string label, bool active, DateOnly? from, DateOnly? until) =>
        AuditEvent.Of(AuditKeys.ServiceChanged, Service(label, active, from, until));
    public static AuditEvent ServiceCopied(string label, bool active, DateOnly? from, DateOnly? until, string sourceName, int sourceId) =>
        AuditEvent.Of(AuditKeys.ServiceCopied, Service(label, active, from, until).Append(("sourceName", sourceName)).Append(("sourceId", sourceId)).ToArray());
    public static AuditEvent ServiceTextsChanged(string label, IEnumerable<string> fields) =>
        AuditEvent.Of(AuditKeys.ServiceTextsChanged, ("service", label), ("fields", fields.ToList()));
    public static AuditEvent ServiceArchived(string label, int future) => AuditEvent.Of(AuditKeys.ServiceArchived, ("service", label), ("future", future));
    public static AuditEvent ServiceRestored(string label) => AuditEvent.Of(AuditKeys.ServiceRestored, ("service", label));
    public static AuditEvent ServiceDeleted(string label, ServiceDeleteCounts c) => AuditEvent.Of(AuditKeys.ServiceDeleted, ("service", label),
        ("counts", new JsonObject
        {
            ["reservations"] = c.Reservations, ["cancelled"] = c.Cancelled, ["attended"] = c.Attended, ["noShow"] = c.NoShow,
            ["unregistered"] = c.Unregistered, ["pastBooked"] = c.PastBooked, ["calendarRows"] = c.CalendarRows, ["reminders"] = c.Reminders,
            ["invitations"] = c.Invitations, ["holds"] = c.Holds, ["accessRules"] = c.AccessRules, ["personalExceptions"] = c.PersonalExceptions
        }));
    public static AuditEvent ServiceOrderChanged(IEnumerable<int> ids) => AuditEvent.Of(AuditKeys.ServiceOrderChanged, ("order", ids.ToList()));

    /// <summary>The rules before and after, as data; when they do not fit in <see cref="MaxRulesJson"/>, only the numbers.</summary>
    public static AuditEvent ServiceAccessChanged(string label, IReadOnlyList<ServiceAccessRule> before, bool showBefore, IReadOnlyList<ServiceAccessRule> after, bool showAfter)
    {
        var full = AuditEvent.Of(AuditKeys.ServiceAccessChanged, ("service", label), ("old", Rules(before, showBefore)), ("new", Rules(after, showAfter)));
        return full.Details.Length <= MaxRulesJson ? full
            : AuditEvent.Of(AuditKeys.ServiceAccessChanged, ("service", label), ("oldRules", before.Count), ("newRules", after.Count));
    }

    private static JsonObject Rules(IReadOnlyList<ServiceAccessRule> rules, bool show) => new()
    {
        ["show"] = show,
        ["rules"] = new JsonArray(rules.Select(r => (JsonNode?)new JsonObject
        {
            ["kind"] = r.Kind.ToString(), ["order"] = r.SortOrder,
            ["conditions"] = new JsonArray(r.Conditions.Select(c => (JsonNode?)new JsonObject
            {
                ["order"] = c.SortOrder, ["attribute"] = c.Attribute, ["operator"] = c.Operator.ToString(),
                ["values"] = new JsonArray(c.Values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray())
            }).ToArray())
        }).ToArray())
    };

    public static AuditEvent AccessUndecided(string label, bool unavailable, IEnumerable<string> attributes) =>
        AuditEvent.Of(AuditKeys.AccessUndecided, ("service", label), ("unavailable", unavailable), ("attributes", attributes.ToList()));

    private static (string, object?)[] Exception(string label, PersonalAccessKind kind, string person, DateOnly? end) =>
        new (string, object?)[] { ("service", label), ("kind", kind), ("person", person), ("end", end) };

    public static AuditEvent ExceptionAdded(string label, PersonalAccessKind kind, string person, DateOnly? end) => AuditEvent.Of(AuditKeys.ExceptionAdded, Exception(label, kind, person, end));
    public static AuditEvent ExceptionDeleted(string label, PersonalAccessKind kind, string person, DateOnly? end) => AuditEvent.Of(AuditKeys.ExceptionDeleted, Exception(label, kind, person, end));
    public static AuditEvent ExceptionExpired(string label, PersonalAccessKind kind, string person, DateOnly? end) => AuditEvent.Of(AuditKeys.ExceptionExpired, Exception(label, kind, person, end));
    public static AuditEvent ExceptionLinked(string label, PersonalAccessKind kind, string person, DateOnly? end) => AuditEvent.Of(AuditKeys.ExceptionLinked, Exception(label, kind, person, end));
    public static AuditEvent ExceptionChanged(string label, string person, PersonalAccessKind oldKind, DateOnly? oldEnd, PersonalAccessKind kind, DateOnly? end) =>
        AuditEvent.Of(AuditKeys.ExceptionChanged, ("service", label), ("person", person), ("oldKind", oldKind), ("oldEnd", oldEnd), ("kind", kind), ("end", end));
    /// <summary>Only the remark changed (the remark itself is never in the audit log).</summary>
    /// <summary>The Soorten of a service: names and dates, and "Ook tonen als een gecombineerde dienst past".</summary>
    public static AuditEvent ServiceAssetTypesChanged(string label, IReadOnlyList<ServiceAssetType> before, bool showBefore, IReadOnlyList<ServiceAssetType> after, bool showAfter)
    {
        static JsonObject Of(IReadOnlyList<ServiceAssetType> types, bool show) => new()
        {
            ["types"] = new JsonArray(types.OrderBy(t => t.SortOrder).Select(t => (JsonNode?)new JsonObject
            {
                ["name"] = t.TemplateName, ["from"] = AuditEvent.Node(t.PurchasedFrom), ["until"] = AuditEvent.Node(t.PurchasedUntil)
            }).ToArray()),
            ["show"] = show
        };
        return AuditEvent.Of(AuditKeys.ServiceAssetTypesChanged, ("service", label), ("old", Of(before, showBefore)), ("new", Of(after, showAfter)));
    }

    public static AuditEvent ExceptionRemarkChanged(string label, string person, PersonalAccessKind kind, DateOnly? end) =>
        AuditEvent.Of(AuditKeys.ExceptionChanged, ("service", label), ("person", person), ("kind", kind), ("end", end), ("remarkOnly", true));
}

public static partial class AuditTexts
{
    public const string ServiceCreatedText = "dienst aangemaakt";
    public const string ServiceChangedText = "dienst gewijzigd";
    public const string ServiceCopiedText = "dienst aangemaakt als kopie";
    public const string ServiceTextsChangedText = "tekst van een dienst gewijzigd";
    public const string ServiceArchivedText = "dienst gearchiveerd";
    public const string ServiceRestoredText = "dienst teruggezet";
    public const string ServiceDeletedText = "dienst verwijderd";
    public const string ServiceOrderChangedText = "volgorde van de diensten gewijzigd";
    public const string ServiceAccessChangedText = "toegangsregels van dienst gewijzigd";
    public const string ServiceAssetTypesChangedText = "Soorten (TOPdesk) van dienst gewijzigd";
    public const string AssetTypeUntil = "{0} tot en met {1}";
    public const string AssetTypeFromUntil = "{0} van {1} tot en met {2}";
    public const string AssetTypesNone = "geen Soorten";
    public const string AssetTypesShow = "ook tonen als een gecombineerde dienst past";
    public const string AccessUndecidedText = "toegang tot dienst niet vast te stellen";
    public const string ExceptionAddedText = "persoonlijke uitzondering toegevoegd";
    public const string ExceptionChangedText = "persoonlijke uitzondering gewijzigd";
    public const string ExceptionDeletedText = "persoonlijke uitzondering verwijderd";
    public const string ExceptionExpiredText = "persoonlijke uitzondering verlopen";
    public const string ExceptionLinkedText = "persoonlijke uitzondering gekoppeld aan gebruiker";

    /// <summary>{0} = label, {1} = active (True/False, as it always was), {2} = visible from, {3} = visible until.</summary>
    public const string ServiceDetails = "{0}; actief={1}; zichtbaar={2}..{3}";
    public const string CopyDetails = "{0}; kopie van: {1} (id {2})";
    public const string TextsDetails = "{0}: {1}";
    public const string FieldInstructions = "instructies";
    public const string FieldAppointmentText = "tekst van de afspraak";
    public const string ArchivedOne = "{0}; 1 toekomstige afspraak blijft staan";
    public const string Archived = "{0}; {1} toekomstige afspraken blijven staan";
    public const string DeletedDetails = "{0}; afspraken verwijderd: {1} (geannuleerd {2}, verschenen {3}, niet verschenen {4}, niet geregistreerd {5}, voorbij zonder registratie {6}); rijen van de agenda-koppeling: {7}; herinneringen: {8}; uitnodigingen: {9}; vastgehouden tijden: {10}; toegangsregels: {11}; persoonlijke uitzonderingen: {12}";
    public const string RulesDetails = "{0}: {1} → {2}";
    public const string RulesHide = "zonder toegang: verbergen";
    public const string RulesShow = "zonder toegang: tonen met uitleg";
    /// <summary>Only when the rules were too large to store: {0} = label, {1} and {2} = numbers of rules.</summary>
    public const string RulesTooLarge = "{0}: {1} regels → {2} regels (te veel regels om hier te tonen)";
    public const int RulesTextMaxLength = 4000;
    public const string UndecidedDetails = "{0}: ontbrekend kenmerk: {1}";
    public const string UnavailableDetails = "{0}: bron niet bereikbaar voor kenmerk: {1}";
    public const string ExceptionDetails = "{0}: {1} voor {2} ({3})";
    public const string ExceptionChangedDetails = "{0}: {1}: {2} → {3}";
    public const string ExceptionRemarkOnly = "{0}: {1}: {2}; alleen de opmerking gewijzigd";
    public const string NoEnd = "geen einddatum";
    public const string Until = "tot en met {0}";

    private static string ServiceText(AuditParams p) => F(ServiceDetails, p.S("service"), p.B("active") ? "True" : "False", p.OptS("from") ?? "", p.OptS("until") ?? "");

    private static string End(AuditParams p, string name) => p.OptS(name) is { } d ? F(Until, d) : NoEnd;
    private static string ExceptionKind(AuditParams p, string name) => PersonalAccessTexts.KindName(Enum.Parse<PersonalAccessKind>(p.S(name)));
    private static string ExceptionText(AuditParams p) => F(ExceptionDetails, p.S("service"), ExceptionKind(p, "kind"), p.S("person"), End(p, "end"));

    private static string RulesText(JsonNode n)
    {
        var o = n.AsObject();
        var rules = o["rules"]!.AsArray().Select(r => new ServiceAccessRule
        {
            Kind = Enum.Parse<AccessRuleKind>(r!["kind"]!.GetValue<string>()), SortOrder = r["order"]!.GetValue<int>(),
            Conditions = r["conditions"]!.AsArray().Select(c => new ServiceAccessCondition
            {
                SortOrder = c!["order"]!.GetValue<int>(), Attribute = c["attribute"]!.GetValue<string>(),
                Operator = Enum.Parse<AccessOperator>(c["operator"]!.GetValue<string>()), Values = Strings(c["values"]).ToList()
            }).ToList()
        }).ToList();
        return AccessSummary.Describe(rules) + " (" + (o["show"]!.GetValue<bool>() ? RulesShow : RulesHide) + ")";
    }

    private static string AssetTypesText(JsonNode n)
    {
        var o = n.AsObject();
        var types = o["types"]!.AsArray().Select(t =>
        {
            var name = t!["name"]!.GetValue<string>();
            var until = t["until"]!.GetValue<string>();
            return t["from"] is { } from ? F(AssetTypeFromUntil, name, from.GetValue<string>(), until) : F(AssetTypeUntil, name, until);
        }).ToList();
        var text = types.Count == 0 ? AssetTypesNone : string.Join("; ", types);
        return o["show"]!.GetValue<bool>() ? text + " (" + AssetTypesShow + ")" : text;
    }

    private static void AreaServices(Dictionary<string, Kind> d)
    {
        d[AuditKeys.ServiceAssetTypesChanged] = K(ServiceAssetTypesChangedText, p => F(RulesDetails, p.S("service"), AssetTypesText(p.Node("old")), AssetTypesText(p.Node("new"))));
        d[AuditKeys.ServiceCreated] = K(ServiceCreatedText, ServiceText);
        d[AuditKeys.ServiceChanged] = K(ServiceChangedText, ServiceText);
        d[AuditKeys.ServiceCopied] = K(ServiceCopiedText, p => F(CopyDetails, ServiceText(p), p.S("sourceName"), p.I("sourceId")));
        d[AuditKeys.ServiceTextsChanged] = K(ServiceTextsChangedText, p => F(TextsDetails, p.S("service"),
            string.Join(", ", p.List("fields").Select(f => f == AuditServiceTexts.Instructions ? FieldInstructions : f == AuditServiceTexts.AppointmentText ? FieldAppointmentText : f))));
        d[AuditKeys.ServiceArchived] = K(ServiceArchivedText, p => F(Plural.Pick(p.I("future"), ArchivedOne, Archived), p.S("service"), p.I("future")));
        d[AuditKeys.ServiceRestored] = K(ServiceRestoredText, p => p.S("service"));
        d[AuditKeys.ServiceDeleted] = K(ServiceDeletedText, p =>
        {
            var c = p.Node("counts").AsObject();
            int N(string k) => c[k]!.GetValue<int>();
            return F(DeletedDetails, p.S("service"), N("reservations"), N("cancelled"), N("attended"), N("noShow"), N("unregistered"), N("pastBooked"),
                N("calendarRows"), N("reminders"), N("invitations"), N("holds"), N("accessRules"), N("personalExceptions"));
        });
        d[AuditKeys.ServiceOrderChanged] = K(ServiceOrderChangedText, p => string.Join(",", p.List("order")));
        d[AuditKeys.ServiceAccessChanged] = K(ServiceAccessChangedText, p =>
        {
            if (!p.Has("old")) return F(RulesTooLarge, p.S("service"), p.I("oldRules"), p.I("newRules"));
            var text = F(RulesDetails, p.S("service"), RulesText(p.Node("old")), RulesText(p.Node("new")));
            return text.Length <= RulesTextMaxLength ? text : text[..(RulesTextMaxLength - 1)] + "…";
        });
        d[AuditKeys.AccessUndecided] = K(AccessUndecidedText, p => F(p.B("unavailable") ? UnavailableDetails : UndecidedDetails, p.S("service"),
            string.Join(", ", p.List("attributes").Select(ServiceAccessTexts.AttributeName))));
        d[AuditKeys.ExceptionAdded] = K(ExceptionAddedText, ExceptionText);
        d[AuditKeys.ExceptionDeleted] = K(ExceptionDeletedText, ExceptionText);
        d[AuditKeys.ExceptionExpired] = K(ExceptionExpiredText, ExceptionText);
        d[AuditKeys.ExceptionLinked] = K(ExceptionLinkedText, ExceptionText);
        d[AuditKeys.ExceptionChanged] = K(ExceptionChangedText, p => p.Has("remarkOnly")
            ? F(ExceptionRemarkOnly, p.S("service"), p.S("person"), ExceptionKind(p, "kind") + ", " + End(p, "end"))
            : F(ExceptionChangedDetails, p.S("service"), p.S("person"), ExceptionKind(p, "oldKind") + ", " + End(p, "oldEnd"), ExceptionKind(p, "kind") + ", " + End(p, "end")));
    }
}
