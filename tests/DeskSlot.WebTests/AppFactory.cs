using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DeskSlot.WebTests;

/// <summary>
/// Starts the real app in memory, in the given environment, with its own temporary folder for the database, backup
/// and keys. It never touches the development database.
/// </summary>
public abstract class AppFactory : WebApplicationFactory<Program>
{
    private readonly string _environment;

    /// <summary>Temporary folder for this app; data, backup and keys are created inside it.</summary>
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "deskslot-webtests", Guid.NewGuid().ToString("N"));

    public string DatabasePath => Path.Combine(Folder, "data", "app.db");

    /// <summary>Everything the app logs (category and formatted message), so tests can check what is and is not logged.</summary>
    public LogCollector Logs { get; } = new();

    /// <summary>The events for the Windows event log; a test never writes to the real event log.</summary>
    public FakeEventLog Events { get; } = new();

    protected AppFactory(string environment) => _environment = environment;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureLogging(l => l.AddProvider(Logs));
        builder.ConfigureServices(s =>
        {
            s.AddSingleton<IStartupFilter, TestClientAddress>();
            // The daily backup task would start a catch-up backup two minutes after startup; tests start a backup
            // themselves (POST /api/admin/backup/run or BackupService), so the result never depends on timing.
            foreach (var d in s.Where(d => d.ImplementationType == typeof(DeskSlot.Data.Backups.BackupWorker)).ToList()) s.Remove(d);
            // The same for the clean-up task for the retention period: tests run it themselves.
            foreach (var d in s.Where(d => d.ImplementationType == typeof(DeskSlot.Data.Retention.RetentionWorker)).ToList()) s.Remove(d);
            // And the reminders: tests run them themselves (ReminderService).
            foreach (var d in s.Where(d => d.ImplementationType == typeof(DeskSlot.Data.Reminders.ReminderWorker)).ToList()) s.Remove(d);
            // And the invitations again: tests run them themselves (InvitationService).
            foreach (var d in s.Where(d => d.ImplementationType == typeof(DeskSlot.Data.Reminders.InvitationWorker)).ToList()) s.Remove(d);
            foreach (var d in s.Where(d => d.ImplementationType == typeof(DeskSlot.Data.Reminders.CancellationWorker)).ToList()) s.Remove(d);
            foreach (var d in s.Where(d => d.ImplementationType == typeof(DeskSlot.Data.Reminders.DayReportWorker)).ToList()) s.Remove(d);
            // And the campaigns: tests run a round themselves (CampaignSender.RunOnceAsync).
            foreach (var d in s.Where(d => d.ImplementationType == typeof(DeskSlot.Data.Campaigns.CampaignWorker)).ToList()) s.Remove(d);
            // And the light check of TOPdesk: tests run a round themselves (TopdeskMonitor.RoundAsync).
            foreach (var d in s.Where(d => d.ImplementationType == typeof(DeskSlot.Data.Topdesk.TopdeskMonitor)).ToList()) s.Remove(d);
            // And the health check every minute: tests ask /health themselves.
            foreach (var d in s.Where(d => d.ImplementationType == typeof(DeskSlot.Data.Health.HealthWorker)).ToList()) s.Remove(d);
            s.AddSingleton<DeskSlot.Core.IOperationalEventLog>(Events);
        });
    }

    /// <summary>
    /// The test server has no client address. Tests set one with the header X-Test-Client-Address; this filter runs
    /// before the app and exists only in the test project (the app itself never trusts such a header).
    /// </summary>
    private sealed class TestClientAddress : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((c, n) =>
            {
                if (IPAddress.TryParse(c.Request.Headers[ClientAddressHeader], out var ip)) c.Connection.RemoteIpAddress = ip;
                return n(c);
            });
            next(app);
        };
    }

    public const string ClientAddressHeader = "X-Test-Client-Address";

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // Program reads the environment and the database path before the host is built, when settings from this
        // factory are not visible yet. Environment variables are, so they go in that way (with an absolute path).
        // They are process-wide: that is why all web tests run one after the other (WebCollection).
        var variables = new Dictionary<string, string>
        {
            [ConnectionVariable] = $"Data Source={DatabasePath}",
            [EnvironmentVariable] = _environment
        };
        // In Development the app also reads dotnet user-secrets of the developer (for example the test settings of
        // OpenID Connect). A blank value counts as "not set" and wins over user-secrets, so no test ever uses them.
        foreach (var key in OidcKeys) variables[key] = " ";
        foreach (var (key, value) in Variables) variables[key] = value;
        var old = variables.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        foreach (var (key, value) in variables) Environment.SetEnvironmentVariable(key, value);
        try
        {
            builder.UseEnvironment(_environment);
            var host = base.CreateHost(builder);
            if (ActiveExampleServices) ActivateExampleServices(host.Services);
            return host;
        }
        finally
        {
            foreach (var (key, value) in old) Environment.SetEnvironmentVariable(key, value);
        }
    }

    /// <summary>
    /// The app creates its six example services as not active. Many web tests book on them as ordinary active
    /// services, so by default this factory sets them active right after the start. A test that checks the
    /// example services themselves turns this off.
    /// </summary>
    protected virtual bool ActiveExampleServices => true;

    private static void ActivateExampleServices(IServiceProvider services)
    {
        using var db = services.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<DeskSlot.Data.AppDbContext>>().CreateDbContext();
        foreach (var s in db.Services) s.Active = true;
        db.SaveChanges();
    }

    /// <summary>Extra environment variables for this app (configuration such as Oidc__Authority).</summary>
    protected virtual IReadOnlyDictionary<string, string> Variables => new Dictionary<string, string>();

    /// <summary>Every Oidc setting the app reads, as environment variable.</summary>
    public static readonly string[] OidcKeys =
    {
        "Oidc__Authority", "Oidc__ClientId", "Oidc__ClientSecret", "Oidc__Scopes", "Oidc__UsePkce",
        "Oidc__Claims__Key", "Oidc__Claims__Email", "Oidc__Claims__DisplayName", "Oidc__Claims__Organisation",
        "Oidc__Claims__Username", "Oidc__Claims__Department", "Oidc__Claims__GivenName", "Oidc__SignInMode", "Oidc__SessionHours",
        "Oidc__RequireEmail", "Oidc__PrivilegedSessionHours", "Oidc__IdleMinutes", "Oidc__ProviderSignOut"
    };

    private const string ConnectionVariable = "ConnectionStrings__Default";
    private const string EnvironmentVariable = "ASPNETCORE_ENVIRONMENT";

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        SqliteConnection.ClearAllPools();   // release the database file, otherwise it cannot be deleted
        try { Directory.Delete(Folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public sealed class ProductionApp : AppFactory
{
    public ProductionApp() : base("Production") { }
}

public sealed class DevelopmentApp : AppFactory
{
    public DevelopmentApp() : base("Development") { }
}

/// <summary>Collects the events for the Windows event log in memory (thread-safe).</summary>
public sealed class FakeEventLog : DeskSlot.Core.IOperationalEventLog
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<(int Id, string Message)> _written = new();
    public IReadOnlyList<(int Id, string Message)> Written => _written.ToArray();
    public void Write(DeskSlot.Core.OperationalEvent e, string message) => _written.Enqueue((e.Id, message));
}

/// <summary>Collects log lines in memory (thread-safe).</summary>
public sealed class LogCollector : ILoggerProvider
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<(string Category, LogLevel Level, string Message)> _lines = new();

    public IReadOnlyList<(string Category, LogLevel Level, string Message)> Lines => _lines.ToArray();

    public IEnumerable<string> Messages(string category) => Lines.Where(l => l.Category == category).Select(l => l.Message);

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName, _lines);

    public void Dispose() { }

    private sealed class Logger(string category, System.Collections.Concurrent.ConcurrentQueue<(string, LogLevel, string)> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            lines.Enqueue((category, logLevel, formatter(state, exception)));
    }
}

/// <summary>All web tests in one collection without parallelism, because AppFactory sets process-wide variables.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class WebCollection
{
    public const string Name = "web";
}
