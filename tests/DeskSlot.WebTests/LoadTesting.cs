using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Xunit.Abstractions;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using DeskSlot.Web;

namespace DeskSlot.WebTests;

/// <summary>
/// Settings of the load test. The small variant runs in every dotnet test; the large one
/// only when DESKSLOT_LOAD_USERS is set (number of users in scenario A, 1 to 2000; 500 is the standard large run).
/// </summary>
internal static class LoadSettings
{
    public const string Variable = "DESKSLOT_LOAD_USERS";
    public const string Category = "Belasting";
    public const int MaxUsers = 2000;

    /// <summary>The number of users for the large variant, or null when it is not asked for.</summary>
    public static int? LargeUsers
    {
        get
        {
            var v = Environment.GetEnvironmentVariable(Variable);
            if (string.IsNullOrWhiteSpace(v)) return null;
            return int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= MaxUsers
                ? n
                : throw new InvalidOperationException($"{Variable} moet een getal van 1 tot en met {MaxUsers} zijn, niet \"{v}\".");
        }
    }

    /// <summary>
    /// The step of start times for a measurement (DESKSLOT_LOAD_STEP, one of the allowed steps), or null
    /// for the default. Only to compare the times at step 5 and 15; the checks stay the same.
    /// </summary>
    public static int? Step
    {
        get
        {
            var v = Environment.GetEnvironmentVariable("DESKSLOT_LOAD_STEP");
            if (string.IsNullOrWhiteSpace(v)) return null;
            return int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && DeskSlot.Core.SchedulingOptions.StartSteps.Contains(n)
                ? n
                : throw new InvalidOperationException($"DESKSLOT_LOAD_STEP moet 5, 10, 15, 20 of 30 zijn, niet \"{v}\".");
        }
    }

    /// <summary>Monday 2 November 2026, 08:00 in Amsterdam: the fixed clock of every load test.</summary>
    public static readonly DateTimeOffset Now = new(2026, 11, 2, 7, 0, 0, TimeSpan.Zero);

    /// <summary>All users come from one address, as behind the ZTNA firewall. A documentation address.</summary>
    public const string Address = "192.0.2.50";

    /// <summary>
    /// At most this many requests in flight at once. App and all users run on the same machine (the development VM
    /// has 2 processors and 8 GB); without a bound thousands of requests would exhaust the thread pool and the memory
    /// of the test machine, and the test would measure that instead of the app. All users still start together
    /// (barrier); they wait for a free place, like browsers waiting for a busy server. Overridable with
    /// DESKSLOT_LOAD_PARALLEL (1 to 256).
    /// </summary>
    public static int Parallel =>
        int.TryParse(Environment.GetEnvironmentVariable("DESKSLOT_LOAD_PARALLEL"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 256 ? n : 32;
}

/// <summary>A test that only runs when the large variant is asked for (DESKSLOT_LOAD_USERS).</summary>
public sealed class LoadFactAttribute : FactAttribute
{
    public LoadFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(LoadSettings.Variable)))
            Skip = $"Alleen op verzoek: zet {LoadSettings.Variable} (bijvoorbeeld 500) en filter op Category={LoadSettings.Category}.";
    }
}

/// <summary>
/// The real app in memory with a temporary database file (the same connection string, WAL and migrations as in
/// production), a fixed clock, and a response header with the limit that refused a request (test only).
/// </summary>
public sealed class LoadApp : AppFactory
{
    public const string LimitHeader = "X-Test-Refused-By";
    public TestClock Clock { get; } = new() { Now = LoadSettings.Now };

    public LoadApp() : base("Development") { }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(s =>
        {
            s.AddSingleton<TimeProvider>(Clock);
            s.AddSingleton<IStartupFilter, RefusedByHeader>();
        });
    }

    /// <summary>The client of the load test: no redirects, and a generous timeout so a slow run is measured, not cut off.</summary>
    public HttpClient LoadClient()
    {
        var c = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        c.Timeout = TimeSpan.FromMinutes(10);
        return c;
    }

    private sealed class RefusedByHeader : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((c, n) =>
            {
                c.Response.OnStarting(() =>
                {
                    if (c.Items.TryGetValue(RateLimits.RejectedBy, out var limit) && limit is string name) c.Response.Headers[LimitHeader] = name;
                    return Task.CompletedTask;
                });
                return n(c);
            });
            next(app);
        };
    }
}

/// <summary>One answer: status, the JSON body (if any) and the limit that refused it (429 only). Status 0 = no answer
/// (time-out or an overloaded test machine), which is not a wrong outcome of the app.</summary>
internal sealed record Reply(int Status, JsonNode? Body, string? RefusedBy)
{
    public string? Error => Body is JsonObject o && o["error"] is JsonValue v ? v.GetValue<string>() : null;
    public bool Ok => Status == 200;

    /// <summary>The outcome of a step that did not succeed: "429:&lt;limit&gt;", "geweigerd:&lt;code&gt;" or "onverwacht:&lt;status&gt;".</summary>
    public string Outcome => Status == 0 ? Overloaded : Status == 429 ? "429:" + RefusedBy : Status == 400 && Error is { } e ? "geweigerd:" + e : "onverwacht:" + Status;
    public const string Overloaded = "geen antwoord (time-out of overbelaste testmachine)";
}

/// <summary>Sends the requests of a load run and measures them: time per endpoint, status codes and refusals per limit.</summary>
internal sealed class LoadRun(HttpClient client)
{
    private sealed record Sample(string Endpoint, int Status, double Ms, string? RefusedBy);
    private readonly ConcurrentQueue<Sample> _samples = new();
    private readonly Stopwatch _clock = new();
    private readonly SemaphoreSlim _inFlight = new(LoadSettings.Parallel);

    public void Start() => _clock.Restart();
    public TimeSpan Elapsed => _clock.Elapsed;
    public int Count => _samples.Count;

    public Task<Reply> Get(string path, string sam) => Send(HttpMethod.Get, path, sam);
    public Task<Reply> Post(string path, string sam, object body) => Send(HttpMethod.Post, path, sam, body);

    public async Task<Reply> Send(HttpMethod method, string path, string sam, object? body = null)
    {
        using var request = Limits.Request(method, path, body, LoadSettings.Address, sam);
        await _inFlight.WaitAsync();
        var watch = Stopwatch.StartNew();
        HttpResponseMessage? received = null;
        string text;
        try
        {
            received = await client.SendAsync(request);
            text = await received.Content.ReadAsStringAsync();
        }
        catch (Exception e) when (e is TaskCanceledException or HttpRequestException or OperationCanceledException)
        {
            // No answer: a time-out or an overloaded test machine, counted apart from wrong outcomes.
            received?.Dispose();
            _samples.Enqueue(new Sample(EndpointName(method, path), 0, watch.Elapsed.TotalMilliseconds, null));
            return new Reply(0, null, null);
        }
        finally
        {
            watch.Stop();
            _inFlight.Release();
        }
        using var response = received!;
        var refusedBy = response.Headers.TryGetValues(LoadApp.LimitHeader, out var v) ? v.First() : null;
        _samples.Enqueue(new Sample(EndpointName(method, path), (int)response.StatusCode, watch.Elapsed.TotalMilliseconds, refusedBy));
        JsonNode? json = null;
        if (text.Length > 0 && response.Content.Headers.ContentType?.MediaType == "application/json")
            try { json = JsonNode.Parse(text); } catch (JsonException) { /* not JSON: the status says enough */ }
        return new Reply((int)response.StatusCode, json, refusedBy);
    }

    /// <summary>"GET /api/slots": the path without query string, with an id in the path replaced by {id}.</summary>
    private static string EndpointName(HttpMethod method, string path)
    {
        var p = path.Split('?')[0];
        var parts = p.Split('/').Select(s => Guid.TryParse(s, out _) ? "{id}" : s);
        return method.Method + " " + string.Join('/', parts);
    }

    public IReadOnlyDictionary<int, int> PerStatus => _samples.GroupBy(s => s.Status).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count());
    public IReadOnlyDictionary<string, int> RefusedPerLimit => _samples.Where(s => s.Status == 429).GroupBy(s => s.RefusedBy ?? "?").ToDictionary(g => g.Key, g => g.Count());
    public int ServerErrors => _samples.Count(s => s.Status >= 500);
    public int NoAnswer => _samples.Count(s => s.Status == 0);

    public static double Percentile(IReadOnlyList<double> sorted, double p) => sorted.Count == 0 ? 0 : sorted[Math.Max(0, (int)Math.Ceiling(p * sorted.Count) - 1)];

    /// <summary>p95 of the slowest endpoint, in milliseconds.</summary>
    public double WorstP95 => _samples.GroupBy(s => s.Endpoint).Select(g => Percentile(g.Select(s => s.Ms).OrderBy(x => x).ToList(), 0.95)).DefaultIfEmpty(0).Max();

    /// <summary>The measurements as text, in Dutch (they go to the person running the test).</summary>
    public string Report(string title, IDictionary<string, int> outcomes)
    {
        var nl = CultureInfo.GetCultureInfo("nl-NL");
        var s = new StringBuilder();
        var seconds = Elapsed.TotalSeconds;
        s.AppendLine(CultureInfo.InvariantCulture, $"=== {title} ===");
        s.AppendLine(Machine());
        s.AppendLine("Let op: de tijden zijn pessimistisch, want de app en alle gebruikers draaien op dezelfde machine. De correctheidscontroles zijn het eigenlijke resultaat.");
        s.AppendLine(string.Format(nl, "Hooguit {0} verzoeken tegelijk onderweg (DESKSLOT_LOAD_PARALLEL); alle gebruikers starten samen.", LoadSettings.Parallel));
        s.AppendLine(string.Format(nl, "Looptijd: {0:0.0} s. Verzoeken: {1}, allemaal van één IP-adres ({2}).", seconds, Count, LoadSettings.Address));
        s.AppendLine(string.Format(nl, "Verzoeken per minuut van dat adres: {0}{1}.", seconds <= 60 ? Count : (int)Math.Round(Count / seconds * 60),
            seconds <= 60 ? " (de hele run viel binnen één minuut, dus alles telt voor één venster van de limiet)" : " (gemiddeld)"));
        s.AppendLine("Per statuscode: " + string.Join(", ", PerStatus.Select(kv => $"{kv.Key}: {kv.Value}")));
        s.AppendLine("429 per limiet: " + (RefusedPerLimit.Count == 0 ? "geen" : string.Join(", ", RefusedPerLimit.Select(kv => $"{kv.Key}: {kv.Value}"))));
        s.AppendLine(NoAnswer == 0 ? "Geen antwoord (time-out of overbelaste testmachine): 0." :
            string.Format(nl, "Geen antwoord (time-out of overbelaste testmachine, geen fout van de app): {0}.", NoAnswer));
        s.AppendLine("Uitkomsten: " + string.Join(", ", outcomes.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key}: {kv.Value}")));
        s.AppendLine("Tijden per eindpunt (ms): aantal, gemiddeld, p50, p95, max");
        foreach (var g in _samples.GroupBy(x => x.Endpoint).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var ms = g.Select(x => x.Ms).OrderBy(x => x).ToList();
            s.AppendLine(string.Format(nl, "  {0,-40} {1,6} {2,9:0.0} {3,9:0.0} {4,9:0.0} {5,9:0.0}", g.Key, ms.Count, ms.Average(), Percentile(ms, 0.5), Percentile(ms, 0.95), ms[^1]));
        }
        if (RefusedPerLimit.TryGetValue("user-api-per-address", out var ceiling))
            s.AppendLine(string.Format(nl, "LET OP: het plafond per IP-adres ({0} per minuut) wees {1} verzoeken af van gebruikers die zelf binnen hun eigen limieten bleven; dat hoort niet.", RateLimits.UserApiPerAddress, ceiling));
        return s.ToString();
    }

    /// <summary>The processors and the memory of the test machine, at the top of every report.</summary>
    public static string Machine()
    {
        var nl = CultureInfo.GetCultureInfo("nl-NL");
        var gc = GC.GetGCMemoryInfo();
        return string.Format(nl, "Testmachine: {0} processors, {1:0.0} GB geheugen beschikbaar voor dit proces, waarvan {2:0.0} GB in gebruik op de machine.",
            Environment.ProcessorCount, gc.TotalAvailableMemoryBytes / 1e9, gc.MemoryLoadBytes / 1e9);
    }

    /// <summary>Writes the report to the test output and to a file next to the tests, so it can be pasted.</summary>
    public static void Publish(ITestOutputHelper output, string name, string report)
    {
        output.WriteLine(report);
        var folder = Path.Combine(AppContext.BaseDirectory, "load-reports");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, name + ".txt");
        File.WriteAllText(file, report);
        output.WriteLine("Rapport ook in: " + file);
    }
}

internal static class LoadAsserts
{
    /// <summary>No error in the log of the app, and nothing about a locked database.</summary>
    public static void CleanLog(AppFactory app)
    {
        var bad = app.Logs.Lines.Where(l => l.Level >= LogLevel.Error
            || l.Message.Contains("locked", StringComparison.OrdinalIgnoreCase)
            || l.Message.Contains("SQLite Error 5", StringComparison.OrdinalIgnoreCase)
            || l.Message.Contains("SQLite Error 6", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.True(bad.Count == 0, "Onverwacht in het log: " + string.Join(" | ", bad.Take(5).Select(l => $"{l.Level} {l.Category}: {l.Message}")));
    }

    /// <summary>The database file is in WAL mode, as in production.</summary>
    public static void Wal(AppFactory app)
    {
        using var c = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            { DataSource = app.DatabasePath, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode";
        Assert.Equal("wal", (string)cmd.ExecuteScalar()!);
    }
}
