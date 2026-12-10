using System.Net;
using DeskSlot.Core;

namespace DeskSlot.Tests;

public class PasswordHasherTests
{
    [Fact]
    public void Hash_verifies_only_the_right_password()
    {
        var hash = PasswordHasher.Hash("een-heel-lang-wachtwoord");
        Assert.DoesNotContain("een-heel-lang-wachtwoord", hash);
        Assert.True(PasswordHasher.Verify("een-heel-lang-wachtwoord", hash));
        Assert.False(PasswordHasher.Verify("een-heel-lang-wachtwoorD", hash));
        Assert.False(PasswordHasher.Verify("x", "geen-geldige-hash"));
    }

    [Fact]
    public void Two_hashes_of_the_same_password_differ()
        => Assert.NotEqual(PasswordHasher.Hash("zelfde-wachtwoord-123"), PasswordHasher.Hash("zelfde-wachtwoord-123"));

    [Theory]
    [InlineData("kort", false)]
    [InlineData("abababababababab", false)]   // too repetitive
    [InlineData("pietje-is-de-beheerder", false)]   // contains the username
    [InlineData("Goed-wachtwoord-2026!", true)]
    public void Policy(string password, bool ok) =>
        Assert.Equal(ok, PasswordHasher.CheckPolicy(password, "pietje") is null);
}

public class IpRangeTests
{
    private static readonly IPAddress Inside = IPAddress.Parse("10.1.2.3");

    [Fact] public void Default_zero_means_no_restriction() => Assert.True(IpRange.IsAllowed(Inside, new[] { "0.0.0.0" }));
    [Fact] public void Empty_list_means_no_restriction() => Assert.True(IpRange.IsAllowed(Inside, Array.Empty<string>()));
    [Fact] public void Cidr_range_matches() => Assert.True(IpRange.IsAllowed(Inside, new[] { "192.168.0.0/16", "10.1.0.0/16" }));
    [Fact] public void Outside_all_ranges_is_refused() => Assert.False(IpRange.IsAllowed(Inside, new[] { "192.168.0.0/16", "10.2.0.0/16" }));
    [Fact] public void Single_address_matches() => Assert.True(IpRange.IsAllowed(Inside, new[] { "10.1.2.3" }));
    [Fact] public void Ipv4_mapped_to_ipv6_matches() => Assert.True(IpRange.IsAllowed(Inside.MapToIPv6(), new[] { "10.1.0.0/16" }));
    [Fact] public void Unknown_address_is_refused_when_restricted() => Assert.False(IpRange.IsAllowed(null, new[] { "10.1.0.0/16" }));
}

public class RulesValidatorTests
{
    [Fact]
    public void Standard_options_are_valid() => Assert.Empty(RulesValidator.Validate(SchedulingOptions.Standard()));

    [Fact]
    public void Capacity_must_be_between_1_and_50()
    {
        var o = SchedulingOptions.Standard();
        o.Capacity = 0;
        Assert.NotEmpty(RulesValidator.Validate(o));
        o.Capacity = 51;
        Assert.NotEmpty(RulesValidator.Validate(o));
        o.Capacity = 50;
        Assert.Empty(RulesValidator.Validate(o));
    }

    [Fact]
    public void Break_outside_opening_hours_is_refused()
    {
        var o = SchedulingOptions.Standard();
        o.Breaks.Add(new BreakRange { From = "08:00", To = "08:30" });
        Assert.NotEmpty(RulesValidator.Validate(o));
    }

    [Fact]
    public void Override_needs_exactly_one_of_date_or_weekday()
    {
        Assert.NotEmpty(RulesValidator.ValidateOverride(new CapacityOverride { Places = 3 }));
        Assert.NotEmpty(RulesValidator.ValidateOverride(new CapacityOverride { Date = new DateOnly(2026, 10, 15), Weekday = 4, Places = 3 }));
        Assert.Empty(RulesValidator.ValidateOverride(new CapacityOverride { Weekday = 4, Places = 3 }));
        Assert.Empty(RulesValidator.ValidateOverride(new CapacityOverride { Date = new DateOnly(2026, 10, 15), Places = 0 }));
    }
}
