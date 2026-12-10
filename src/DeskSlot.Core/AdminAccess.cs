using System.Security.Claims;

namespace DeskSlot.Core;

/// <summary>Who may do what in admin. Kept apart from AuthPolicies so it can be tested without a web server.</summary>
public static class AdminAccess
{
    /// <summary>All admin functions: rules, services, start page, settings, audit log.</summary>
    public static bool IsAdmin(ClaimsPrincipal user) => Allowed(user, Roles.Admin);

    /// <summary>Desk functions (bookings, attendance): desk staff or admin.</summary>
    public static bool IsDesk(ClaimsPrincipal user) => Allowed(user, Roles.Admin, Roles.Desk);

    private static bool Allowed(ClaimsPrincipal user, params string[] roles) =>
        user.Identity?.IsAuthenticated == true
        && roles.Any(user.IsInRole)
        && !user.HasClaim("mustchange", "1");
}
