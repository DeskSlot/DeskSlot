using DeskSlot.Core;

namespace DeskSlot.Tests;

public class SessionLimitTests
{
    private static readonly DateTime Login = new(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_session_is_valid_until_8_hours_after_logging_in()
    {
        var value = SessionLimit.Format(Login);
        Assert.Equal(SessionAge.Valid, SessionLimit.Check(value, Login));
        Assert.Equal(SessionAge.Valid, SessionLimit.Check(value, Login.AddHours(8).AddSeconds(-1)));
        Assert.Equal(SessionAge.TooOld, SessionLimit.Check(value, Login.AddHours(8)));
        Assert.Equal(SessionAge.TooOld, SessionLimit.Check(value, Login.AddDays(3)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("geen tijd")]
    [InlineData("2026-10-12T08:00:00")]          // no time zone: not accepted
    [InlineData("2026-10-12T08:00:00+02:00")]    // not UTC
    public void A_session_without_a_valid_login_time_must_log_in_again(string? value) =>
        Assert.Equal(SessionAge.NoStart, SessionLimit.Check(value, Login));

    [Fact]
    public void The_login_time_survives_formatting_and_reading()
    {
        Assert.Equal(Login, SessionLimit.Parse(SessionLimit.Format(Login)));
        Assert.Equal(TimeSpan.FromHours(8), SessionLimit.MaxAge);
    }
}
