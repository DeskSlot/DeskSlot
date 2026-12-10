using DeskSlot.Core;

namespace DeskSlot.Tests;

public class CapacityRulesTests
{
    private static readonly DateOnly Thursday = new(2026, 10, 15);   // a Thursday
    private static readonly TimeOnly Morning = new(10, 0);
    private static readonly TimeOnly Afternoon = new(14, 0);

    private static CapacityOverride ThursdayMorning(int places) =>
        new() { Weekday = 4, From = new TimeOnly(9, 0), To = new TimeOnly(12, 30), Places = places };

    [Fact]
    public void Without_overrides_the_default_applies() =>
        Assert.Equal(5, CapacityRules.PlacesFor(Thursday, Morning, 5, Array.Empty<CapacityOverride>()));

    [Fact]
    public void Weekday_daypart_override_applies_only_in_its_window()
    {
        var ov = new[] { ThursdayMorning(3) };
        Assert.Equal(3, CapacityRules.PlacesFor(Thursday, Morning, 5, ov));
        Assert.Equal(5, CapacityRules.PlacesFor(Thursday, Afternoon, 5, ov));
        Assert.Equal(5, CapacityRules.PlacesFor(Thursday.AddDays(1), Morning, 5, ov));   // Friday
        Assert.Equal(3, CapacityRules.PlacesFor(Thursday, new TimeOnly(9, 0), 5, ov));   // the start time counts
        Assert.Equal(5, CapacityRules.PlacesFor(Thursday, new TimeOnly(12, 30), 5, ov));   // the end time does not count
    }

    [Fact]
    public void A_specific_date_beats_a_weekday_rule()
    {
        var ov = new[] { ThursdayMorning(3), new CapacityOverride { Date = Thursday, Places = 8 } };
        Assert.Equal(8, CapacityRules.PlacesFor(Thursday, Morning, 5, ov));
        Assert.Equal(8, CapacityRules.PlacesFor(Thursday, Afternoon, 5, ov));
    }

    [Fact]
    public void Lowest_number_wins_between_equal_kinds()
    {
        var ov = new[] { ThursdayMorning(4), ThursdayMorning(2) };
        Assert.Equal(2, CapacityRules.PlacesFor(Thursday, Morning, 5, ov));
    }

    [Fact]
    public void Validity_period_of_a_weekday_rule_is_respected()
    {
        var rule = ThursdayMorning(3);
        rule.ValidFrom = new DateOnly(2026, 10, 20);
        Assert.Equal(5, CapacityRules.PlacesFor(Thursday, Morning, 5, new[] { rule }));
        Assert.Equal(3, CapacityRules.PlacesFor(new DateOnly(2026, 10, 22), Morning, 5, new[] { rule }));
    }

    [Fact]
    public void Zero_places_closes_the_table() =>
        Assert.Equal(0, CapacityRules.PlacesFor(Thursday, Morning, 5, new[] { new CapacityOverride { Date = Thursday, Places = 0 } }));
}
