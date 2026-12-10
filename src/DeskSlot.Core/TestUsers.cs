using System.Text.RegularExpressions;

namespace DeskSlot.Core;

/// <summary>Names of the test users in Development (/api/dev/login?sam=user1). An internal user id (a GUID, 36 characters) never matches.</summary>
public static class TestUsers
{
    /// <summary>Letters, digits, dot, underscore and hyphen, 1 to 20 characters (like a user name from AD).</summary>
    public const string NamePattern = "^[A-Za-z0-9._-]{1,20}$";

    public static bool IsTestName(string? name) => name is not null && Regex.IsMatch(name, NamePattern);
}
