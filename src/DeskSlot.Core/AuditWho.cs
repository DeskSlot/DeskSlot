using System.Security.Claims;

namespace DeskSlot.Core;

/// <summary>
/// Who did it, as stored in the audit log: the name of a person as it is, or a fixed key for the system,
/// the command line, SSO or unknown. A key starts with ~; a real name that starts with ~ is stored with one extra ~,
/// so a typed name can never look like a key. The Dutch word comes only when the line is shown (<see cref="Display"/>).
/// </summary>
public static class AuditWho
{
    public const string System = "~system";
    public const string CommandLine = "~commandline";
    public const string Sso = "~sso";
    public const string Unknown = "~unknown";

    public static readonly IReadOnlyList<string> Keys = new[] { System, CommandLine, Sso, Unknown };

    /// <summary>A person's name for the audit log (null: unknown).</summary>
    public static string Name(string? name) =>
        name is null ? Unknown : name.StartsWith('~') ? "~" + name : name;

    /// <summary>The signed-in user of a request; the one place for "unknown" when there is no name.</summary>
    public static string Of(ClaimsPrincipal? user) => Name(user?.Identity?.Name);

    /// <summary>The text on the tab Auditlog (and the blocks that show who did something).</summary>
    public static string Display(string stored) => stored switch
    {
        System => AuditTexts.WhoSystem,
        CommandLine => AuditTexts.WhoCommandLine,
        Sso => AuditTexts.WhoSso,
        Unknown => AuditTexts.WhoUnknown,
        _ when stored.StartsWith("~~", StringComparison.Ordinal) => stored[1..],
        _ => stored
    };
}
