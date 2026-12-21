using System.Globalization;
using System.Threading.RateLimiting;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Web;

/// <summary>
/// Request limits, all values in one place, with the built-in rate limiter
/// (AddRateLimiter). Counted per minute (requests, not open connections), in memory: after a restart or app pool
/// recycle they start again. An endpoint gets a group with .Limit(group); every limit of that group applies, checked
/// in the order of <see cref="All"/>. Behind the ZTNA firewall many users may share one address,
/// so the user APIs count per user, with only a wide ceiling per address. The address is the one of the connection
/// (LocalAuth.ClientIp, no X-Forwarded-For); 127.0.0.1 has no exception. Over a limit: 429 with Retry-After and
/// error code TooManyRequests, and per limit at most one summary warning per minute in the log.
/// </summary>
public static class RateLimits
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    /// <summary>Sliding window for login: the minute moves on in steps of 10 seconds.</summary>
    public const int SlidingSegments = 6;

    // Groups of endpoints
    public const string Login = "login";
    /// <summary>
    /// Login per account name, per account name and address, and all addresses together; checked in the login endpoint
    /// after the IP restriction, so an address that may not try a password uses up none of them.
    /// </summary>
    public const string LoginAccount = "login-account";
    public const string Password = "password";
    public const string Hold = "hold";
    public const string Booking = "booking";   // book and cancel together
    public const string Lookup = "lookup";     // availability and slots together
    public const string UserApi = "user-api";  // all user APIs (the /api group)
    public const string CspReport = "csp-report";
    public const string CalendarTest = "calendar-test";   // the connection test of the calendar link (network calls)
    public const string CalendarRetry = "calendar-retry"; // "Opnieuw proberen" of a failed appointment
    public const string SsoTest = "sso-test";             // the connection test of the SSO tab (fetches the discovery document)
    public const string TopdeskTest = "topdesk-test";     // the connection test of the page TOPdesk (calls to the TOPdesk API)
    public const string TopdeskUserTest = "topdesk-usertest";   // "Test een gebruiker" on the tab Filter (two calls to TOPdesk)
    public const string CampaignSave = "campaign-save";     // a campaign saved or deleted
    public const string CampaignPreview = "campaign-preview"; // the preview of a campaign (all persons and assets from TOPdesk)
    public const string CampaignSend = "campaign-send";       // Starten, Pauzeren, Hervatten, Beëindigen
    public const string CampaignMailPreview = "campaign-mail-preview"; // the preview of a mail of a campaign
    public const string CampaignTest = "campaign-test";       // "Testmail versturen" of a campaign (one mail)
    public const string CampaignDelete = "campaign-delete";   // an ended campaign deleted
    public const string CampaignExport = "campaign-export";   // the export of the tab Deelnemers of a campaign
    public const string TopdeskTemplates = "topdesk-templates";  // the templates for the tab Middelen of a service (one call to TOPdesk)
    public const string ReportPdf = "report-pdf";         // a PDF report (computing work)
    public const string BackupRun = "backup-run";         // "Nu back-up maken" (copies the whole database)
    public const string RetentionPreview = "retention-preview"; // "Voorbeeld" of the clean-up task (counts over large tables)
    public const string RetentionRun = "retention-run";         // "Nu uitvoeren" of the clean-up task
    public const string BookingsExport = "bookings-export";     // the CSV export of the tab Boekingen
    public const string AuditLogExport = "auditlog-export";     // the export of the page Auditlog
    public const string Health = "health";                      // GET /health, for a monitoring system
    public const string AppointmentPreview = "appointment-preview"; // the preview of the appointment text
    public const string ReminderPreview = "reminder-preview";   // the preview of the reminder
    public const string ReminderTest = "reminder-test";         // "Testmail versturen": a real mail through Exchange
    public const string ReminderRetry = "reminder-retry";       // "Opnieuw proberen" of a failed reminder
    public const string SsoLogin = "sso-login";                 // /sso/login and the return from the provider
    public const string Announcement = "announcement";          // GET /api/announcement, without signing in
    public const string Favicon = "favicon";                    // GET /favicon.svg, without signing in
    public const string Attendance = "attendance";              // Verschenen, Niet verschenen, Terugzetten and Alles verschenen
    public const string Invite = "invite";                      // "Opnieuw uitnodigen" from the tab Afspraken
    public const string InvitationPreview = "invitation-preview"; // the preview of the invitation text
    public const string DeskCancel = "desk-cancel";             // cancelling one appointment by the desk, and "Opnieuw proberen" of its mail
    public const string DeskCancelAll = "desk-cancel-all";      // "Alle afspraken van deze dag annuleren"
    public const string CancellationPreview = "cancellation-preview"; // the preview of the mail at a cancellation
    public const string Reports = "reports";                    // the extra PDF reports of the tab Rapporten
    public const string Logo = "logo";                          // uploading or removing the logo of the PDFs
    public const string DayReportPreview = "dayreport-preview"; // the preview of the day report mail
    public const string AlertTest = "alert-test";              // the test alert of the tab Meldingen
    public const string DayReportMail = "dayreport-mail";       // "Nu mailen" of the day report: a real mail through Exchange
    public const string ServiceDeleteCheck = "service-delete-check"; // what deleting a service would remove
    public const string ServiceDelete = "service-delete";         // deleting a service

    // Values per minute
    /// <summary>
    /// Behind the ZTNA firewall every colleague has the same address, so this limit is shared.
    /// 60 leaves room for six people with ten attempts each in one minute; one person with ten wrong attempts no longer
    /// closes local login for everyone. Was 10.
    /// </summary>
    public const int LoginPerAddress = 60;
    /// <summary>All addresses together: the safety net (unchanged).</summary>
    public const int LoginTotal = 100;
    /// <summary>One account name from all addresses together; above the lockout after 5 wrong passwords, so the lockout comes first.</summary>
    public const int LoginPerAccount = 20;
    /// <summary>One account name from one address; the old value per address, so one person still meets the same limit as before.</summary>
    public const int LoginPerAccountAndAddress = 10;
    public const int PasswordPerUser = 5;
    public const int HoldPerUser = 30;
    public const int BookingPerUser = 10;
    public const int LookupPerUser = 120;
    public const int UserApiPerAddress = 20000;   // enough for about 2000 users with about 10 requests each, behind one address
    public const int CspReportsPerAddress = 20;
    public const int CspReportsTotal = 200;
    public const int CalendarTestsPerAdmin = 10;
    public const int CalendarRetriesPerAdmin = 30;
    public const int SsoTestsPerAdmin = 10;   // Like the calendar test
    public const int TopdeskTestsPerAdmin = 10;   // Like the SSO test
    public const int TopdeskUserTestsPerAdmin = 10;
    public const int CampaignSavesPerAdmin = 20;
    public const int CampaignPreviewsPerAdmin = 3;    // A preview reads all persons and assets
    public const int CampaignSendActionsPerAdmin = 10; // Uc-verzenden (Starten reads TOPdesk again; it also counts as a preview)
    public const int CampaignMailPreviewsPerAdmin = 20; // like the other previews of a mail
    public const int CampaignTestsPerAdmin = 3;        // like the test mail of the reminders
    public const int CampaignDeletesPerAdmin = 5;      // Like deleting a service, a rare and final action
    public const int CampaignExportsPerAdmin = 6;      // Like the export of the bookings and the audit log
    public const int TopdeskTemplatesPerAdmin = 20;   // Branch 2 (opening a service panel asks once)
    public const int ReportPdfsPerUser = 6;   // Per desk user or admin
    public const int BackupRunsPerAdmin = 3;
    public const int RetentionPreviewsPerAdmin = 10;
    public const int RetentionRunsPerAdmin = 3;       // Like the backup
    public const int BookingsExportsPerAdmin = 6;     // Like the PDF report
    public const int AuditLogExportsPerAdmin = 6;      // Like the export of the bookings
    public const int HealthPerAddress = 60;           // A monitor asks at most once a second
    public const int AppointmentPreviewsPerAdmin = 20;
    public const int ReminderPreviewsPerAdmin = 20;    // Like the appointment preview
    public const int ReminderTestsPerAdmin = 3;
    public const int ReminderRetriesPerAdmin = 30;     // Like "Opnieuw proberen" of an appointment
    /// <summary>
    /// Every user API request of one signed-in user together. Behind the ZTNA firewall all users share one
    /// address, so without this one user with a loop could use up the ceiling per address for everybody. A browser
    /// that books makes about 10 requests; 600 is ten a second for a whole minute.
    /// </summary>
    public const int UserApiPerUser = 600;
    /// <summary>
    /// /sso/login and the return address (/signin-oidc) together, per address. Behind the ZTNA firewall that
    /// is everybody together, so the value is wide: 1000 sign-ins (two requests each) in one minute is far above a
    /// normal peak (tens at the same time), and a sign-in session lasts 8 hours. It stops a loop or a script from
    /// sending the provider an unlimited number of sign-ins and token requests.
    /// </summary>
    public const int SsoLoginPerAddress = 2000;
    /// <summary>
    /// The public reading of the announcement, per address and sliding: behind the ZTNA firewall all
    /// colleagues share one address, so 2000 open pages (one read per 5 minutes, about 400 per minute) plus everyone
    /// opening the page in the same minute fit.
    /// </summary>
    public const int AnnouncementPerAddress = 3000;
    /// <summary>
    /// The public favicon, per address and sliding: every page view asks it once (no-cache, mostly a 304),
    /// and behind the ZTNA firewall all users share one address; the same room as the announcement. A refusal only
    /// leaves the tab without its icon.
    /// </summary>
    public const int FaviconPerAddress = 3000;
    /// <summary>
    /// Per desk user or admin. Recording a busy day one by one is a few clicks a minute;
    /// 120 leaves room for quick corrections and still stops a script.
    /// </summary>
    public const int AttendancePerUser = 120;
    /// <summary>An invitation is a real mail through Exchange, so like "Opnieuw proberen" of a reminder.</summary>
    public const int InvitesPerUser = 30;
    public const int InvitationPreviewsPerAdmin = 20;   // Like the reminder preview
    /// <summary>One cancellation is a real mail through Exchange, like "Opnieuw uitnodigen".</summary>
    public const int DeskCancelsPerUser = 30;
    /// <summary>A whole day at once is rare and final.</summary>
    public const int DeskCancelAllsPerUser = 3;
    public const int CancellationPreviewsPerAdmin = 20; // Like the reminder preview
    /// <summary>The four extra reports together, per desk user or admin; twice the PDF of a day, because a week is often looked at in more reports.</summary>
    public const int ReportsPerUser = 12;
    public const int LogosPerAdmin = 10;
    public const int DayReportPreviewsPerAdmin = 20;   // Like the reminder preview
    public const int AlertTestsPerAdmin = 3;           // Like the test mail of the reminders
    public const int DayReportMailsPerUser = 3;        // Like "Testmail versturen" of the reminders
    public const int ServiceDeleteChecksPerAdmin = 20; // Only reading, like a preview
    public const int ServiceDeletesPerAdmin = 5;       // A rare and final action

    /// <summary>
    /// What a limit counts per: the client address, the user (IUserProvider), the admin (user name) or all requests
    /// together. User and Admin count per address without a user; SignedInUser counts only signed-in users and does not
    /// limit a request without a user (behind the ZTNA firewall that would be one counter for every visitor).
    /// </summary>
    public enum Key { Address, User, Admin, All, SignedInUser, Account, AccountAndAddress }

    public sealed record LimitRule(string Name, string Group, int PerMinute, Key Key, bool Sliding = false);

    /// <summary>All limits. Order = order of checking: the specific ones first, the ceiling per address of the user APIs last.</summary>
    public static readonly IReadOnlyList<LimitRule> All =
    [
        // Before the IP restriction: an address outside it cannot read the settings without end.
        new("login-per-address", Login, LoginPerAddress, Key.Address, Sliding: true),
        // Not on an endpoint: the login endpoint asks LoginAccountLimiter after the IP restriction, in this order.
        new("login-per-account-and-address", LoginAccount, LoginPerAccountAndAddress, Key.AccountAndAddress, Sliding: true),
        new("login-per-account", LoginAccount, LoginPerAccount, Key.Account, Sliding: true),
        new("login-total", LoginAccount, LoginTotal, Key.All),
        new("password-per-user", Password, PasswordPerUser, Key.Admin),
        new("calendar-test-per-admin", CalendarTest, CalendarTestsPerAdmin, Key.Admin),
        new("calendar-retry-per-admin", CalendarRetry, CalendarRetriesPerAdmin, Key.Admin),
        new("sso-test-per-admin", SsoTest, SsoTestsPerAdmin, Key.Admin),
        new("topdesk-test-per-admin", TopdeskTest, TopdeskTestsPerAdmin, Key.Admin),
        new("topdesk-usertest-per-admin", TopdeskUserTest, TopdeskUserTestsPerAdmin, Key.Admin),
        new("topdesk-templates-per-admin", TopdeskTemplates, TopdeskTemplatesPerAdmin, Key.Admin),
        new("campaign-save-per-admin", CampaignSave, CampaignSavesPerAdmin, Key.Admin),
        new("campaign-preview-per-admin", CampaignPreview, CampaignPreviewsPerAdmin, Key.Admin),
        new("campaign-send-per-admin", CampaignSend, CampaignSendActionsPerAdmin, Key.Admin),
        new("campaign-mail-preview-per-admin", CampaignMailPreview, CampaignMailPreviewsPerAdmin, Key.Admin),
        new("campaign-test-per-admin", CampaignTest, CampaignTestsPerAdmin, Key.Admin),
        new("campaign-export-per-admin", CampaignExport, CampaignExportsPerAdmin, Key.Admin),
        new("campaign-delete-per-admin", CampaignDelete, CampaignDeletesPerAdmin, Key.Admin),
        new("report-pdf-per-user", ReportPdf, ReportPdfsPerUser, Key.Admin),
        new("backup-run-per-admin", BackupRun, BackupRunsPerAdmin, Key.Admin),
        new("retention-preview-per-admin", RetentionPreview, RetentionPreviewsPerAdmin, Key.Admin),
        new("retention-run-per-admin", RetentionRun, RetentionRunsPerAdmin, Key.Admin),
        new("bookings-export-per-admin", BookingsExport, BookingsExportsPerAdmin, Key.Admin),
        new("auditlog-export-per-admin", AuditLogExport, AuditLogExportsPerAdmin, Key.Admin),
        new("appointment-preview-per-admin", AppointmentPreview, AppointmentPreviewsPerAdmin, Key.Admin),
        new("reminder-preview-per-admin", ReminderPreview, ReminderPreviewsPerAdmin, Key.Admin),
        new("reminder-test-per-admin", ReminderTest, ReminderTestsPerAdmin, Key.Admin),
        new("reminder-retry-per-admin", ReminderRetry, ReminderRetriesPerAdmin, Key.Admin),
        new("attendance-per-user", Attendance, AttendancePerUser, Key.Admin),
        new("invite-per-user", Invite, InvitesPerUser, Key.Admin),
        new("invitation-preview-per-admin", InvitationPreview, InvitationPreviewsPerAdmin, Key.Admin),
        new("desk-cancel-per-user", DeskCancel, DeskCancelsPerUser, Key.Admin),
        new("desk-cancel-all-per-user", DeskCancelAll, DeskCancelAllsPerUser, Key.Admin),
        new("cancellation-preview-per-admin", CancellationPreview, CancellationPreviewsPerAdmin, Key.Admin),
        new("reports-per-user", Reports, ReportsPerUser, Key.Admin),
        new("logo-per-admin", Logo, LogosPerAdmin, Key.Admin),
        new("dayreport-preview-per-admin", DayReportPreview, DayReportPreviewsPerAdmin, Key.Admin),
        new("alert-test-per-admin", AlertTest, AlertTestsPerAdmin, Key.Admin),
        new("dayreport-mail-per-user", DayReportMail, DayReportMailsPerUser, Key.Admin),
        new("service-delete-check-per-admin", ServiceDeleteCheck, ServiceDeleteChecksPerAdmin, Key.Admin),
        new("service-delete-per-admin", ServiceDelete, ServiceDeletesPerAdmin, Key.Admin),
        new("hold-per-user", Hold, HoldPerUser, Key.User),
        new("booking-per-user", Booking, BookingPerUser, Key.User),
        new("lookup-per-user", Lookup, LookupPerUser, Key.User),
        new("csp-report-per-address", CspReport, CspReportsPerAddress, Key.Address),
        new("health-per-address", Health, HealthPerAddress, Key.Address),
        new("announcement-per-address", Announcement, AnnouncementPerAddress, Key.Address, Sliding: true),
        new("favicon-per-address", Favicon, FaviconPerAddress, Key.Address, Sliding: true),
        new("csp-report-total", CspReport, CspReportsTotal, Key.All),
        // Not on an endpoint: the sign-in route is checked by SsoLoginLimit, before the OpenID Connect handler.
        new("sso-login-per-address", SsoLogin, SsoLoginPerAddress, Key.Address, Sliding: true),
        new("user-api-per-user", UserApi, UserApiPerUser, Key.SignedInUser),
        new("user-api-per-address", UserApi, UserApiPerAddress, Key.Address),
    ];

    /// <summary>The key in HttpContext.Items with the name of the limit that refused a request (also read by the load test).</summary>
    public const string RejectedBy = "DeskSlot.RateLimits.RejectedBy";

    public static void Add(IServiceCollection services)
    {
        services.AddSingleton<RateLimitLog>();
        services.AddSingleton<SsoLoginLimiter>();
        services.AddSingleton<LoginAccountLimiter>();
        services.AddRateLimiter(o =>
        {
            o.GlobalLimiter = PartitionedRateLimiter.CreateChained(All.Where(l => l.Group != SsoLogin && l.Group != LoginAccount).Select(l => Build(l, OnEndpoint(l))).ToArray());
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = OnRejectedAsync;
        });
    }

    /// <summary>Puts an endpoint (or group) under the limits of the given groups.</summary>
    public static TBuilder Limit<TBuilder>(this TBuilder builder, params string[] groups) where TBuilder : IEndpointConventionBuilder
    {
        foreach (var g in groups) builder.WithMetadata(new LimitGroup(g));
        return builder;
    }

    private sealed record LimitGroup(string Name);

    private static Func<HttpContext, bool> OnEndpoint(LimitRule limit) =>
        c => c.GetEndpoint()?.Metadata.GetOrderedMetadata<LimitGroup>().Any(g => g.Name == limit.Group) == true;

    private static PartitionedRateLimiter<HttpContext> Build(LimitRule limit, Func<HttpContext, bool> applies) => new NamedLimiter(limit.Name,
        PartitionedRateLimiter.Create<HttpContext, string>(c =>
        {
            if (!applies(c)) return RateLimitPartition.GetNoLimiter("");
            var key = PartitionKey(c, limit.Key);
            if (key is null) return RateLimitPartition.GetNoLimiter("");
            return limit.Sliding
                ? RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
                    { PermitLimit = limit.PerMinute, Window = Window, SegmentsPerWindow = SlidingSegments, QueueLimit = 0, AutoReplenishment = true })
                : RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                    { PermitLimit = limit.PerMinute, Window = Window, QueueLimit = 0, AutoReplenishment = true });
        }));

    /// <summary>The counter a request belongs to. Without a user (not logged in) the address counts instead; null = no limit.</summary>
    private static string? PartitionKey(HttpContext c, Key key) => key switch
    {
        Key.All => "all",
        Key.SignedInUser => c.RequestServices.GetRequiredService<IUserProvider>().GetUser(c) is { } su ? "user:" + su.Sam.ToUpperInvariant() : null,
        Key.User when c.RequestServices.GetRequiredService<IUserProvider>().GetUser(c) is { } u => "user:" + u.Sam.ToUpperInvariant(),
        // An SSO admin by its internal id, a local account by its name.
        Key.Admin when c.User.Identity is { IsAuthenticated: true, Name: not null } => "admin:" + UserSession.AdminKey(c.User),
        _ => "address:" + (LocalAuth.ClientIp(c)?.ToString() ?? "-")
    };

    private static async ValueTask OnRejectedAsync(Microsoft.AspNetCore.RateLimiting.OnRejectedContext ctx, CancellationToken token)
    {
        var c = ctx.HttpContext;
        var limit = All.FirstOrDefault(l => Equals(c.Items[RejectedBy], l.Name));
        c.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        c.Response.Headers.RetryAfter = ((int)Window.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        c.RequestServices.GetRequiredService<RateLimitLog>().Hit(limit?.Name ?? "?");
        if (limit?.Group == Login)
            await c.RequestServices.GetRequiredService<LocalAccounts>()
                .LogTooManyAttemptsAsync(LocalAuth.ClientIp(c), limit.Key == Key.All, limit.PerMinute);
        await c.Response.WriteAsJsonAsync(new { error = "TooManyRequests" }, token);
    }

    /// <summary>
    /// The limit of the SSO sign-in route. The return from the provider (/signin-oidc) is handled by the
    /// OpenID Connect handler inside UseAuthentication, without an endpoint, so the endpoint limiter never sees it;
    /// this limiter goes by path and runs just before UseAuthentication.
    /// </summary>
    public sealed class SsoLoginLimiter : IDisposable
    {
        private readonly PartitionedRateLimiter<HttpContext> _limiter = PartitionedRateLimiter.CreateChained(
            All.Where(l => l.Group == SsoLogin).Select(l => Build(l, IsSsoLoginRequest)).ToArray());

        public static bool IsSsoLoginRequest(HttpContext c) =>
            c.Request.Path.Equals(Sso.LoginPath, StringComparison.OrdinalIgnoreCase) || c.Request.Path.Equals(Sso.CallbackPath, StringComparison.OrdinalIgnoreCase);

        public static async Task InvokeAsync(HttpContext c, RequestDelegate next)
        {
            if (!IsSsoLoginRequest(c)) { await next(c); return; }
            using (var lease = c.RequestServices.GetRequiredService<SsoLoginLimiter>()._limiter.AttemptAcquire(c))
                if (lease.IsAcquired) { await next(c); return; }
            c.RequestServices.GetRequiredService<RateLimitLog>().Hit(c.Items[RejectedBy] as string ?? SsoLogin);
            c.Response.Headers.RetryAfter = ((int)Window.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            await Sso.WriteTooManyAsync(c.Response);
        }

        public void Dispose() => _limiter.Dispose();
    }

    /// <summary>
    /// The limits per account name, and all addresses together. The name comes from the body of the request, so this
    /// cannot be a partition of the endpoint limiter; the login endpoint asks it after the IP restriction and before
    /// the password is checked, so an address that may not try a password never uses them up. The name is normalised like LocalAccounts does (trimmed, lower case, at most 64 characters),
    /// also for names that do not exist, so the answer reveals nothing. Idle partitions are removed by the limiter.
    /// </summary>
    public sealed class LoginAccountLimiter : IDisposable
    {
        private readonly List<(LimitRule Rule, PartitionedRateLimiter<(string Account, string Address)> Limiter)> _limiters =
            All.Where(l => l.Group == LoginAccount).Select(l => (l, PartitionedRateLimiter.Create<(string Account, string Address), string>(a =>
            {
                var key = l.Key switch
                {
                    Key.AccountAndAddress => "account-address:" + a.Account + "|" + a.Address,
                    Key.Account => "account:" + a.Account,
                    _ => "all"
                };
                return l.Sliding
                    ? RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
                        { PermitLimit = l.PerMinute, Window = Window, SegmentsPerWindow = SlidingSegments, QueueLimit = 0, AutoReplenishment = true })
                    : RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                        { PermitLimit = l.PerMinute, Window = Window, QueueLimit = 0, AutoReplenishment = true });
            }))).ToList();

        public static string Normalise(string? name)
        {
            var n = (name ?? "").Trim().ToLowerInvariant();
            return n.Length <= 64 ? n : n[..64];
        }

        /// <summary>
        /// The limit that refused this attempt, or null when it may go on. First every limit is only looked at, so an
        /// attempt that one limit refuses uses up none of the others; only an attempt that all allow is counted.
        /// </summary>
        public LimitRule? Refused(string? account, string address)
        {
            var key = (Normalise(account), address);
            foreach (var (rule, limiter) in _limiters)
                if (limiter.GetStatistics(key) is { CurrentAvailablePermits: < 1 }) return rule;
            foreach (var (rule, limiter) in _limiters)
                using (var lease = limiter.AttemptAcquire(key))
                    if (!lease.IsAcquired) return rule;
            return null;
        }

        /// <summary>Refuses a login attempt above one of these limits: 429, the summary in the log and one audit line without the name.</summary>
        public static async Task<IResult?> CheckAsync(HttpContext c, string? account)
        {
            var ip = LocalAuth.ClientIp(c);
            var rule = c.RequestServices.GetRequiredService<LoginAccountLimiter>().Refused(account, ip?.ToString() ?? "-");
            if (rule is null) return null;
            c.RequestServices.GetRequiredService<RateLimitLog>().Hit(rule.Name);
            var accounts = c.RequestServices.GetRequiredService<LocalAccounts>();
            if (rule.Key == Key.All) await accounts.LogTooManyAttemptsAsync(ip, allAddresses: true, rule.PerMinute);
            else await accounts.LogTooManyForAccountAsync(ip, rule.Key == Key.AccountAndAddress, rule.PerMinute);
            c.Response.Headers.RetryAfter = ((int)Window.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            return Results.Json(new { error = "TooManyRequests" }, statusCode: StatusCodes.Status429TooManyRequests);
        }

        public void Dispose() { foreach (var (_, l) in _limiters) l.Dispose(); }
    }

    /// <summary>Passes everything to the inner limiter, and notes on the request which limit refused it (for log and audit).</summary>
    private sealed class NamedLimiter(string name, PartitionedRateLimiter<HttpContext> inner) : PartitionedRateLimiter<HttpContext>
    {
        public override RateLimiterStatistics? GetStatistics(HttpContext resource) => inner.GetStatistics(resource);

        protected override RateLimitLease AttemptAcquireCore(HttpContext resource, int permitCount) =>
            Mark(resource, inner.AttemptAcquire(resource, permitCount));

        protected override async ValueTask<RateLimitLease> AcquireAsyncCore(HttpContext resource, int permitCount, CancellationToken token) =>
            Mark(resource, await inner.AcquireAsync(resource, permitCount, token));

        private RateLimitLease Mark(HttpContext c, RateLimitLease lease)
        {
            if (!lease.IsAcquired) c.Items.TryAdd(RejectedBy, name);
            return lease;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }
}

/// <summary>Per limit at most one summary warning per minute when requests are refused.</summary>
public sealed class RateLimitLog(TimeProvider time, ILoggerFactory loggers)
{
    private readonly ILogger _logger = loggers.CreateLogger("DeskSlot.RateLimits");
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, LimitHitLog> _hits = new();

    public void Hit(string limit)
    {
        if (_hits.GetOrAdd(limit, _ => new LimitHitLog(RateLimits.Window)).Hit(time.GetUtcNow().UtcDateTime) is { } count)
            _logger.LogWarning(RateLimitTexts.LimitHit, limit, count);
    }
}
