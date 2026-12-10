using System.Text.RegularExpressions;
using DeskSlot.Core;

namespace DeskSlot.Web;

/// <summary>
/// The logged-in user of the booking screens. Sam is the user key in reservations and holds: for a test user the test
/// name, for a user who signed in with SSO the internal user id. Source: "sso" or "dev".
/// </summary>
public record UserInfo(string Sam, string Name, string Email, string Organization, string Source = UserInfo.DevSource, string? Username = null,
    string Department = "")
{
    public const string DevSource = "dev";
    public const string SsoSource = "sso";

    /// <summary>Who asks, for the access rules per service.</summary>
    public AccessSubject Access => new(Sam, Organization, Department);
}

public interface IUserProvider
{
    UserInfo? GetUser(HttpContext ctx);
}

/// <summary>
/// First a session of the app after signing in with SSO (UserSession), otherwise, in Development only, a test user.
/// The rest of the app only sees UserInfo and works the same for both.
/// </summary>
public sealed class AppUserProvider : IUserProvider
{
    private readonly DevUserProvider _dev;

    public AppUserProvider(DevUserProvider dev) => _dev = dev;

    public UserInfo? GetUser(HttpContext ctx) =>
        UserSession.Current(ctx) is { } u
            ? new UserInfo(u.Id, u.DisplayName.Length > 0 ? u.DisplayName : u.Username ?? "", u.Email, u.Organization, UserInfo.SsoSource, u.Username, u.Department)
            : _dev.GetUser(ctx);
}

/// <summary>
/// DEVELOPMENT ONLY: a fake user via a cookie. Outside the Development environment this never returns a user,
/// so nobody can log in on a real server until SSO exists there. With SSO on, only a chosen test user (the cookie
/// dev_sam, "Lokaal aanmelden") counts as a session; otherwise there would always be one and the choice screen never shows.
/// </summary>
public class DevUserProvider : IUserProvider
{
    /// <summary>Allowed test user names: letters, digits, dot, underscore and hyphen, 1 to 20 characters (like a user name from AD).</summary>
    public const string NamePattern = TestUsers.NamePattern;
    public const string Cookie = "dev_sam";
    /// <summary>
    /// Organisation and department of the test user, to try the access rules without SSO. Set by /api/dev/login
    /// with organization= and department=; without the cookie the organisation is "Voorbeeldorganisatie" and there is
    /// no department, as before. An empty value means "missing".
    /// </summary>
    public const string OrganizationCookie = "dev_org";
    public const string DepartmentCookie = "dev_dept";
    public const string DefaultOrganization = "Voorbeeldorganisatie";
    public const int MaxAttributeLength = AccessRuleLimits.MaxValueLength;

    /// <summary>A usable value for the test cookies: at most MaxAttributeLength characters, no control characters.</summary>
    public static bool IsAttributeValue(string? value) => value is not null && value.Length <= MaxAttributeLength && !value.Any(char.IsControl);

    private readonly bool _dev;
    private readonly SsoRuntime? _sso;
    private readonly DeskSlot.Data.CalendarSettings? _calendar;

    /// <param name="calendar">For the e-mail domain for test users (tab "Agenda en e-mail", Development only).</param>
    /// <param name="sso">When SSO is on, a test user needs the cookie (no "DEMO" without choosing).</param>
    public DevUserProvider(IWebHostEnvironment env, DeskSlot.Data.CalendarSettings? calendar = null, SsoRuntime? sso = null)
    {
        _dev = env.IsDevelopment();
        _calendar = calendar;
        _sso = sso;
    }

    public bool IsAvailable => _dev;

    public UserInfo? GetUser(HttpContext ctx)
    {
        if (!_dev) return null;
        var sam = ctx.Request.Cookies[Cookie];
        if (sam is null || !Regex.IsMatch(sam, NamePattern))
        {
            if (_sso?.IsOn == true) return null;
            sam = "DEMO";
        }
        var name = sam == "DEMO" ? "Demo Gebruiker" : $"Testgebruiker {sam}";
        var domain = _calendar?.DevEmailDomain() is { Length: > 0 } d ? d : "voorbeeld.nl";
        var organization = ctx.Request.Cookies[OrganizationCookie] is { } o && IsAttributeValue(o) ? o.Trim() : DefaultOrganization;
        var department = ctx.Request.Cookies[DepartmentCookie] is { } dep && IsAttributeValue(dep) ? dep.Trim() : "";
        return new UserInfo(sam, name, $"{sam.ToLowerInvariant()}@{domain}", organization, UserInfo.DevSource, null, department);
    }
}
