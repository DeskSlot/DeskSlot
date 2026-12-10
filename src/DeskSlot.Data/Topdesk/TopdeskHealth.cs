using DeskSlot.Core;

namespace DeskSlot.Data.Topdesk;

/// <summary>The state of TOPdesk for the tab Verbinding: working, or a fault since a moment, with the next attempt.</summary>
public sealed record TopdeskHealthState(bool Down, DateTime? SinceUtc, DateTime? NextAttemptUtc, string? Code);

/// <summary>
/// Whether TOPdesk answers, in memory: every call for a user and every light check counts (the
/// connection test only when it succeeds: then TOPdesk answers again). Two failures in a row start event 1008 (again
/// every 4 hours while it lasts, through <see cref="ProblemTracker"/>); the first usable answer ends it (1900, with the
/// duration from the first failure, the moment "Storing sinds" on the screen). A call that the gate refused (waiting or
/// the ceiling) is no attempt and does not count.
/// </summary>
public sealed class TopdeskHealth
{
    /// <summary>How many failures in a row make a fault (two, so one lost answer is not an alarm).</summary>
    public const int FailuresForFault = 2;
    /// <summary>The light check (GET /version) when there was no real call for this long.</summary>
    public static readonly TimeSpan ProbeInterval = TimeSpan.FromMinutes(5);

    private readonly TimeProvider _time;
    private readonly ProblemTracker? _tracker;
    private readonly object _lock = new();
    private int _failures;
    private DateTime? _since;
    private string? _code;
    private DateTime _lastAttemptUtc = DateTime.MinValue;

    public TopdeskHealth(TimeProvider time, ProblemTracker? tracker = null)
    {
        _time = time;
        _tracker = tracker;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    /// <summary>The outcome of one attempt (a call for a user or the light check). <paramref name="code"/>: the fixed code of a failure.</summary>
    public void Record(bool ok, string? code = null)
    {
        bool fault;
        DateTime? since;
        lock (_lock)
        {
            _lastAttemptUtc = Now;
            if (ok)
            {
                _failures = 0; _since = null; _code = null;
                fault = false;
            }
            else
            {
                _failures++;
                _since ??= Now;
                _code = code;
                fault = _failures >= FailuresForFault;
            }
            since = _since;
        }
        // Recovered writes 1900 only when 1008 was written.
        if (fault) _tracker?.ProblemSince(OperationalEvents.TopdeskDown, since, code ?? OperationalEvents.Unknown);
        else if (ok) _tracker?.Recovered(OperationalEvents.TopdeskDown);
    }

    /// <summary>Whether the light check is due: no attempt (real or light) for <see cref="ProbeInterval"/>.</summary>
    public bool ProbeDue { get { lock (_lock) return Now - _lastAttemptUtc >= ProbeInterval; } }

    /// <summary>For the screen: down after <see cref="FailuresForFault"/> failures, with since when and the next light check.</summary>
    public TopdeskHealthState State()
    {
        lock (_lock)
        {
            if (_failures < FailuresForFault) return new(false, null, null, null);
            return new(true, _since, _lastAttemptUtc + ProbeInterval, _code);
        }
    }
}
