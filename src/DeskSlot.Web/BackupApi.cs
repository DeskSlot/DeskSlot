using System.Globalization;
using System.Security.Claims;
using DeskSlot.Core;
using DeskSlot.Data.Backups;

namespace DeskSlot.Web;

public record BackupDto(bool Enabled, string? Time, int DailyRetentionDays, int CopyRetentionDays);

/// <summary>
/// The block "Back-up" on the Settings tab. Admins only (the /api/admin group);
/// changing requests need the CSRF header like all others; "Nu back-up maken" has its own limit per admin. There is
/// deliberately no download: a copy holds all personal data, and the list shows only names, dates and sizes.
/// Errors have the shape of the other admin APIs, { error, message }: a failed backup that the app handled (folder not
/// writable, too little space, a failed check) is 422 with the code Backup + the reason and the fresh status; a backup
/// that is already running is 409; anything unexpected is 500 with a Dutch message, and the cause goes to the log.
/// </summary>
public static class BackupApi
{
    public static void Map(RouteGroupBuilder admin)
    {
        admin.MapGet("/backup", (BackupSettings s, BackupService b, TimeProvider time, IWebHostEnvironment env, ILogger<BackupService> log) =>
            Guarded(log, async () => Results.Ok(await ToDtoAsync(s, b, time, env.IsDevelopment()))));

        admin.MapPut("/backup", (BackupDto dto, ClaimsPrincipal user, BackupSettings s, BackupService b, TimeProvider time, IWebHostEnvironment env, ILogger<BackupService> log) =>
            Guarded(log, async () =>
            {
                var r = await s.SaveAsync(new BackupOptions
                {
                    Enabled = dto.Enabled, Time = dto.Time ?? "", DailyRetentionDays = dto.DailyRetentionDays, CopyRetentionDays = dto.CopyRetentionDays
                }, AuditWho.Of(user));
                if (!r.Ok) return Results.BadRequest(new { errors = r.Errors });
                return Results.Ok(new { changes = r.Changes, backup = await ToDtoAsync(s, b, time, env.IsDevelopment()) });
            }));

        admin.MapPost("/backup/run", (ClaimsPrincipal user, BackupSettings s, BackupService b, TimeProvider time, IWebHostEnvironment env, ILogger<BackupService> log) =>
            Guarded(log, async () =>
            {
                var r = await b.RunAsync(AuditWho.Of(user));
                if (r.Status == BackupRunStatus.AlreadyRunning) return Results.Json(new { error = "BackupRunning", message = r.Reason }, statusCode: 409);
                var backup = await ToDtoAsync(s, b, time, env.IsDevelopment());
                if (r.Status == BackupRunStatus.Ok)
                    return Results.Ok(new { ok = true, file = r.File, deleted = r.Deleted, note = r.Note, backup });
                return Results.Json(new { error = "Backup" + r.Failure, message = r.Reason, backup },
                    statusCode: r.Failure == BackupFailure.Unexpected ? StatusCodes.Status500InternalServerError : StatusCodes.Status422UnprocessableEntity);
            })).Limit(RateLimits.BackupRun);
    }

    /// <summary>An unexpected error still gets a usable answer (500 with a Dutch message); the cause goes to the log.</summary>
    private static async Task<IResult> Guarded(ILogger log, Func<Task<IResult>> handler)
    {
        try { return await handler(); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "{Message}", BackupTexts.LogApiError);
            return Results.Json(new { error = "BackupUnexpected", message = BackupTexts.UnexpectedServer }, statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private static async Task<object> ToDtoAsync(BackupSettings s, BackupService b, TimeProvider time, bool development)
    {
        var o = await s.GetAsync();
        var st = await s.GetStatusAsync();
        var now = time.GetUtcNow().UtcDateTime;
        var zone = b.Zone;
        var listing = b.List();
        string Local(DateTime utc) => LocalTime.Format(utc, zone);
        return new
        {
            enabled = o.Enabled, time = o.Time, dailyRetentionDays = o.DailyRetentionDays, copyRetentionDays = o.CopyRetentionDays,
            lastAttempt = st.LastAttemptUtc is { } a ? Local(a) : null,
            lastOk = st.LastOk,
            lastReason = st.LastReason,
            lastSuccess = st.LastSuccessUtc is { } ls ? Local(ls) : null,
            lastFile = st.LastFile,
            next = o.Enabled ? Local(BackupSchedule.NextRunUtc(now, o.GetTime(), zone)) : null,
            // A failed automatic backup is tried again: when, and how many retries are behind it.
            retryAt = b.PendingRetryUtc(st, o) is { } retry ? Local(retry) : null,
            retriesDone = st.RetriesDone,
            maxRetries = BackupSchedule.MaxRetries,
            running = b.IsRunning,
            // Warnings: no successful backup for 36 hours (while it is on), or switched off outside Development.
            warnOld = o.Enabled && BackupRules.TooOld(st.LastSuccessUtc, now),
            warnOff = !o.Enabled && !development,
            files = listing.Files.Select(f => new { name = f.Name, kind = f.Kind.ToString(), date = f.Stamp.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), size = f.SizeBytes }),
            // The folder cannot be read: the list is empty and this says why (folder, account, solution).
            listProblem = listing.Problem,
            limits = new
            {
                minDaily = BackupRules.MinDailyRetentionDays, maxDaily = BackupRules.MaxDailyRetentionDays,
                minCopies = BackupRules.MinCopyRetentionDays, maxCopies = BackupRules.MaxCopyRetentionDays
            }
        };
    }
}
