using DeskSlot.Core;

namespace DeskSlot.Tests;

/// <summary>The direct link to the calendar of one service, /?service=12.</summary>
public class BookingLinkTests
{
    [Fact]
    public void The_link_is_the_root_with_the_service_id()
    {
        Assert.Equal("/?service=12", BookingLink.PathFor(12));
        Assert.Equal("service", BookingLink.ServiceParameter);
    }

    [Theory]
    [InlineData("12", 12)]
    [InlineData("1", 1)]
    [InlineData("2147483647", int.MaxValue)]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("0", null)]
    [InlineData("-1", null)]
    [InlineData("+1", null)]
    [InlineData(" 1", null)]
    [InlineData("1 ", null)]
    [InlineData("1a", null)]
    [InlineData("1.0", null)]
    [InlineData("2147483648", null)]
    [InlineData("/evil", null)]
    public void Only_digits_above_zero_are_a_service(string? value, int? expected) =>
        Assert.Equal(expected, BookingLink.ServiceOf(value));

    [Theory]
    [InlineData("7", "/?service=7")]
    [InlineData(null, "/")]
    [InlineData("x", "/")]
    [InlineData("//elders.voorbeeld.nl", "/")]
    public void The_way_back_after_signing_in_is_the_link_or_the_root(string? value, string expected)
    {
        Assert.Equal(expected, BookingLink.ReturnPath(value));
        Assert.True(OidcRules.IsLocalReturnUrl(BookingLink.ReturnPath(value)));
    }
}
