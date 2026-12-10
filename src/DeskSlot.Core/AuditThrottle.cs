namespace DeskSlot.Core;

/// <summary>
/// Limits audit lines that anyone can cause without logging in (unknown users, refused addresses): at most
/// <c>limit</c> per window. In memory and thread-safe; after a restart it simply starts again.
/// </summary>
public sealed class AuditThrottle
{
    /// <summary>Log: write the normal line. LimitReached: write one "limit reached" line instead.
    /// SuppressedBefore: attempts of the previous window that were not logged (write a summary first when > 0).</summary>
    public readonly record struct Decision(bool Log, bool LimitReached, int SuppressedBefore);

    private readonly int _limit;
    private readonly TimeSpan _window;
    private readonly object _gate = new();
    private DateTime _windowStart = DateTime.MinValue;
    private int _logged;
    private int _suppressed;

    public AuditThrottle(int limit, TimeSpan window)
    {
        _limit = limit;
        _window = window;
    }

    public Decision Next(DateTime nowUtc)
    {
        lock (_gate)
        {
            var suppressedBefore = 0;
            if (nowUtc - _windowStart >= _window)
            {
                suppressedBefore = _suppressed;
                _windowStart = nowUtc;
                _logged = 0;
                _suppressed = 0;
            }
            if (_logged < _limit)
            {
                _logged++;
                return new Decision(true, false, suppressedBefore);
            }
            _suppressed++;
            return new Decision(false, _suppressed == 1, suppressedBefore);
        }
    }
}
