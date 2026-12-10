using Microsoft.Extensions.Logging;

namespace DeskSlot.Data.Topdesk;

/// <summary>Why a call to TOPdesk did not get a slot.</summary>
public enum TopdeskGateRefusal { None, Waiting, Ceiling }

/// <summary>
/// The one counter for all calls to TOPdesk, like EwsGate: at most two at the same time for the whole
/// app; after a failure or a 429 no call until the waiting time is over (the Retry-After of TOPdesk, otherwise
/// <see cref="DefaultBackOff"/>); and a fixed ceiling of <see cref="MaxPerMinute"/> calls per minute. A call of a user
/// that is refused does not wait: that user sees all tiles. The connection test of an admin waits only for a slot.
/// </summary>
public sealed class TopdeskGate
{
    public const int MaxConcurrent = 2;
    /// <summary>The ceiling for the whole app: above it the user sees all tiles, without event 1008.</summary>
    public const int MaxPerMinute = 300;
    public static readonly TimeSpan DefaultBackOff = TimeSpan.FromMinutes(5);
    /// <summary>A Retry-After longer than this is capped, so an odd value cannot stop the link for days.</summary>
    public static readonly TimeSpan MaxBackOff = TimeSpan.FromHours(1);
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _slots = new(MaxConcurrent, MaxConcurrent);
    private readonly TimeProvider _time;
    private readonly ILogger? _log;
    private readonly object _lock = new();
    private readonly Queue<DateTime> _recent = new();
    private DateTime _waitUntilUtc = DateTime.MinValue;
    private DateTime _ceilingLoggedUtc = DateTime.MinValue;
    private int _inUse, _maxInUse;

    public TopdeskGate(TimeProvider time, ILogger<TopdeskGate>? log = null)
    {
        _time = time;
        _log = log;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    /// <summary>For tests: the most calls that were ever running at the same time.</summary>
    public int MaxSeenConcurrent { get { lock (_lock) return _maxInUse; } }
    /// <summary>Until when no call of a user goes to TOPdesk (MinValue: no waiting).</summary>
    public DateTime WaitUntilUtc { get { lock (_lock) return _waitUntilUtc; } }

    /// <summary>
    /// A call of a user: refused at once while waiting after a failure, or above the ceiling (one log line per minute);
    /// otherwise it waits for a free slot (cancelled with <paramref name="ct"/>). Dispose the slot when done.
    /// </summary>
    public async Task<(IDisposable? Slot, TopdeskGateRefusal Refusal)> TryEnterAsync(CancellationToken ct)
    {
        lock (_lock)
        {
            var now = Now;
            if (now < _waitUntilUtc) return (null, TopdeskGateRefusal.Waiting);
            Trim(now);
            if (_recent.Count >= MaxPerMinute)
            {
                if (now - _ceilingLoggedUtc >= Window)
                {
                    _ceilingLoggedUtc = now;
                    _log?.LogWarning("Meer dan {Max} verzoeken per minuut naar TOPdesk: gebruikers zien deze minuut alle tegels.", MaxPerMinute);
                }
                return (null, TopdeskGateRefusal.Ceiling);
            }
            _recent.Enqueue(now);
        }
        return (await TakeSlotAsync(ct), TopdeskGateRefusal.None);
    }

    /// <summary>A call of the connection test: no waiting time or ceiling, only a slot (it still counts for the ceiling).</summary>
    public async Task<IDisposable> EnterForTestAsync(CancellationToken ct)
    {
        lock (_lock) { Trim(Now); _recent.Enqueue(Now); }
        return await TakeSlotAsync(ct);
    }

    /// <summary>After a failure of a call: wait <paramref name="retryAfter"/> (capped), or <see cref="DefaultBackOff"/>.</summary>
    public void Failed(TimeSpan? retryAfter = null)
    {
        var wait = retryAfter is { } r && r > TimeSpan.Zero ? (r > MaxBackOff ? MaxBackOff : r) : DefaultBackOff;
        lock (_lock)
        {
            var until = Now + wait;
            if (until > _waitUntilUtc) _waitUntilUtc = until;
        }
    }

    /// <summary>After a usable answer (also of the connection test): the waiting time is over.</summary>
    public void Succeeded()
    {
        lock (_lock) _waitUntilUtc = DateTime.MinValue;
    }

    private void Trim(DateTime now)
    {
        while (_recent.Count > 0 && now - _recent.Peek() >= Window) _recent.Dequeue();
    }

    private async Task<IDisposable> TakeSlotAsync(CancellationToken ct)
    {
        await _slots.WaitAsync(ct);
        lock (_lock) { _inUse++; _maxInUse = Math.Max(_maxInUse, _inUse); }
        return new Slot(this);
    }

    private sealed class Slot(TopdeskGate gate) : IDisposable
    {
        private int _done;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 1) return;
            lock (gate._lock) gate._inUse--;
            gate._slots.Release();
        }
    }
}
