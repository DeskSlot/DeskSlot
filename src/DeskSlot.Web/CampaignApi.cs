using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Data.Reports;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Campaigns;

namespace DeskSlot.Web;

/// <summary>
/// The page Campagnes, only for beheerders (group /api/admin): campaigns as a concept and their preview
/// and starting, pausing, resuming, ending, the texts, the test mail and the state of the sending.
/// No names or addresses of participants in the answers.
/// </summary>
public static class CampaignApi
{
    public sealed record TextsRequest(string? SubjectPrefix, string? InvitationSubject, string? InvitationText, string? ReminderSubject, string? ReminderText);
    /// <summary>Kind: "invitation" or "reminder"; the texts of the screen (not yet saved).</summary>
    public sealed record MailPreviewRequest(string? Kind, string? SubjectPrefix, string? InvitationSubject, string? InvitationText, string? ReminderSubject, string? ReminderText);
    public sealed record TestRequest(string? Kind, string? Address);
    public sealed record ConfirmRequest(bool Confirm);
    /// <summary>The tab Deelnemers: a state or "NoResponse" (empty: all), a search text in the body.</summary>
    public sealed record ParticipantsRequest(string? State, string? Search, int Page = 1, string? Format = null);

    /// <summary>ConfirmShortTerm: the admin confirmed a term below 3 days.</summary>
    public sealed record CampaignRequest(string? Name, List<int>? ServiceIds, string? StartDate, string? Deadline, int PerSendDay,
        List<int>? SendDays, string? SendFrom, string? SendUntil, int ReminderEveryDays, int MaxReminders, bool ConfirmShortTerm = false);

    public sealed record EndedDeleteRequest(string? Name);

    public static void Map(RouteGroupBuilder admin)
    {
        admin.MapGet("/campaigns", async (CampaignStore store, BookingService b, IServiceProvider sp) =>
        {
            var names = await ServiceNamesAsync(sp);
            var usable = await b.GetCampaignServiceIdsAsync();
            return Results.Ok(new
            {
                campaigns = (await store.ListAsync()).Select(c => Dto(c, names)),
                services = names.Where(n => usable.Contains(n.Key)).OrderBy(n => n.Value, StringComparer.CurrentCultureIgnoreCase).Select(n => new { id = n.Key, name = n.Value }),
                texts = new
                {
                    prefix = ReminderRules.DefaultPrefix, maxPrefix = ReminderRules.MaxPrefixLength, maxSubject = CampaignSendRules.MaxSubjectLength,
                    invitationSubject = CampaignSendTexts.InvitationSubject, invitationText = CampaignSendTexts.InvitationTemplate,
                    reminderSubject = CampaignSendTexts.ReminderSubject, reminderText = CampaignSendTexts.ReminderTemplate
                },
                defaults = new
                {
                    perSendDay = CampaignRules.DefaultPerSendDay, sendDays = CampaignRules.ParseDays(CampaignRules.DefaultSendDays),
                    sendFrom = CampaignRules.DefaultSendFrom, sendUntil = CampaignRules.DefaultSendUntil,
                    reminderEveryDays = CampaignRules.DefaultReminderEveryDays, maxReminders = CampaignRules.DefaultMaxReminders
                }
            });
        });

        admin.MapGet("/campaigns/{id:int}", async (int id, CampaignStore store, IServiceProvider sp) =>
            await store.GetAsync(id) is { } c ? Results.Ok(Dto(c, await ServiceNamesAsync(sp))) : Results.NotFound(new { errors = new[] { CampaignTexts.NotFound } }));

        admin.MapPost("/campaigns", (CampaignRequest req, ClaimsPrincipal user, CampaignStore store, IServiceProvider sp) => SaveAsync(null, req, user, store, sp))
            .Limit(RateLimits.CampaignSave);
        admin.MapPut("/campaigns/{id:int}", (int id, CampaignRequest req, ClaimsPrincipal user, CampaignStore store, IServiceProvider sp) => SaveAsync(id, req, user, store, sp))
            .Limit(RateLimits.CampaignSave);

        admin.MapPost("/campaigns/{id:int}/delete", async (int id, ClaimsPrincipal user, CampaignStore store) =>
            await store.DeleteAsync(id, AuditWho.Of(user)) is { } error ? Results.BadRequest(new { errors = new[] { error } }) : Results.Ok(new { message = CampaignTexts.Deleted }))
            .Limit(RateLimits.CampaignSave);

        // An ended campaign deleted, with its participants and mails, after the typed name.
        admin.MapPost("/campaigns/{id:int}/ended/check", async (int id, CampaignStore store) =>
            await store.CheckDeleteEndedAsync(id) is { } k
                ? Results.Ok(new { name = k.Name, allowed = k.Allowed, message = k.Allowed ? null : k.Reason ?? CampaignTexts.OnlyEnded, people = k.People, mails = k.Mails, mailedToday = k.MailedToday })
                : Results.NotFound(new { message = CampaignTexts.NotFound, errors = new[] { CampaignTexts.NotFound } }))
            .Limit(RateLimits.CampaignSave);
        admin.MapPost("/campaigns/{id:int}/ended/delete", async (int id, EndedDeleteRequest req, ClaimsPrincipal user, CampaignStore store) =>
        {
            var r = await store.DeleteEndedAsync(id, req.Name, AuditWho.Of(user));
            return r.Outcome switch
            {
                EndedDeleteOutcome.Deleted => Results.Ok(new { message = r.Message, people = r.People, mails = r.Mails }),
                EndedDeleteOutcome.NotFound => Results.NotFound(new { message = r.Message, errors = new[] { r.Message } }),
                EndedDeleteOutcome.NotEnded or EndedDeleteOutcome.Busy => Results.Conflict(new { message = r.Message, errors = new[] { r.Message } }),
                _ => Results.BadRequest(new { message = r.Message, errors = new[] { r.Message } })
            };
        }).Limit(RateLimits.CampaignDelete);

        // The preview: starts in the background (at most one in the whole app), the screen asks for its state.
        admin.MapPost("/campaigns/{id:int}/preview", async (int id, ClaimsPrincipal user, CampaignPreviews previews, TopdeskAssets assets) =>
        {
            var madeUp = await assets.IsMadeUpAsync();
            var error = await previews.StartAsync(UserSession.AdminKey(user), id, AuditWho.Of(user), await assets.PopulationAsync(), requireTest: !madeUp);
            return error is null ? Results.Ok(new { started = true }) : Results.Json(new { errors = new[] { error } }, statusCode: 409);
        }).Limit(RateLimits.CampaignPreview);

        admin.MapGet("/campaigns/{id:int}/preview", (int id, ClaimsPrincipal user, CampaignPreviews previews) =>
            previews.Get(UserSession.AdminKey(user), id) is { } p ? Results.Ok(PreviewDto(p)) : Results.Ok(new { status = "none", message = CampaignTexts.PreviewGone }));

        // ---- sending ----

        // Starten: only after a preview of this admin (so the confirmation names its number); TOPdesk is read again in
        // the background, and only the invited are stored. The screen follows it with GET .../preview.
        admin.MapPost("/campaigns/{id:int}/start", async (int id, ConfirmRequest req, ClaimsPrincipal user, CampaignStore store, CampaignPreviews previews,
            TopdeskAssets assets, IServiceProvider sp) =>
        {
            if (await store.GetAsync(id) is not { } c) return Results.NotFound(new { errors = new[] { CampaignTexts.NotFound } });
            if (!req.Confirm) return Results.BadRequest(new { errors = new[] { CampaignSendTexts.StartNeedsPreview } });
            if (await StartRefusalAsync(c, user, previews, sp) is { } refusal) return Results.Json(new { errors = new[] { refusal } }, statusCode: 409);
            var madeUp = await assets.IsMadeUpAsync();
            var error = await previews.StartAsync(UserSession.AdminKey(user), id, AuditWho.Of(user), await assets.PopulationAsync(), requireTest: !madeUp, mode: PreviewMode.Start);
            if (error is not null) return Results.Json(new { errors = new[] { error } }, statusCode: 409);
            return Results.Ok(new { started = true, message = CampaignSendTexts.Starting });
        }).Limit(RateLimits.CampaignSend);

        admin.MapPost("/campaigns/{id:int}/pause", async (int id, ClaimsPrincipal user, CampaignStore store) =>
            await store.PauseAsync(id, AuditWho.Of(user)) is { } e ? Results.BadRequest(new { errors = new[] { e } }) : Results.Ok(new { message = CampaignSendTexts.Paused }))
            .Limit(RateLimits.CampaignSend);
        admin.MapPost("/campaigns/{id:int}/resume", async (int id, ClaimsPrincipal user, CampaignStore store, CampaignSignal signal) =>
        {
            if (await store.ResumeAsync(id, AuditWho.Of(user)) is { } e) return Results.BadRequest(new { errors = new[] { e } });
            signal.Notify();
            return Results.Ok(new { message = CampaignSendTexts.Resumed });
        }).Limit(RateLimits.CampaignSend);
        admin.MapPost("/campaigns/{id:int}/end", async (int id, ConfirmRequest req, ClaimsPrincipal user, CampaignStore store) =>
        {
            if (!req.Confirm) return Results.BadRequest(new { errors = new[] { CampaignSendTexts.NotRunning } });
            return await store.EndAsync(id, AuditWho.Of(user)) is { } e ? Results.BadRequest(new { errors = new[] { e } }) : Results.Ok(new { message = CampaignSendTexts.Ended });
        }).Limit(RateLimits.CampaignSend);

        admin.MapGet("/campaigns/{id:int}/sending", async (int id, CampaignStore store, CampaignSender sender, CampaignParticipants participants, BookingService booking) =>
        {
            if (await store.GetAsync(id) is not { } c) return Results.NotFound(new { errors = new[] { CampaignTexts.NotFound } });
            var s = await sender.GetStatusAsync(c);
            // The outlook of the free places, only while the campaign runs or is paused.
            string? room = null;
            var roomShort = false;
            if (c.Status is CampaignStatus.Running or CampaignStatus.Paused)
            {
                var (waiting, perService) = await participants.WithoutAppointmentAsync(c.Id);
                var places = await booking.GetCampaignRoomAsync(c.Deadline, perService);
                room = CampaignFollowUpTexts.RoomText(places, waiting);
                roomShort = CampaignFollowUpTexts.RoomShort(places, waiting);
            }
            return Results.Ok(new
            {
                status = c.Status.ToString(), pauseReason = c.PauseReason,
                waiting = s.Waiting, invited = s.Invited, booked = s.Booked, bookedLate = s.BookedLate, dropped = s.Dropped, failed = s.Failed,
                invitationsSent = s.InvitationsSent, remindersSent = s.RemindersSent, sentToday = s.SentToday, noResponse = s.NoResponse,
                reasons = s.DropReasons.Select(r => new { text = r.Text, count = r.Count }),
                nextDay = s.Next is { } n ? ReportTexts.LongDate(n.Day) : null, nextCount = s.Next?.Count ?? 0,
                nextAt = s.Next?.At?.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), nextNow = s.Next is { At: null },
                window = c.SendFrom + "–" + c.SendUntil,
                notice = s.Notice,
                room, roomWarning = roomShort ? CampaignFollowUpTexts.RoomWarning : null,
                canSearchNew = (c.Status is CampaignStatus.Running or CampaignStatus.Paused) && c.Deadline >= booking.Today
            });
        });

        admin.MapPut("/campaigns/{id:int}/texts", async (int id, TextsRequest req, ClaimsPrincipal user, CampaignStore store, IServiceProvider sp) =>
        {
            var r = await store.SaveTextsAsync(id, new CampaignTextsInput(req.SubjectPrefix, req.InvitationSubject, req.InvitationText, req.ReminderSubject, req.ReminderText), AuditWho.Of(user));
            if (r is null) return Results.NotFound(new { errors = new[] { CampaignTexts.NotFound } });
            if (r.Value.Errors.Count > 0) return Results.BadRequest(new { errors = r.Value.Errors });
            return Results.Ok(new { message = r.Value.Changed ? CampaignSendTexts.TextsSaved : CampaignSendTexts.TextsUnchanged,
                campaign = Dto((await store.GetAsync(id))!, await ServiceNamesAsync(sp)) });
        }).Limit(RateLimits.CampaignSave);

        // The preview of a mail with the texts of the screen and test data, shown through the preview of the appointment text.
        admin.MapPost("/campaigns/{id:int}/mailpreview", async (int id, MailPreviewRequest req, ClaimsPrincipal user, CampaignStore store, IAppUrlProvider appUrls,
            IMailFrameProvider frames, AppointmentPreviews previews, IServiceProvider sp) =>
        {
            if (await store.GetAsync(id) is not { } c) return Results.NotFound(new { errors = new[] { CampaignTexts.NotFound } });
            var t = CampaignSendRules.Clean(new CampaignTextsInput(req.SubjectPrefix, req.InvitationSubject, req.InvitationText, req.ReminderSubject, req.ReminderText));
            var errors = CampaignSendRules.ValidateTexts(t);
            if (errors.Count > 0) return Results.BadRequest(new { errors });
            c.SubjectPrefix = t.SubjectPrefix!; c.InvitationSubject = t.InvitationSubject!; c.InvitationText = t.InvitationText!;
            c.ReminderSubject = t.ReminderSubject!; c.ReminderText = t.ReminderText!;
            var kind = Kind(req.Kind);
            var appUrl = await appUrls.GetAppUrlAsync();
            var (label, serviceId) = await FirstServiceAsync(c, sp);
            var (subject, html) = CampaignMailBuilder.Build(kind, c, AppointmentTexts.PreviewName, AppointmentTexts.PreviewGivenName, label, serviceId,
                BookedAssetTexts.Preview, appUrl, await frames.GetAsync());
            var pid = previews.Add(UserSession.AdminKey(user), html);
            return Results.Ok(new { url = "/api/admin" + AppointmentApi.PreviewPath + "/" + pid.ToString("D"), subject, note = appUrl.Length == 0 ? AppointmentTexts.NoAppUrl : null });
        }).Limit(RateLimits.CampaignMailPreview);

        admin.MapPost("/campaigns/{id:int}/testmail", async (int id, TestRequest req, ClaimsPrincipal user, CampaignStore store, CampaignSender sender, IServiceProvider sp) =>
        {
            if (await store.GetAsync(id) is not { } c) return Results.NotFound(new { errors = new[] { CampaignTexts.NotFound } });
            var (label, _) = await FirstServiceAsync(c, sp);
            var r = await sender.SendTestAsync(c, Kind(req.Kind), req.Address ?? "", label, AuditWho.Of(user));
            return r.Ok ? Results.Ok(new { message = r.Message }) : Results.BadRequest(new { errors = new[] { r.Message } });
        }).Limit(RateLimits.CampaignTest);

        // ---- following ----

        // The tab Deelnemers: a page of 50 with a filter on the state (also "niet gereageerd") and a search text in the body.
        admin.MapPost("/campaigns/{id:int}/participants", async (int id, ParticipantsRequest req, CampaignStore store, CampaignParticipants participants, CancellationToken ct) =>
        {
            if (await store.GetAsync(id) is not { } c) return Results.NotFound(new { errors = new[] { CampaignTexts.NotFound } });
            if (!CampaignFollowUp.IsFilter(req.State)) return Results.BadRequest(new { errors = new[] { CampaignFollowUpTexts.BadFilter } });
            if (req.Page < 1) return Results.BadRequest(new { errors = new[] { CampaignFollowUpTexts.BadPage } });
            var page = await participants.PageAsync(c, req.State, req.Search, req.Page, ct);
            return Results.Ok(new
            {
                status = c.Status.ToString(),
                // After the cleanup of the retention an ended campaign has no participants any more (no error).
                cleaned = c.Status == CampaignStatus.Ended && !await participants.AnyAsync(c.Id),
                total = page.Total, page = page.Page, pageSize = CampaignFollowUp.PageSize,
                pages = Math.Max(1, (page.Total + CampaignFollowUp.PageSize - 1) / CampaignFollowUp.PageSize),
                maxExportRows = CampaignFollowUp.MaxExportRows,
                columns = ParticipantTable.Columns,
                filters = CampaignFollowUp.Filters,
                rows = page.Rows.Select(ParticipantTable.Values)
            });
        });

        // The export of the same selection (CSV or Excel), like Overzicht en export and the audit log.
        admin.MapPost("/campaigns/{id:int}/participants/export", async (int id, ParticipantsRequest req, ClaimsPrincipal user, HttpContext http, CampaignStore store,
            CampaignParticipants participants, IDbContextFactory<AppDbContext> factory) =>
        {
            if (await store.GetAsync(id) is not { } c) return Results.NotFound(new { errors = new[] { CampaignTexts.NotFound } });
            if (!CampaignFollowUp.IsFilter(req.State)) return Results.BadRequest(new { errors = new[] { CampaignFollowUpTexts.BadFilter } });
            var format = string.IsNullOrEmpty(req.Format) ? "csv" : req.Format;
            if (!CampaignFollowUp.Formats.Contains(format)) return Results.BadRequest(new { errors = new[] { CampaignFollowUpTexts.BadFormat } });
            var rows = await participants.RowsAsync(c, req.State, req.Search, http.RequestAborted);
            if (rows.Count > CampaignFollowUp.MaxExportRows)
                return Results.Json(new { error = "TooManyRows", errors = new[] { string.Format(CampaignFollowUpTexts.Culture, CampaignFollowUpTexts.TooManyRows, rows.Count, CampaignFollowUp.MaxExportRows) } },
                    statusCode: StatusCodes.Status422UnprocessableEntity);
            // The audit line: the campaign, the filter, whether there was a search text (never the text), the rows and the format.
            await using (var db = await factory.CreateDbContextAsync())
            {
                Audit.Add(db, AuditWho.Of(user), AuditEvents.CampaignPeopleExported(c.Name, string.IsNullOrEmpty(req.State) ? null : req.State,
                    CampaignFollowUp.CleanSearch(req.Search) is not null, rows.Count, format));
                await db.SaveChangesAsync();
            }
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.Pragma = "no-cache";
            var values = rows.Select(ParticipantTable.Values).ToList();
            if (format == "xlsx")
                return Results.File(XlsxWriter.Write(ParticipantTable.Columns, ParticipantTable.Kinds, values, CampaignFollowUpTexts.SheetName),
                    XlsxWriter.ContentType, CampaignFollowUp.FileName(c.Id, "xlsx"));
            return Results.Stream(async body =>
            {
                await using var w = new StreamWriter(body, new UTF8Encoding(false), bufferSize: 16 * 1024, leaveOpen: true) { NewLine = CsvWriter.NewLine };
                await CsvWriter.WriteAsync(w, ParticipantTable.Columns, Async(values), http.RequestAborted);
            }, "text/csv; charset=utf-8", CampaignFollowUp.FileName(c.Id, "csv"));
        }).Limit(RateLimits.CampaignExport);

        // Nieuwe deelnemers zoeken: first a preview in the background, like Starten; never automatic.
        admin.MapPost("/campaigns/{id:int}/newpeople", async (int id, ClaimsPrincipal user, CampaignStore store, CampaignPreviews previews,
            TopdeskAssets assets, IServiceProvider sp) =>
        {
            if (await store.GetAsync(id) is not { } c) return Results.NotFound(new { errors = new[] { CampaignTexts.NotFound } });
            if (await SearchRefusalAsync(c, sp) is { } refusal) return Results.Json(new { errors = new[] { refusal } }, statusCode: 409);
            var madeUp = await assets.IsMadeUpAsync();
            var error = await previews.StartAsync(UserSession.AdminKey(user), id, AuditWho.Of(user), await assets.PopulationAsync(), requireTest: !madeUp, mode: PreviewMode.Search);
            return error is null ? Results.Ok(new { started = true, message = CampaignFollowUpTexts.SearchStarting }) : Results.Json(new { errors = new[] { error } }, statusCode: 409);
        }).Limit(RateLimits.CampaignPreview);

        // Toevoegen: only after a search of this admin; TOPdesk is read again and only who is then still new and fits is added.
        admin.MapPost("/campaigns/{id:int}/newpeople/add", async (int id, ConfirmRequest req, ClaimsPrincipal user, CampaignStore store, CampaignPreviews previews,
            TopdeskAssets assets, CampaignSignal signal, IServiceProvider sp) =>
        {
            if (await store.GetAsync(id) is not { } c) return Results.NotFound(new { errors = new[] { CampaignTexts.NotFound } });
            if (!req.Confirm) return Results.BadRequest(new { errors = new[] { CampaignFollowUpTexts.AddNeedsSearch } });
            if (await SearchRefusalAsync(c, sp) is { } refusal) return Results.Json(new { errors = new[] { refusal } }, statusCode: 409);
            if (previews.Get(UserSession.AdminKey(user), id) is not { Status: PreviewStatus.Done, Mode: PreviewMode.Search })
                return Results.Json(new { errors = new[] { CampaignFollowUpTexts.AddNeedsSearch } }, statusCode: 409);
            var madeUp = await assets.IsMadeUpAsync();
            var error = await previews.StartAsync(UserSession.AdminKey(user), id, AuditWho.Of(user), await assets.PopulationAsync(), requireTest: !madeUp, mode: PreviewMode.Add);
            if (error is not null) return Results.Json(new { errors = new[] { error } }, statusCode: 409);
            signal.Notify();
            return Results.Ok(new { started = true, message = CampaignFollowUpTexts.Adding });
        }).Limit(RateLimits.CampaignSend);
    }

#pragma warning disable CS1998 // the rows are already in memory
    private static async IAsyncEnumerable<IReadOnlyList<string>> Async(IEnumerable<IReadOnlyList<string>> rows)
    {
        foreach (var r in rows) yield return r;
    }
#pragma warning restore CS1998

    /// <summary>Why Nieuwe deelnemers zoeken or Toevoegen cannot; null: it can.</summary>
    private static async Task<string?> SearchRefusalAsync(Campaign c, IServiceProvider sp)
    {
        if (c.Status is not (CampaignStatus.Running or CampaignStatus.Paused)) return CampaignFollowUpTexts.SearchNotLive;
        if (c.Deadline < sp.GetRequiredService<BookingService>().Today) return CampaignFollowUpTexts.SearchDeadlinePassed;
        if (!(await sp.GetRequiredService<DeskSlot.Data.Topdesk.TopdeskSettings>().GetFilterAsync()).Enabled) return CampaignSendTexts.StartNeedsFilter;
        return null;
    }

    private static CampaignMailKind Kind(string? kind) => kind == "reminder" ? CampaignMailKind.Reminder : CampaignMailKind.Invitation;

    /// <summary>The first service of the campaign (by id), for the test data; without services the name of the example service.</summary>
    private static async Task<(string Label, int Id)> FirstServiceAsync(Campaign c, IServiceProvider sp)
    {
        var id = c.Services.Select(s => s.ServiceId).OrderBy(x => x).FirstOrDefault();
        var names = await ServiceNamesAsync(sp);
        return (names.GetValueOrDefault(id) ?? AppointmentTexts.PreviewService, id);
    }

    /// <summary>Why Starten cannot (yet); null: it can.</summary>
    private static async Task<string?> StartRefusalAsync(Campaign c, ClaimsPrincipal user, CampaignPreviews previews, IServiceProvider sp)
    {
        if (c.Status != CampaignStatus.Concept) return CampaignSendTexts.StartNotConcept;
        var booking = sp.GetRequiredService<BookingService>();
        if (c.Deadline < booking.Today) return CampaignSendTexts.StartDeadlinePassed;
        if (!(await sp.GetRequiredService<DeskSlot.Data.Topdesk.TopdeskSettings>().GetFilterAsync()).Enabled) return CampaignSendTexts.StartNeedsFilter;
        var mail = InvitationRules.NotPossible(await sp.GetRequiredService<ICalendarOptionsProvider>().GetAsync(), await sp.GetRequiredService<IAppUrlProvider>().GetAppUrlAsync()) switch
        {
            "MailNotConfigured" => CampaignSendTexts.StartMailNotConfigured,
            "NoAppUrl" => CampaignSendTexts.StartNoAppUrl,
            _ => null
        };
        if (mail is not null) return mail;
        // Last: a preview of this admin (so the confirmation could name its number).
        return previews.Get(UserSession.AdminKey(user), c.Id) is { Status: PreviewStatus.Done, Mode: PreviewMode.Preview } ? null : CampaignSendTexts.StartNeedsPreview;
    }

    private static async Task<IResult> SaveAsync(int? id, CampaignRequest req, ClaimsPrincipal user, CampaignStore store, IServiceProvider sp)
    {
        var input = new CampaignInput(req.Name ?? "", req.ServiceIds ?? new(), Date(req.StartDate), Date(req.Deadline), req.PerSendDay,
            req.SendDays ?? new(), (req.SendFrom ?? "").Trim(), (req.SendUntil ?? "").Trim(), req.ReminderEveryDays, req.MaxReminders);
        if (CampaignRules.NeedsTermConfirmation(req.ReminderEveryDays) && req.ReminderEveryDays >= CampaignRules.MinReminderEveryDays && !req.ConfirmShortTerm)
            return Results.Json(new { error = "ConfirmShortTerm", title = CampaignTexts.TermWarningTitle, text = CampaignTexts.TermWarning }, statusCode: 409);
        var r = await store.SaveAsync(id, input, AuditWho.Of(user));
        if (r.NotFound) return Results.NotFound(new { errors = new[] { CampaignTexts.NotFound } });
        if (r.Errors.Count > 0) return Results.BadRequest(new { errors = r.Errors });
        return Results.Ok(new { message = CampaignTexts.Saved, campaign = Dto(r.Campaign!, await ServiceNamesAsync(sp)) });
    }

    private static DateOnly? Date(string? s) =>
        DateOnly.TryParseExact(s ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<Dictionary<int, string>> ServiceNamesAsync(IServiceProvider sp)
    {
        var catalog = sp.GetRequiredService<ServiceCatalog>();
        return (await catalog.ListAllAsync()).ToDictionary(r => r.Service.Id, r => ServiceNaming.Label(r.Service.Name, r.Service.Subtitle));
    }

    private static object Dto(Campaign c, IReadOnlyDictionary<int, string> names) => new
    {
        id = c.Id,
        name = c.Name,
        status = c.Status.ToString(),
        startDate = D(c.StartDate),
        deadline = D(c.Deadline),
        perSendDay = c.PerSendDay,
        sendDays = CampaignRules.ParseDays(c.SendDays),
        sendFrom = c.SendFrom,
        sendUntil = c.SendUntil,
        reminderEveryDays = c.ReminderEveryDays,
        maxReminders = c.MaxReminders,
        serviceIds = c.Services.Select(s => s.ServiceId).Order(),
        services = c.Services.Select(s => names.GetValueOrDefault(s.ServiceId) ?? "").Order(StringComparer.CurrentCultureIgnoreCase),
        pauseReason = c.PauseReason,
        subjectPrefix = c.SubjectPrefix,
        invitationSubject = c.InvitationSubject,
        invitationText = c.InvitationText,
        reminderSubject = c.ReminderSubject,
        reminderText = c.ReminderText
    };

    private static object PreviewDto(PreviewState p)
    {
        // Nieuwe deelnemers zoeken and Toevoegen (shown on the tab Verzending).
        if (p.Mode == PreviewMode.Add)
            return new
            {
                status = p.Status == PreviewStatus.Running ? "running" : p.Status == PreviewStatus.Done ? "added" : "failed", mode = "add", pages = p.Pages, error = p.Error,
                added = p.Added,
                message = p.Added is int a ? (a == 1 ? CampaignFollowUpTexts.AddedOne : string.Format(CampaignFollowUpTexts.Culture, CampaignFollowUpTexts.Added, a)) : null
            };
        if (p.Mode == PreviewMode.Search)
        {
            if (p.Status != PreviewStatus.Done || p.Result is not { } sr)
                return new { status = p.Status == PreviewStatus.Running ? "running" : "failed", mode = "search", pages = p.Pages, error = p.Error };
            string Svc(int? id) => id is int i ? p.ServiceNames.GetValueOrDefault(i) ?? "" : "";
            return new
            {
                status = "done", mode = "search", pages = p.Pages, personsRead = sr.PersonsRead,
                found = p.NewPeople.Count, previouslyDropped = p.PreviouslyDropped,
                room = p.Room is int n ? CampaignFollowUpTexts.RoomText(n, p.RoomWaiting) : null,
                roomWarning = p.Room is int n2 && CampaignFollowUpTexts.RoomShort(n2, p.RoomWaiting) ? CampaignFollowUpTexts.RoomWarning : null,
                list = p.NewPeople.Select(x => new
                {
                    name = x.Name, username = x.Username, email = x.Email, service = Svc(x.ServiceId),
                    assets = BookedAssets.List(x.Assets.Select(a => new BookedAsset(a.TemplateName, a.Name)).ToList())
                })
            };
        }
        // Starten: the state of the start (the result of the selection is not shown again).
        if (p.Start)
            return new
            {
                status = p.Status == PreviewStatus.Running ? "running" : p.Status == PreviewStatus.Done ? "started" : "failed", start = true, pages = p.Pages, error = p.Error,
                started = p.Started,
                message = p.Started is int n ? (n == 1 ? CampaignSendTexts.StartedOne : string.Format(ReportTexts.Culture, CampaignSendTexts.Started, n)) : null
            };
        if (p.Status != PreviewStatus.Done || p.Result is not { } r)
            return new { status = p.Status == PreviewStatus.Running ? "running" : "failed", pages = p.Pages, error = p.Error };
        var invited = r.Candidates.Where(x => x.Reason == CampaignReason.Invited).ToList();
        var (days, last) = p.Forecast;
        var forecast = CampaignTexts.ForecastText(invited.Count, p.PerSendDay, days, last, p.Deadline);
        string Service(int? id) => id is int i ? p.ServiceNames.GetValueOrDefault(i) ?? "" : "";
        return new
        {
            status = "done",
            pages = p.Pages,
            personsRead = r.PersonsRead,
            personsWithAssets = r.PersonsWithAssets,
            assetsRead = r.AssetsRead,
            invited = invited.Count,
            perService = invited.GroupBy(x => x.ServiceId).Select(g => new { service = Service(g.Key), count = g.Count() })
                .OrderBy(x => x.service, StringComparer.CurrentCultureIgnoreCase),
            reasons = r.Candidates.Where(x => x.Reason != CampaignReason.Invited).GroupBy(x => x.Reason).OrderBy(g => g.Key)
                .Select(g => new { reason = g.Key.ToString(), text = CampaignTexts.Reason(g.Key), count = g.Count() }),
            onlyLocation = r.AssetsOnlyLocation == 0 ? null
                : r.AssetsOnlyLocation == 1 ? CampaignTexts.AssetOnlyLocation : string.Format(ReportTexts.Culture, CampaignTexts.AssetsOnlyLocation, r.AssetsOnlyLocation),
            assetCounts = new[]
            {
                new { text = CampaignTexts.AssetsWithoutActivePerson, count = r.AssetsWithoutActivePerson },
                new { text = CampaignTexts.AssetsWithExcessLinks, count = r.AssetsWithExcessLinks }
            }.Where(x => x.count > 0),
            forecast,
            // The outlook of the free places, a sentence apart from the forecast of the sending.
            room = p.Room is int places ? CampaignFollowUpTexts.RoomText(places, p.RoomWaiting) : null,
            roomWarning = p.Room is int places2 && CampaignFollowUpTexts.RoomShort(places2, p.RoomWaiting) ? CampaignFollowUpTexts.RoomWarning : null,
            differences = r.Differences.Select(d => new
            {
                name = d.Name, username = d.Username, appOrganization = d.AppOrganization, topdeskOrganization = d.TopdeskOrganization,
                appDepartment = d.AppDepartment, topdeskDepartment = d.TopdeskDepartment
            }),
            list = r.Candidates.Select(x => new
            {
                name = x.Name, username = x.Username, email = x.Email, service = Service(x.ServiceId),
                assets = x.Owned is { } owned ? CampaignTexts.Owned(owned) : BookedAssets.List(x.Assets.Select(a => new BookedAsset(a.TemplateName, a.Name)).ToList()),
                reason = x.Reason.ToString(), reasonText = CampaignTexts.Reason(x.Reason), known = x.KnownUser
            })
        };
    }
}
