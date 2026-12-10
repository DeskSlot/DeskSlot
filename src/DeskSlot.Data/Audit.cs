using DeskSlot.Core;

namespace DeskSlot.Data;

public static class Audit
{
    /// <summary>
    /// Adds an audit line with a fixed key and its parameters: Action holds the key, Details the parameters
    /// as JSON. <paramref name="who"/> is a name made with <see cref="AuditWho.Name"/> or one of the keys of AuditWho.
    /// </summary>
    public static void Add(AppDbContext db, string who, AuditEvent e) => db.AuditLog.Add(Entry(who, e));

    /// <summary>The line as it is stored (also for the tests of the tab Auditlog).</summary>
    public static AuditEntry Entry(string who, AuditEvent e, DateTime? whenUtc = null) =>
        new() { WhenUtc = whenUtc ?? DateTime.UtcNow, Who = who, Action = e.Key, Details = e.Details };
}
