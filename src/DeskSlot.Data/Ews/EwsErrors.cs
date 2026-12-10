using System.Globalization;
using DeskSlot.Core;

namespace DeskSlot.Data.Ews;

/// <summary>
/// The one place that sorts EWS response codes into outcomes for the outbox and texts for the connection test.
/// Exchange answers a mailbox without rights not with ErrorAccessDenied but with ErrorConnectionFailed and the text
/// "Cannot open mailbox ..."; that is a lasting configuration error, not a connection problem.
/// </summary>
public static class EwsErrors
{
    public static bool IsNoMailboxAccess(EwsParsed p) =>
        p.ResponseCode is "ErrorAccessDenied" or "ErrorFolderNotFound"
        || (p.ResponseCode == "ErrorConnectionFailed" && (p.MessageText ?? "").Contains("Cannot open mailbox", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A response code as it may be shown and stored: only letters, digits and a few signs, at most 80;
    /// anything else becomes "Unknown". A real EWS code is a name like ErrorServerBusy.
    /// </summary>
    public static string SafeCode(string? code) =>
        code is { Length: > 0 and <= 80 } && code.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-' or '.' or ' ') ? code : "Unknown";

    /// <summary>The outcome for a response message that is not NoError.</summary>
    public static CalendarResult ToResult(EwsParsed p, string mailbox)
    {
        var code = SafeCode(p.ResponseCode);
        if (IsNoMailboxAccess(p)) return new(CalendarOutcome.Permanent, null, "NoMailboxAccess", F(ConnectionTestTexts.MailboxNoAccess, mailbox));
        return code switch
        {
            "ErrorNonExistentMailbox" => new(CalendarOutcome.Permanent, null, code, F(ConnectionTestTexts.MailboxNotFound, mailbox)),
            "ErrorSendAsDenied" => new(CalendarOutcome.Permanent, null, code, ConnectionTestTexts.SendAsDenied),
            "ErrorItemNotFound" => new(CalendarOutcome.NotFound, null, code, ConnectionTestTexts.ItemNotFound),
            "ErrorConnectionFailed" or "ErrorMailboxStoreUnavailable" => new(CalendarOutcome.ConnectionProblem, null, code, F(ConnectionTestTexts.MailboxConnectionFailed, code)),
            // Busy or temporary trouble on the server, and anything unknown: try again later (Failed after 24 hours).
            _ => new(CalendarOutcome.Transient, null, code, F(ConnectionTestTexts.MailboxOther, SafeCode(code)))
        };
    }

    private static string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);
}
