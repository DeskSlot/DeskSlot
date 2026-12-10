using DeskSlot.Core;

namespace DeskSlot.Data.Ews;

/// <summary>
/// Looks up the current address of a colleague in the address list of Exchange:
/// ResolveNames on the e-mail address only, via EwsClient (so with the DNS and Kerberos checks first, no redirects, safe
/// XML, at most 1 MB and fixed time-outs). Exactly one result counts; more than one is never guessed.
/// </summary>
public sealed class EwsAddressDirectory : IAddressDirectory
{
    private readonly EwsClient _ews;
    private readonly ICalendarOptionsProvider _options;

    public EwsAddressDirectory(EwsClient ews, ICalendarOptionsProvider options)
    {
        _ews = ews;
        _options = options;
    }

    public async Task<AddressLookupResult> LookupAsync(string email, CancellationToken ct) =>
        await LookupAsync(_ews, await _options.GetAsync(), email, ct);

    /// <summary>With given settings; also used by the connection test (step h).</summary>
    public static async Task<AddressLookupResult> LookupAsync(EwsClient ews, CalendarOptions o, string email, CancellationToken ct)
    {
        // Never a call for anything but a plain e-mail address: no names, no lists, nothing that is not an address.
        if (!AddressRules.IsLookupAddress(email)) return new(AddressLookupOutcome.Permanent, null, "InvalidAddress", AddressTexts.InvalidAddress);
        if (o.Kind != CalendarKind.ExchangeOnPremises) return new(AddressLookupOutcome.ConnectionProblem, null, "Kind", CalendarTexts.KindNotSupported);
        return Map(await ews.SendAsync(o, EwsSoap.ResolveAddress(email), ct), o.Mailbox);
    }

    /// <summary>From what happened on the wire to an outcome. Connection problems and time-outs as for the calendar (EwsCalendarService.Map).</summary>
    internal static AddressLookupResult Map(EwsCallResult call, string mailbox)
    {
        if (call.Status == EwsCallStatus.Ok) return FromAnswer(call.Parsed!, mailbox);
        if (call.Status == EwsCallStatus.SoapFault) return FromCode(call.Parsed!, mailbox);
        if (call.Status == EwsCallStatus.HttpError && call.Parsed is { Valid: true, ResponseCode: not null } p) return FromCode(p, mailbox);
        var c = EwsCalendarService.Map(call, mailbox, expectItem: false);
        // An answer that cannot be read is not temporary: never let the appointment wait on it (fall back, with a note).
        if (call.Status is EwsCallStatus.TooLarge or EwsCallStatus.InvalidXml) return new(AddressLookupOutcome.Permanent, null, c.ErrorCode, c.ErrorText);
        return new(c.Outcome switch
        {
            CalendarOutcome.ConnectionProblem => AddressLookupOutcome.ConnectionProblem,
            CalendarOutcome.Transient => AddressLookupOutcome.Transient,
            _ => AddressLookupOutcome.Permanent
        }, null, c.ErrorCode, c.ErrorText);
    }

    private static AddressLookupResult FromAnswer(EwsParsed p, string mailbox)
    {
        if (!p.IsSuccess) return FromCode(p, mailbox);
        var found = p.Resolutions ?? [];
        if (found.Count == 0) return new(AddressLookupOutcome.NotFound);
        if (found.Count > 1) return new(AddressLookupOutcome.Ambiguous, null, "Multiple");
        var one = found[0];
        if (one.RoutingType is { Length: > 0 } routing && !string.Equals(routing, "SMTP", StringComparison.OrdinalIgnoreCase)
            || !AddressRules.IsLookupAddress(one.EmailAddress))
            return new(AddressLookupOutcome.Permanent, null, "NotSmtp", AddressTexts.NotSmtp);
        return new(AddressLookupOutcome.Found, one.EmailAddress);
    }

    private static AddressLookupResult FromCode(EwsParsed p, string mailbox)
    {
        var code = p.ResponseCode;
        if (code is null) return new(AddressLookupOutcome.Permanent, null, "Fault", ConnectionTestTexts.Fault);
        if (EwsErrors.IsNoMailboxAccess(p) && code != "ErrorAccessDenied") return Convert(EwsErrors.ToResult(p, mailbox));
        return code switch
        {
            "ErrorNameResolutionNoResults" => new(AddressLookupOutcome.NotFound, null, code),
            "ErrorNameResolutionMultipleResults" => new(AddressLookupOutcome.Ambiguous, null, code),
            "ErrorNameResolutionNoMailbox" => new(AddressLookupOutcome.Permanent, null, code, AddressTexts.NoMailbox),
            "ErrorAccessDenied" => new(AddressLookupOutcome.Permanent, null, code, AddressTexts.AccessDenied),
            "ErrorServerBusy" or "ErrorTimeoutExpired" or "ErrorInternalServerTransientError" =>
                new(AddressLookupOutcome.Transient, null, code, F(AddressTexts.Other, EwsErrors.SafeCode(code))),
            "ErrorConnectionFailed" or "ErrorMailboxStoreUnavailable" => Convert(EwsErrors.ToResult(p, mailbox)),
            // Lasting or unknown: the appointment must not wait on it (fall back, with a note).
            _ => new(AddressLookupOutcome.Permanent, null, code, F(AddressTexts.Other, EwsErrors.SafeCode(code)))
        };
    }

    private static AddressLookupResult Convert(CalendarResult c) => new(c.Outcome switch
    {
        CalendarOutcome.ConnectionProblem => AddressLookupOutcome.ConnectionProblem,
        CalendarOutcome.Transient => AddressLookupOutcome.Transient,
        _ => AddressLookupOutcome.Permanent
    }, null, c.ErrorCode, c.ErrorText);

    private static string F(string format, params object[] args) => string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args);
}
