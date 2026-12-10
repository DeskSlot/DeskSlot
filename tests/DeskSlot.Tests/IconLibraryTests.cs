using System.Text.RegularExpressions;
using DeskSlot.Core;

namespace DeskSlot.Tests;

/// <summary>The icon of a service: one key, or a combination of two different keys.</summary>
public class IconLibraryTests
{
    [Theory]
    [InlineData("laptop")]
    [InlineData("general")]
    [InlineData("laptop&phone")]
    [InlineData("phone&laptop")]
    [InlineData("monitor&keyboard")]
    public void Valid_icons(string key) => Assert.True(IconLibrary.IsValid(key));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("bestaat-niet")]
    [InlineData("Laptop")]
    [InlineData("laptop&laptop")]
    [InlineData("laptop&bestaat-niet")]
    [InlineData("bestaat-niet&phone")]
    [InlineData("laptop&phone&monitor")]
    [InlineData("laptop&")]
    [InlineData("&phone")]
    [InlineData("&")]
    [InlineData("&&")]
    [InlineData(" laptop&phone")]
    [InlineData("laptop & phone")]
    [InlineData("laptop,phone")]
    public void Invalid_icons(string? key) => Assert.False(IconLibrary.IsValid(key));

    [Fact]
    public void The_validator_accepts_a_combination_and_refuses_a_wrong_one_with_the_existing_message()
    {
        var s = new Service { Name = "Laptop en telefoon", Icon = "laptop&phone", SlotMinutes = 25, ChangeDeadlineHours = 24, ReminderDays = 1 };
        Assert.Empty(ServiceValidator.Validate(s));
        s.Icon = "laptop&laptop";
        Assert.Equal(new[] { "Kies een icoon uit de bibliotheek." }, ServiceValidator.Validate(s));
    }

    [Fact]
    public void The_keys_in_IconLibrary_and_icons_js_are_the_same_and_in_the_same_order()
    {
        var js = File.ReadAllText(Path.Combine(InlineStyleTests.RepoRoot(), "src", "DeskSlot.Web", "wwwroot", "js", "icons.js"));
        var keys = Regex.Matches(js, "\"key\": \"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(IconLibrary.Keys, keys);
        // Every icon has its bounding box, used to place the two icons of a combination.
        Assert.Equal(keys.Count, Regex.Matches(js, "\"box\": \\[").Count);
    }

    [Fact]
    public void No_key_contains_the_separator() => Assert.DoesNotContain(IconLibrary.Keys, k => k.Contains(IconLibrary.Separator));
}
