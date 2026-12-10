namespace DeskSlot.Core;

/// <summary>
/// Dutch names of the roles in server messages and audit lines (one place). The admin screen has its own
/// list (ROLE_LABELS in admin.js). Both move to the language file.
/// </summary>
public static class RoleTexts
{
    public static string Name(string role) => role switch
    {
        Roles.Admin => "Beheerder",
        Roles.Desk => "Baliemedewerker",
        Roles.User => "Gebruiker",
        _ => role
    };
}
