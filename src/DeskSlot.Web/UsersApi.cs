using System.Globalization;
using System.Security.Claims;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Web;

/// <summary>
/// Tab "Gebruikers": the users who signed in with SSO, their role and block, and the allowed
/// organisations. Only for admins (the /api/admin group). The details come from the provider and cannot be edited here.
/// </summary>
public static class UsersApi
{
    public sealed record RoleRequest(string? Role);
    /// <summary>The search of the tab: in the body, so a name never lands in an address or a log of IIS.</summary>
    public sealed record SearchRequest(string? Q, string? Organization, string? Department, string? Role = null);
    public sealed record AccessRequest(List<string>? AllowedOrganizations, bool ConfirmExclusion = false);


    public static void Map(RouteGroupBuilder admin)
    {
        // POST only because the search text is in the body; it changes nothing and writes no audit line.
        admin.MapPost("/users/search", async (SearchRequest? req, SsoUsers users, ISchedulingOptionsProvider scheduling) =>
        {
            // The filter on role: empty or missing = all (an older screen sends none); exact role codes only.
            var role = req?.Role?.Trim() ?? "";
            if (role.Length > 0 && !AppUserRules.AssignableRoles.Contains(role, StringComparer.Ordinal))
                return Results.BadRequest(new { error = AccessTexts.UnknownRoleFilter });
            var list = await users.ListAsync(req?.Q, req?.Organization, req?.Department, role);
            var zone = LocalTime.Zone(scheduling);   // Local time, not UTC
            return Results.Ok(new
            {
                total = list.Total,
                max = SsoUsers.MaxListed,
                organizations = list.Organizations,
                departments = list.Departments,
                users = list.Users.Select(r => new
                {
                    id = r.User.Id,
                    name = r.User.DisplayName,
                    username = r.User.Username,
                    email = r.User.Email,
                    organization = r.User.Organization,
                    department = r.User.Department,
                    givenName = r.User.GivenName,
                    role = r.User.Role,
                    blocked = r.User.Blocked,
                    firstLogin = LocalTime.Format(r.User.FirstLoginUtc, zone),
                    lastLogin = LocalTime.Format(r.User.LastLoginUtc, zone),
                    identities = r.Identities
                })
            });
        });

        admin.MapPut("/users/{id}/role", async (string id, RoleRequest req, ClaimsPrincipal user, SsoUsers users) =>
            await users.SetRoleAsync(id, req.Role ?? "", Who(user)) is { } error ? Results.BadRequest(new { error }) : Results.Ok());

        admin.MapPost("/users/{id}/block", async (string id, ClaimsPrincipal user, SsoUsers users) =>
            await users.SetBlockedAsync(id, true, Who(user), SelfId(user)) is { } error ? Results.BadRequest(new { error }) : Results.Ok());

        admin.MapPost("/users/{id}/unblock", async (string id, ClaimsPrincipal user, SsoUsers users) =>
            await users.SetBlockedAsync(id, false, Who(user), SelfId(user)) is { } error ? Results.BadRequest(new { error }) : Results.Ok());

        admin.MapGet("/access", async (AccessSettings access) => Results.Ok(new
        {
            allowedOrganizations = await access.GetAllowedAsync(),
            knownOrganizations = await access.GetKnownAsync(),
            maxOrganizations = AccessRules.MaxOrganizations,
            departmentSeparator = await access.GetSeparatorAsync()
        }));

        admin.MapPut("/access", async (AccessRequest req, ClaimsPrincipal user, AccessSettings access) =>
        {
            var r = await access.SaveAsync(req.AllowedOrganizations, Who(user), req.ConfirmExclusion);
            if (r.Errors.Count > 0) return Results.BadRequest(new { errors = r.Errors });
            // Users with a role would be shut out: ask first.
            if (r.NeedsConfirmation) return Results.Json(new { error = "ExcludesRoles", message = AccessTexts.ExcludesRoles, users = r.Excluded }, statusCode: 409);
            return Results.Ok(new { allowedOrganizations = await access.GetAllowedAsync() });
        });
    }

    private static string Who(ClaimsPrincipal user) => AuditWho.Of(user);

    /// <summary>The internal id of the admin when signed in with SSO; null for a local admin.</summary>
    private static string? SelfId(ClaimsPrincipal user) =>
        user.FindFirst(LocalAuth.SourceClaim)?.Value == UserSession.SsoSource ? user.FindFirst(UserSession.UserIdClaim)?.Value : null;
}
