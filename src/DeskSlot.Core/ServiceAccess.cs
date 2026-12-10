namespace DeskSlot.Core;

// Access rules per service. Per service a list of allow rules and a list of exclude
// rules; a rule is one or more conditions that must all hold (AND); a condition is an attribute, an operator and one
// or more values. No database and no ASP.NET here, so the evaluation is tested on its own.

public enum AccessRuleKind { Allow = 0, Exclude = 1 }

public enum AccessOperator { Is, IsNot, IsOneOf, IsNoneOf, StartsWith, NotStartsWith }

/// <summary>One rule of a service, stored in ServiceAccessRules.</summary>
public class ServiceAccessRule
{
    public int Id { get; set; }
    public int ServiceId { get; set; }
    public AccessRuleKind Kind { get; set; }
    /// <summary>Order within its kind (1, 2, ...): the number the admin sees ("toelatingsregel 2").</summary>
    public int SortOrder { get; set; }
    public List<ServiceAccessCondition> Conditions { get; set; } = new();
}

/// <summary>One condition of a rule, stored in ServiceAccessConditions. Values as a JSON list in one text column.</summary>
public class ServiceAccessCondition
{
    public int Id { get; set; }
    public int RuleId { get; set; }
    public int SortOrder { get; set; }
    /// <summary>A key from AccessAttributes (neutral text, so another source can add attributes later).</summary>
    public string Attribute { get; set; } = "";
    public AccessOperator Operator { get; set; }
    public List<string> Values { get; set; } = new();
}

/// <summary>The attributes a rule can use. Now only from the sign-in (Users); later perhaps from TOPdesk (device type, purchase date).</summary>
public static class AccessAttributes
{
    public const string Organization = "organization";
    public const string Department = "department";
    public static readonly string[] All = { Organization, Department };
    public static bool IsKnown(string? key) => All.Contains(key);
}

/// <summary>The operators as text in the API (English, like all names in the code) and their rules.</summary>
public static class AccessOperators
{
    private static readonly Dictionary<string, AccessOperator> ByKey = new(StringComparer.Ordinal)
    {
        ["is"] = AccessOperator.Is, ["isNot"] = AccessOperator.IsNot, ["isOneOf"] = AccessOperator.IsOneOf,
        ["isNoneOf"] = AccessOperator.IsNoneOf, ["startsWith"] = AccessOperator.StartsWith, ["notStartsWith"] = AccessOperator.NotStartsWith
    };

    public static IEnumerable<string> Keys => ByKey.Keys;
    public static bool TryParse(string? key, out AccessOperator op) => ByKey.TryGetValue(key ?? "", out op);
    public static string Key(AccessOperator op) => ByKey.First(p => p.Value == op).Key;

    /// <summary>"is een van" and "is geen van" take a list; the others exactly one value.</summary>
    public static bool TakesList(AccessOperator op) => op is AccessOperator.IsOneOf or AccessOperator.IsNoneOf;
}

/// <summary>
/// Who asks: the user key and the attributes from the sign-in. A source (IUserAttributeSource) turns this into the
/// attribute values a rule needs.
/// </summary>
public sealed record AccessSubject(string UserKey, string? Organization, string? Department);

public enum AttributeState { Known, Missing, Unavailable }

/// <summary>An attribute of a user: known (with its value, trimmed), missing (empty) or unavailable (the source could not be reached).</summary>
public readonly record struct AttributeValue(AttributeState State, string Value = "")
{
    public static AttributeValue Of(string? value) =>
        string.IsNullOrWhiteSpace(value) ? new(AttributeState.Missing) : new(AttributeState.Known, value.Trim());
    public static readonly AttributeValue Unavailable = new(AttributeState.Unavailable);
}

/// <summary>
/// Where the attributes come from, behind a neutral interface. Now only the sign-in
/// (ProfileAttributeSource). A later source (for example TOPdesk) that cannot be reached returns Unavailable, and one
/// that knows nothing about the user returns Missing: in both cases the rule cannot be decided, so no access, with an
/// explanation (fail closed).
/// </summary>
public interface IUserAttributeSource
{
    Task<IReadOnlyDictionary<string, AttributeValue>> GetAsync(AccessSubject subject, IReadOnlyCollection<string> attributes, CancellationToken ct = default);
}

/// <summary>Organisation and department as received at sign-in (kept in Users; for a test user from the test cookies).</summary>
public sealed class ProfileAttributeSource : IUserAttributeSource
{
    public Task<IReadOnlyDictionary<string, AttributeValue>> GetAsync(AccessSubject subject, IReadOnlyCollection<string> attributes, CancellationToken ct = default)
    {
        var result = new Dictionary<string, AttributeValue>();
        foreach (var a in attributes)
            result[a] = a switch
            {
                AccessAttributes.Organization => AttributeValue.Of(subject.Organization),
                AccessAttributes.Department => AttributeValue.Of(subject.Department),
                _ => AttributeValue.Unavailable   // no source knows this attribute
            };
        return Task.FromResult<IReadOnlyDictionary<string, AttributeValue>>(result);
    }
}

/// <summary>Three values: a rule holds, does not hold, or cannot be decided because an attribute is missing.</summary>
public enum Truth { False, True, Unknown }

public enum AccessReason
{
    /// <summary>No rules at all: everyone.</summary>
    NoRules,
    /// <summary>No allow rules and no exclude rule holds.</summary>
    NoAllowRules,
    /// <summary>This allow rule holds and no exclude rule holds.</summary>
    AllowedByRule,
    /// <summary>This exclude rule holds (an exclude rule always wins).</summary>
    Excluded,
    /// <summary>There are allow rules and none of them holds (each is certainly false).</summary>
    NotAllowed,
    /// <summary>The outcome depends on a missing (or unavailable) attribute.</summary>
    Undecided,
    /// <summary>A personal exception "always allow": the rules are not looked at.</summary>
    PersonalAllow,
    /// <summary>A personal exception "always refuse": the rules are not looked at.</summary>
    PersonalDeny
}

/// <summary>
/// The outcome for one user and one service. Rule: the kind and number (1, 2, ...) of the deciding rule, if any.
/// Missing: the attributes whose absence made it undecided (only for Undecided). Unavailable: one of them came from a
/// source that could not be reached. Personal: the deciding personal exception (PersonalAllow, PersonalDeny).
/// </summary>
public sealed record AccessDecision(bool Allowed, AccessReason Reason, AccessRuleKind? RuleKind = null, int? RuleNumber = null,
    IReadOnlyList<string>? Missing = null, bool Unavailable = false, PersonalAccess? Personal = null)
{
    public static readonly AccessDecision Everyone = new(true, AccessReason.NoRules);
    public IReadOnlyList<string> MissingAttributes => Missing ?? Array.Empty<string>();
}

/// <summary>
/// The one evaluation of the rules of a service. Order:
/// (0) layer 1, an active personal exception: "always allow" or "always refuse", before everything below and
///     without looking at the rules or the attributes (so it also applies when an attribute is missing);
/// (1) an exclude rule that holds: refused (it always wins);
/// (2) allow rules: none means everyone; otherwise one that holds is enough (OR between rules, AND within a rule);
///     are all of them certainly false: refused, "not allowed" (completing data would not help);
/// (3) an exclude rule that cannot be decided: refused, undecided (fail closed);
/// (4) no allow rule holds but one cannot be decided: refused, undecided;
/// (5) otherwise allowed.
/// Within a rule (AND): a false condition makes the rule false, even when another attribute is missing (three-valued);
/// all true makes it true; otherwise unknown.
/// </summary>
public static class AccessEvaluator
{
    public const string DefaultSeparator = "/";

    /// <summary>The attributes these rules use (to ask the source only for those).</summary>
    public static IReadOnlyCollection<string> Needed(IEnumerable<ServiceAccessRule> rules) =>
        rules.SelectMany(r => r.Conditions).Select(c => c.Attribute).Distinct().ToList();

    /// <summary>Step 0 and then the rules. personal: the active exception of this user for this service, or null.</summary>
    public static AccessDecision Evaluate(IReadOnlyList<ServiceAccessRule> rules, PersonalAccess? personal, IReadOnlyDictionary<string, AttributeValue> who, string separator) =>
        personal is null ? Evaluate(rules, who, separator)
            : personal.Kind == PersonalAccessKind.Allow ? new(true, AccessReason.PersonalAllow, Personal: personal)
            : new(false, AccessReason.PersonalDeny, Personal: personal);

    /// <summary>The rules only (steps 1 to 5).</summary>
    public static AccessDecision Evaluate(IReadOnlyList<ServiceAccessRule> rules, IReadOnlyDictionary<string, AttributeValue> who, string separator)
    {
        if (rules.Count == 0) return AccessDecision.Everyone;
        var excludes = Ordered(rules, AccessRuleKind.Exclude);
        var allows = Ordered(rules, AccessRuleKind.Allow);
        var exclude = excludes.Select((r, i) => (Number: i + 1, Result: Rule(r, who, separator))).ToList();
        var allow = allows.Select((r, i) => (Number: i + 1, Result: Rule(r, who, separator))).ToList();

        if (exclude.FirstOrDefault(x => x.Result.Truth == Truth.True) is { Number: > 0 } hit)
            return new(false, AccessReason.Excluded, AccessRuleKind.Exclude, hit.Number);

        if (allow.Count > 0 && allow.All(x => x.Result.Truth == Truth.False))
            return new(false, AccessReason.NotAllowed);

        var undecidedExclude = exclude.Where(x => x.Result.Truth == Truth.Unknown).ToList();
        var firstAllow = allow.FirstOrDefault(x => x.Result.Truth == Truth.True);
        var undecided = undecidedExclude.Select(x => x.Result).ToList();
        if (allow.Count > 0 && firstAllow.Number == 0)
            undecided.AddRange(allow.Where(x => x.Result.Truth == Truth.Unknown).Select(x => x.Result));
        if (undecided.Count > 0)
        {
            var first = undecidedExclude.Count > 0 ? (AccessRuleKind.Exclude, undecidedExclude[0].Number)
                : (AccessRuleKind.Allow, allow.First(x => x.Result.Truth == Truth.Unknown).Number);
            var missing = undecided.SelectMany(u => u.Missing).Distinct().OrderBy(a => Array.IndexOf(AccessAttributes.All, a)).ToList();
            return new(false, AccessReason.Undecided, first.Item1, first.Item2, missing, undecided.Any(u => u.Unavailable));
        }

        return allow.Count == 0
            ? new(true, AccessReason.NoAllowRules)
            : new(true, AccessReason.AllowedByRule, AccessRuleKind.Allow, firstAllow.Number);
    }

    private static List<ServiceAccessRule> Ordered(IEnumerable<ServiceAccessRule> rules, AccessRuleKind kind) =>
        rules.Where(r => r.Kind == kind).OrderBy(r => r.SortOrder).ThenBy(r => r.Id).ToList();

    private sealed record RuleResult(Truth Truth, List<string> Missing, bool Unavailable);

    private static RuleResult Rule(ServiceAccessRule rule, IReadOnlyDictionary<string, AttributeValue> who, string separator)
    {
        var missing = new List<string>();
        var unavailable = false;
        var anyUnknown = false;
        foreach (var c in rule.Conditions)
        {
            var value = who.TryGetValue(c.Attribute, out var v) ? v : AttributeValue.Unavailable;
            if (value.State != AttributeState.Known)
            {
                anyUnknown = true;
                missing.Add(c.Attribute);
                unavailable |= value.State == AttributeState.Unavailable;
                continue;
            }
            if (!Condition(c.Operator, value.Value, c.Values, separator)) return new(Truth.False, new(), false);
        }
        return anyUnknown ? new(Truth.Unknown, missing.Distinct().ToList(), unavailable) : new(Truth.True, missing, false);
    }

    /// <summary>One condition on a known value. Compared ignoring case, after trimming spaces.</summary>
    public static bool Condition(AccessOperator op, string actual, IReadOnlyCollection<string> values, string separator)
    {
        var a = actual.Trim();
        bool Eq(string v) => string.Equals(a, v.Trim(), StringComparison.OrdinalIgnoreCase);
        bool Starts(string v) => StartsWithSegment(a, v, separator);
        return op switch
        {
            AccessOperator.Is or AccessOperator.IsOneOf => values.Any(Eq),
            AccessOperator.IsNot or AccessOperator.IsNoneOf => !values.Any(Eq),
            AccessOperator.StartsWith => values.Any(Starts),
            AccessOperator.NotStartsWith => !values.Any(Starts),
            _ => false
        };
    }

    /// <summary>
    /// "Begins with" on the border of the separator: OD matches OD and OD/TH, not ODX. A separator at the end of the
    /// value is ignored (OD/ is the same as OD). Without a usable separator only an exact match counts.
    /// </summary>
    public static bool StartsWithSegment(string actual, string value, string separator)
    {
        var a = actual.Trim();
        var v = value.Trim();
        if (separator.Length > 0)
            while (v.EndsWith(separator, StringComparison.OrdinalIgnoreCase)) v = v[..^separator.Length].TrimEnd();
        if (v.Length == 0) return false;
        if (string.Equals(a, v, StringComparison.OrdinalIgnoreCase)) return true;
        return separator.Length > 0 && a.StartsWith(v + separator, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Limits on the rules of one service, against mistakes and misuse.</summary>
public static class AccessRuleLimits
{
    public const int MaxRules = 20;   // allow and exclude together
    public const int MaxConditions = 10;
    public const int MaxValues = 20;
    public const int MaxValueLength = 200;   // the same as an organisation name (AccessRules)
    public const int MaxSeparatorLength = 3;
}

/// <summary>Checking and cleaning the rules an admin sends (trimmed values, no empty ones, no duplicates ignoring case).</summary>
public static class AccessRuleValidator
{
    /// <summary>Cleaned rules (SortOrder 1, 2, ... per kind) and Dutch errors; nothing is saved when there are errors.</summary>
    public static (List<ServiceAccessRule> Rules, List<string> Errors) Clean(IEnumerable<ServiceAccessRule> input)
    {
        var errors = new List<string>();
        var rules = new List<ServiceAccessRule>();
        var list = input.ToList();
        if (list.Count > AccessRuleLimits.MaxRules) errors.Add(ServiceAccessTexts.TooManyRules(AccessRuleLimits.MaxRules));
        foreach (var kind in new[] { AccessRuleKind.Allow, AccessRuleKind.Exclude })
        {
            var n = 0;
            foreach (var r in list.Where(r => r.Kind == kind))
            {
                n++;
                var label = ServiceAccessTexts.RuleName(kind, n);
                var rule = new ServiceAccessRule { Kind = kind, SortOrder = n };
                if (r.Conditions.Count == 0) errors.Add(ServiceAccessTexts.NoConditions(label));
                if (r.Conditions.Count > AccessRuleLimits.MaxConditions) errors.Add(ServiceAccessTexts.TooManyConditions(label, AccessRuleLimits.MaxConditions));
                var m = 0;
                foreach (var c in r.Conditions)
                {
                    m++;
                    var values = (c.Values ?? new()).Select(v => (v ?? "").Trim()).Where(v => v.Length > 0).DistinctBy(v => v.ToLowerInvariant()).ToList();
                    if (!AccessAttributes.IsKnown(c.Attribute)) errors.Add(ServiceAccessTexts.UnknownAttribute(label, m));
                    if (values.Count == 0) errors.Add(ServiceAccessTexts.NoValue(label, m));
                    else if (!AccessOperators.TakesList(c.Operator) && values.Count > 1) errors.Add(ServiceAccessTexts.OneValue(label, m));
                    if (values.Count > AccessRuleLimits.MaxValues) errors.Add(ServiceAccessTexts.TooManyValues(label, m, AccessRuleLimits.MaxValues));
                    if (values.Any(v => v.Length > AccessRuleLimits.MaxValueLength || v.Any(char.IsControl)))
                        errors.Add(ServiceAccessTexts.BadValue(label, m, AccessRuleLimits.MaxValueLength));
                    rule.Conditions.Add(new ServiceAccessCondition { SortOrder = m, Attribute = c.Attribute, Operator = c.Operator, Values = values });
                }
                rules.Add(rule);
            }
        }
        return (rules, errors.Distinct().ToList());
    }

    /// <summary>The separator for departments: 1 to 3 characters, no letters, digits, control characters or only spaces.</summary>
    public static string? SeparatorError(string? separator) =>
        string.IsNullOrEmpty(separator) || separator.Length > AccessRuleLimits.MaxSeparatorLength || string.IsNullOrWhiteSpace(separator)
        || separator.Any(ch => char.IsLetterOrDigit(ch) || char.IsControl(ch))
            ? ServiceAccessTexts.BadSeparator(AccessRuleLimits.MaxSeparatorLength) : null;

    /// <summary>The main department: the part before the first separator (for grouping the choice list).</summary>
    public static string MainDepartment(string department, string separator)
    {
        var d = department.Trim();
        var i = separator.Length > 0 ? d.IndexOf(separator, StringComparison.Ordinal) : -1;
        return i > 0 ? d[..i].Trim() : d;
    }
}

/// <summary>
/// The rules in plain sentences (summary on the service screen and in the audit log). Within a rule "en" (all
/// conditions), between rules a numbered list with "of" (one is enough); values of a list only with commas, so the
/// words "en" and "of" always mean the same.
/// </summary>
public static class AccessSummary
{
    public static string Describe(IReadOnlyList<ServiceAccessRule> rules)
    {
        if (rules.Count == 0) return ServiceAccessTexts.SummaryNoRules;
        var allow = rules.Where(r => r.Kind == AccessRuleKind.Allow).OrderBy(r => r.SortOrder).ToList();
        var exclude = rules.Where(r => r.Kind == AccessRuleKind.Exclude).OrderBy(r => r.SortOrder).ToList();
        var allowText = allow.Count == 0 ? ServiceAccessTexts.SummaryEveryone
            : string.Format(Plural.Pick(allow.Count, ServiceAccessTexts.SummaryAllowOne, ServiceAccessTexts.SummaryAllowMany), Rules(allow));
        return exclude.Count == 0 ? allowText
            : allowText + " " + string.Format(Plural.Pick(exclude.Count, ServiceAccessTexts.SummaryExcludeOne, ServiceAccessTexts.SummaryExcludeMany), Rules(exclude));
    }

    private static string Rules(List<ServiceAccessRule> rules) =>
        rules.Count == 1 ? Rule(rules[0])
            : string.Join(ServiceAccessTexts.SummaryOr, rules.Select((r, i) => string.Format(ServiceAccessTexts.SummaryNumbered, i + 1, Rule(r))));

    public static string Rule(ServiceAccessRule rule) =>
        string.Join(ServiceAccessTexts.SummaryAnd, rule.Conditions.OrderBy(c => c.SortOrder).Select(Condition));

    public static string Condition(ServiceAccessCondition c) =>
        string.Format(ServiceAccessTexts.SummaryCondition, ServiceAccessTexts.AttributeName(c.Attribute), ServiceAccessTexts.OperatorName(c.Operator),
            string.Join(ServiceAccessTexts.SummaryValueSeparator, c.Values));
}

/// <summary>Texts of the access rules (one place, whole sentences with placeholders).</summary>
public static class ServiceAccessTexts
{
    public static string AttributeName(string key) => key switch
    {
        AccessAttributes.Organization => "organisatie",
        AccessAttributes.Department => "afdeling",
        _ => key
    };

    public static string OperatorName(AccessOperator op) => op switch
    {
        AccessOperator.Is => "is",
        AccessOperator.IsNot => "is niet",
        AccessOperator.IsOneOf => "is een van",
        AccessOperator.IsNoneOf => "is geen van",
        AccessOperator.StartsWith => "begint met",
        AccessOperator.NotStartsWith => "begint niet met",
        _ => op.ToString()
    };

    public static string RuleName(AccessRuleKind kind, int number) =>
        kind == AccessRuleKind.Allow ? $"Toelatingsregel {number}" : $"Uitsluitregel {number}";

    // Summary. {0} = attribute, {1} = operator, {2} = values.
    public const string SummaryCondition = "{0} {1} {2}";
    public const string SummaryAnd = " en ";
    public const string SummaryValueSeparator = ", ";
    public const string SummaryOr = "; of ";
    /// <summary>{0} = number, {1} = the rule.</summary>
    public const string SummaryNumbered = "({0}) {1}";
    public const string SummaryNoRules = "Geen regels: iedereen heeft toegang.";
    public const string SummaryEveryone = "Toegestaan voor iedereen.";
    /// <summary>{0} = the rule(s).</summary>
    public const string SummaryAllowOne = "Toegestaan als: {0}.";
    public const string SummaryAllowMany = "Toegestaan als één van deze regels klopt: {0}.";
    public const string SummaryExcludeOne = "Behalve als: {0}.";
    public const string SummaryExcludeMany = "Behalve als één van deze regels klopt: {0}.";

    // Validation.
    public static string TooManyRules(int max) => $"Een dienst kan hooguit {max} regels hebben (toelating en uitsluiting samen).";
    public static string NoConditions(string rule) => $"{rule} heeft geen voorwaarden. Voeg een voorwaarde toe of verwijder de regel.";
    public static string TooManyConditions(string rule, int max) => $"{rule} heeft meer dan {max} voorwaarden.";
    public static string UnknownAttribute(string rule, int n) => $"{rule}, voorwaarde {n}: onbekend kenmerk.";
    public static string NoValue(string rule, int n) => $"{rule}, voorwaarde {n}: vul een waarde in.";
    public static string OneValue(string rule, int n) => $"{rule}, voorwaarde {n}: deze vergelijking heeft precies één waarde. Kies \"is een van\" of \"is geen van\" voor een lijst.";
    public static string TooManyValues(string rule, int n, int max) => $"{rule}, voorwaarde {n}: hooguit {max} waarden.";
    public static string BadValue(string rule, int n, int max) => $"{rule}, voorwaarde {n}: een waarde mag hooguit {max} tekens hebben en geen stuurtekens.";
    public const string UnknownOperator = "Onbekende vergelijking in een voorwaarde.";
    public static string BadSeparator(int max) => $"Het scheidingsteken moet 1 tot {max} tekens zijn, zonder letters, cijfers of alleen spaties.";

    // Test this user. {0} = rule name (RuleName), {1} = attributes.
    public const string TestAllowedNoRules = "Toegang: ja. Deze dienst heeft geen regels.";
    public const string TestAllowedNoAllowRules = "Toegang: ja. Er zijn geen toelatingsregels en geen uitsluitregel klopt.";
    public const string TestAllowedByRule = "Toegang: ja. Bepaald door {0}; geen uitsluitregel klopt.";
    public const string TestExcluded = "Toegang: nee. Bepaald door {0} (een uitsluitregel wint altijd).";
    public const string TestNotAllowed = "Toegang: nee. Geen enkele toelatingsregel klopt.";
    public const string TestUndecided = "Toegang: nee. Niet vast te stellen door {0}: ontbrekend kenmerk: {1}.";
    public const string TestUnavailable = "Toegang: nee. Niet vast te stellen door {0}: de bron van het kenmerk is niet bereikbaar: {1}.";
    public const string TestUserNotFound = "Deze gebruiker bestaat niet.";
    public static string TestBadValue(int max) => $"Een organisatie of afdeling mag hooguit {max} tekens hebben en geen stuurtekens.";

    public static string TestResult(AccessDecision d)
    {
        string Rule() => RuleName(d.RuleKind ?? AccessRuleKind.Allow, d.RuleNumber ?? 0).ToLowerInvariant();
        var attrs = string.Join(", ", d.MissingAttributes.Select(AttributeName));
        return d.Reason switch
        {
            AccessReason.NoRules => TestAllowedNoRules,
            AccessReason.NoAllowRules => TestAllowedNoAllowRules,
            AccessReason.AllowedByRule => string.Format(TestAllowedByRule, Rule()),
            AccessReason.Excluded => string.Format(TestExcluded, Rule()),
            AccessReason.NotAllowed => TestNotAllowed,
            AccessReason.PersonalAllow => string.Format(PersonalAccessTexts.TestAllowed, d.Personal?.Remark),
            AccessReason.PersonalDeny => string.Format(PersonalAccessTexts.TestDenied, d.Personal?.Remark),
            _ => string.Format(d.Unavailable ? TestUnavailable : TestUndecided, Rule(), attrs)
        };
    }

    // Audit (who, what changed; no personal data).
    /// <summary>{0} = old, {1} = new.</summary>
}
