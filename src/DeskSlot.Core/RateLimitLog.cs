namespace DeskSlot.Core;

/// <summary>
/// For a request limit: says when to write the summary warning, at most once per interval, with the number of
/// refused requests since the previous warning. Thread-safe.
/// </summary>
public sealed class LimitHitLog
{
    private readonly TimeSpan _interval;
    private readonly object _gate = new();
    private DateTime? _lastLogged;
    private int _pending;

    public LimitHitLog(TimeSpan interval) => _interval = interval;

    /// <summary>The number to log now, or null (already logged in this interval).</summary>
    public int? Hit(DateTime nowUtc)
    {
        lock (_gate)
        {
            _pending++;
            if (_lastLogged is { } last && nowUtc - last < _interval) return null;
            var n = _pending;
            _pending = 0;
            _lastLogged = nowUtc;
            return n;
        }
    }
}

/// <summary>
/// Says whether something may be logged for a key (for example an IP address): at most once per interval per key.
/// Keeps at most maxKeys keys; when full, keys not seen for an interval make room, and otherwise a new key is not
/// logged (so many addresses cannot fill the memory). Thread-safe; after a restart it starts again.
/// </summary>
public sealed class OncePerKey
{
    private readonly TimeSpan _interval;
    private readonly int _maxKeys;
    private readonly Dictionary<string, DateTime> _last = new();
    private readonly object _gate = new();

    public OncePerKey(TimeSpan interval, int maxKeys)
    {
        _interval = interval;
        _maxKeys = maxKeys;
    }

    public bool ShouldLog(string key, DateTime nowUtc)
    {
        lock (_gate)
        {
            if (_last.TryGetValue(key, out var last) && nowUtc - last < _interval) return false;
            if (!_last.ContainsKey(key) && _last.Count >= _maxKeys)
            {
                foreach (var old in _last.Where(e => nowUtc - e.Value >= _interval).Select(e => e.Key).ToList()) _last.Remove(old);
                if (_last.Count >= _maxKeys) return false;
            }
            _last[key] = nowUtc;
            return true;
        }
    }
}

/// <summary>Texts of the request limits in the application log (one place).</summary>
public static class RateLimitTexts
{
    // Message template for ILogger: the {Name} parts are filled in by the logger.
    public const string LimitHit =
        "Limiet {Limit} geraakt: {Count} verzoeken geweigerd sinds de vorige regel (hooguit één regel per minuut).";
}
