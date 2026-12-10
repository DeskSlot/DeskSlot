using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Backups;
using DeskSlot.Web;
using Xunit.Abstractions;

namespace DeskSlot.WebTests;

/// <summary>The block "Back-up" on the Settings tab, through the real app.</summary>
[Collection(WebCollection.Name)]
public class BackupApiTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;
    public BackupApiTests(ProductionApp app) => _app = app;

    private string BackupFolder => Path.Combine(Path.GetDirectoryName(_app.DatabasePath)!, "backup");

    private static async Task<JsonObject> GetAsync(HttpClient client)
    {
        var r = await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/backup", address: AdminSession.Address));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private static Task<HttpResponseMessage> Run(HttpClient client) =>
        client.SendAsync(Limits.Request(HttpMethod.Post, "/api/admin/backup/run", new { }, AdminSession.Address));

    private static Task<HttpResponseMessage> Put(HttpClient client, object body) =>
        client.SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/backup", body, AdminSession.Address));

    [Fact]
    public async Task Outside_development_the_backup_is_on_by_default_with_the_agreed_values()
    {
        var b = await GetAsync(await AdminSession.LoginAsync(_app, "bkpstandaard"));
        Assert.True((bool)b["enabled"]!);
        Assert.Equal("01:30", (string)b["time"]!);
        Assert.Equal(14, (int)b["dailyRetentionDays"]!);
        Assert.Equal(30, (int)b["copyRetentionDays"]!);
        Assert.False((bool)b["warnOff"]!);
        Assert.NotNull((string?)b["next"]);
        Assert.Equal(1, (int)b["limits"]!["minDaily"]!);
        Assert.Equal(365, (int)b["limits"]!["maxCopies"]!);
        Assert.Null((string?)b["retryAt"]);   // no retry waiting
        Assert.Equal(3, (int)b["maxRetries"]!);
    }

    [Fact]
    public async Task Saving_validates_and_writes_an_audit_line_and_switched_off_warns()
    {
        var client = await AdminSession.LoginAsync(_app, "bkpinstellen");
        var bad = await Put(client, new { enabled = true, time = "25:00", dailyRetentionDays = 0, copyRetentionDays = 400 });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(3, (await bad.Content.ReadFromJsonAsync<JsonObject>())!["errors"]!.AsArray().Count);

        var ok = await Put(client, new { enabled = false, time = "03:15", dailyRetentionDays = 7, copyRetentionDays = 60 });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var saved = (await ok.Content.ReadFromJsonAsync<JsonObject>())!["backup"]!;
        Assert.Equal("03:15", (string)saved["time"]!);
        Assert.True((bool)saved["warnOff"]!);
        Assert.Null((string?)saved["next"]);
        var line = Assert.Single(await Limits.AuditAsync(_app, AuditTexts.BackupSettingsText));
        Assert.Equal("bkpinstellen", line.Who);
        Assert.Contains("dagelijkse back-up: aan → uit; tijdstip: 01:30 → 03:15", line.Details);

        // back to the defaults, so the other tests in this class see them
        Assert.Equal(HttpStatusCode.OK, (await Put(client, new { enabled = true, time = "01:30", dailyRetentionDays = 14, copyRetentionDays = 30 })).StatusCode);
    }

    [Fact]
    public async Task Make_a_backup_now_puts_it_in_the_folder_the_list_and_the_audit_log()
    {
        var client = await AdminSession.LoginAsync(_app, "bkpnu");
        var r = await Run(client);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = (await r.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.True((bool)body["ok"]!, (string?)body["reason"]);
        var file = (string)body["file"]!;
        Assert.Matches(@"^app-daily-\d{8}-\d{6}\.db$", file);
        Assert.True(File.Exists(Path.Combine(BackupFolder, file)));
        var b = body["backup"]!;
        Assert.Contains(b["files"]!.AsArray(), f => (string)f!["name"]! == file && (string)f["kind"]! == "Daily" && (long)f["size"]! > 0);
        Assert.True((bool)b["lastOk"]!);
        Assert.False((bool)b["warnOld"]!);
        Assert.Contains(await Limits.AuditAsync(_app, AuditTexts.BackupMadeText), a => a.Who == "bkpnu" && a.Details.StartsWith($"bestand {file}; "));
    }

    [Fact]
    public async Task Make_a_backup_now_needs_the_csrf_header()
    {
        var client = await AdminSession.LoginAsync(_app, "bkpcsrf");
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/backup/run") { Content = JsonContent.Create(new { }) };
        request.Headers.Add(AppFactory.ClientAddressHeader, AdminSession.Address);
        var r = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("CsrfCheckFailed", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_fourth_backup_in_a_minute_by_one_admin_gives_429()
    {
        var client = await AdminSession.LoginAsync(_app, "bkplimiet");
        // Three runs in the same second share a file name, so a later one may fail with 422 (RenameFailed); this test
        // is about the limit only: those runs are not refused by it.
        for (var i = 0; i < RateLimits.BackupRunsPerAdmin; i++)
            Assert.Contains((await Run(client)).StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.UnprocessableEntity });
        await Limits.AssertTooMany(await Run(client));
        // another admin is not affected
        Assert.Contains((await Run(await AdminSession.LoginAsync(_app, "bkpander"))).StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.UnprocessableEntity });
    }

    [Fact]
    public async Task The_list_shows_only_names_of_files_directly_in_backup()
    {
        var client = await AdminSession.LoginAsync(_app, "bkplijst");
        Directory.CreateDirectory(Path.Combine(BackupFolder, "sub"));
        File.WriteAllText(Path.Combine(BackupFolder, "sub", "app-daily-29991231-235959.db"), "x");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(_app.DatabasePath)!, "app-daily-29991230-235959.db"), "x");
        File.WriteAllText(Path.Combine(BackupFolder, "notities.txt"), "x");
        File.WriteAllText(Path.Combine(BackupFolder, "app-before-update-29991229-235959.db"), "x");

        var files = (await GetAsync(client))["files"]!.AsArray().Select(f => (string)f!["name"]!).ToList();

        Assert.Contains("app-before-update-29991229-235959.db", files);
        Assert.DoesNotContain("app-daily-29991231-235959.db", files);
        Assert.DoesNotContain("app-daily-29991230-235959.db", files);
        Assert.DoesNotContain("notities.txt", files);
        Assert.All(files, n => Assert.DoesNotContain('\\', n));
        Assert.All(files, n => Assert.DoesNotContain('/', n));
        Assert.DoesNotContain(BackupFolder, await (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/backup", address: AdminSession.Address))).Content.ReadAsStringAsync());
    }
}

/// <summary>The folder backup as a test wants it: the write check and the reading fail the way Windows does it.</summary>
public sealed class SwitchableBackupFolder : IBackupFolder
{
    private readonly FileSystemBackupFolder _real = new();
    public string? WriteError { get; set; }
    public Exception? ReadError { get; set; }
    public string? WriteProblem(string folder) => WriteError ?? _real.WriteProblem(folder);
    public IReadOnlyList<string> FileNames(string folder) => ReadError is { } e ? throw e : _real.FileNames(folder);
    public void Reset() { WriteError = null; ReadError = null; }
}

/// <summary>The production app with a folder backup that a test can make unwritable or unreadable.</summary>
public sealed class BackupFolderApp : AppFactory
{
    public BackupFolderApp() : base("Production") { }
    public SwitchableBackupFolder BackupFolder { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(s =>
        {
            foreach (var d in s.Where(d => d.ServiceType == typeof(IBackupFolder)).ToList()) s.Remove(d);
            s.AddSingleton<IBackupFolder>(BackupFolder);
        });
    }
}

/// <summary>
/// With write rights denied on the folder backup (icacls /deny … (W)) "Nu back-up maken" must not give a 500 and
/// only "Er ging iets mis." on the screen because the list cannot read the folder. The block
/// always loads, a handled failure is 422 with a code and a Dutch message, and only the unexpected is 500.
/// The answers are written to the test output, as the example for the screen.
/// </summary>
[Collection(WebCollection.Name)]
public class BackupFolderProblemTests : IClassFixture<BackupFolderApp>, IDisposable
{
    private readonly BackupFolderApp _app;
    private readonly ITestOutputHelper _output;

    public BackupFolderProblemTests(BackupFolderApp app, ITestOutputHelper output)
    {
        _app = app;
        _output = output;
        _app.BackupFolder.Reset();
    }

    public void Dispose() => _app.BackupFolder.Reset();

    private string Folder => Path.Combine(Path.GetDirectoryName(_app.DatabasePath)!, "backup");
    private string NoWrite => $"Access to the path '{Folder}\\.write-test-0123456789abcdef.tmp' is denied.";
    private UnauthorizedAccessException NoRead => new($"Access to the path '{Folder}' is denied.");

    private async Task<(HttpStatusCode Status, JsonObject Body)> Send(HttpClient client, HttpMethod method, string url, string label)
    {
        var r = await client.SendAsync(method == HttpMethod.Get
            ? Limits.Request(method, url, address: AdminSession.Address)
            : Limits.Request(method, url, new { }, AdminSession.Address));
        var text = await r.Content.ReadAsStringAsync();
        _output.WriteLine($"{label}: {(int)r.StatusCode} {text}");
        return (r.StatusCode, JsonNode.Parse(text)!.AsObject());
    }

    private static void AssertBlock(JsonNode b)
    {
        // The rest of the block is there: settings, last outcome, next planned backup, warnings, limits.
        Assert.True((bool)b["enabled"]!);
        Assert.Equal("01:30", (string)b["time"]!);
        Assert.NotNull((string?)b["next"]);
        Assert.NotNull(b["warnOld"]);
        Assert.NotNull(b["limits"]);
        Assert.NotNull(b["files"]);
    }

    [Fact]
    public async Task A_folder_that_cannot_be_written_gives_422_with_a_code_and_only_the_dutch_sentence()
    {
        var client = await AdminSession.LoginAsync(_app, "bkpschrijf");
        _app.BackupFolder.WriteError = NoWrite;

        var (status, body) = await Send(client, HttpMethod.Post, "/api/admin/backup/run", "run, (WD,AD)");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Equal("BackupCannotWrite", (string)body["error"]!);
        var message = (string)body["message"]!;
        Assert.Equal(string.Format(BackupTexts.CannotWrite, Folder, WriteCheck.CurrentAccount()), message);
        Assert.DoesNotContain(".write-test", message);
        Assert.DoesNotContain("Access to the path", message);
        var b = body["backup"]!;
        AssertBlock(b);
        Assert.False((bool)b["lastOk"]!);
        Assert.Equal(message, (string)b["lastReason"]!);
        Assert.Null((string?)b["listProblem"]);
        Assert.Contains(_app.Logs.Lines, l => l.Level == LogLevel.Warning && l.Message.Contains(".write-test-0123456789abcdef.tmp"));

        var (getStatus, get) = await Send(client, HttpMethod.Get, "/api/admin/backup", "status, (WD,AD)");
        Assert.Equal(HttpStatusCode.OK, getStatus);
        Assert.Equal(message, (string)get["lastReason"]!);
    }

    [Fact]
    public async Task A_folder_that_cannot_be_read_keeps_the_block_working_and_the_backup_is_made()
    {
        var client = await AdminSession.LoginAsync(_app, "bkplezen");
        _app.BackupFolder.ReadError = NoRead;

        var (getStatus, get) = await Send(client, HttpMethod.Get, "/api/admin/backup", "status, (RD)");
        Assert.Equal(HttpStatusCode.OK, getStatus);
        AssertBlock(get);
        Assert.Empty(get["files"]!.AsArray());
        Assert.Equal(string.Format(BackupTexts.CannotRead, Folder, WriteCheck.CurrentAccount()), (string)get["listProblem"]!);

        var (status, body) = await Send(client, HttpMethod.Post, "/api/admin/backup/run", "run, (RD)");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True((bool)body["ok"]!);
        Assert.Equal(BackupTexts.CleanupSkipped, (string)body["note"]!);
        Assert.True(File.Exists(Path.Combine(Folder, (string)body["file"]!)));
        Assert.NotNull((string?)body["backup"]!["listProblem"]);
    }

    [Fact]
    public async Task A_folder_that_can_be_neither_written_nor_read_as_with_W_still_gives_usable_answers()
    {
        var client = await AdminSession.LoginAsync(_app, "bkpbeide");
        _app.BackupFolder.WriteError = NoWrite;
        _app.BackupFolder.ReadError = NoRead;

        var (getStatus, get) = await Send(client, HttpMethod.Get, "/api/admin/backup", "status, (W)");
        Assert.Equal(HttpStatusCode.OK, getStatus);
        AssertBlock(get);
        Assert.NotNull((string?)get["listProblem"]);

        var (status, body) = await Send(client, HttpMethod.Post, "/api/admin/backup/run", "run, (W)");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Equal("BackupCannotWrite", (string)body["error"]!);
        Assert.NotNull((string?)body["backup"]!["listProblem"]);
    }

    [Fact]
    public async Task An_unexpected_error_gives_500_with_a_dutch_message_and_the_cause_in_the_log()
    {
        var client = await AdminSession.LoginAsync(_app, "bkponverwacht");
        _app.BackupFolder.ReadError = new InvalidOperationException("kapot");

        var (getStatus, get) = await Send(client, HttpMethod.Get, "/api/admin/backup", "status, onverwacht");
        Assert.Equal(HttpStatusCode.InternalServerError, getStatus);
        Assert.Equal("BackupUnexpected", (string)get["error"]!);
        Assert.Equal(BackupTexts.UnexpectedServer, (string)get["message"]!);
        Assert.Contains(_app.Logs.Lines, l => l.Level == LogLevel.Error && l.Message == BackupTexts.LogApiError);

        var (status, body) = await Send(client, HttpMethod.Post, "/api/admin/backup/run", "run, onverwacht");
        Assert.Equal(HttpStatusCode.InternalServerError, status);
        Assert.Equal(BackupTexts.UnexpectedServer, (string)body["message"]!);
    }
}

[Collection(WebCollection.Name)]
public class BackupInDevelopmentTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public BackupInDevelopmentTests(DevelopmentApp app) => _app = app;

    [Fact]
    public async Task In_development_the_backup_is_off_by_default_without_a_warning()
    {
        var client = await AdminSession.LoginAsync(_app, "bkpontwikkeling");
        var b = (await (await client.SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/backup", address: AdminSession.Address))).Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.False((bool)b["enabled"]!);
        Assert.False((bool)b["warnOff"]!);
        Assert.False((bool)b["warnOld"]!);
    }
}
