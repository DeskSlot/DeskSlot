using System.Globalization;
using DeskSlot.Core;

namespace DeskSlot.Data.Ews;

/// <summary>
/// The calendar link for Exchange on-premises: appointments in the calendar of the desk
/// mailbox, as the service account (delegate access, no impersonation), via EwsClient (so with the Kerberos check
/// first). Creating and finding, moving and cancelling.
/// </summary>
public sealed class EwsCalendarService : ICalendarService
{
    private readonly EwsClient _ews;
    private readonly ICalendarOptionsProvider _options;

    public EwsCalendarService(EwsClient ews, ICalendarOptionsProvider options)
    {
        _ews = ews;
        _options = options;
    }

    public async Task<CalendarResult> CreateAsync(AppointmentData data, CancellationToken ct)
    {
        var o = await _options.GetAsync();
        if (o.Kind != CalendarKind.ExchangeOnPremises) return new(CalendarOutcome.ConnectionProblem, null, "Kind", CalendarTexts.KindNotSupported);
        return Map(await _ews.SendAsync(o, EwsSoap.CreateAppointment(data, o.Mailbox), ct), o.Mailbox, expectItem: true);
    }

    public async Task<CalendarResult> FindByReservationAsync(Guid reservationId, DateTime aroundUtc, CancellationToken ct)
    {
        var o = await _options.GetAsync();
        if (o.Kind != CalendarKind.ExchangeOnPremises) return new(CalendarOutcome.ConnectionProblem, null, "Kind", CalendarTexts.KindNotSupported);
        var r = Map(await _ews.SendAsync(o, EwsSoap.FindByReservation(reservationId, o.Mailbox), ct), o.Mailbox, expectItem: false);
        // Found nothing: a successful answer without an item.
        return r.Outcome == CalendarOutcome.Ok && r.Item is null ? new CalendarResult(CalendarOutcome.NotFound) : r;
    }

    public async Task<CalendarResult> UpdateAsync(CalendarItemRef item, AppointmentData data, CancellationToken ct)
    {
        var o = await _options.GetAsync();
        if (o.Kind != CalendarKind.ExchangeOnPremises) return new(CalendarOutcome.ConnectionProblem, null, "Kind", CalendarTexts.KindNotSupported);
        var r = Map(await _ews.SendAsync(o, EwsSoap.UpdateAppointment(item.Id, data), ct), o.Mailbox, expectItem: false);
        // The answer normally carries the item with its new change key; without it, keep the id (the version is informative only).
        return r.Outcome == CalendarOutcome.Ok && r.Item is null ? CalendarResult.Done(item with { Version = null }) : r;
    }

    public async Task<CalendarResult> CancelAsync(CalendarItemRef item, bool notifyAttendee, CancellationToken ct)
    {
        var o = await _options.GetAsync();
        if (o.Kind != CalendarKind.ExchangeOnPremises) return new(CalendarOutcome.ConnectionProblem, null, "Kind", CalendarTexts.KindNotSupported);
        return Map(await _ews.SendAsync(o, EwsSoap.DeleteAppointment(item.Id, notifyAttendee), ct), o.Mailbox, expectItem: false);
    }

    /// <summary>
    /// From what happened on the wire to an outcome for the outbox. ConnectionProblem only when nothing can have been
    /// created (unknown name, no ticket, no connection, refused login, wrong address); an answer that may have come after the item was
    /// made (time-out, broken connection, server error) is Transient, so the next attempt searches first.
    /// </summary>
    internal static CalendarResult Map(EwsCallResult call, string mailbox, bool expectItem)
    {
        switch (call.Status)
        {
            case EwsCallStatus.Ok:
                var p = call.Parsed!;
                if (p.IsSuccess)
                    return p.ItemId is { Length: > 0 } id ? CalendarResult.Done(new CalendarItemRef(id, p.ChangeKey))
                        : expectItem ? new(CalendarOutcome.Transient, null, "NoItemId", null) : CalendarResult.Done();
                return EwsErrors.ToResult(p, mailbox);
            case EwsCallStatus.SoapFault:
                return EwsErrors.ToResult(call.Parsed!, mailbox);
            case EwsCallStatus.NameNotResolved:
                return new(CalendarOutcome.ConnectionProblem, null, "DNS", call.Detail);
            case EwsCallStatus.KerberosBlocked:
                return new(CalendarOutcome.ConnectionProblem, null, "Kerberos", call.Kerberos?.Text);
            case EwsCallStatus.InvalidSettings:
                return new(CalendarOutcome.ConnectionProblem, null, "Settings", call.Detail);
            case EwsCallStatus.Unauthorized:
                return new(CalendarOutcome.ConnectionProblem, null, "HTTP 401", ConnectionTestTexts.LoginRefused);
            case EwsCallStatus.Forbidden:
                return new(CalendarOutcome.ConnectionProblem, null, "HTTP 403", ConnectionTestTexts.LoginForbidden);
            case EwsCallStatus.Redirect:
                return new(CalendarOutcome.ConnectionProblem, null, "Redirect", ConnectionTestTexts.LoginRedirect);
            case EwsCallStatus.NotFound:
                return new(CalendarOutcome.ConnectionProblem, null, "HTTP 404", ConnectionTestTexts.LoginNotFound);
            case EwsCallStatus.Certificate:
                return new(CalendarOutcome.ConnectionProblem, null, "Certificate", ConnectionTestTexts.LoginCertificate);
            case EwsCallStatus.ConnectFailed:
                return new(CalendarOutcome.ConnectionProblem, null, "Connect", ConnectionTestTexts.LoginNetwork);
            case EwsCallStatus.Timeout:
                return new(CalendarOutcome.Transient, null, "Timeout", F(ConnectionTestTexts.LoginTimeout, (int)EwsHttp.RequestTimeout.TotalSeconds));
            case EwsCallStatus.HttpError:
                return call.Parsed is { Valid: true } hp && hp.ResponseCode != null ? EwsErrors.ToResult(hp, mailbox)
                    : new(CalendarOutcome.Transient, null, $"HTTP {call.HttpStatus}", F(ConnectionTestTexts.LoginHttpError, call.HttpStatus));
            case EwsCallStatus.TooLarge:
                return new(CalendarOutcome.Transient, null, "TooLarge", ConnectionTestTexts.LoginTooLarge);
            case EwsCallStatus.InvalidXml:
                return new(CalendarOutcome.Transient, null, "InvalidXml", ConnectionTestTexts.LoginInvalidXml);
            default:
                return new(CalendarOutcome.Transient, null, call.Status.ToString(), ConnectionTestTexts.LoginNetwork);
        }
    }

    private static string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);
}
