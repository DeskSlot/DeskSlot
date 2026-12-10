using Microsoft.AspNetCore.Authorization;
using DeskSlot.Core;

namespace DeskSlot.Web;

/// <summary>Admin authorization policies; the rules themselves are in AdminAccess (tested).</summary>
public static class AuthPolicies
{
    public const string Admin = "Admin";
    public const string Desk = "Desk";

    public static void Add(AuthorizationOptions o)
    {
        o.AddPolicy(Admin, p => p.RequireAssertion(c => AdminAccess.IsAdmin(c.User)));
        o.AddPolicy(Desk, p => p.RequireAssertion(c => AdminAccess.IsDesk(c.User)));
    }
}
