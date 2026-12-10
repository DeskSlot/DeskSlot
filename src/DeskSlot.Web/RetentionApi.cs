using System.Globalization;
using System.Security.Claims;
using DeskSlot.Core;
using DeskSlot.Data.Backups;
using DeskSlot.Data.Retention;

namespace DeskSlot.Web;

/// <summary>CampaignMonths null (an older screen or script): the stored value stays.</summary>
public record RetentionDto(bool Enabled, string? Time, int Months, int AuditMonths, int? CampaignMonths = null);

public record RetentionRunDto(bool Confirm);

/// <summary>
/// The block "Bewaartermijn" on the Settings tab. Admins only (the /api/admin group);
/// changing requests need the CSRF header like all others. "Voorbeeld" and "Nu uitvoeren" have their own limit per
/// admin. Errors have the shape of the other admin APIs, { error, message }: a backup or another run going is 409;
/// a run that failed halfway is 500 with a Dutch message and the fresh status; anything unexpected is 500 with a Dutch
/// message, and the cause goes to the log.
/// </summary>
public static class RetentionApi
{
    public static void Map(RouteGroupBuilder admin)
    {
        admin.MapGet("/retention", (RetentionSettings s, RetentionService r, BackupService b, TimeProvider time, ILogger<RetentionService> log) =>
            Guarded(log, async () => Results.Ok(await ToDtoAsync(s, r, b, time))));

        admin.MapPut("/retention", (RetentionDto dto, ClaimsPrincipal user, RetentionSettings s, RetentionService r, BackupService b, TimeProvider time, ILogger<RetentionService> log) =>
            Guarded(log, async () =>
            {
                var result = await s.SaveAsync(new RetentionOptions
                {
                    Enabled = dto.Enabled, Time = dto.Time ?? "", Months = dto.Months, AuditMonths = dto.AuditMonths,
                    CampaignMonths = dto.CampaignMonths ?? (await s.GetAsync()).CampaignMonths
                }, AuditWho.Of(user));
                if (!result.Ok) return Results.BadRequest(new { errors = result.Errors });
                return Results.Ok(new { changes = result.Changes, retention = await ToDtoAsync(s, r, b, time) });
            }));

        // "Voorbeeld": the same selection as a run, only counted (RetentionSelection); changes nothing.
        admin.MapGet("/retention/preview", (RetentionService r, ILogger<RetentionService> log) =>
            Guarded(log, async () => Results.Ok(Counts(await r.PreviewAsync())))).Limit(RateLimits.RetentionPreview);

        admin.MapPost("/retention/run", (RetentionRunDto dto, ClaimsPrincipal user, RetentionSettings s, RetentionService r, BackupService b, TimeProvider time, ILogger<RetentionService> log) =>
            Guarded(log, async () =>
            {
                if (!dto.Confirm) return Results.BadRequest(new { error = "RetentionConfirmRequired", message = RetentionTexts.ConfirmRequired });
                var result = await r.RunAsync(AuditWho.Of(user));
                if (result.Status is RetentionRunStatus.BackupRunning or RetentionRunStatus.AlreadyRunning)
                    return Results.Json(new { error = "Retention" + result.Status, message = result.Reason }, statusCode: StatusCodes.Status409Conflict);
                var retention = await ToDtoAsync(s, r, b, time);
                if (result.Status == RetentionRunStatus.Ok) return Results.Ok(new { ok = true, counts = Counts(result.Counts), retention });
                return Results.Json(new { error = "RetentionFailed", message = result.Reason, counts = Counts(result.Counts), retention },
                    statusCode: StatusCodes.Status500InternalServerError);
            })).Limit(RateLimits.RetentionRun);
    }

    private static async Task<IResult> Guarded(ILogger log, Func<Task<IResult>> handler)
    {
        try { return await handler(); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "{Message}", RetentionTexts.LogApiError);
            return Results.Json(new { error = "RetentionUnexpected", message = RetentionTexts.UnexpectedServer }, statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private static object Counts(RetentionCounts c) => new
    {
        reservations = c.Reservations, markedUnregistered = c.MarkedUnregistered, holds = c.Holds, calendarRows = c.CalendarRows,
        calendarPending = c.CalendarPending, people = c.People, users = c.Users, auditLines = c.AuditLines, campaignPeople = c.CampaignPeople
    };

    private static async Task<object> ToDtoAsync(RetentionSettings s, RetentionService r, BackupService b, TimeProvider time)
    {
        var o = await s.GetAsync();
        var st = await s.GetStatusAsync();
        var now = time.GetUtcNow().UtcDateTime;
        var zone = r.Zone;
        string Local(DateTime utc) => LocalTime.Format(utc, zone);
        return new
        {
            enabled = o.Enabled, time = o.Time, months = o.Months, auditMonths = o.AuditMonths, campaignMonths = o.CampaignMonths,
            lastRun = st.LastRunUtc is { } run ? Local(run) : null,
            lastOk = st.LastOk,
            lastWho = st.LastWho is null ? null : AuditWho.Display(st.LastWho),
            lastReason = st.LastReason,
            lastCounts = st.LastCounts is { } c ? Counts(c) : null,
            lastSuccess = st.LastSuccessUtc is { } ok ? Local(ok) : null,
            next = o.Enabled ? Local(BackupSchedule.NextRunUtc(now, o.GetTime(), zone)) : null,
            running = r.IsRunning,
            backupRunning = b.IsRunning,
            limits = new { minMonths = RetentionRules.MinMonths, maxMonths = RetentionRules.MaxMonths, minCampaignMonths = RetentionRules.MinCampaignMonths, maxCampaignMonths = RetentionRules.MaxCampaignMonths }
        };
    }
}
