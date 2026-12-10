using DeskSlot.Core;

namespace DeskSlot.Tests;

/// <summary>Settings, claim mapping and return addresses of the sign-in with OpenID Connect (first step).</summary>
public class OidcTests
{
    private static Func<string, string?> Config(Dictionary<string, string?> values) => k => values.TryGetValue(k, out var v) ? v : null;

    private static readonly Dictionary<string, string?> Complete = new()
    {
        ["Authority"] = "https://idp.voorbeeld.nl/adfs", ["ClientId"] = "deskslot-web", ["ClientSecret"] = "geheim-voor-de-test"
    };

    [Fact]
    public void Without_settings_everything_required_is_missing_by_name()
    {
        var s = OidcSettings.From(Config(new()));
        Assert.False(s.IsComplete);
        Assert.Equal(new[] { "Oidc:Authority", "Oidc:ClientId", "Oidc:ClientSecret" }, s.Missing);
        Assert.Equal(OidcState.Incomplete, OidcRules.Decide(s));
    }

    [Fact]
    public void Blank_values_count_as_missing()
    {
        var s = OidcSettings.From(Config(new() { ["Authority"] = " ", ["ClientId"] = "x", ["ClientSecret"] = " " }));
        Assert.Equal(new[] { "Oidc:Authority", "Oidc:ClientSecret" }, s.Missing);
    }

    [Fact]
    public void Complete_settings_from_the_configuration_are_on()
    {
        var s = OidcSettings.From(Config(Complete));
        Assert.True(s.IsComplete);
        Assert.Equal(OidcState.On, OidcRules.Decide(s));
        Assert.True(s.UsePkce);
        Assert.Equal(new[] { "openid", "profile", "email" }, s.Scopes);
    }

    [Fact]
    public void The_secret_is_not_in_the_text_of_the_settings()
    {
        var text = OidcSettings.From(Config(Complete)).ToString();
        Assert.DoesNotContain("geheim-voor-de-test", text);
        Assert.DoesNotContain("idp.voorbeeld.nl", text);
    }

    [Theory]
    [InlineData("openid profile email voorbeeldscope", new[] { "openid", "profile", "email", "voorbeeldscope" })]
    [InlineData("profile,email", new[] { "openid", "profile", "email" })]
    [InlineData("  ", new[] { "openid", "profile", "email" })]
    [InlineData(null, new[] { "openid", "profile", "email" })]
    [InlineData("openid openid email", new[] { "openid", "email" })]
    public void Scopes_are_read_from_one_line_and_always_contain_openid(string? text, string[] expected) =>
        Assert.Equal(expected, OidcSettings.ParseScopes(text));

    [Theory]
    [InlineData("false", false)]
    [InlineData("False", false)]
    [InlineData("true", true)]
    [InlineData("nee", true)]
    [InlineData(null, true)]
    public void Pkce_is_on_unless_switched_off_explicitly(string? value, bool expected)
    {
        var values = new Dictionary<string, string?>(Complete) { ["UsePkce"] = value };
        Assert.Equal(expected, OidcSettings.From(Config(values)).UsePkce);
    }

    [Fact]
    public void The_default_mapping_is_generic_and_has_no_organisation()
    {
        var map = OidcSettings.From(Config(Complete)).Claims;
        Assert.Equal(("sub", "email", "name", ""), (map.Key, map.Email, map.DisplayName, map.Organisation));
    }

    [Fact]
    public void The_mapping_comes_from_the_configuration_and_blank_means_default()
    {
        var values = new Dictionary<string, string?>(Complete)
        {
            ["Claims:Key"] = " objectguid ", ["Claims:Email"] = " ", ["Claims:DisplayName"] = "displayname", ["Claims:Organisation"] = "company"
        };
        var map = OidcSettings.From(Config(values)).Claims;
        Assert.Equal(("objectguid", "email", "displayname", "company"), (map.Key, map.Email, map.DisplayName, map.Organisation));
    }

    [Fact]
    public void Resolve_finds_each_role_and_says_what_is_missing()
    {
        var map = new OidcClaimMap { Key = "objectguid", Organisation = "company" };
        var roles = map.Resolve(new[] { ("sub", "x"), ("email", "collega1@voorbeeld.nl"), ("email", "tweede@voorbeeld.nl"), ("name", "Collega Een") });
        Assert.Equal(new[] { OidcRole.Key, OidcRole.Email, OidcRole.DisplayName, OidcRole.Organisation, OidcRole.Username, OidcRole.Department, OidcRole.GivenName }, roles.Select(r => r.Role));
        Assert.All(roles.Skip(4), r => Assert.Null(r.ClaimType));   // user name, department and first name: not set by default
        Assert.Equal("objectguid", roles[0].ClaimType);
        Assert.Empty(roles[0].Values);   // not found
        Assert.Equal(new[] { "collega1@voorbeeld.nl", "tweede@voorbeeld.nl" }, roles[1].Values);
        Assert.Equal(new[] { "Collega Een" }, roles[2].Values);
        Assert.Equal("company", roles[3].ClaimType);
        Assert.Empty(roles[3].Values);
    }

    [Fact]
    public void Without_an_organisation_claim_the_role_is_not_configured()
    {
        var org = new OidcClaimMap().Resolve(new[] { ("company", "Voorbeeldorganisatie") })[3];
        Assert.Null(org.ClaimType);
        Assert.Empty(org.Values);
    }

    [Theory]
    [InlineData("/", true)]
    [InlineData("/dev/claims", true)]
    [InlineData("/dev/claims?x=1#y", true)]
    [InlineData("//andere-site.voorbeeld.nl", false)]
    [InlineData("/\\andere-site.voorbeeld.nl", false)]
    [InlineData("/dev\\..\\x", false)]
    [InlineData("https://andere-site.voorbeeld.nl/", false)]
    [InlineData("http:/andere-site.voorbeeld.nl", false)]
    [InlineData("dev/claims", false)]
    [InlineData("~/dev/claims", false)]
    [InlineData("/dev/\tclaims", false)]
    [InlineData("/dev/\nclaims", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_a_path_on_this_site_is_a_return_address(string? url, bool expected) =>
        Assert.Equal(expected, OidcRules.IsLocalReturnUrl(url));

    [Fact]
    public void A_very_long_return_address_is_refused() =>
        Assert.False(OidcRules.IsLocalReturnUrl("/" + new string('a', OidcRules.MaxReturnUrlLength)));
}
