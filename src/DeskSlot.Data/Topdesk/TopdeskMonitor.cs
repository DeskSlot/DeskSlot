using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DeskSlot.Data.Topdesk;

/// <summary>
/// The light check of TOPdesk: every minute it looks whether the filter is on and there was no
/// attempt for <see cref="TopdeskHealth.ProbeInterval"/> (no user signed in, or TOPdesk was down); then one GET /version.
/// With the filter off it never calls TOPdesk. Two failures in a row give event 1008 (<see cref="TopdeskHealth"/>).
/// </summary>
public sealed class TopdeskMonitor : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    private readonly TopdeskClient _client;
    private readonly TopdeskSettings _settings;
    private readonly TopdeskHealth _health;
    private readonly TimeProvider _time;
    private readonly ILogger? _log;

    public TopdeskMonitor(TopdeskClient client, TopdeskSettings settings, TopdeskHealth health, TimeProvider time, ILogger<TopdeskMonitor>? log = null)
    {
        _client = client;
        _settings = settings;
        _health = health;
        _time = time;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Tick, _time, stoppingToken);
                await RoundAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception e) { _log?.LogWarning("De controle van TOPdesk mislukte: {Type}", e.GetType().Name); }
        }
    }

    /// <summary>One round (also for the tests): the light check when it is due and the filter is on.</summary>
    public async Task RoundAsync(CancellationToken ct)
    {
        if (!_health.ProbeDue || !(await _settings.GetFilterAsync()).Enabled) return;
        await _client.ProbeAsync(ct);
    }
}
