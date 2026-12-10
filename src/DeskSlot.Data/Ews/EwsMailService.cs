using DeskSlot.Core;

namespace DeskSlot.Data.Ews;

/// <summary>
/// Sends a separate mail from the desk mailbox, in two steps, because CreateItem with SendOnly does not
/// support delegate access: CreateItem (SaveOnly) of a draft in the Drafts folder of the desk mailbox with From = the
/// desk mailbox, then SendItem without a copy (SaveItemToFolder false). Exchange checks Send As when sending; without
/// it the answer is ErrorSendAsDenied (EwsErrors: Permanent). A draft that was made but not sent is given back, so the
/// next try sends that same draft (with its current ChangeKey, from GetItem) and never makes a second one.
/// </summary>
public sealed class EwsMailService : IMailService
{
    /// <summary>A draft of a mail that is never kept (SendOnceAsync) older than this was left behind: the next send removes it.</summary>
    public static readonly TimeSpan LeftBehindAfter = TimeSpan.FromMinutes(10);

    private readonly EwsClient _ews;
    private readonly ICalendarOptionsProvider _options;
    private readonly TimeProvider _time;

    public EwsMailService(EwsClient ews, ICalendarOptionsProvider options, TimeProvider? time = null)
    {
        _ews = ews;
        _options = options;
        _time = time ?? TimeProvider.System;
    }

    private sealed class Progress
    {
        public string? DraftId;
        public bool SendStarted;
    }

    /// <summary>
    /// The day report and Nu mailen: make the draft, add the attachments, read the ChangeKey, send;
    /// whatever fails after the draft was made (an answer of Exchange, a time-out, the app stopping), the draft is
    /// removed afterwards, never kept for a next try. Is it gone when removing after a send without a known outcome
    /// (a time-out, or the app stopping), then Exchange did send it: that counts as sent, so it never goes twice.
    /// Removing that fails gives DraftLeft. Before a new draft, drafts of the same kind (Marker) older than ten minutes
    /// are removed: they were left behind by an earlier try. Only drafts with the hidden property of this app and this
    /// marker are found, so other drafts of the desk are never touched.
    /// </summary>
    public async Task<MailSendResult> SendOnceAsync(MailData mail, CancellationToken ct)
    {
        var o = await _options.GetAsync();
        if (o.Kind != CalendarKind.ExchangeOnPremises) return new(CalendarOutcome.ConnectionProblem, null, "Kind", CalendarTexts.KindNotSupported);
        var cleaned = mail.Marker is { Length: > 0 } marker ? await CleanUpAsync(o, marker, ct) : 0;
        var progress = new Progress();
        MailSendResult? result = null;
        try
        {
            result = await StepsAsync(o, mail, progress, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            result = new MailSendResult(CalendarOutcome.Transient, null, MailFailure.Cancelled);
        }
        finally
        {
            // An unexpected error on the way: still try to remove the draft (nothing to report then).
            if (result is null && progress.DraftId is { } lost)
                try { await _ews.SendAsync(o, EwsSoap.DeleteDraft(lost), CancellationToken.None); } catch (Exception) { /* the error itself goes up */ }
        }
        if (result.Outcome == CalendarOutcome.Ok || progress.DraftId is not { } draft) return result with { DraftId = null, Cleaned = cleaned };

        var unknown = progress.SendStarted && result.ErrorCode is MailFailure.Timeout or MailFailure.Cancelled;
        var removed = EwsCalendarService.Map(await _ews.SendAsync(o, EwsSoap.DeleteDraft(draft), CancellationToken.None), o.Mailbox, expectItem: false);
        if (removed.Outcome == CalendarOutcome.Ok) return result with { DraftId = null, Cleaned = cleaned };
        // Gone: after a send without a known outcome Exchange did send it; otherwise there is nothing left to remove.
        if (removed.Outcome == CalendarOutcome.NotFound) return unknown ? MailSendResult.Sent with { Cleaned = cleaned } : result with { DraftId = null, Cleaned = cleaned };
        return result with { DraftId = null, DraftLeft = true, Cleaned = cleaned };
    }

    private async Task<MailSendResult> StepsAsync(CalendarOptions o, MailData mail, Progress progress, CancellationToken ct)
    {
        var made = EwsCalendarService.Map(await _ews.SendAsync(o, EwsSoap.CreateDraft(mail, o.Mailbox), ct), o.Mailbox, expectItem: true);
        if (made.Outcome != CalendarOutcome.Ok) return From(made, null);
        var draft = made.Item!;
        progress.DraftId = draft.Id;
        foreach (var file in mail.Attachments ?? [])
        {
            var added = EwsCalendarService.Map(await _ews.SendAsync(o, EwsSoap.CreateAttachment(draft.Id, file), ct), o.Mailbox, expectItem: false);
            if (added.Outcome != CalendarOutcome.Ok) return From(added, draft.Id);
        }
        if (mail.Attachments is { Count: > 0 })
        {
            var again = EwsCalendarService.Map(await _ews.SendAsync(o, EwsSoap.GetItemId(draft.Id), ct), o.Mailbox, expectItem: true);
            if (again.Outcome != CalendarOutcome.Ok) return From(again, draft.Id);
            draft = again.Item!;
        }
        if (string.IsNullOrEmpty(draft.Version)) return new MailSendResult(CalendarOutcome.Transient, draft.Id, "NoChangeKey", null);
        progress.SendStarted = true;
        var sent = EwsCalendarService.Map(await _ews.SendAsync(o, EwsSoap.SendDraft(draft.Id, draft.Version), ct), o.Mailbox, expectItem: false);
        if (sent.Outcome != CalendarOutcome.Ok) return From(sent, draft.Id);
        progress.DraftId = null;
        return MailSendResult.Sent;
    }

    /// <summary>Removes drafts with this marker older than LeftBehindAfter (best effort; a failure only means they stay until a next send).</summary>
    private async Task<int> CleanUpAsync(CalendarOptions o, string marker, CancellationToken ct)
    {
        var found = await _ews.SendAsync(o, EwsSoap.FindDrafts(marker, _time.GetUtcNow().UtcDateTime - LeftBehindAfter, o.Mailbox), ct);
        if (found.Status != EwsCallStatus.Ok || found.Parsed is not { IsSuccess: true } p || p.ItemIds is not { Count: > 0 } ids) return 0;
        var removed = 0;
        foreach (var id in ids.Distinct())
            if (EwsCalendarService.Map(await _ews.SendAsync(o, EwsSoap.DeleteDraft(id), ct), o.Mailbox, expectItem: false).Outcome == CalendarOutcome.Ok) removed++;
        return removed;
    }

    public async Task<MailSendResult> SendAsync(MailData mail, string? draftId, CancellationToken ct)
    {
        var o = await _options.GetAsync();
        if (o.Kind != CalendarKind.ExchangeOnPremises) return new(CalendarOutcome.ConnectionProblem, draftId, "Kind", CalendarTexts.KindNotSupported);
        CalendarItemRef draft;
        if (draftId is null)
        {
            var made = EwsCalendarService.Map(await _ews.SendAsync(o, EwsSoap.CreateDraft(mail, o.Mailbox), ct), o.Mailbox, expectItem: true);
            if (made.Outcome != CalendarOutcome.Ok) return From(made, null);
            draft = made.Item!;
            if (mail.Attachments is { Count: > 0 } files)
            {
                // The attachments go on the draft before it is sent. Fails one, then the draft is removed
                // and nothing is kept: a next try makes a new, complete draft (never a mail without its attachment).
                foreach (var file in files)
                {
                    var added = EwsCalendarService.Map(await _ews.SendAsync(o, EwsSoap.CreateAttachment(draft.Id, file), ct), o.Mailbox, expectItem: false);
                    if (added.Outcome == CalendarOutcome.Ok) continue;
                    await _ews.SendAsync(o, EwsSoap.DeleteDraft(draft.Id), CancellationToken.None);
                    return From(added, null);
                }
                // The attachment gave the draft a new ChangeKey: read it, as with a kept draft.
                var again = EwsCalendarService.Map(await _ews.SendAsync(o, EwsSoap.GetItemId(draft.Id), ct), o.Mailbox, expectItem: true);
                if (again.Outcome != CalendarOutcome.Ok) return From(again, draft.Id);
                draft = again.Item!;
            }
        }
        else
        {
            // A kept draft of an earlier try: first its current ChangeKey (GetItem). Gone means it was sent then (the
            // answer got lost): sent, never again. Not a new draft: that could send the mail twice.
            var found = EwsCalendarService.Map(await _ews.SendAsync(o, EwsSoap.GetItemId(draftId), ct), o.Mailbox, expectItem: true);
            if (found.Outcome == CalendarOutcome.NotFound) return MailSendResult.Sent;
            if (found.Outcome != CalendarOutcome.Ok) return From(found, draftId);
            draft = found.Item!;
        }
        // SendItem needs the ChangeKey as well as the Id (ErrorChangeKeyRequiredForWriteOperations without it).
        if (string.IsNullOrEmpty(draft.Version)) return new MailSendResult(CalendarOutcome.Transient, draft.Id, "NoChangeKey", null);
        var sent = EwsCalendarService.Map(await _ews.SendAsync(o, EwsSoap.SendDraft(draft.Id, draft.Version), ct), o.Mailbox, expectItem: false);
        return sent.Outcome == CalendarOutcome.Ok ? MailSendResult.Sent : From(sent, draft.Id);
    }

    public async Task DeleteDraftAsync(string draftId, CancellationToken ct)
    {
        var o = await _options.GetAsync();
        if (o.Kind != CalendarKind.ExchangeOnPremises) return;
        await _ews.SendAsync(o, EwsSoap.DeleteDraft(draftId), ct);
    }

    private static MailSendResult From(CalendarResult r, string? draftId) => new(r.Outcome, draftId, r.ErrorCode, r.ErrorText);
}
