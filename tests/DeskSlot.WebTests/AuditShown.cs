using DeskSlot.Core;

namespace DeskSlot.WebTests;

/// <summary>Tests read an audit line as the tab Auditlog shows it (the Dutch text made from the key).</summary>
public static class AuditShown
{
    public static string ActionText(this AuditEntry e) => AuditView.Show(e).Action;
    public static string Text(this AuditEntry e) => AuditView.Show(e).Details;
    public static string WhoText(this AuditEntry e) => AuditView.Show(e).Who;

    /// <summary>A copy with Action and Details as shown on the tab (Who stays as stored: a name or a key of AuditWho).</summary>
    public static AuditEntry Shown(this AuditEntry e)
    {
        var v = AuditView.Show(e);
        return new AuditEntry { Id = e.Id, WhenUtc = e.WhenUtc, Who = e.Who, Action = v.Action, Details = v.Details };
    }
}
