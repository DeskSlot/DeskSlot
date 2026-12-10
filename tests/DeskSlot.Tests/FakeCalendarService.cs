using DeskSlot.Core;

namespace DeskSlot.Tests;

/// <summary>
/// Calendar in memory, only for tests: records every call and can fail on request. Never registered in
/// the app.
/// </summary>
internal sealed class FakeCalendarService : ICalendarService
{
    private int _next;
    public Dictionary<string, AppointmentData> Items { get; } = new();
    public Dictionary<string, int> Versions { get; } = new();
    public List<string> Calls { get; } = new();
    /// <summary>Outcomes to return for the next calls (any kind of call), before doing anything.</summary>
    public Queue<CalendarResult> Failures { get; } = new();
    /// <summary>The next create makes the item but the answer gets lost (time-out): Transient.</summary>
    public bool LoseNextCreateAnswer { get; set; }
    /// <summary>Runs during a call, before it returns: to change the database while the worker is busy.</summary>
    public Func<Task>? DuringCall { get; set; }

    public static CalendarResult Fail(CalendarOutcome outcome, string code = "Proef") => new(outcome, null, code, "Proeffout " + code);

    private async Task<CalendarResult?> StartAsync(string call)
    {
        Calls.Add(call);
        if (DuringCall is { } during) { DuringCall = null; await during(); }
        return Failures.Count > 0 ? Failures.Dequeue() : null;
    }

    private CalendarItemRef Ref(string id) => new(id, "v" + Versions[id]);

    public async Task<CalendarResult> CreateAsync(AppointmentData data, CancellationToken ct)
    {
        if (await StartAsync("create") is { } fail) return fail;
        var id = "item-" + ++_next;
        Items[id] = data;
        Versions[id] = 1;
        if (LoseNextCreateAnswer) { LoseNextCreateAnswer = false; return Fail(CalendarOutcome.Transient, "Timeout"); }
        return CalendarResult.Done(Ref(id));
    }

    public async Task<CalendarResult> UpdateAsync(CalendarItemRef item, AppointmentData data, CancellationToken ct)
    {
        if (await StartAsync("update " + item.Id) is { } fail) return fail;
        if (!Items.TryGetValue(item.Id, out var before)) return new CalendarResult(CalendarOutcome.NotFound);
        // Like EWS: the hidden property (reservation id) and the attendee stay as they were.
        Items[item.Id] = data with { ReservationId = before.ReservationId, Attendee = before.Attendee };
        Notified.Add(data.Attendee != null);
        Versions[item.Id]++;
        return CalendarResult.Done(Ref(item.Id));
    }

    /// <summary>For each update or cancel: was the attendee to be told?</summary>
    public List<bool> Notified { get; } = new();

    public async Task<CalendarResult> CancelAsync(CalendarItemRef item, bool notifyAttendee, CancellationToken ct)
    {
        if (await StartAsync("cancel " + item.Id) is { } fail) return fail;
        Notified.Add(notifyAttendee);
        return Items.Remove(item.Id) ? CalendarResult.Done() : new CalendarResult(CalendarOutcome.NotFound);
    }

    public async Task<CalendarResult> FindByReservationAsync(Guid reservationId, DateTime aroundUtc, CancellationToken ct)
    {
        if (await StartAsync("find") is { } fail) return fail;
        var hit = Items.FirstOrDefault(i => i.Value.ReservationId == reservationId);
        return hit.Key is null ? new CalendarResult(CalendarOutcome.NotFound) : CalendarResult.Done(Ref(hit.Key));
    }
}
