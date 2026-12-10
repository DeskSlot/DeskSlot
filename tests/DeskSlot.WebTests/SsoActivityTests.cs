using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>The idle time-out of SSO rights, without the web server.</summary>
public class SsoActivityTests
{
    private static readonly DateTime Login = new(2026, 10, 16, 8, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(30);

    [Fact]
    public void Activity_keeps_the_session_active_and_a_long_pause_ends_it_for_good()
    {
        var a = new SsoActivity();
        Assert.True(a.Touch("s1", Login, Login.AddMinutes(1), Idle));
        Assert.True(a.Touch("s1", Login, Login.AddMinutes(30), Idle));
        Assert.True(a.Touch("s1", Login, Login.AddMinutes(59), Idle));
        Assert.False(a.Touch("s1", Login, Login.AddMinutes(90), Idle));
        Assert.False(a.Touch("s1", Login, Login.AddMinutes(91), Idle));   // stays ended
        Assert.True(a.Touch("s2", Login.AddMinutes(91), Login.AddMinutes(91), Idle));   // a new sign-in
    }

    [Fact]
    public void An_unknown_session_counts_from_the_moment_of_signing_in()
    {
        // After a restart the memory is empty: an older session gets no rights until a new sign-in (the safe side).
        Assert.True(new SsoActivity().Touch("s", Login, Login.AddMinutes(10), Idle));
        Assert.False(new SsoActivity().Touch("s", Login, Login.AddMinutes(45), Idle));
    }
}
