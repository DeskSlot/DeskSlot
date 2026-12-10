using DeskSlot.Core;

namespace DeskSlot.Tests;

/// <summary>The evaluation of the access rules per service. Only neutral example values.</summary>
public class ServiceAccessEvaluatorTests
{
    private const string Sep = "/";

    internal static ServiceAccessCondition C(string attribute, AccessOperator op, params string[] values) =>
        new() { Attribute = attribute, Operator = op, Values = values.ToList() };

    internal static ServiceAccessRule Allow(params ServiceAccessCondition[] conditions) => new() { Kind = AccessRuleKind.Allow, Conditions = conditions.ToList() };
    internal static ServiceAccessRule Exclude(params ServiceAccessCondition[] conditions) => new() { Kind = AccessRuleKind.Exclude, Conditions = conditions.ToList() };

    /// <summary>Numbers the rules per kind (1, 2, ...), as AccessRuleValidator does when saving.</summary>
    internal static List<ServiceAccessRule> Rules(params ServiceAccessRule[] rules)
    {
        foreach (var g in rules.GroupBy(r => r.Kind)) { var n = 0; foreach (var r in g) r.SortOrder = ++n; }
        return rules.ToList();
    }

    internal static Dictionary<string, AttributeValue> Who(string? organization, string? department) => new()
    {
        [AccessAttributes.Organization] = AttributeValue.Of(organization),
        [AccessAttributes.Department] = AttributeValue.Of(department)
    };

    private static AccessDecision Eval(List<ServiceAccessRule> rules, string? org, string? dep) => AccessEvaluator.Evaluate(rules, Who(org, dep), Sep);

    private const string Org = AccessAttributes.Organization;
    private const string Dep = AccessAttributes.Department;

    // ---------- operators ----------

    [Theory]
    [InlineData("Organisatie A", true)]
    [InlineData("organisatie a", true)]   // case does not count
    [InlineData("  ORGANISATIE A  ", true)]   // outer spaces do not count
    [InlineData("Organisatie AB", false)]
    [InlineData("Organisatie", false)]
    public void Is_compares_ignoring_case_and_outer_spaces(string actual, bool expected)
    {
        Assert.Equal(expected, AccessEvaluator.Condition(AccessOperator.Is, actual, new[] { " Organisatie A " }, Sep));
        Assert.Equal(!expected, AccessEvaluator.Condition(AccessOperator.IsNot, actual, new[] { "Organisatie A" }, Sep));
    }

    [Theory]
    [InlineData("AB/CD", true)]
    [InlineData("ab/ef", true)]
    [InlineData("AB/GH", false)]
    [InlineData("AB", false)]
    public void Is_one_of_and_is_none_of(string actual, bool expected)
    {
        var values = new[] { "AB/CD", "AB/EF" };
        Assert.Equal(expected, AccessEvaluator.Condition(AccessOperator.IsOneOf, actual, values, Sep));
        Assert.Equal(!expected, AccessEvaluator.Condition(AccessOperator.IsNoneOf, actual, values, Sep));
    }

    [Theory]
    [InlineData("OD", true)]
    [InlineData("od", true)]
    [InlineData("OD/TH", true)]
    [InlineData("od/th/xy", true)]
    [InlineData(" OD/TH ", true)]
    [InlineData("ODX", false)]   // not on the border of the separator
    [InlineData("ODX/TH", false)]
    [InlineData("XOD", false)]
    [InlineData("TH/OD", false)]
    public void Starts_with_works_on_the_border_of_the_separator(string actual, bool expected)
    {
        Assert.Equal(expected, AccessEvaluator.Condition(AccessOperator.StartsWith, actual, new[] { "OD" }, Sep));
        Assert.Equal(!expected, AccessEvaluator.Condition(AccessOperator.NotStartsWith, actual, new[] { "OD" }, Sep));
    }

    [Fact]
    public void Starts_with_ignores_a_separator_at_the_end_of_the_value_and_follows_the_setting()
    {
        Assert.True(AccessEvaluator.Condition(AccessOperator.StartsWith, "OD/TH", new[] { "OD/" }, "/"));
        Assert.True(AccessEvaluator.Condition(AccessOperator.StartsWith, "OD", new[] { "OD/" }, "/"));
        Assert.True(AccessEvaluator.Condition(AccessOperator.StartsWith, "AB/CD/EF", new[] { "AB/CD" }, "/"));
        // Another separator: "/" is then an ordinary character.
        Assert.True(AccessEvaluator.Condition(AccessOperator.StartsWith, "OD - TH", new[] { "OD" }, " - "));
        Assert.False(AccessEvaluator.Condition(AccessOperator.StartsWith, "OD/TH", new[] { "OD" }, " - "));
        Assert.True(AccessEvaluator.Condition(AccessOperator.StartsWith, "OD.TH", new[] { "od" }, "."));
    }

    // ---------- AND within a rule, OR between rules, exclusion wins ----------

    [Fact]
    public void Without_rules_everyone_has_access_even_without_attributes()
    {
        var d = Eval(new(), null, null);
        Assert.True(d.Allowed);
        Assert.Equal(AccessReason.NoRules, d.Reason);
    }

    [Fact]
    public void All_conditions_of_a_rule_must_hold()
    {
        var rules = Rules(Allow(C(Org, AccessOperator.Is, "Organisatie A"), C(Dep, AccessOperator.IsOneOf, "AB/CD", "AB/EF")));
        Assert.True(Eval(rules, "Organisatie A", "AB/EF").Allowed);
        Assert.False(Eval(rules, "Organisatie A", "AB/GH").Allowed);
        Assert.False(Eval(rules, "Organisatie B", "AB/CD").Allowed);
        Assert.Equal(AccessReason.NotAllowed, Eval(rules, "Organisatie B", "AB/CD").Reason);
    }

    [Fact]
    public void One_allow_rule_is_enough_and_the_first_that_holds_is_named()
    {
        var rules = Rules(Allow(C(Org, AccessOperator.Is, "Organisatie A")), Allow(C(Dep, AccessOperator.StartsWith, "XY")));
        var byFirst = Eval(rules, "Organisatie A", "XY/Z");
        Assert.True(byFirst.Allowed);
        Assert.Equal((AccessReason.AllowedByRule, AccessRuleKind.Allow, 1), (byFirst.Reason, byFirst.RuleKind!.Value, byFirst.RuleNumber!.Value));
        var bySecond = Eval(rules, "Organisatie B", "XY/Z");
        Assert.True(bySecond.Allowed);
        Assert.Equal(2, bySecond.RuleNumber);
        Assert.False(Eval(rules, "Organisatie B", "AB/CD").Allowed);
    }

    [Fact]
    public void An_exclude_rule_always_wins()
    {
        var rules = Rules(Allow(C(Org, AccessOperator.Is, "Organisatie A")), Exclude(C(Dep, AccessOperator.StartsWith, "XY")));
        var d = Eval(rules, "Organisatie A", "XY/AB");
        Assert.False(d.Allowed);
        Assert.Equal((AccessReason.Excluded, AccessRuleKind.Exclude, 1), (d.Reason, d.RuleKind!.Value, d.RuleNumber!.Value));
        Assert.True(Eval(rules, "Organisatie A", "AB/CD").Allowed);
    }

    [Fact]
    public void Without_allow_rules_everyone_except_the_excluded()
    {
        var rules = Rules(Exclude(C(Org, AccessOperator.IsOneOf, "Organisatie X", "Organisatie Y")));
        var d = Eval(rules, "Organisatie A", "AB/CD");
        Assert.True(d.Allowed);
        Assert.Equal(AccessReason.NoAllowRules, d.Reason);
        Assert.False(Eval(rules, "organisatie y", "AB/CD").Allowed);
    }

    // ---------- missing attributes (three values) ----------

    [Fact]
    public void A_missing_attribute_makes_an_allow_rule_undecided_and_refuses()
    {
        var rules = Rules(Allow(C(Dep, AccessOperator.StartsWith, "AB")));
        var d = Eval(rules, "Organisatie A", null);
        Assert.False(d.Allowed);
        Assert.Equal(AccessReason.Undecided, d.Reason);
        Assert.Equal(new[] { Dep }, d.MissingAttributes);
        Assert.Equal((AccessRuleKind.Allow, 1), (d.RuleKind!.Value, d.RuleNumber!.Value));
        Assert.False(d.Unavailable);
    }

    [Fact]
    public void A_negative_operator_on_a_missing_attribute_is_also_undecided()
    {
        // "is not X" with no department is not "true": the value is unknown.
        Assert.Equal(AccessReason.Undecided, Eval(Rules(Allow(C(Dep, AccessOperator.IsNot, "XY"))), "Organisatie A", "  ").Reason);
        Assert.Equal(AccessReason.Undecided, Eval(Rules(Allow(C(Dep, AccessOperator.NotStartsWith, "XY"))), "Organisatie A", null).Reason);
    }

    [Fact]
    public void An_exclude_rule_that_cannot_be_decided_refuses()
    {
        var rules = Rules(Exclude(C(Dep, AccessOperator.StartsWith, "XY")));
        var d = Eval(rules, "Organisatie A", null);
        Assert.False(d.Allowed);
        Assert.Equal(AccessReason.Undecided, d.Reason);
        Assert.Equal((AccessRuleKind.Exclude, 1), (d.RuleKind!.Value, d.RuleNumber!.Value));
        Assert.Equal(new[] { Dep }, d.MissingAttributes);
    }

    [Fact]
    public void A_false_condition_decides_the_rule_even_when_another_attribute_is_missing()
    {
        // Exclusion "organisation is A and department begins with XY", user of organisation B without department:
        // the exclusion certainly does not hold, so no refusal (three values).
        var exclusion = Rules(Exclude(C(Org, AccessOperator.Is, "Organisatie A"), C(Dep, AccessOperator.StartsWith, "XY")));
        Assert.True(Eval(exclusion, "Organisatie B", null).Allowed);
        Assert.Equal(AccessReason.Undecided, Eval(exclusion, "Organisatie A", null).Reason);

        var allow = Rules(Allow(C(Org, AccessOperator.Is, "Organisatie A"), C(Dep, AccessOperator.StartsWith, "AB")));
        var d = Eval(allow, "Organisatie B", null);
        Assert.Equal(AccessReason.NotAllowed, d.Reason);   // completing the department would not help
        Assert.Empty(d.MissingAttributes);
    }

    [Fact]
    public void Another_allow_rule_that_holds_wins_over_an_undecided_one()
    {
        var rules = Rules(Allow(C(Dep, AccessOperator.StartsWith, "AB")), Allow(C(Org, AccessOperator.Is, "Organisatie A")));
        var d = Eval(rules, "Organisatie A", null);
        Assert.True(d.Allowed);
        Assert.Equal(2, d.RuleNumber);
    }

    [Fact]
    public void An_exclusion_that_holds_wins_over_an_undecided_one()
    {
        var rules = Rules(Exclude(C(Dep, AccessOperator.StartsWith, "XY")), Exclude(C(Org, AccessOperator.Is, "Organisatie A")));
        var d = Eval(rules, "Organisatie A", null);
        Assert.Equal((AccessReason.Excluded, 2), (d.Reason, d.RuleNumber!.Value));
    }

    [Fact]
    public void Certainly_not_allowed_wins_over_an_undecided_exclusion()
    {
        // No allow rule can hold, so completing the department would not help: "not allowed", not "incomplete".
        var rules = Rules(Allow(C(Org, AccessOperator.Is, "Organisatie A")), Exclude(C(Dep, AccessOperator.StartsWith, "XY")));
        Assert.Equal(AccessReason.NotAllowed, Eval(rules, "Organisatie B", null).Reason);
        // Allowed by the allow rule, but the exclusion is undecided: refused (fail closed).
        var d = Eval(rules, "Organisatie A", null);
        Assert.Equal(AccessReason.Undecided, d.Reason);
        Assert.Equal(AccessRuleKind.Exclude, d.RuleKind);
    }

    [Fact]
    public void Missing_attributes_of_all_undecided_rules_are_named_once()
    {
        var rules = Rules(Allow(C(Dep, AccessOperator.Is, "AB/CD"), C(Org, AccessOperator.Is, "Organisatie A")), Exclude(C(Dep, AccessOperator.StartsWith, "XY")));
        var d = Eval(rules, null, null);
        Assert.Equal(AccessReason.Undecided, d.Reason);
        Assert.Equal(new[] { Org, Dep }, d.MissingAttributes);
    }

    [Fact]
    public void An_unreachable_source_counts_as_undecided_with_its_own_reason()
    {
        var rules = Rules(Allow(C(Org, AccessOperator.Is, "Organisatie A")));
        var who = new Dictionary<string, AttributeValue> { [Org] = AttributeValue.Unavailable };
        var d = AccessEvaluator.Evaluate(rules, who, Sep);
        Assert.False(d.Allowed);
        Assert.True(d.Unavailable);
        // An attribute the source does not return at all also counts as unavailable.
        Assert.True(AccessEvaluator.Evaluate(rules, new Dictionary<string, AttributeValue>(), Sep).Unavailable);
    }

    [Fact]
    public async Task The_profile_source_gives_organisation_and_department_from_the_sign_in()
    {
        var values = await new ProfileAttributeSource().GetAsync(new AccessSubject("u1", " Organisatie A ", ""), new[] { Org, Dep, "deviceType" });
        Assert.Equal(new AttributeValue(AttributeState.Known, "Organisatie A"), values[Org]);
        Assert.Equal(AttributeState.Missing, values[Dep].State);
        Assert.Equal(AttributeState.Unavailable, values["deviceType"].State);
    }

    // ---------- validation and limits ----------

    [Fact]
    public void Clean_trims_drops_empty_and_duplicate_values_and_numbers_the_rules()
    {
        var (rules, errors) = AccessRuleValidator.Clean(new[]
        {
            Allow(C(Org, AccessOperator.IsOneOf, " Organisatie A ", "organisatie a", "", "Organisatie B")),
            Exclude(C(Dep, AccessOperator.StartsWith, "XY")),
            Allow(C(Dep, AccessOperator.Is, "AB/CD"))
        });
        Assert.Empty(errors);
        Assert.Equal(new[] { "Organisatie A", "Organisatie B" }, rules[0].Conditions[0].Values);
        Assert.Equal(new[] { (AccessRuleKind.Allow, 1), (AccessRuleKind.Allow, 2), (AccessRuleKind.Exclude, 1) }, rules.Select(r => (r.Kind, r.SortOrder)));
    }

    [Fact]
    public void The_limits_give_clear_messages()
    {
        string[] Errors(params ServiceAccessRule[] rules) => AccessRuleValidator.Clean(rules).Errors.ToArray();

        Assert.Contains(Errors(Enumerable.Range(0, 21).Select(_ => Allow(C(Org, AccessOperator.Is, "A"))).ToArray()), e => e.Contains("hooguit 20 regels"));
        Assert.Contains(Errors(Allow(Enumerable.Range(0, 11).Select(_ => C(Org, AccessOperator.Is, "A")).ToArray())), e => e.Contains("meer dan 10 voorwaarden"));
        Assert.Contains(Errors(Allow(C(Org, AccessOperator.IsOneOf, Enumerable.Range(0, 21).Select(i => "Organisatie " + i).ToArray()))), e => e.Contains("hooguit 20 waarden"));
        Assert.Contains(Errors(Allow(C(Org, AccessOperator.Is, new string('a', 201)))), e => e.Contains("hooguit 200 tekens"));
        Assert.Contains(Errors(Allow(C(Org, AccessOperator.Is, "A\u0007B"))), e => e.Contains("stuurtekens"));
        Assert.Contains(Errors(Allow()), e => e.Contains("Toelatingsregel 1 heeft geen voorwaarden"));
        Assert.Contains(Errors(Exclude(C(Org, AccessOperator.Is, " "))), e => e.StartsWith("Uitsluitregel 1, voorwaarde 1: vul een waarde in"));
        Assert.Contains(Errors(Allow(C(Org, AccessOperator.Is, "A", "B"))), e => e.Contains("precies één waarde"));
        Assert.Contains(Errors(Allow(C("phone", AccessOperator.Is, "A"))), e => e.Contains("onbekend kenmerk"));
        // Exactly at the limits is allowed.
        Assert.Empty(Errors(Enumerable.Range(0, 20).Select(_ => Allow(Enumerable.Range(0, 10).Select(_ => C(Org, AccessOperator.IsOneOf,
            Enumerable.Range(0, 20).Select(i => new string('a', 199) + (char)('a' + i)).ToArray())).ToArray())).ToArray()));
    }

    [Theory]
    [InlineData("/", true)]
    [InlineData(" - ", true)]
    [InlineData(".", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("a", false)]
    [InlineData("1", false)]
    [InlineData("////", false)]
    [InlineData("\t", false)]
    public void The_separator_is_checked(string separator, bool valid) =>
        Assert.Equal(valid, AccessRuleValidator.SeparatorError(separator) is null);

    [Fact]
    public void The_main_department_is_the_part_before_the_separator()
    {
        Assert.Equal("AB", AccessRuleValidator.MainDepartment("AB/CD/EF", "/"));
        Assert.Equal("AB", AccessRuleValidator.MainDepartment("AB", "/"));
        Assert.Equal("AB/CD", AccessRuleValidator.MainDepartment("AB/CD - EF", " - "));
    }

    // ---------- summary and test text ----------

    [Fact]
    public void The_summary_keeps_and_and_or_apart()
    {
        var one = Rules(Allow(C(Org, AccessOperator.Is, "Organisatie A"), C(Dep, AccessOperator.IsOneOf, "AB/CD", "AB/EF")), Exclude(C(Dep, AccessOperator.StartsWith, "XY")));
        Assert.Equal("Toegestaan als: organisatie is Organisatie A en afdeling is een van AB/CD, AB/EF. Behalve als: afdeling begint met XY.", AccessSummary.Describe(one));

        var two = Rules(Allow(C(Org, AccessOperator.Is, "Organisatie A")), Allow(C(Org, AccessOperator.Is, "Organisatie B"), C(Dep, AccessOperator.NotStartsWith, "XY")));
        Assert.Equal("Toegestaan als één van deze regels klopt: (1) organisatie is Organisatie A; of (2) organisatie is Organisatie B en afdeling begint niet met XY.",
            AccessSummary.Describe(two));

        Assert.Equal("Toegestaan voor iedereen. Behalve als: organisatie is geen van Organisatie A, Organisatie B.",
            AccessSummary.Describe(Rules(Exclude(C(Org, AccessOperator.IsNoneOf, "Organisatie A", "Organisatie B")))));
        Assert.Equal("Geen regels: iedereen heeft toegang.", AccessSummary.Describe(new List<ServiceAccessRule>()));
    }

    [Fact]
    public void The_test_text_names_the_deciding_rule_and_the_missing_attribute()
    {
        var rules = Rules(Allow(C(Org, AccessOperator.Is, "Organisatie A")), Exclude(C(Dep, AccessOperator.StartsWith, "XY")));
        Assert.Equal("Toegang: ja. Bepaald door toelatingsregel 1; geen uitsluitregel klopt.", ServiceAccessTexts.TestResult(Eval(rules, "Organisatie A", "AB")));
        Assert.Equal("Toegang: nee. Bepaald door uitsluitregel 1 (een uitsluitregel wint altijd).", ServiceAccessTexts.TestResult(Eval(rules, "Organisatie A", "XY")));
        Assert.Equal("Toegang: nee. Geen enkele toelatingsregel klopt.", ServiceAccessTexts.TestResult(Eval(rules, "Organisatie B", "AB")));
        Assert.Equal("Toegang: nee. Niet vast te stellen door uitsluitregel 1: ontbrekend kenmerk: afdeling.", ServiceAccessTexts.TestResult(Eval(rules, "Organisatie A", null)));
    }

    [Fact]
    public void Every_operator_has_a_key_and_a_dutch_name()
    {
        foreach (var op in Enum.GetValues<AccessOperator>())
        {
            Assert.True(AccessOperators.TryParse(AccessOperators.Key(op), out var back));
            Assert.Equal(op, back);
            Assert.NotEqual(op.ToString(), ServiceAccessTexts.OperatorName(op));
        }
        Assert.False(AccessOperators.TryParse("contains", out _));
    }
}
