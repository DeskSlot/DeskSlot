using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using DeskSlot.Core;

namespace DeskSlot.Data.Health;

/// <summary>The three checks of /health, each without throwing.</summary>
public interface IHealthProbe
{
    Task<bool> DatabaseReadableAsync(CancellationToken ct);
    bool DatabaseWritable();
    bool DataFolderWritable();
}

/// <summary>
/// The real checks: a small read through EF Core (provider-neutral), the database file opened for writing without
/// changing it, and a temporary file in the data folder (WriteCheck, removed at once). Opening the file is SQLite
/// specific (one file); it stays behind this interface.
/// </summary>
public sealed class HealthProbe(IDbContextFactory<AppDbContext> factory, string databasePath, ILogger<HealthProbe> log) : IHealthProbe
{
    public async Task<bool> DatabaseReadableAsync(CancellationToken ct)
    {
        try
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            await db.Settings.AsNoTracking().AnyAsync(ct);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "{Message}", HealthLogTexts.ReadFailed);
            return false;
        }
    }

    public bool DatabaseWritable()
    {
        try
        {
            using var f = new FileStream(databasePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "{Message}", HealthLogTexts.WriteFailed);
            return false;
        }
    }

    public bool DataFolderWritable()
    {
        if (WriteCheck.FirstProblem([Path.GetDirectoryName(databasePath)!]) is not { } problem) return true;
        log.LogWarning("{Message} {Detail}", HealthLogTexts.FolderFailed, problem.Error);
        return false;
    }
}

internal static class HealthLogTexts
{
    public const string ReadFailed = "Gezondheidscontrole: de database is niet te lezen.";
    public const string WriteFailed = "Gezondheidscontrole: het databasebestand is niet te schrijven.";
    public const string FolderFailed = "Gezondheidscontrole: de datamap is niet beschrijfbaar.";
    public const string WorkerError = "Gezondheidscontrole: onverwachte fout; de volgende ronde probeert het opnieuw.";
}

/// <summary>
/// The outcome of the health check, remembered for <see cref="HealthRules.CacheFor"/> so a monitor that asks every
/// second does not load the database; one check at a time. Reports event 1003 at the start of a problem and 1900 after.
/// </summary>
public sealed class HealthMonitor(IHealthProbe probe, ProblemTracker problems, TimeProvider time)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (DateTime At, HealthProblem? Problem)? _last;

    public async Task<HealthProblem?> CheckAsync(CancellationToken ct = default)
    {
        if (Fresh() is { } cached) return cached.Problem;
        await _gate.WaitAsync(ct);
        try
        {
            if (Fresh() is { } again) return again.Problem;
            var problem = HealthRules.Decide(await probe.DatabaseReadableAsync(ct), probe.DatabaseWritable(), probe.DataFolderWritable());
            _last = (time.GetUtcNow().UtcDateTime, problem);
            if (problem is { } p) problems.Problem(OperationalEvents.DataUnavailable, HealthTexts.Reason(p));
            else problems.Recovered(OperationalEvents.DataUnavailable);
            return problem;
        }
        finally { _gate.Release(); }
    }

    private (DateTime At, HealthProblem? Problem)? Fresh() =>
        _last is { } l && time.GetUtcNow().UtcDateTime - l.At < HealthRules.CacheFor ? l : null;
}

/// <summary>Checks the health every minute, so event 1003 (and 1900) also come when nothing asks /health.</summary>
public sealed class HealthWorker(HealthMonitor monitor, ILogger<HealthWorker> log) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await monitor.CheckAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception e) { log.LogWarning(e, "{Message}", HealthLogTexts.WorkerError); }
            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
