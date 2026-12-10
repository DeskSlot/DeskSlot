using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using DeskSlot.Core;

namespace DeskSlot.Data.Topdesk;

/// <summary>
/// The assets of a user for the filter on the tiles, only in memory. The lookup starts in the
/// background at an SSO sign-in (<see cref="Start"/>); the request for the tiles waits for it at most
/// <see cref="Wait"/>. A usable outcome (found, or the person unknown) is kept <see cref="CacheTime"/> per internal user
/// id; a failure (no answer, not configured) is never kept, so the next request tries again (within the gate).
/// Only the templates of the services are asked, with the date field of the tab Filter.
/// </summary>
public sealed class TopdeskLookups
{
    public static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    /// <summary>A bound on the memory: more entries than this and the expired ones go, then the oldest.</summary>
    public const int MaxEntries = 20000;

    private sealed record Entry(string Signature, AssetLookup Lookup, DateTime ExpiresUtc);

    private readonly IAssetDirectory _directory;
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly TimeProvider _time;
    private readonly ILogger? _log;
    private readonly ConcurrentDictionary<string, Entry> _cache = new();
    private readonly ConcurrentDictionary<string, Lazy<Task<AssetLookup>>> _running = new();

    public TopdeskLookups(IAssetDirectory directory, IDbContextFactory<AppDbContext> factory, TimeProvider time, ILogger<TopdeskLookups>? log = null)
    {
        _directory = directory;
        _factory = factory;
        _time = time;
        _log = log;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    /// <summary>At an SSO sign-in: start the lookup, without waiting (only when the filter is on).</summary>
    public void Start(string userKey, string? username) => _ = Task.Run(async () =>
    {
        try { await GetAsync(userKey, username, CancellationToken.None, wait: false); }
        catch (Exception e) when (e is not OperationCanceledException) { _log?.LogWarning("Het opzoeken in TOPdesk bij het aanmelden mislukte: {Type}", e.GetType().Name); }
    });

    /// <summary>
    /// The assets of this user: from the memory, from a lookup that is running, or a new one. Waits at most
    /// <see cref="Wait"/> (then NoAnswer "waiting-for-lookup": all tiles; the lookup goes on and fills the memory).
    /// </summary>
    public async Task<AssetLookup> GetAsync(string userKey, string? username, CancellationToken ct, bool wait = true)
    {
        var query = await QueryAsync(username);
        if (query is null) return AssetLookup.Unknown;
        var signature = Signature(query);
        if (_cache.TryGetValue(userKey, out var e) && e.Signature == signature && e.ExpiresUtc > Now) return e.Lookup;

        // One lookup per user at a time; Lazy, so two requests at once never start two lookups.
        var key = userKey + "|" + signature;
        var mine = new Lazy<Task<AssetLookup>>(() => RunAsync(userKey, signature, query));
        var lazy = _running.GetOrAdd(key, mine);
        // A lookup that has just finished may still be in the list (it removes itself a moment later): never reuse it.
        if (!ReferenceEquals(lazy, mine) && lazy.IsValueCreated && lazy.Value.IsCompleted)
        {
            _running.TryUpdate(key, mine, lazy);
            lazy = _running.GetOrAdd(key, mine);
        }
        var task = lazy.Value;
        _ = task.ContinueWith(_ => _running.TryRemove(new KeyValuePair<string, Lazy<Task<AssetLookup>>>(key, lazy)), TaskScheduler.Default);
        if (!wait) return await task;
        var done = await Task.WhenAny(task, Task.Delay(Wait, ct));
        return done == task ? await task : AssetLookup.NoAnswer("waiting-for-lookup");
    }

    /// <summary>"Test een gebruiker": always a new lookup, never from or into the memory.</summary>
    public async Task<AssetLookup> FreshAsync(string username, CancellationToken ct)
    {
        var query = await QueryAsync(username);
        return query is null ? AssetLookup.Unknown : await _directory.FindAsync(query, ct);
    }

    private async Task<AssetLookup> RunAsync(string userKey, string signature, AssetQuery query)
    {
        await Task.Yield();
        var lookup = await _directory.FindAsync(query, CancellationToken.None);
        if (lookup.Outcome is AssetLookupOutcome.Found or AssetLookupOutcome.PersonUnknown)
        {
            if (_cache.Count >= MaxEntries) Trim();
            _cache[userKey] = new Entry(signature, lookup, Now + CacheTime);
        }
        return lookup;
    }

    private void Trim()
    {
        var now = Now;
        foreach (var (k, v) in _cache) if (v.ExpiresUtc <= now) _cache.TryRemove(k, out _);
        foreach (var k in _cache.OrderBy(x => x.Value.ExpiresUtc).Take(Math.Max(0, _cache.Count - MaxEntries + 1)).Select(x => x.Key).ToList())
            _cache.TryRemove(k, out _);
    }

    /// <summary>
    /// The query: the user name (a user without one, or with one that may not go to TOPdesk, is unknown: all tiles),
    /// the templates of the services (only those), the date field of the tab Filter. Null: nothing to ask.
    /// </summary>
    private async Task<AssetQuery?> QueryAsync(string? username)
    {
        if (!TopdeskRules.IsLookupName(username)) return null;
        await using var db = await _factory.CreateDbContextAsync();
        var templates = await db.ServiceAssetTypes.AsNoTracking().Select(t => t.TemplateId).Distinct().ToListAsync();
        var filter = await TopdeskSettings.ReadFilterAsync(db);
        return new AssetQuery(username!, templates.Order(StringComparer.OrdinalIgnoreCase).ToList(), filter.DateField);
    }

    private static string Signature(AssetQuery q) => q.Username.ToLowerInvariant() + "|" + q.DateField + "|" + string.Join(",", q.TemplateIds).ToLowerInvariant();
}
