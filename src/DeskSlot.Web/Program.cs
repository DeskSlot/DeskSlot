using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Topdesk;
using DeskSlot.Data.Backups;
using DeskSlot.Data.Retention;
using DeskSlot.Data.Ews;
using DeskSlot.Web;

// Check the command line before anything else, so a typo never starts the app or touches the database.
var command = CommandLine.Parse(args);
if (command.Kind == CommandKind.Help) { Console.WriteLine(CommandLine.HelpText()); return 0; }
if (command.Kind == CommandKind.Unknown) { Console.Error.WriteLine(CommandLine.UnknownText(command.Argument!)); return 1; }
if (CommandLine.MissingArgumentText(command) is string usage) { Console.WriteLine(usage); return 1; }
// The password is read key by key; with redirected input (| or <) that is impossible, so refuse before anything else.
if (CommandLine.InputProblemText(command, Console.IsInputRedirected) is string inputProblem) { Console.Error.WriteLine(inputProblem); return 1; }
var isCommand = CommandLine.IsCommand(command.Kind);

// Outside Development the content root is the program folder, so settings, screens and the database are found
// there whatever folder the app or a command is started from. dotnet run (Development) keeps the project folder.
var environmentName = ArgValue(args, "--environment")
    ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = DatabaseLocation.ContentRootFor(environmentName) });
// Commands show only their own Dutch messages; the running app keeps its configured log levels.
if (isCommand)
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Logging:LogLevel:Microsoft.EntityFrameworkCore"] = "Warning" });
// A relative path is anchored to the content root; an absolute path (appsettings.Production.json) wins.
var connectionString = DatabaseLocation.Resolve(builder.Configuration.GetConnectionString("Default"), builder.Environment.ContentRootPath);
var dbPath = DatabaseLocation.FilePath(connectionString);
Console.WriteLine($"Database: {dbPath}");

// Before anything touches the database or the keys (also for the commands): the platform must allow encrypted keys,
// and the app must be able to write in data, backup and keys. Messages on stderr plus exit code 1: under IIS the
// ASP.NET Core Module puts them in the Windows event log (Application).
var folders = DataFolders.For(dbPath);
switch (KeyStorage.CheckPlatform(OperatingSystem.IsWindows(), builder.Environment.IsDevelopment()))
{
    case PlatformVerdict.Refuse: Console.Error.WriteLine(StartupText.PlatformRefused); return 1;
    case PlatformVerdict.WarnUnencrypted: Console.WriteLine(StartupText.PlatformWarning(folders.Keys)); break;
}
if (WriteCheck.FirstProblem(folders.All) is { } writeProblem)
{
    Console.Error.WriteLine(StartupText.CannotWrite(writeProblem, WriteCheck.CurrentAccount(), folders.Data, isCommand));
    return 1;
}

// Initial values for the first start: "Scheduling" or "LocalLogin" from appsettings.json are taken over once if
// still present (older installation), otherwise neutral defaults apply. After that the database leads.
var schedulingSection = builder.Configuration.GetSection("Scheduling");
var localLoginSection = builder.Configuration.GetSection("LocalLogin");
var initialScheduling = schedulingSection.Exists() ? schedulingSection.Get<SchedulingOptions>()! : SchedulingOptions.Standard();
if (!schedulingSection.GetSection(nameof(SchedulingOptions.TimeZoneId)).Exists()) initialScheduling.TimeZoneId = TimeZoneHelper.ServerZoneId();
var initialPortal = new PortalOptions();
if (localLoginSection.Exists())
{
    initialPortal.LocalLoginEnabled = localLoginSection.GetValue("Enabled", true);
    initialPortal.AllowedRanges = IpRange.Normalize(localLoginSection.GetSection("AllowedRanges").Get<List<string>>());
}

builder.Services.AddSingleton(Options.Create(initialScheduling));
builder.Services.AddDbContextFactory<AppDbContext>(o => o.UseSqlite(connectionString));
builder.Services.AddSingleton(TimeProvider.System);
// The versions (?v=) of the own scripts and styles, from the files in wwwroot.
builder.Services.AddSingleton(sp => new AssetVersions(sp.GetRequiredService<IWebHostEnvironment>().WebRootFileProvider));
builder.Services.AddSingleton<SchedulingSettings>();
builder.Services.AddSingleton<ISchedulingOptionsProvider>(sp => sp.GetRequiredService<SchedulingSettings>());
builder.Services.AddSingleton(sp => new PortalSettings(sp.GetRequiredService<IDbContextFactory<AppDbContext>>(),
    sp.GetRequiredService<SchedulingSettings>(), initialPortal));
// The web address of the app lives in the general settings; every mail and preview asks it there.
builder.Services.AddSingleton<IAppUrlProvider>(sp => sp.GetRequiredService<PortalSettings>());
// Where the attributes for the access rules per service come from: now the sign-in; later perhaps TOPdesk.
builder.Services.AddSingleton<IUserAttributeSource, ProfileAttributeSource>();
builder.Services.AddSingleton<BookingService>();
// Calendar link: the outbox and its worker send to Exchange (EWS) once the link is switched on on
// the tab "Agenda en e-mail" (creating with invitation, moving and cancelling).
builder.Services.AddSingleton<CalendarSignal>();
builder.Services.AddSingleton<CalendarSettings>();
builder.Services.AddSingleton<ICalendarOptionsProvider>(sp => sp.GetRequiredService<CalendarSettings>());
// Settings and the connection test. The only EWS call is the test's GetFolder; the SOAP trace exists only
// in Development, in a folder outside the repository.
builder.Services.AddSingleton<IKerberosCheck>(sp => new KerberosCheck(sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton(sp => new EwsClient(EwsHttp.CreateHandler(), sp.GetRequiredService<IConnectionProbes>(), sp.GetRequiredService<IKerberosCheck>(),
    sp.GetRequiredService<TimeProvider>(), builder.Environment.IsDevelopment() ? new SoapTrace(SoapTrace.DefaultFolder()) : null,
    log: sp.GetRequiredService<ILogger<EwsClient>>()));
builder.Services.AddSingleton<NetworkProbes>();
builder.Services.AddSingleton<IConnectionProbes>(sp => sp.GetRequiredService<NetworkProbes>());
builder.Services.AddSingleton<IAddressProbes>(sp => sp.GetRequiredService<NetworkProbes>());
builder.Services.AddSingleton<CalendarConnectionTest>();
builder.Services.AddSingleton<ICalendarService, EwsCalendarService>();
// The current address of a colleague, looked up (ResolveNames) just before a new item is sent.
builder.Services.AddSingleton<IAddressDirectory, EwsAddressDirectory>();
builder.Services.AddSingleton(sp => new CalendarOutbox(sp.GetRequiredService<IDbContextFactory<AppDbContext>>(),
    sp.GetRequiredService<ICalendarService>(), sp.GetRequiredService<ICalendarOptionsProvider>(), sp.GetRequiredService<IAppUrlProvider>(), sp.GetRequiredService<ISchedulingOptionsProvider>(),
    sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<CalendarOutbox>>(), sp.GetRequiredService<CalendarSignal>(),
    builder.Environment.IsDevelopment(), sp.GetRequiredService<IAddressDirectory>(), sp.GetRequiredService<IMailFrameProvider>()));
builder.Services.AddHostedService<CalendarSyncWorker>();
// The reminder mail: a separate mail from the desk mailbox, through the same EwsClient
// (one shared counter and back-off for all calls), off until the admin switches it on.
builder.Services.AddSingleton<IMailService, EwsMailService>();
// One counter per minute for all loose mail (5): reminders, Opnieuw uitnodigen, Annuleren door de balie and campaigns.
builder.Services.AddSingleton<SendRateLimiter>();
builder.Services.AddSingleton<DeskSlot.Data.Reminders.ReminderSignal>();
builder.Services.AddSingleton<DeskSlot.Data.Reminders.ReminderSettings>();
builder.Services.AddSingleton(sp => new DeskSlot.Data.Reminders.ReminderService(sp.GetRequiredService<IDbContextFactory<AppDbContext>>(),
    sp.GetRequiredService<DeskSlot.Data.Reminders.ReminderSettings>(), sp.GetRequiredService<ICalendarOptionsProvider>(), sp.GetRequiredService<IAppUrlProvider>(),
    sp.GetRequiredService<ISchedulingOptionsProvider>(), sp.GetRequiredService<IMailService>(), sp.GetRequiredService<CalendarOutbox>(),
    sp.GetRequiredService<MaintenanceGate>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<DeskSlot.Data.Reminders.ReminderService>>(),
    sp.GetRequiredService<IMailFrameProvider>(), sp.GetRequiredService<ProblemTracker>(), sp.GetRequiredService<SendRateLimiter>()));
builder.Services.AddHostedService<DeskSlot.Data.Reminders.ReminderWorker>();
// "Opnieuw uitnodigen" after Niet verschenen: the same mail layer as the reminders.
builder.Services.AddSingleton<DeskSlot.Data.Reminders.InvitationSignal>();
builder.Services.AddSingleton<DeskSlot.Data.Reminders.InvitationSettings>();
builder.Services.AddSingleton(sp => new DeskSlot.Data.Reminders.InvitationService(sp.GetRequiredService<IDbContextFactory<AppDbContext>>(),
    sp.GetRequiredService<DeskSlot.Data.Reminders.InvitationSettings>(), sp.GetRequiredService<DeskSlot.Data.Reminders.ReminderSettings>(),
    sp.GetRequiredService<ICalendarOptionsProvider>(), sp.GetRequiredService<IAppUrlProvider>(), sp.GetRequiredService<ISchedulingOptionsProvider>(), sp.GetRequiredService<IMailService>(),
    sp.GetRequiredService<CalendarOutbox>(), sp.GetRequiredService<MaintenanceGate>(), sp.GetRequiredService<TimeProvider>(),
    sp.GetRequiredService<DeskSlot.Data.Reminders.InvitationSignal>(), sp.GetRequiredService<IMailFrameProvider>(),
    sp.GetRequiredService<ILogger<DeskSlot.Data.Reminders.InvitationService>>(), sp.GetRequiredService<SendRateLimiter>()));
builder.Services.AddHostedService<DeskSlot.Data.Reminders.InvitationWorker>();
// Cancelling by the desk: the mail to the colleague with the same mail layer.
builder.Services.AddSingleton<DeskSlot.Data.Reminders.CancellationSignal>();
builder.Services.AddSingleton<DeskSlot.Data.Reminders.CancellationSettings>();
builder.Services.AddSingleton(sp => new DeskSlot.Data.Reminders.CancellationService(sp.GetRequiredService<IDbContextFactory<AppDbContext>>(),
    sp.GetRequiredService<DeskSlot.Data.Reminders.CancellationSettings>(), sp.GetRequiredService<DeskSlot.Data.Reminders.ReminderSettings>(),
    sp.GetRequiredService<ICalendarOptionsProvider>(), sp.GetRequiredService<IAppUrlProvider>(), sp.GetRequiredService<ISchedulingOptionsProvider>(), sp.GetRequiredService<IMailService>(),
    sp.GetRequiredService<CalendarOutbox>(), sp.GetRequiredService<MaintenanceGate>(), sp.GetRequiredService<TimeProvider>(),
    sp.GetRequiredService<DeskSlot.Data.Reminders.CancellationSignal>(), sp.GetRequiredService<IMailFrameProvider>(),
    sp.GetRequiredService<ILogger<DeskSlot.Data.Reminders.CancellationService>>(), sp.GetRequiredService<SendRateLimiter>()));
builder.Services.AddHostedService<DeskSlot.Data.Reminders.CancellationWorker>();
// The day report by e-mail: the PDF of a day to internal addresses, with the same mail layer.
builder.Services.AddSingleton(sp => sp.GetRequiredService<ReportStyle>().Colors);
builder.Services.AddSingleton<DeskSlot.Data.Reminders.DayReportSettings>();
builder.Services.AddSingleton(sp => new DeskSlot.Data.Reminders.DayReportService(sp.GetRequiredService<IDbContextFactory<AppDbContext>>(),
    sp.GetRequiredService<DeskSlot.Data.Reminders.DayReportSettings>(), sp.GetRequiredService<ICalendarOptionsProvider>(), sp.GetRequiredService<IAppUrlProvider>(),
    sp.GetRequiredService<ISchedulingOptionsProvider>(), sp.GetRequiredService<IMailService>(), sp.GetRequiredService<DeskSlot.Data.Reports.DayOverviewStore>(),
    sp.GetRequiredService<DeskSlot.Data.Reports.LogoSettings>(), sp.GetRequiredService<DeskSlot.Data.Reports.ReportColors>(),
    sp.GetRequiredService<MaintenanceGate>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<IMailFrameProvider>(),
    sp.GetRequiredService<ProblemTracker>(), sp.GetRequiredService<ILogger<DeskSlot.Data.Reminders.DayReportService>>()));
builder.Services.AddHostedService<DeskSlot.Data.Reminders.DayReportWorker>();
builder.Services.AddSingleton<LocalAccounts>();
builder.Services.AddSingleton<ServiceCatalog>();
builder.Services.AddSingleton<PersonalAccessStore>();
builder.Services.AddHostedService<PersonalAccessExpiryWorker>();
// The daily backup with clean-up: SQLite only behind IDatabaseBackup.
builder.Services.AddSingleton<IDatabaseBackup>(sp => new SqliteDatabaseBackup(dbPath, sp.GetRequiredService<ILogger<SqliteDatabaseBackup>>()));
builder.Services.AddSingleton<IBackupFolder, FileSystemBackupFolder>();
builder.Services.AddSingleton<IDiskSpace, DriveDiskSpace>();
builder.Services.AddSingleton<BackupSignal>();
builder.Services.AddSingleton(sp => new BackupSettings(sp.GetRequiredService<IDbContextFactory<AppDbContext>>(), sp.GetRequiredService<BackupSignal>(),
    BackupSettings.InitialFor(builder.Environment.IsDevelopment())));
builder.Services.AddSingleton<BackupService>();
builder.Services.AddHostedService<BackupWorker>();
// The clean-up task for the retention period: off until an admin switches it on;
// shares the gate with the backup, so the two never run at the same time.
builder.Services.AddSingleton<MaintenanceGate>();
// The Windows event log and /health.
builder.Services.AddSingleton<IOperationalEventLog, WindowsEventLog>();
// The alerts by e-mail hear what the tracker writes, through a bounded queue in memory (never waiting).
builder.Services.AddSingleton<DeskSlot.Data.Alerts.AlertQueue>(sp => new DeskSlot.Data.Alerts.AlertQueue(sp.GetRequiredService<ILogger<DeskSlot.Data.Alerts.AlertQueue>>()));
builder.Services.AddSingleton<IOperationalEventObserver>(sp => sp.GetRequiredService<DeskSlot.Data.Alerts.AlertQueue>());
builder.Services.AddSingleton(sp => new ProblemTracker(sp.GetRequiredService<IOperationalEventLog>(), sp.GetRequiredService<TimeProvider>(),
    sp.GetRequiredService<IOperationalEventObserver>()));
builder.Services.AddSingleton<DeskSlot.Data.Alerts.AlertSettings>();
builder.Services.AddSingleton(sp => new DeskSlot.Data.Alerts.AlertService(sp.GetRequiredService<IDbContextFactory<AppDbContext>>(),
    sp.GetRequiredService<DeskSlot.Data.Alerts.AlertSettings>(), sp.GetRequiredService<DeskSlot.Data.Alerts.AlertQueue>(),
    sp.GetRequiredService<ICalendarOptionsProvider>(), sp.GetRequiredService<IAppUrlProvider>(), sp.GetRequiredService<ISchedulingOptionsProvider>(),
    sp.GetRequiredService<IMailService>(), sp.GetRequiredService<DeskSlot.Data.Reminders.ReminderSettings>(), sp.GetRequiredService<SendRateLimiter>(),
    sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<IMailFrameProvider>(), sp.GetRequiredService<ILogger<DeskSlot.Data.Alerts.AlertService>>()));
builder.Services.AddHostedService<DeskSlot.Data.Alerts.AlertWorker>();
builder.Services.AddSingleton<DeskSlot.Data.Health.IHealthProbe>(sp => new DeskSlot.Data.Health.HealthProbe(
    sp.GetRequiredService<IDbContextFactory<AppDbContext>>(), dbPath, sp.GetRequiredService<ILogger<DeskSlot.Data.Health.HealthProbe>>()));
builder.Services.AddSingleton<DeskSlot.Data.Health.HealthMonitor>();
builder.Services.AddHostedService<DeskSlot.Data.Health.HealthWorker>();
builder.Services.AddSingleton<RetentionSignal>();
builder.Services.AddSingleton<RetentionSettings>();
builder.Services.AddSingleton<RetentionService>();
builder.Services.AddHostedService<RetentionWorker>();
builder.Services.AddSingleton<StartPageSettings>();
builder.Services.AddSingleton<AnnouncementSettings>();
// The tab "Afspraken" for desk staff and admins: the day overview and its PDF.
builder.Services.AddSingleton<DeskSlot.Data.Reports.DayOverviewStore>();
builder.Services.AddSingleton<DeskSlot.Data.Reports.PeriodReportStore>();
builder.Services.AddSingleton<DeskSlot.Data.Reports.LogoSettings>();
builder.Services.AddSingleton<DeskSlot.Data.Reports.BookingsStore>();
builder.Services.AddSingleton<DeskSlot.Data.Reports.AuditLogStore>();
builder.Services.AddSingleton<ReportStyle>();
builder.Services.AddSingleton<FaviconProvider>();   // the favicon from icons.js and tokens.css
// The frame of the appointment text: the organisation name and the colours from tokens.css.
builder.Services.AddSingleton<IMailFrameProvider, MailFrameProvider>();
builder.Services.AddSingleton<AppointmentPreviews>();
// The user of the booking screens: a session after SSO, otherwise in Development a test user.
builder.Services.AddSingleton<SsoUsers>();
builder.Services.AddSingleton<AccessSettings>();
builder.Services.AddSingleton<DevUserProvider>();
// SSO settings in the admin portal: stored options and encrypted secret, the connection test, idle time-out.
builder.Services.AddSingleton<SsoSettings>();
builder.Services.AddSingleton<SsoActivity>();
builder.Services.AddSingleton<SsoSignOut>();
builder.Services.AddSingleton(sp => new DeskSlot.Data.Sso.OidcConnectionTest(DeskSlot.Data.Sso.OidcConnectionTest.CreateHandler(), sp.GetRequiredService<ILogger<DeskSlot.Data.Sso.OidcConnectionTest>>()));
builder.Services.AddSingleton<IUserProvider, AppUserProvider>();
// TOPdesk: the settings with the encrypted application password, the one client with its gate, and the connection test.
builder.Services.AddSingleton<DeskSlot.Data.Topdesk.TopdeskSettings>();
builder.Services.AddSingleton<DeskSlot.Data.Topdesk.TopdeskGate>();
// Branch 2: whether TOPdesk answers (event 1008), the assets per user in memory (10 minutes), the light check every 5
// minutes, and in Development without a real TOPdesk the made-up one of /api/dev/login (TopdeskAssets).
builder.Services.AddSingleton(sp => new DeskSlot.Data.Topdesk.TopdeskHealth(sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ProblemTracker>()));
builder.Services.AddSingleton(sp => new DeskSlot.Data.Topdesk.TopdeskClient(DeskSlot.Data.Topdesk.TopdeskClient.CreateHandler(),
    sp.GetRequiredService<DeskSlot.Data.Topdesk.TopdeskSettings>(), sp.GetRequiredService<DeskSlot.Data.Topdesk.TopdeskGate>(),
    sp.GetRequiredService<ILogger<DeskSlot.Data.Topdesk.TopdeskClient>>(), sp.GetRequiredService<DeskSlot.Data.Topdesk.TopdeskHealth>()));
builder.Services.AddSingleton<IAssetDirectory>(sp => sp.GetRequiredService<DeskSlot.Data.Topdesk.TopdeskClient>());
builder.Services.AddSingleton<DeskSlot.Data.Topdesk.TopdeskConnectionTest>();
builder.Services.AddSingleton<DeskSlot.Data.Topdesk.TopdeskLookups>();
builder.Services.AddSingleton<TopdeskAssets>();
// The invitation campaign: the campaigns and the preview in memory.
builder.Services.AddSingleton<DeskSlot.Data.Campaigns.CampaignStore>();
builder.Services.AddSingleton<DeskSlot.Data.Campaigns.CampaignPreviews>();
builder.Services.AddSingleton<DeskSlot.Data.Campaigns.CampaignParticipants>();
// The sending of the campaigns, with the mail layer of the reminders and the one counter per minute.
builder.Services.AddSingleton<IPopulationSource>(sp => sp.GetRequiredService<TopdeskAssets>());
builder.Services.AddSingleton<DeskSlot.Data.Campaigns.CampaignSignal>();
builder.Services.AddSingleton(sp => new DeskSlot.Data.Campaigns.CampaignSender(sp.GetRequiredService<IDbContextFactory<AppDbContext>>(),
    sp.GetRequiredService<BookingService>(), sp.GetRequiredService<DeskSlot.Data.Topdesk.TopdeskSettings>(), sp.GetRequiredService<ICalendarOptionsProvider>(),
    sp.GetRequiredService<IAppUrlProvider>(), sp.GetRequiredService<IMailService>(), sp.GetRequiredService<CalendarOutbox>(), sp.GetRequiredService<MaintenanceGate>(),
    sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<SendRateLimiter>(), sp.GetRequiredService<DeskSlot.Data.Reminders.ReminderSettings>(),
    sp.GetRequiredService<IPopulationSource>(), sp.GetRequiredService<IMailFrameProvider>(), sp.GetRequiredService<ProblemTracker>(),
    sp.GetRequiredService<ILogger<DeskSlot.Data.Campaigns.CampaignSender>>()));
builder.Services.AddHostedService<DeskSlot.Data.Campaigns.CampaignWorker>();
builder.Services.AddHostedService<DeskSlot.Data.Topdesk.TopdeskMonitor>();
// Keys for the login cookie and encrypted secrets, kept in the keys folder so they survive a restart.
builder.Services.AddPersistentKeys(folders.Keys);
builder.Services.AddSingleton<SecretProtector>();
builder.Services.AddSingleton<CspReportLog>();
RateLimits.Add(builder.Services);

// Sign-in with OpenID Connect (first step): read here, registered below as an extra scheme.
// The admin portal leads; the Oidc configuration is only the initial value while the portal is empty.
var oidcConfiguration = Sso.Read(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.AddSingleton(sp => new SsoRuntime(oidcConfiguration, sp));

// Admin: cookie login (local accounts now, ADFS later)
var authentication = builder.Services.AddAuthentication(LocalAuth.Scheme);
authentication.AddCookie(LocalAuth.Scheme, o =>
{
    o.Cookie.Name = "sp_admin";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    o.ExpireTimeSpan = SessionLimit.Idle;
    o.SlidingExpiration = true;
    o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
    // On every request with a local-account session: is local login still allowed, from this address?
    // If not, the session ends at once (also after a change while working, or via the emergency command).
    o.Events.OnValidatePrincipal = LocalAuth.ValidateSessionAsync;
});
// Only with all settings and only in Development; the default scheme above stays the admin cookie (TO 5.3).
// Always registered; SsoRuntime switches the OpenID Connect scheme on or off without a restart.
Sso.Add(authentication);
UserSession.Add(authentication);   // the session of the app after SSO, not the default scheme
builder.Services.AddAuthorization(AuthPolicies.Add);
// No "Server: Kestrel" header (under IIS, web.config removes the IIS headers).
// One limit on the size of a request: Kestrel, IIS in-process and the middleware below; web.config the same.
builder.WebHost.ConfigureKestrel(o => { o.AddServerHeader = false; o.Limits.MaxRequestBodySize = RequestSizeLimit.MaxBytes; });
builder.Services.Configure<Microsoft.AspNetCore.Builder.IISServerOptions>(o => o.MaxRequestBodySize = RequestSizeLimit.MaxBytes);
builder.Services.AddHsts(o =>
{
    o.MaxAge = SecurityHeaders.HstsMaxAge;
    o.IncludeSubDomains = SecurityHeaders.HstsIncludeSubDomains;
    o.Preload = SecurityHeaders.HstsPreload;
});

var app = builder.Build();


// Make the first key now (not at the first login), so a key problem shows at startup. The commands do not use keys.
if (!isCommand && KeyStorage.SelfTest(app.Services.GetRequiredService<IDataProtectionProvider>()) is string keyError)
{
    Console.Error.WriteLine(StartupText.KeysUnusable(folders.Keys, keyError));
    return 1;
}

// The one place where the database is created or migrated; the app and the commands both pass here.
using (var scope = app.Services.CreateScope())
{
    var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
    using var db = factory.CreateDbContext();
    var outcome = DatabaseMigrator.Migrate(db, DateTime.Now);
    switch (outcome.Status)
    {
        case MigrationStatus.OldDevelopmentDatabase:
            Console.Error.WriteLine($"Deze database komt uit een oudere ontwikkelversie. Stop de app, hernoem {dbPath} en start opnieuw.");
            Console.Error.WriteLine($"Hernoem deze bestanden SAMEN (bijvoorbeeld naar app-oud.db, app-oud.db-wal en app-oud.db-shm), voor zover ze bestaan:");
            Console.Error.WriteLine($"  {dbPath}");
            Console.Error.WriteLine($"  {dbPath}-wal");
            Console.Error.WriteLine($"  {dbPath}-shm");
            Console.Error.WriteLine("Blijft een oud -wal-bestand achter, dan kan dat de nieuwe database beschadigen.");
            Console.Error.WriteLine("Er is niets gewijzigd. Daarna eerst opnieuw een beheerder aanmaken met --create-admin.");
            return 1;
        case MigrationStatus.BackupFailed:
            Console.Error.WriteLine($"De kopie van de database vóór het bijwerken is mislukt: {outcome.Error}");
            Console.Error.WriteLine($"De database is niet bijgewerkt en de app start niet. Controleer of de map {Path.Combine(Path.GetDirectoryName(dbPath)!, DatabaseMigrator.BackupFolder)} beschrijfbaar is en er genoeg schijfruimte is.");
            return 1;
    }
    // WAL mode back after a restore from a copy; a failure is only a log line, the app starts anyway.
    if (outcome.JournalMode is { Result: JournalModeResult.Switched } walSwitched)
        app.Logger.LogInformation("{Message}", StartupText.WalSwitched(dbPath, walSwitched.Previous ?? ""));
    else if (outcome.JournalMode is { Result: JournalModeResult.Failed } walFailed)
        app.Logger.LogWarning(StartupText.WalFailedLog, walFailed.Error ?? walFailed.Previous ?? "");
    if (outcome.CreatedNew)
        Console.WriteLine("Let op: hier stond nog geen database; er is een nieuwe, lege database aangemaakt.");
    else if (outcome.BackupPath != null)
        Console.WriteLine($"De database is bijgewerkt ({string.Join(", ", outcome.Applied!)}). Vooraf is een kopie gemaakt: {outcome.BackupPath}");
    DbSeeder.Seed(db);
    if (!db.LocalUsers.Any() && !isCommand)
        Console.WriteLine(StartupText.NoAdminYet(app.Environment.IsDevelopment(), AppContext.BaseDirectory));
}
// Store the initial rules and settings once; after that the database leads.
await app.Services.GetRequiredService<SchedulingSettings>().EnsureStoredAsync(schedulingSection.Exists() ? AuditSources.AppSettings : AuditSources.Defaults);
await app.Services.GetRequiredService<PortalSettings>().EnsureStoredAsync(localLoginSection.Exists() ? AuditSources.AppSettings : AuditSources.Defaults);
// Once after the update: a web address stored with the calendar link moves to the general settings.
await app.Services.GetRequiredService<PortalSettings>().MoveAppUrlFromCalendarAsync();
// Once after the update: older cancelled appointments get who cancelled (desk, moved or user).
var filled = await app.Services.GetRequiredService<BookingService>().FillCancelledByAsync();
if (filled.Total > 0)
    app.Logger.LogInformation("Geannuleerde afspraken van vóór deze versie aangevuld met wie annuleerde: {Desk} balie, {Moved} verzet, {User} gebruiker.", filled.Desk, filled.Moved, filled.User);
// SSO from the admin portal (or the configuration as initial value); unusable settings switch only SSO off.
if (!isCommand) await app.Services.GetRequiredService<SsoRuntime>().ReloadAsync();

// Emergency command: remove the IP restriction and switch local login on (after locking yourself out)
if (command.Kind == CommandKind.ResetIpRestriction)
{
    var details = await app.Services.GetRequiredService<PortalSettings>().ResetIpRestrictionAsync(AuditWho.CommandLine);
    Console.WriteLine("De IP-beperking voor lokaal inloggen is opgeheven: inloggen kan weer vanaf elk adres, en lokale login staat aan.");
    Console.WriteLine($"Wat er veranderde: {details.Replace("→", "->")}.");
    Console.WriteLine("Dit staat in de auditlog (bron: opdrachtregel). Draait de app al, dan geldt het meteen; anders bij de volgende start.");
    Console.WriteLine("Stel daarna in het beheer (pagina Instellingen, tabblad Algemeen) weer een passende IP-beperking in.");
    return 0;
}

// Set the IP restriction for local login (first installation, tools/Install-DeskSlot.ps1); same checks as the tab
if (command.Kind == CommandKind.SetIpRestriction)
{
    var set = await app.Services.GetRequiredService<PortalSettings>().SetIpRestrictionAsync(CommandLine.SplitRanges(command.Argument), AuditWho.CommandLine);
    var ranges = PortalSettings.RangesText(CommandLine.SplitRanges(command.Argument));
    if (!set.Ok)
    {
        foreach (var e in set.Errors) Console.Error.WriteLine(e);
        Console.Error.WriteLine(IpRestrictionTexts.Refused);
        return 1;
    }
    Console.WriteLine(set.Changes.Length == 0 ? IpRestrictionTexts.Unchanged(ranges) : IpRestrictionTexts.Done(ranges));
    return 0;
}

// Show the IP restriction without changing it; exit code 2 means "no restriction" (the Settings tab warns)
if (command.Kind == CommandKind.ShowIpRestriction)
{
    var current = await app.Services.GetRequiredService<PortalSettings>().GetAsync();
    Console.WriteLine(IpRestrictionTexts.Current(PortalSettings.RangesText(current.AllowedRanges), current.LocalLoginEnabled));
    var unrestricted = IpRange.IsUnrestricted(current.AllowedRanges);
    Console.WriteLine(unrestricted ? IpRestrictionTexts.NotRestricted : IpRestrictionTexts.Restricted);
    return unrestricted ? 2 : 0;
}

// Command line: create the first admin (or reset the password)
if (command.Kind == CommandKind.CreateAdmin)
{
    var name = command.Argument ?? "";
    // A refused name before the password is asked; the account itself checks again.
    if (await app.Services.GetRequiredService<LocalAccounts>().CheckNewNameAsync(name) is { } refusedName) { Console.WriteLine(refusedName); return 1; }
    Console.Write("Wachtwoord (minimaal 14 tekens): ");
    var p1 = ReadSecret();
    Console.Write("Herhaal het wachtwoord: ");
    var p2 = ReadSecret();
    if (p1 != p2) { Console.WriteLine(CommandLine.PasswordsDifferText); return 1; }
    var result = await app.Services.GetRequiredService<LocalAccounts>().CreateOrResetAsync(name, name, "", Roles.Admin, p1);
    Console.WriteLine(result.Error ?? CommandLine.CreateAdminDoneText(name.Trim().ToLowerInvariant(), result.PreviousRole));
    return result.Error is null ? 0 : 1;
}

static string ReadSecret()
{
    var sb = new System.Text.StringBuilder();
    ConsoleKeyInfo k;
    while ((k = Console.ReadKey(true)).Key != ConsoleKey.Enter)
    {
        if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) sb.Length--; }
        else if (!char.IsControl(k.KeyChar)) sb.Append(k.KeyChar);
    }
    Console.WriteLine();
    return sb.ToString();
}

app.Use(SecurityHeaders.InvokeAsync);
// HSTS only outside Development, and only on https; localhost is excluded by ASP.NET itself.
if (!app.Environment.IsDevelopment()) app.UseHsts();
// Changing API requests need the own header and must come from this site (403 otherwise), before anything else reads them.
app.Use(CsrfProtection.InvokeAsync);
app.Use(RequestSizeLimit.InvokeAsync);
app.Use(LoginRequestLimit.InvokeAsync);
// The session of a user who signed in with SSO: before the static files, so SignInMode Automatic can send a
// visit of the user page to SSO, and before the rate limiter, which counts per user. It reads its own cookie.
app.Use(UserSession.InvokeAsync);
// The pages with ?v= behind every own script and style (no-cache and ETag as before).
app.Use(VersionedPages.InvokeAsync);
app.UseDefaultFiles();
// The page files get Cache-Control: no-cache, so a visit always reaches UserSession above.
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = SecurityHeaders.PrepareStaticFile });
// The SSO sign-in route has its own limit, before the OpenID Connect handler handles the return address.
app.Use(RateLimits.SsoLoginLimiter.InvokeAsync);
app.UseAuthentication();
// After authentication, so a limit per admin can use the user name (RateLimits).
app.UseRateLimiter();
app.UseAuthorization();

// Value of a host option given as "--name value" or "--name=value", or null.
static string? ArgValue(string[] args, string name)
{
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i].StartsWith(name + "=", StringComparison.OrdinalIgnoreCase)) return args[i][(name.Length + 1)..];
        if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) return args[i + 1];
    }
    return null;
}

static string D(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

// Access rules: a refused access is 403 with the reason code; a closed service keeps its old answer (empty lists, 400).
static async Task<IResult?> AccessRefusal(BookingService b, int serviceId, UserInfo me)
{
    var check = await b.IsBookableAsync(serviceId, me.Access);
    return check.Open && !check.Access.Allowed ? Results.Json(new { error = check.Error }, statusCode: 403) : null;
}
static IResult BookingError(string? error) =>
    error is "NoAccess" or "AccessIncomplete" or "AccessUnavailable" ? Results.Json(new { error }, statusCode: 403) : Results.BadRequest(new { error });
static object Over(OverbookedMoment m) => new { date = D(m.Date), time = m.Time, count = m.Count, places = m.Places };

// ---------------- health ----------------
// For a monitoring system: no sign-in (outside /api, so no session or ceiling of the user APIs; a GET needs no CSRF
// header), only "ok" with 200 or "fout" with 503, never stored. The outcome is remembered for 10 seconds (HealthMonitor).
app.MapGet("/health", async (HttpContext c, DeskSlot.Data.Health.HealthMonitor monitor) =>
{
    var problem = await monitor.CheckAsync(c.RequestAborted);
    c.Response.Headers.CacheControl = "no-store";
    return Results.Text(problem is null ? HealthTexts.Ok : HealthTexts.Fault, "text/plain; charset=utf-8",
        statusCode: problem is null ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
}).Limit(RateLimits.Health);
// The announcement banner: public, outside the /api group, with its own limit per address.
AnnouncementApi.MapPublic(app);
// The favicon: public, outside the /api group, with its own limit per address.
FaviconApi.Map(app);

// ---------------- users: booking ----------------
// All user APIs share a ceiling per address; some endpoints have their own limit per user (RateLimits).
var api = app.MapGroup("/api").Limit(RateLimits.UserApi);
var ssoRuntime = app.Services.GetRequiredService<SsoRuntime>();
Sso.MapApi(api, ssoRuntime);

api.MapGet("/me", (HttpContext c, IUserProvider up) =>
    up.GetUser(c) is { } me ? Results.Ok(me) : Results.Unauthorized());

api.MapGet("/services", async (string? all, HttpContext c, IUserProvider up, BookingService b, TopdeskSettings topdesk, TopdeskAssets assets) =>
{
    var me = up.GetUser(c);
    if (me is null) return Results.Unauthorized();
    // The TOPdesk filter: only with the main switch on. "?all=1" (the link "Mijn apparaat staat
    // er niet bij", only when that link is on) gives the tiles without TOPdesk.
    var filter = await topdesk.GetFilterAsync();
    var showAll = all == "1" && filter.Enabled && filter.ShowAllLink;
    var lookup = filter.Enabled && !showAll ? await assets.ForUserAsync(c, me) : null;
    var list = await b.GetFilteredTilesAsync(me.Access, lookup);
    return Results.Ok(new
    {
        // Tiles without access are only in the list when shown with an explanation; noAccess is then the reason code.
        tiles = list.Tiles.Select(t => new
        {
            id = t.Service.Id, name = t.Service.Name, subtitle = t.Service.Subtitle, icon = t.Service.Icon, instructions = RichText.Clean(t.Service.Instructions),
            noAccess = t.Access.Allowed ? null : BookingService.AccessError(t.Access),
            // Only the own assets that made the tile fit, for the summary (never in the invitation).
            // type: the Soort (the template name stored with the service), for the line above the calendar.
            assets = t.Assets.Select(a => new { id = a.Name, type = a.TemplateName, purchased = a.FromYear ? null : D(a.Date), year = a.FromYear ? a.Date.Year : (int?)null })
        }),
        // The filter was applied (on, and TOPdesk knew the user): the start page then says that the tile fits.
        applied = list.Applied,
        filtered = list.Filtered,
        showAllLink = filter.ShowAllLink && (list.Filtered || showAll),
        all = showAll,
        nothingFits = list.Tiles.Count == 0
    });
});

// Organisation name for header and page title (also on the admin login page, so without login; not secret).
api.MapGet("/organization", async (PortalSettings ps) => Results.Ok(new { name = (await ps.GetAsync()).OrganizationName }));

api.MapGet("/start-page", async (HttpContext c, IUserProvider up, StartPageSettings s) =>
    up.GetUser(c) is null ? Results.Unauthorized() : Results.Ok(StartPageMapper.ToDto(await s.GetCurrentAsync())));

// Without year and month the server picks the month: the month of the first day with a free time in the booking
// window, or the current month when there is none (noFreeDays). One request when the calendar opens.
api.MapGet("/availability", async (int serviceId, int? year, int? month, Guid? replace, HttpContext c, IUserProvider up, BookingService b) =>
{
    var me = up.GetUser(c);
    if (me is null) return Results.Unauthorized();
    if (year is null != month is null) return Results.BadRequest(new { error = "BadRequest" });
    if (month is { } mo && (mo < 1 || mo > 12) || year is { } yr && (yr < 2000 || yr > 2100)) return Results.BadRequest(new { error = "BadRequest" });
    if (await AccessRefusal(b, serviceId, me) is { } refused) return refused;
    bool? noFreeDays = null;
    if (year is null)
    {
        var firstDay = await b.GetFirstAvailableDayAsync(serviceId, me.Sam, replace, me.Access);
        noFreeDays = firstDay is null;
        var shown = firstDay ?? b.Today;
        (year, month) = (shown.Year, shown.Month);
    }
    var days = await b.GetAvailableDaysAsync(serviceId, year.Value, month!.Value, me.Sam, replace, me.Access);
    var w = b.Window;
    return Results.Ok(new { year, month, days = days.Select(D), from = D(w.From), to = D(w.To), noFreeDays });
}).Limit(RateLimits.Lookup);

api.MapGet("/slots", async (int serviceId, string date, Guid? replace, HttpContext c, IUserProvider up, BookingService b) =>
{
    var me = up.GetUser(c);
    if (me is null) return Results.Unauthorized();
    if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        return Results.BadRequest(new { error = "BadRequest" });
    if (await AccessRefusal(b, serviceId, me) is { } refused) return refused;
    var slots = await b.GetAvailableSlotsAsync(serviceId, d, me.Sam, replace, me.Access);
    return Results.Ok(slots.Select(s => new
    {
        startUtc = DateTime.SpecifyKind(s.StartUtc, DateTimeKind.Utc),
        label = b.Label(s)
    }));
}).Limit(RateLimits.Lookup);

api.MapPost("/hold", async (HoldRequest req, HttpContext c, IUserProvider up, BookingService b) =>
{
    var me = up.GetUser(c);
    if (me is null) return Results.Unauthorized();
    var r = await b.CreateHoldAsync(me.Sam, req.ServiceId, req.StartUtc, req.ReplaceReservationId, me.Access);
    return r.Ok
        // nowUtc: the clock of the server, so the screen can count down the hold with a browser clock that is off.
        ? Results.Ok(new { holdId = r.HoldId, expiresUtc = DateTime.SpecifyKind(r.ExpiresUtc, DateTimeKind.Utc), nowUtc = b.NowUtc })
        : BookingError(r.Error);
}).Limit(RateLimits.Hold);

api.MapPost("/book", async (BookRequest req, HttpContext c, IUserProvider up, BookingService b, ICalendarOptionsProvider calendar, TopdeskSettings topdesk, TopdeskAssets assets) =>
{
    var me = up.GetUser(c);
    if (me is null) return Results.Unauthorized();
    // With the filter on, the assets that make the tile fit are stored with the appointment (the lookup of
    // the tiles, from memory). Name, e-mail and organisation come from the logged-in user, never from the form.
    var lookup = (await topdesk.GetFilterAsync()).Enabled ? await assets.ForUserAsync(c, me) : null;
    var r = await b.BookAsync(req.HoldId, me.Sam, me.Name, me.Email, me.Organization, me.Access, lookup);
    // invitation: the calendar link is on, so an invitation follows (the screen says so); assets: for "Neem mee" on the confirmation.
    return r.Ok ? Results.Ok(new
    {
        id = r.Reservation!.Id, invitation = (await calendar.GetAsync()).Enabled,
        assets = BookedAssets.Parse(r.Reservation.Assets).Select(a => new { type = a.Type, id = a.Id })
    }) : BookingError(r.Error);
}).Limit(RateLimits.Booking);

api.MapGet("/my-reservations", async (HttpContext c, IUserProvider up, BookingService b) =>
{
    var me = up.GetUser(c);
    if (me is null) return Results.Unauthorized();
    var list = await b.GetMyReservationsAsync(me.Sam);
    // Existing appointments stay visible, also for a service without access; another time only with access.
    var bookable = await b.GetBookableServiceIdsAsync(me.Access);
    return Results.Ok(list.Select(r => new
    {
        id = r.Id,
        serviceId = r.ServiceId,
        serviceName = r.Service!.Name,
        subtitle = r.Service.Subtitle,
        date = D(DateOnly.FromDateTime(b.Local(r.StartUtc))),
        time = b.Label(new TimeSlot(r.StartUtc, r.EndUtc)),
        canChange = b.CanChange(r, r.Service),   // cancel (and reschedule) still within the change deadline
        changeDeadlineHours = r.Service.ChangeDeadlineHours,   // for the screen text when changing is no longer possible
        canReschedule = b.CanChange(r, r.Service) && bookable.Contains(r.ServiceId)   // another time only while the service is bookable for this user
    }));
});

api.MapPost("/reservations/{id:guid}/cancel", async (Guid id, HttpContext c, IUserProvider up, BookingService b) =>
{
    var me = up.GetUser(c);
    if (me is null) return Results.Unauthorized();
    var r = await b.CancelAsync(id, me.Sam);
    return r.Ok ? Results.Ok() : Results.BadRequest(new { error = r.Error });
}).Limit(RateLimits.Booking);

if (app.Environment.IsDevelopment())
{
    // Switch test user: /api/dev/login?sam=user1 (stored in upper case). Optional, for the access rules:
    // &organization=Organisatie%20A&department=AB/CD; an empty value means "missing", leaving it out the default.
    // And for the made-up TOPdesk: &assets=Laptop:2021-03-01,Smartphone:2022-05-01; without it the
    // person is unknown in TOPdesk (all tiles).
    app.MapGet("/api/dev/login", (string sam, HttpContext c) =>
    {
        if (!Regex.IsMatch(sam, DevUserProvider.NamePattern)) return Results.BadRequest();
        foreach (var name in new[] { "organization", "department" })
            if (c.Request.Query.TryGetValue(name, out var v) && !DevUserProvider.IsAttributeValue(v.ToString())) return Results.BadRequest();
        if (c.Request.Query.TryGetValue("assets", out var assetsValue) && !DevTopdesk.IsAssetsValue(assetsValue.ToString())) return Results.BadRequest();
        if (c.Request.Query.ContainsKey("assets")) c.Response.Cookies.Append(DevTopdesk.Cookie, assetsValue.ToString());
        else c.Response.Cookies.Delete(DevTopdesk.Cookie);
        c.Response.Cookies.Append(DevUserProvider.Cookie, sam.ToUpperInvariant());
        foreach (var (name, cookie) in new[] { ("organization", DevUserProvider.OrganizationCookie), ("department", DevUserProvider.DepartmentCookie) })
        {
            if (c.Request.Query.TryGetValue(name, out var v)) c.Response.Cookies.Append(cookie, v.ToString());
            else c.Response.Cookies.Delete(cookie);
        }
        // &service=12: back to the direct link of that service, as after SSO.
        return Results.Redirect(BookingLink.ReturnPath(c.Request.Query[BookingLink.ServiceParameter]));
    });
}

// ---------------- admin: login ----------------
var auth = app.MapGroup("/api/auth");

auth.MapPost("/login", async (LoginRequest req, HttpContext c, LocalAccounts la, PortalSettings ps, TimeProvider time) =>
{
    // First the IP restriction, always from the current settings (no restart needed after a change). An address
    // outside it may never try a password, so it must not use up a limit that counts per account or for everyone.
    var ip = LocalAuth.ClientIp(c);
    var refused = await ps.CheckLocalLoginAsync(ip);
    if (refused != null)
    {
        await la.LogRefusedAsync(req.Username ?? "", refused, ip);
        return Results.Json(new { error = refused }, statusCode: 403);
    }
    // Then per account name, per name and address, and all addresses together, so one person cannot close local login for everyone.
    if (await RateLimits.LoginAccountLimiter.CheckAsync(c, req.Username) is { } tooMany) return tooMany;
    var (user, error) = await la.LoginAsync(req.Username ?? "", req.Password ?? "");
    if (user is null) return Results.Json(new { error }, statusCode: 401);
    await c.SignInAsync(LocalAuth.Scheme, LocalAuth.ToPrincipal(user, time.GetUtcNow().UtcDateTime));
    return Results.Ok(new { name = user.DisplayName, role = user.Role, mustChangePassword = user.MustChangePassword });
}).Limit(RateLimits.Login);

auth.MapPost("/logout", async (HttpContext c) =>
{
    await c.SignOutAsync(LocalAuth.Scheme);
    return Results.Ok();
});

auth.MapGet("/me", (ClaimsPrincipal user) => Results.Ok(new
{
    name = user.FindFirst("display")?.Value,
    role = user.FindFirst(ClaimTypes.Role)?.Value,
    source = user.FindFirst(LocalAuth.SourceClaim)?.Value ?? LocalAuth.LocalSource,
    mustChangePassword = user.HasClaim("mustchange", "1")
})).RequireAuthorization();

auth.MapPost("/password", async (PasswordRequest req, ClaimsPrincipal user, HttpContext c, LocalAccounts la) =>
{
    // A user who signed in with SSO has no password in the app.
    if (user.FindFirst(LocalAuth.SourceClaim)?.Value == UserSession.SsoSource) return Results.Forbid();
    var name = user.Identity?.Name ?? "";
    var error = await la.ChangePasswordAsync(name, req.Old ?? "", req.New ?? "");
    if (error != null) return Results.BadRequest(new { error });
    var fresh = await la.FindAsync(name);
    // New cookie with the new state, but the original login time: changing the password does not extend the session.
    if (fresh != null && SessionLimit.Parse(user.FindFirst(LocalAuth.LoginClaim)?.Value) is { } login)
        await c.SignInAsync(LocalAuth.Scheme, LocalAuth.ToPrincipal(fresh, login));
    return Results.Ok();
}).RequireAuthorization().Limit(RateLimits.Password);

// ---------------- admin: rules and capacity (admins only) ----------------
var admin = app.MapGroup("/api/admin").RequireAuthorization(AuthPolicies.Admin);

// windowWarning: saved values from older versions can give an empty booking window; they are not changed, only shown.
admin.MapGet("/rules", async (SchedulingSettings s) =>
    Results.Ok(new
    {
        options = s.Current, overrides = (await s.GetOverridesAsync()).Select(RulesMapper.ToDto),
        windowWarning = BookingWindow.IsEmpty(s.Current) ? string.Format(BookingWindowTexts.Culture, BookingWindowTexts.SavedEmpty, BookingWindowTexts.Empty(s.Current)) : null
    }));

admin.MapGet("/overbooked", async (BookingService b) =>
    Results.Ok(new { overbooked = (await b.GetOverbookedAsync()).Select(Over) }));

// What would be overbooked under these rules, and which newly closed days still have appointments? (warning before
// saving). A moment on such a closed day is reported once, as the closed day, not again as
// overbooked (for example when the same day also has an override with 0 places).
admin.MapPost("/rules/check", async (RulesDto dto, BookingService b) =>
{
    var (options, overrides, errors) = RulesMapper.Parse(dto);
    if (errors.Count > 0) return Results.BadRequest(new { errors = errors });
    var closed = await b.GetBookingsOnNewlyClosedDaysAsync(options);
    var closedSet = closed.Select(x => x.Date).ToHashSet();
    var over = (await b.GetOverbookedAsync(options, overrides)).Where(m => !closedSet.Contains(m.Date));
    return Results.Ok(new
    {
        overbooked = over.Select(Over),
        closedDays = closed.Select(x => new { date = D(x.Date), count = x.Count, line = ClosedDayTexts.Line(x) }),
        closedDaysIntro = closed.Count > 0 ? ClosedDayTexts.Intro(closed.Count) : null,
        closedDaysFooter = closed.Count > 0 ? ClosedDayTexts.Footer : null
    });
});

admin.MapPut("/rules", async (RulesDto dto, ClaimsPrincipal user, SchedulingSettings s, BookingService b) =>
{
    var (options, overrides, errors) = RulesMapper.Parse(dto);
    if (errors.Count > 0) return Results.BadRequest(new { errors = errors });
    // A booking window of 1 to 6 days is saved only after confirmation; without it nothing is saved.
    if (BookingWindow.IsShort(options) && !dto.ConfirmShortWindow)
        return Results.Json(new { error = BookingWindowTexts.ConfirmCode, days = BookingWindow.Days(options), message = BookingWindowTexts.Short(options, b.Today) }, statusCode: 409);
    await s.SaveAsync(options, overrides, AuditWho.Of(user));
    return Results.Ok(new { overbooked = (await b.GetOverbookedAsync()).Select(Over) });
});

// Services (tiles)
admin.MapGet("/services", async (ServiceCatalog c) =>
    Results.Ok((await c.ListAllAsync()).Select(r => ServiceMapper.ToDto(r.Service, r.FutureReservations, r.Rules, r.AssetTypes))));

admin.MapPost("/services", async (ServiceDto dto, ClaimsPrincipal user, ServiceCatalog c) =>
{
    var (service, errors) = ServiceMapper.Parse(dto, 0);
    var (rules, accessErrors) = ServiceMapper.ParseAccess(dto.Access);
    errors.AddRange(accessErrors);
    var (types, typeErrors) = ServiceMapper.ParseAssetTypes(dto.AssetTypes);
    errors.AddRange(typeErrors);
    if (errors.Count > 0) return Results.BadRequest(new { errors = errors });
    var (saved, error) = await c.SaveAsync(service, AuditWho.Of(user), dto.CopiedFromId, rules, dto.ShowWithoutAccess, types);
    return saved is null ? ServiceMapper.SaveError(error) : Results.Ok(ServiceMapper.ToDto(saved, 0, await c.GetRulesAsync(saved.Id), await c.GetAssetTypesAsync(saved.Id)));
});

admin.MapPut("/services/{id:int}", async (int id, ServiceDto dto, ClaimsPrincipal user, ServiceCatalog c, BookingService b) =>
{
    var (service, errors) = ServiceMapper.Parse(dto, id);
    var (rules, accessErrors) = ServiceMapper.ParseAccess(dto.Access);
    errors.AddRange(accessErrors);
    var (types, typeErrors) = ServiceMapper.ParseAssetTypes(dto.AssetTypes);
    errors.AddRange(typeErrors);
    if (errors.Count > 0) return Results.BadRequest(new { errors = errors });
    // Future appointments of users who would lose access: ask first; only information, nothing is cancelled.
    if (rules is not null && !dto.ConfirmImpact && await b.GetAccessImpactAsync(id, rules, null) is { Count: > 0 } impact)
        return ServiceAccessApi.ImpactConflict(impact);
    var (saved, error) = await c.SaveAsync(service, AuditWho.Of(user), null, rules, dto.ShowWithoutAccess, types);
    return saved is null ? ServiceMapper.SaveError(error) : Results.Ok(ServiceMapper.ToDto(saved, 0, await c.GetRulesAsync(saved.Id), await c.GetAssetTypesAsync(saved.Id)));
});

// Prefilled form for a copy, with the access rules; nothing is saved until the admin saves the new service.
admin.MapGet("/services/{id:int}/copy", async (int id, ServiceCatalog c) =>
    await c.PrepareCopyAsync(id) is { } copy ? Results.Ok(ServiceMapper.ToDto(copy.Service, 0, copy.Rules, copy.AssetTypes)) : Results.NotFound(new { error = "NotFound" }));

// Access rules per service: choice lists, summary, "test this user" and the separator of departments
ServiceAccessApi.Map(admin);
// Deleting an inactive service without future reservations
ServiceDeleteApi.Map(admin);

admin.MapPost("/services/order", async (OrderRequest req, ClaimsPrincipal user, ServiceCatalog c) =>
{
    await c.ReorderAsync(req.Ids ?? new List<int>(), AuditWho.Of(user));
    return Results.Ok();
});

// Calendar and e-mail
CalendarApi.Map(admin);
AppointmentApi.Map(admin);
// The block "Herinneringen" on the tab Agenda en e-mail
ReminderApi.Map(admin);
// The block "Opnieuw uitnodigen" on the same tab
InvitationApi.Map(admin);
CancellationApi.Map(admin);
DayReportApi.Map(admin, app);
AlertApi.Map(admin);

// Users who signed in with SSO and the allowed organisations
UsersApi.Map(admin);

// The block "Back-up" on the Settings tab
BackupApi.Map(admin);
RetentionApi.Map(admin);
AnnouncementApi.MapAdmin(admin);
// The data inventory for the data protection officer
PrivacyApi.Map(admin);
// The tab "Boekingen": overview and CSV export, admins only (part).
BookingsApi.Map(admin);

// Settings: login and general (admins only, through the /api/admin group)
admin.MapGet("/settings", async (HttpContext c, PortalSettings ps, IWebHostEnvironment env) =>
    Results.Ok(SettingsMapper.ToDto(await ps.GetAsync(), ps.TimeZoneId, LocalAuth.ClientIp(c), env.IsDevelopment(), c.Request.Host.Host)));

admin.MapPut("/settings", async (SettingsDto dto, HttpContext c, ClaimsPrincipal user, PortalSettings ps, IWebHostEnvironment env) =>
{
    var ip = LocalAuth.ClientIp(c);
    // No other admin login method yet; becomes true once ADFS admins are configured.
    const bool otherAdminLoginAvailable = false;
    var input = SettingsMapper.Parse(dto);
    // An older screen or script without the field keeps the stored web address.
    if (dto.AppUrl is null) input.AppUrl = (await ps.GetAsync()).AppUrl;
    var r = await ps.SaveAsync(input, dto.TimeZone ?? "", AuditWho.Of(user), ip,
        dto.ConfirmSelfExclusion, otherAdminLoginAvailable);
    if (!r.Ok && r.ExcludesSelf) return Results.Json(new { error = "ExcludesSelf", clientIp = ip?.ToString() }, statusCode: 409);
    if (!r.Ok) return Results.BadRequest(new { errors = r.Errors });
    return Results.Ok(new { changes = r.Changes, settings = SettingsMapper.ToDto(await ps.GetAsync(), ps.TimeZoneId, ip, env.IsDevelopment(), c.Request.Host.Host) });
});

// Start page texts
admin.MapGet("/start-page", async (StartPageSettings s, ISchedulingOptionsProvider scheduling) => Results.Ok(new
{
    current = StartPageMapper.ToDto(await s.GetCurrentAsync()),
    @default = StartPageMapper.ToDto(StartPageText.Standard),
    versions = (await s.GetVersionsAsync()).Select(v => StartPageMapper.ToDto(v, LocalTime.Zone(scheduling)))
}));

// Preview: exactly as shown after saving (cleaned), without saving.
admin.MapPost("/start-page/preview", (StartPageDto dto) =>
{
    var clean = StartPageText.Clean(StartPageMapper.Parse(dto));
    return Results.Ok(new { text = StartPageMapper.ToDto(clean), errors = StartPageText.Validate(clean) });
});

admin.MapPut("/start-page", async (StartPageDto dto, ClaimsPrincipal user, StartPageSettings s, ISchedulingOptionsProvider scheduling) =>
{
    var (saved, errors) = await s.SaveAsync(StartPageMapper.Parse(dto), AuditWho.Of(user));
    return saved is null ? Results.BadRequest(new { errors = errors }) : Results.Ok(StartPageMapper.ToDto(saved, LocalTime.Zone(scheduling)));
});

admin.MapPost("/start-page/restore/{number:int}", async (int number, ClaimsPrincipal user, StartPageSettings s, ISchedulingOptionsProvider scheduling) =>
{
    var (saved, errors) = await s.RestoreAsync(number, AuditWho.Of(user));
    return saved is null ? Results.NotFound(new { error = errors.FirstOrDefault() }) : Results.Ok(StartPageMapper.ToDto(saved, LocalTime.Zone(scheduling)));
});

admin.MapPost("/start-page/default", async (ClaimsPrincipal user, StartPageSettings s, ISchedulingOptionsProvider scheduling) =>
{
    var (saved, errors) = await s.RestoreStandardAsync(AuditWho.Of(user));
    return saved is null ? Results.BadRequest(new { errors = errors }) : Results.Ok(StartPageMapper.ToDto(saved, LocalTime.Zone(scheduling)));
});

// The page Auditlog: browsing, filters and export.
AuditLogApi.Map(admin);

// The day overview and its PDF (desk staff and admins)
DeskApi.Map(app);
ReportsApi.Map(app);
LogoApi.Map(app);

// Sign-in with OpenID Connect and the development page with the received claims (TO 5.3)
Sso.Map(app, ssoRuntime);
// SSO tab in admin
SsoSettingsApi.Map(admin);
TopdeskApi.Map(admin);
CampaignApi.Map(admin);

// CSP reports from browsers (no login; own limits)
CspReportApi.Map(app);

// Event 1100: the app has started, with version and commit only.
app.Lifetime.ApplicationStarted.Register(() => app.Services.GetRequiredService<ProblemTracker>()
    .Note(OperationalEvents.Started, AppVersionInfo.Current.Version, AppVersionInfo.Current.Commit is { } commit ? commit[..Math.Min(7, commit.Length)] : OperationalEvents.Unknown));
app.Run();
return 0;

public partial class Program { }
