using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using DeskSlot.Web;

namespace DeskSlot.Screenshots;

/// <summary>
/// The real app in this process, on a real port of 127.0.0.1 (Kestrel), in Development, with a temporary folder for
/// the database, backup and keys (like the web tests). It never touches the development database. Differences with an
/// ordinary run, all only in this tool: a fixed clock, no background tasks, and the user of the user page comes from
/// <see cref="ShowcaseUserProvider"/> (Jan Voorbeeld instead of "Testgebruiker USER1").
/// </summary>
public sealed class ShowcaseApp : WebApplicationFactory<Program>
{
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "deskslot-screenshots", Guid.NewGuid().ToString("N"));
    public string DatabasePath => Path.Combine(Folder, "data", "app.db");
    public int Port { get; } = FreePort();
    public string BaseUrl => $"http://127.0.0.1:{Port}";
    public FixedClock Clock { get; } = new(ShowcaseData.Now);

    private readonly string _contentRoot;

    /// <param name="root">The project folder (with DeskSlot.slnx); the app serves wwwroot of src/DeskSlot.Web.</param>
    public ShowcaseApp(string root)
    {
        _contentRoot = Path.Combine(root, "src", "DeskSlot.Web");
        UseKestrel(Port);
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseContentRoot(_contentRoot);
        builder.ConfigureLogging(l => l.SetMinimumLevel(LogLevel.Warning));
        builder.ConfigureServices(s =>
        {
            // No background tasks: the pictures may not depend on timing (the same list as the web tests).
            var workers = new[]
            {
                typeof(DeskSlot.Data.Backups.BackupWorker), typeof(DeskSlot.Data.Retention.RetentionWorker),
                typeof(DeskSlot.Data.Reminders.ReminderWorker), typeof(DeskSlot.Data.Reminders.InvitationWorker),
                typeof(DeskSlot.Data.Reminders.CancellationWorker), typeof(DeskSlot.Data.Reminders.DayReportWorker),
                typeof(DeskSlot.Data.Health.HealthWorker), typeof(DeskSlot.Data.CalendarSyncWorker), typeof(DeskSlot.Data.Campaigns.CampaignWorker),
                typeof(DeskSlot.Data.Topdesk.TopdeskMonitor)
            };
            foreach (var d in s.Where(d => workers.Contains(d.ImplementationType)).ToList()) s.Remove(d);
            s.AddSingleton<TimeProvider>(Clock);
            s.AddSingleton<IUserProvider, ShowcaseUserProvider>();
            // TOPdesk is made up in this process (ShowcaseTopdesk): the same client of the app, with another HTTP
            // handler, so the tiles, "Neem mee" and the preview of a campaign come from the real code without network.
            foreach (var d in s.Where(d => d.ServiceType == typeof(DeskSlot.Data.Topdesk.TopdeskClient)).ToList()) s.Remove(d);
            s.AddSingleton(sp => new DeskSlot.Data.Topdesk.TopdeskClient(new ShowcaseTopdesk(),
                sp.GetRequiredService<DeskSlot.Data.Topdesk.TopdeskSettings>(), sp.GetRequiredService<DeskSlot.Data.Topdesk.TopdeskGate>(),
                sp.GetRequiredService<ILogger<DeskSlot.Data.Topdesk.TopdeskClient>>(), sp.GetRequiredService<DeskSlot.Data.Topdesk.TopdeskHealth>()));
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // Program reads the environment and the database path before the host is built; environment variables are
        // visible then (the same way as AppFactory in the web tests). A blank Oidc setting wins over user-secrets.
        var variables = new Dictionary<string, string>
        {
            ["ConnectionStrings__Default"] = $"Data Source={DatabasePath}",
            ["ASPNETCORE_ENVIRONMENT"] = "Development",
            ["Oidc__Authority"] = " ", ["Oidc__ClientId"] = " ", ["Oidc__ClientSecret"] = " "
        };
        var old = variables.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        foreach (var (k, v) in variables) Environment.SetEnvironmentVariable(k, v);
        try
        {
            builder.UseEnvironment("Development");
            builder.UseContentRoot(_contentRoot);
            return base.CreateHost(builder);
        }
        finally
        {
            foreach (var (k, v) in old) Environment.SetEnvironmentVariable(k, v);
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>A clock that stands still at one moment, so every run gives the same dates, times and statuses.</summary>
public sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

/// <summary>
/// The user of the user page, from the cookie <see cref="Cookie"/> with the id of an example user. It looks like a
/// user signed in with SSO (name and user name in the header), as in production. Without the cookie: nobody.
/// </summary>
public sealed class ShowcaseUserProvider : IUserProvider
{
    public const string Cookie = "showcase_user";

    public UserInfo? GetUser(HttpContext ctx) =>
        ctx.Request.Cookies[Cookie] is { } id && ShowcaseData.Users.FirstOrDefault(u => u.Id == id) is { } u
            ? new UserInfo(u.Id, u.Name, u.Email, u.Organization, UserInfo.SsoSource, u.Username, u.Department)
            : null;
}
