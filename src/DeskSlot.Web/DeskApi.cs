using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Reminders;
using DeskSlot.Data.Reports;

namespace DeskSlot.Web;

/// <summary>
/// The tab "Afspraken" (part, and the first report): the day overview and its PDF, for desk staff
/// and admins (policy Desk). Read fresh on every request; the PDF is made in memory, sent with Cache-Control: no-store
/// and never kept. Also attendance (Verschenen, Niet verschenen, Terugzetten, Alles verschenen) and
/// "Opnieuw uitnodigen"; the server checks status and transition itself (AttendanceRules), never the client. Every
/// changing request is a POST with the CSRF header and has its own limit per desk user or admin.
/// </summary>
public static class DeskApi
{
    public sealed record PdfRequest(string? Date, List<int>? Services);
    public sealed record AttendanceRequest(Guid Id, string? Status);
    public sealed record AttendanceAllRequest(List<Guid>? Ids);
    public sealed record InviteRequest(Guid Id);
    public sealed record CancelRequest(Guid Id, string? Reason);
    public sealed record CancelAllRequest(List<Guid>? Ids, string? Reason);
    public sealed record CancelRetryRequest(Guid Id);

    /// <summary>At most this many earlier days are listed in the warning (the total counts all of them).</summary>
    public const int MaxUnrecordedDays = 10;

    /// <summary>At most this many services in a filter (a service list is never longer in practice).</summary>
    public const int MaxFilter = 200;

    public static void Map(WebApplication app)
    {
        var desk = app.MapGroup("/api/desk").RequireAuthorization(AuthPolicies.Desk);

        desk.MapGet("/day", async (string? date, string? services, DayOverviewStore store, InvitationService invitations, CancellationService cancellations) =>
        {
            var d = ParseDate(date, store);
            var filter = ParseFilter(services);
            if (d is null) return Results.BadRequest(new { error = "BadDate", message = ReportTexts.BadDate });
            if (filter is null) return Results.BadRequest(new { error = "BadServices", message = ReportTexts.BadServices });
            var (o, choices) = await store.GetAsync(d.Value, filter);
            if (filter.Any(id => choices.All(s => s.Id != id))) return Results.BadRequest(new { error = "BadServices", message = ReportTexts.BadServices });
            var invited = await invitations.GetAsync(o.Lines.Select(l => l.Entry.Id).ToList());
            var notPossible = await invitations.NotPossibleAsync();
            var cancelled = await cancellations.GetForDayAsync(d.Value, filter);
            return Results.Ok(ToDto(o, choices, store, invited, notPossible, await store.UnrecordedDaysAsync(), cancelled, await cancellations.NoMailAsync()));
        });

        // Attendance: one appointment, or "Terugzetten" with status Booked.
        desk.MapPost("/attendance", async (AttendanceRequest req, ClaimsPrincipal user, BookingService booking) =>
        {
            var target = AttendanceRules.Targets.Where(t => t.ToString() == req.Status).Select(t => (ReservationStatus?)t).FirstOrDefault();
            if (target is null) return Error("BadStatus");
            var r = await booking.SetAttendanceAsync(req.Id, target.Value, Who(user));
            return r.Ok ? Results.Ok(new { status = r.Status.ToString(), changed = r.Changed }) : Error(r.Error!);
        }).Limit(RateLimits.Attendance);

        // "Alles verschenen": the rows the screen showed; only Booked appointments that have started change.
        desk.MapPost("/attendance/all", async (AttendanceAllRequest req, ClaimsPrincipal user, BookingService booking) =>
        {
            if (req.Ids is null) return Error("BadStatus");
            var (error, changed) = await booking.MarkAllAttendedAsync(req.Ids, Who(user));
            return error is null ? Results.Ok(new { changed = changed.Count }) : Error(error);
        }).Limit(RateLimits.Attendance);

        // "Opnieuw uitnodigen" after Niet verschenen: at most once per appointment (a failed one can be tried again).
        desk.MapPost("/invite", async (InviteRequest req, ClaimsPrincipal user, InvitationService invitations) =>
        {
            var r = await invitations.RequestAsync(req.Id, Who(user));
            if (r.Ok) return Results.Ok(new { message = InvitationTexts.Requested });
            var status = r.Error == "NotFound" ? StatusCodes.Status404NotFound : StatusCodes.Status409Conflict;
            return Results.Json(new { error = r.Error, message = InvitationTexts.Message(r.Error!) }, statusCode: status);
        }).Limit(RateLimits.Invite);

        // Cancelling by the desk: one appointment, with a reason; the mail is decided now.
        desk.MapPost("/cancel", async (CancelRequest req, ClaimsPrincipal user, BookingService booking, CancellationService cancellations) =>
        {
            var noMail = await cancellations.NoMailAsync();
            var (error, done) = await booking.CancelByDeskAsync(new[] { req.Id }, req.Reason ?? "", noMail, Who(user), all: false);
            if (error is not null) return CancelError(error);
            cancellations.Notify();
            return Results.Ok(new { cancelled = done.Count, message = CancellationTexts.CancelledOne });
        }).Limit(RateLimits.DeskCancel);

        // "Alle afspraken van deze dag annuleren": the rows the screen showed; only Booked appointments that have not started.
        desk.MapPost("/cancel/all", async (CancelAllRequest req, ClaimsPrincipal user, BookingService booking, CancellationService cancellations) =>
        {
            if (req.Ids is null) return CancelError("NoneToCancel");
            var noMail = await cancellations.NoMailAsync();
            var (error, done) = await booking.CancelByDeskAsync(req.Ids, req.Reason ?? "", noMail, Who(user), all: true);
            if (error is not null) return CancelError(error);
            cancellations.Notify();
            return Results.Ok(new
            {
                cancelled = done.Count,
                message = done.Count == 1 ? CancellationTexts.CancelledOne : string.Format(CancellationTexts.Culture, CancellationTexts.CancelledMany, done.Count)
            });
        }).Limit(RateLimits.DeskCancelAll);

        // "Opnieuw proberen" of a failed mail after a cancellation.
        desk.MapPost("/cancel/retry", async (CancelRetryRequest req, ClaimsPrincipal user, CancellationService cancellations) =>
        {
            var r = await cancellations.RetryAsync(req.Id, Who(user));
            if (r.Ok) return Results.Ok(new { message = CancellationTexts.Retried });
            if (r.Error is "Off" or "MailNotConfigured")
                return Results.Json(new { error = r.Error, message = CancellationTexts.NoMailText(r.Error) }, statusCode: StatusCodes.Status409Conflict);
            return CancelError(r.Error!);
        }).Limit(RateLimits.DeskCancel);

        // POST with the CSRF check (a link from another site cannot make a report); the screen downloads the answer.
        desk.MapPost("/day/pdf", async (PdfRequest req, ClaimsPrincipal user, HttpContext c, DayOverviewStore store, ReportStyle style,
            IDbContextFactory<AppDbContext> factory, LogoSettings logo) =>
        {
            var d = ParseDate(req.Date, store);
            var filter = req.Services is { Count: > MaxFilter } ? null : (req.Services ?? new List<int>()).ToHashSet();
            if (d is null) return Results.BadRequest(new { error = "BadDate", message = ReportTexts.BadDate });
            if (filter is null) return Results.BadRequest(new { error = "BadServices", message = ReportTexts.BadServices });
            var (o, choices) = await store.GetAsync(d.Value, filter);
            if (filter.Any(id => choices.All(s => s.Id != id))) return Results.BadRequest(new { error = "BadServices", message = ReportTexts.BadServices });
            if (o.Lines.Count > DayReportRules.MaxAppointments)
                return Results.Json(new { error = "TooManyAppointments", message = string.Format(ReportTexts.Culture, ReportTexts.TooManyAppointments, DayReportRules.MaxAppointments) },
                    statusCode: StatusCodes.Status422UnprocessableEntity);

            var pdf = DayReportPdf.Render(o, store.NowLocal, style.Colors, await logo.GetAsync());
            // FO 8.2: every report in the audit log, with who, which report and which day; never names of clients.
            await using (var db = await factory.CreateDbContextAsync())
            {
                Audit.Add(db, AuditWho.Of(user), AuditEvents.ReportDay(d.Value, o.Filtered ? o.Shown.Select(s => s.Label).ToList() : null, o.Lines.Count));
                await db.SaveChangesAsync();
            }
            c.Response.Headers.CacheControl = "no-store";
            c.Response.Headers.Pragma = "no-cache";
            return Results.File(pdf, "application/pdf", DayReportRules.FileName(d.Value));
        }).Limit(RateLimits.ReportPdf);
    }

    private static string Who(ClaimsPrincipal user) => AuditWho.Of(user);

    /// <summary>NotFound 404, a status that cannot be chosen 400, any other refused change 409; always with a Dutch message.</summary>
    private static IResult Error(string error) => Results.Json(new { error, message = AttendanceTexts.Message(error) },
        statusCode: error switch { "NotFound" => StatusCodes.Status404NotFound, "BadStatus" or "TooMany" => StatusCodes.Status400BadRequest, _ => StatusCodes.Status409Conflict });

    /// <summary>NotFound 404, a reason that is missing or too long and too many 400, any other refusal 409; always with a Dutch message.</summary>
    private static IResult CancelError(string error) => Results.Json(new { error, message = CancellationTexts.Message(error) },
        statusCode: error switch
        {
            "NotFound" => StatusCodes.Status404NotFound,
            "NoReason" or "ReasonTooLong" or "TooMany" => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status409Conflict
        });

    private static object? Invite(Guid id, ReservationStatus status, bool anonymous, IReadOnlyDictionary<Guid, InvitationInfo> invited, TimeZoneInfo zone)
    {
        if (invited.TryGetValue(id, out var i))
            return new { state = i.State.ToString(), sent = i.SentUtc is { } s ? ReportTexts.DateAndTime(s, zone) : null, reason = i.Reason, canRetry = i.State == ReminderState.Failed && status == ReservationStatus.NoShow };
        return null;
    }

    private static object ToDto(DayOverview o, IReadOnlyList<DayService> choices, DayOverviewStore store,
        IReadOnlyDictionary<Guid, InvitationInfo> invited, string? inviteNotPossible, IReadOnlyList<(DateOnly Date, int Count)> unrecorded,
        IReadOnlyList<DeskCancellationInfo> cancelled, string? noMail) => new
    {
        date = D(o.Date),
        label = ReportTexts.LongDate(o.Date),
        today = D(store.Today),
        tomorrow = D(store.Today.AddDays(1)),
        nextWorkday = D(store.NextWorkday),
        outsideRetention = o.OutsideRetention,
        retentionNote = DayReportRules.ShowRetentionNote(o.Date, store.Today) ? ReportTexts.RetentionNote : null,
        closed = o.Closed,
        closedReason = o.ClosedReason,
        empty = o.Empty,
        filtered = o.Filtered,
        maxAppointments = DayReportRules.MaxAppointments,
        services = choices.Select(s => new { id = s.Id, label = s.Label }),
        shown = o.Blocks.Select(b => new { id = b.Service.Id, label = b.Service.Label, count = b.Lines.Count }),
        // The buttons of a row come from the server (AttendanceRules.Actions), so the screen never decides.
        invitePossible = inviteNotPossible is null,
        inviteNote = inviteNotPossible is null ? null : InvitationTexts.Message(inviteNotPossible),
        unrecorded = new
        {
            total = unrecorded.Sum(u => u.Count),
            days = unrecorded.Take(MaxUnrecordedDays).Select(u => new { date = D(u.Date), label = ReportTexts.LongDate(u.Date), count = u.Count })
        },
        entries = o.Lines.Select(l => new
        {
            id = l.Entry.Id, time = l.Time, name = l.Entry.Name, organization = l.Entry.Organization, assets = l.Entry.Assets,
            serviceId = l.Entry.ServiceId, service = l.ServiceLabel, status = l.Entry.Status.ToString(), mark = l.Entry.Mark.ToString(),
            actions = l.Entry.Anonymous ? new List<string>() : AttendanceRules.Actions(l.Entry.Status, l.Entry.StartUtc <= store.NowUtc).Select(a => a.ToString()).ToList(),
            invite = Invite(l.Entry.Id, l.Entry.Status, l.Entry.Anonymous, invited, store.Zone),
            canInvite = !l.Entry.Anonymous && l.Entry.Status == ReservationStatus.NoShow && !invited.ContainsKey(l.Entry.Id),
            // The desk may cancel a Booked appointment until it starts (not the change deadline of the service).
            canCancel = CancellationRules.CanCancel(l.Entry.Status, l.Entry.Anonymous, l.Entry.StartUtc, store.NowUtc)
        }),
        // The appointments of this day that the desk cancelled (they are no longer in the list), with the mail.
        cancelMail = noMail is null,
        cancelNote = noMail is null ? null : CancellationTexts.Note(noMail),
        cancelNoMail = noMail,
        maxReason = CancellationRules.MaxReason,
        cancelled = cancelled.Select(c => new
        {
            id = c.Id, time = ReportTexts.TimeRange(Local(c.StartUtc, store.Zone), Local(c.EndUtc, store.Zone)), service = c.Service, name = c.Name, organization = c.Organization, reason = c.Reason,
            mail = new { state = c.State.ToString(), sent = c.SentUtc is { } s ? ReportTexts.DateAndTime(s, store.Zone) : null, reason = c.Text },
            canRetry = c.State == ReminderState.Failed && noMail is null
        })
    };

    private static DateTime Local(DateTime utc, TimeZoneInfo zone) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);

    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>yyyy-MM-dd, or empty: today in the time zone of the settings; null when invalid.</summary>
    private static DateOnly? ParseDate(string? s, DayOverviewStore store)
    {
        if (string.IsNullOrWhiteSpace(s)) return store.Today;
        return DateOnly.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year is >= 2000 and <= 2100 ? d : null;
    }

    /// <summary>"1,2,3" or empty (all); null when invalid.</summary>
    private static HashSet<int>? ParseFilter(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return new HashSet<int>();
        if (s.Length > 2000 || !Regex.IsMatch(s, @"^\d{1,9}(,\d{1,9})*$")) return null;
        var ids = s.Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToHashSet();
        return ids.Count > MaxFilter ? null : ids;
    }
}

/// <summary>
/// The colours of the reports, read once from tokens.css (rule 6: colours only there): the light values of :root.
/// A token that is missing gives black text or no shading; the report stays readable in black and white.
/// </summary>
public sealed class ReportStyle
{
    public ReportColors Colors { get; }

    public ReportStyle(IWebHostEnvironment env)
    {
        var file = env.WebRootFileProvider.GetFileInfo("css/tokens.css");
        var text = "";
        if (file.Exists) { using var s = file.CreateReadStream(); using var r = new StreamReader(s); text = r.ReadToEnd(); }
        Colors = FromTokens(text);
    }

    /// <summary>The first :root block (light); --pri for headings, --bd for lines, --offbg for shading, --mut for small text, --tint for a continuing appointment.</summary>
    public static ReportColors FromTokens(string css)
    {
        var root = Regex.Match(css, @":root\s*\{(?<b>[^}]*)\}");
        string? Token(string name)
        {
            var m = Regex.Match(root.Success ? root.Groups["b"].Value : "", $@"--{name}\s*:\s*(?<v>#[0-9a-fA-F]{{6}})\b");
            return m.Success ? m.Groups["v"].Value : null;
        }
        return new ReportColors(Token("pri"), Token("bd"), Token("offbg"), Token("mut"), Token("tint"));
    }
}
