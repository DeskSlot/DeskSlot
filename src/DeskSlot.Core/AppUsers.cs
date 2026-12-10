namespace DeskSlot.Core;

/// <summary>
/// A user of the app who signs in with SSO. Id is the internal user id: it is the
/// user key in reservations, holds, People and the calendar outbox (Reservation.Sam). External keys live in
/// UserIdentity, so a second provider (or a switch, for example to Entra ID) can be one more link to the same user.
/// Only what the app needs is kept: no SID, no UPN, no other claims.
/// </summary>
public class AppUser
{
    /// <summary>A GUID as text (36 characters), so it can never look like a test user name (at most 20 characters).</summary>
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";
    /// <summary>Last known address; empty when the provider sent none (then the rules for "no address" apply).</summary>
    public string Email { get; set; } = "";
    public string Organization { get; set; } = "";
    /// <summary>As received, not split (a separator may become a setting later).</summary>
    public string Department { get; set; } = "";
    /// <summary>Readable name for admin screens only; never used to recognise a user.</summary>
    public string? Username { get; set; }
    /// <summary>
    /// The first name, only for {aanhef} in the mails; empty when no claim is set or none was sent.
    /// Updated at every sign-in like the other details; never copied into a reservation.
    /// </summary>
    public string GivenName { get; set; } = "";
    /// <summary>
    /// Roles.User, unless an admin gave Desk or Admin in the app. Never from the token: read from
    /// the database on every request.
    /// </summary>
    public string Role { get; set; } = Roles.User;
    public DateTime FirstLoginUtc { get; set; }
    public DateTime LastLoginUtc { get; set; }
    /// <summary>Set by an admin: no sign-in, and an existing session is refused on the next request.</summary>
    public bool Blocked { get; set; }
}

/// <summary>One external identity of a user: the provider (its issuer) and the key value, opaque text never converted.</summary>
public class UserIdentity
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public string Provider { get; set; } = "";
    public string Value { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
}

public static class AppUserRules
{
    /// <summary>May this user have a session now? Checked at signing in and on every request.</summary>
    public static bool MaySignIn(AppUser user) => !user.Blocked;

    /// <summary>The roles an admin can give a user who signs in with SSO.</summary>
    public static readonly string[] AssignableRoles = { Roles.User, Roles.Desk, Roles.Admin };

    public static bool HasRights(string role) => role is Roles.Admin or Roles.Desk;

    /// <summary>Prefix of the name of an admin or desk user who signed in with SSO.</summary>
    public const string NamePrefix = "sso:";

    /// <summary>
    /// The name of an SSO user with rights in the audit log and the log: the user name for
    /// reading, with the internal id that never changes, so a renamed user or two users with the same user name from
    /// two forests stay apart. Without a user name only the id. Older audit lines keep the name they were written with.
    /// </summary>
    public static string AdminName(string? username, string id) =>
        string.IsNullOrWhiteSpace(username) ? $"{NamePrefix}(id {id})" : $"{NamePrefix}{username} (id {id})";

    /// <summary>
    /// Would this change leave the app without an admin? An admin is an active local account with the role Admin, or
    /// a user (SSO) with the role Admin who is not blocked. A change that takes the rights away from the last one is refused.
    /// </summary>
    public static bool LeavesNoAdmin(AppUser target, string newRole, bool newBlocked, int activeLocalAdmins, int activeSsoAdmins)
    {
        var wasAdmin = target.Role == Roles.Admin && !target.Blocked;
        var staysAdmin = newRole == Roles.Admin && !newBlocked;
        return wasAdmin && !staysAdmin && activeLocalAdmins + activeSsoAdmins - 1 <= 0;
    }
}

/// <summary>Which organisations may sign in: an empty list means everyone.</summary>
public static class AccessRules
{
    public const int MaxOrganizations = 200;
    public const int MaxNameLength = 200;

    /// <summary>Exact match, ignoring case and outer spaces. With a list, a user without an organisation is not allowed.</summary>
    public static bool IsOrganizationAllowed(IReadOnlyCollection<string> allowed, string? organization) =>
        allowed.Count == 0
        || (!string.IsNullOrWhiteSpace(organization) && allowed.Any(a => string.Equals(a.Trim(), organization.Trim(), StringComparison.OrdinalIgnoreCase)));

    /// <summary>Trimmed, without empty lines and duplicates (ignoring case), in the order given.</summary>
    public static List<string> Normalize(IEnumerable<string>? names) =>
        (names ?? Array.Empty<string>()).Select(n => (n ?? "").Trim()).Where(n => n.Length > 0)
            .DistinctBy(n => n.ToLowerInvariant()).ToList();

    /// <summary>Dutch errors (texts in AccessTexts); empty when the list is valid.</summary>
    public static List<string> Validate(IReadOnlyCollection<string> names)
    {
        var errors = new List<string>();
        if (names.Count > MaxOrganizations) errors.Add(AccessTexts.TooMany(MaxOrganizations));
        if (names.Any(n => n.Length > MaxNameLength || n.Any(char.IsControl))) errors.Add(AccessTexts.BadName(MaxNameLength));
        return errors;
    }
}

/// <summary>Texts of user management and access, in one place.</summary>
public static class AccessTexts
{
    public static string TooMany(int max) => $"Er kunnen hooguit {max} organisaties in de lijst staan.";
    public static string BadName(int max) => $"Een organisatienaam mag hooguit {max} tekens hebben en geen stuurtekens.";
    public const string LastAdmin = "Dit kan niet: dan is er geen beheerder meer. Geef eerst een ander de rol Beheerder.";
    public const string NotYourself = "Je kunt jezelf niet blokkeren.";
    public const string UnknownRole = "Onbekende rol.";
    /// <summary>The filter on role of the page Gebruikers got a value that is not a role.</summary>
    public const string UnknownRoleFilter = "Kies een rol uit de lijst: Beheerder, Baliemedewerker of Gebruiker.";
    public const string UserNotFound = "Deze gebruiker bestaat niet.";

    public static string ExcludedUser(string name, string role, string organization) =>
        $"{name} ({RoleTexts.Name(role)}, {(organization.Length == 0 ? "geen organisatie" : organization)})";
    public const string ExcludesRoles = "Let op: met deze lijst kunnen deze gebruikers met een rol zich niet meer met SSO aanmelden. De lokale noodtoegang blijft werken. Toch opslaan?";
}

