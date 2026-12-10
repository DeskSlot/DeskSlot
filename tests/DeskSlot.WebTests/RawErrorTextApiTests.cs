using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Ews;

namespace DeskSlot.WebTests;

/// <summary>
/// The app with the real EWS layer, but every call to Exchange fails with a raw text that holds a made-up internal host
/// name, IP address and e-mail address. Nothing goes over the network.
/// </summary>
public sealed class RawErrorApp : AppFactory
{
    public const string Raw = "Verbinding met exch01.intern.voorbeeld.nl (192.0.2.15) geweigerd voor jan.jansen@voorbeeld.nl";
    public RawErrorApp() : base("Development") { }

    private sealed class Failing : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException(HttpRequestError.Unknown, Raw);
    }

    private sealed class OkProbes : IConnectionProbes
    {
        public Task<ProbeResult> ResolveAsync(string host, CancellationToken ct) => Task.FromResult(new ProbeResult(true, "gevonden"));
        public Task<ProbeResult> ConnectAsync(string host, CancellationToken ct) => Task.FromResult(new ProbeResult(true, "bereikbaar"));
        public Task<ProbeResult> TlsAsync(string host, CancellationToken ct) => Task.FromResult(new ProbeResult(true, "vertrouwd"));
    }

    private sealed class OkKerberos : IKerberosCheck
    {
        public KerberosResult Check(string host, bool fresh) => new(true, "Completed", "Kerberos-ticket gekregen.");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(s =>
        {
            s.AddSingleton<IConnectionProbes, OkProbes>();
            s.AddSingleton<IKerberosCheck, OkKerberos>();
            s.AddSingleton(sp => new EwsClient(new Failing(), sp.GetRequiredService<IConnectionProbes>(), sp.GetRequiredService<IKerberosCheck>(),
                TimeProvider.System, log: sp.GetRequiredService<ILogger<EwsClient>>()));
        });
    }
}

[Collection(WebCollection.Name)]
public class RawErrorTextApiTests : IClassFixture<RawErrorApp>
{
    private static readonly string[] Leaks = ["exch01", "192.0.2.15", "jan.jansen"];
    private readonly RawErrorApp _app;
    public RawErrorTextApiTests(RawErrorApp app) => _app = app;

    private static void AssertClean(string? text)
    {
        foreach (var leak in Leaks) Assert.DoesNotContain(leak, text ?? "");
    }

    private async Task<List<AuditEntry>> AuditAsync()
    {
        await using var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return (await db.AuditLog.AsNoTracking().ToListAsync()).Select(a => a.Shown()).ToList();
    }

    [Fact]
    public async Task A_failed_test_mail_day_report_and_connection_test_show_and_store_no_raw_text_and_the_log_has_it()
    {
        var saved = await _app.Services.GetRequiredService<CalendarSettings>().SaveAsync(new CalendarOptions
        {
            ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl",
            AllowedDomains = new() { "voorbeeld.nl" }
        }, "test", false);
        Assert.True(saved.Ok, string.Join(" ", saved.Errors));
        await AppUrlSetting.SetAsync(_app, "https://deskslot.example.nl/");
        var admin = await AdminSession.LoginAsync(_app, "ruwefoutbeheer");
        int service;
        await using (var db = await _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync())
            service = await db.Services.Where(x => x.Active).Select(x => x.Id).FirstAsync();

        var test = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/reminders/test",
            new { serviceId = service, address = "proef@voorbeeld.nl" }, AdminSession.Address));
        Assert.Equal((HttpStatusCode)422, test.StatusCode);
        AssertClean(await test.Content.ReadAsStringAsync());

        var now = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/desk/day/mail", new { address = "proef@voorbeeld.nl" }, AdminSession.Address));
        Assert.Equal((HttpStatusCode)422, now.StatusCode);
        AssertClean(await now.Content.ReadAsStringAsync());

        var connection = await admin.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/calendar/test", new { }, AdminSession.Address));
        AssertClean(await connection.Content.ReadAsStringAsync());

        foreach (var path in new[] { "/api/admin/calendar", "/api/admin/calendar/reminders", "/api/admin/calendar/dayreport" })
        {
            var status = await admin.SendAsync(Limits.Request(HttpMethod.Get, path, address: AdminSession.Address));
            Assert.Equal(HttpStatusCode.OK, status.StatusCode);
            AssertClean(await status.Content.ReadAsStringAsync());
        }

        var audit = await AuditAsync();
        Assert.Contains(audit, a => a.Action == AuditTexts.ReminderTestFailedText);
        Assert.Contains(audit, a => a.Action == AuditTexts.DayReportNowFailedText);
        foreach (var line in audit) AssertClean(line.Details);

        // The raw text is in the log of the app (on Windows a warning also goes to the Windows log).
        Assert.Contains(_app.Logs.Lines, l => l.Level == LogLevel.Warning && l.Message.Contains("exch01"));
    }
}
