using System.Globalization;

namespace DeskSlot.Core;

public enum SessionAge { Valid, TooOld, NoStart }

/// <summary>
/// Absolute maximum duration of an admin session: counted from the login,
/// whatever happens in between (the 30 minutes without use come on top). Fixed in the code for now; the same limit
/// must apply to SSO sessions later.
/// </summary>
public static class SessionLimit
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(8);
    /// <summary>A local admin session ends after this time without a request (sliding); also the default for SSO rights.</summary>
    public static readonly TimeSpan Idle = TimeSpan.FromMinutes(30);

    /// <summary>The login time as stored in the session (UTC, round-trip format).</summary>
    public static string Format(DateTime loginUtc) => loginUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    public static DateTime? Parse(string? value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) && t.Kind == DateTimeKind.Utc ? t : null;

    /// <summary>NoStart: a session without (valid) login time, from before this rule; it must log in again once.</summary>
    public static SessionAge Check(string? loginValue, DateTime nowUtc) =>
        Parse(loginValue) is not { } login ? SessionAge.NoStart
        : nowUtc - login >= MaxAge ? SessionAge.TooOld
        : SessionAge.Valid;
}
