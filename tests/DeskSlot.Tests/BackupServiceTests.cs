using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Backups;

namespace DeskSlot.Tests;

/// <summary>Free space as the test wants it (null = unknown).</summary>
internal sealed class FakeDisk : IDiskSpace
{
    public long? Free { get; set; }
    public long? FreeBytes(string folder) => Free;
}

/// <summary>Wraps the real SQLite copy, so a test can break or block it.</summary>
internal sealed class TestCopier(IDatabaseBackup inner) : IDatabaseBackup
{
    public Action<string>? AfterCopy { get; set; }
    public Exception? Throw { get; set; }
    public ManualResetEventSlim? Block { get; set; }
    public ManualResetEventSlim Started { get; } = new();
    public int Copies { get; private set; }

    public string DatabasePath => inner.DatabasePath;
    public long SizeBytes() => inner.SizeBytes();
    public void CopyTo(string targetPath)
    {
        Copies++;
        Started.Set();
        Block?.Wait(TimeSpan.FromSeconds(10));
        if (Throw != null) throw Throw;
        inner.CopyTo(targetPath);
        AfterCopy?.Invoke(targetPath);
    }
    public string? Verify(string copyPath) => inner.Verify(copyPath);
}

/// <summary>The folder as the test wants it: the write check or the reading can fail like Windows does it.</summary>
internal sealed class FakeFolder : IBackupFolder
{
    private readonly FileSystemBackupFolder _real = new();
    public string? WriteError { get; set; }
    public Exception? ReadError { get; set; }
    public string? WriteProblem(string folder) => WriteError ?? _real.WriteProblem(folder);
    public IReadOnlyList<string> FileNames(string folder) => ReadError is { } e ? throw e : _real.FileNames(folder);
}

/// <summary>Collects every log line of the backup (level and formatted message).</summary>
internal sealed class BackupLog : ILogger<BackupService>
{
    public List<(LogLevel Level, string Message)> Lines { get; } = [];
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (Lines) Lines.Add((logLevel, formatter(state, exception)));
    }
}

/// <summary>A real database (with the migrations, in WAL mode) in its own temporary folder with data and backup.</summary>
internal sealed class BackupEnv : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "deskslot-backup-tests", Guid.NewGuid().ToString("N"));
    public string DbPath => Path.Combine(Root, "data", "app.db");
    public string Backup => Path.Combine(Root, "data", "backup");
    public TestFactory Factory { get; }
    public FixedTime Time { get; } = new(new DateTimeOffset(2026, 10, 29, 9, 0, 0, TimeSpan.Zero));   // 10:00 in Amsterdam
    public FakeDisk Disk { get; } = new() { Free = 10L * 1024 * 1024 * 1024 };
    public TestCopier Copier { get; }
    public BackupSignal Signal { get; } = new();
    public BackupSettings Settings { get; }
    public BackupService Service { get; }
    public BackupLog Log { get; } = new();

    public BackupEnv(BackupOptions? options = null, IBackupFolder? folder = null)
    {
        Directory.CreateDirectory(Backup);
        Factory = new TestFactory($"Data Source={DbPath}");
        using (var db = Factory.CreateDbContext()) DatabaseMigrator.Migrate(db, DateTime.Now);
        Copier = new TestCopier(new SqliteDatabaseBackup(DbPath));
        Settings = new BackupSettings(Factory, Signal, options ?? new BackupOptions());
        Service = new BackupService(Settings, Copier, Disk, Time, new StaticSchedulingOptions(SchedulingOptions.Standard()), Log, folder);
    }

    public string[] BackupNames() => Directory.EnumerateFileSystemEntries(Backup).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToArray();

    public void Plant(string name) => File.WriteAllText(Path.Combine(Backup, name), "test");

    public async Task<List<AuditEntry>> AuditAsync(string action)
    {
        using var db = Factory.CreateDbContext();
        return (await db.AuditLog.OrderBy(x => x.Id).ToListAsync()).Where(a => a.Action == action || a.ActionText() == action).Select(a => a.Shown()).ToList();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public class BackupServiceTests
{
    [Fact]
    public async Task A_backup_of_a_database_in_wal_mode_holds_what_is_still_in_the_wal_file()
    {
        using var e = new BackupEnv();
        // Keep a connection open, so SQLite does not move the WAL file into the database (no checkpoint).
        using var keep = new SqliteConnection($"Data Source={e.DbPath};Pooling=False");
        keep.Open();
        using (var cmd = keep.CreateCommand()) { cmd.CommandText = "PRAGMA journal_mode"; Assert.Equal("wal", cmd.ExecuteScalar()); }
        using (var db = e.Factory.CreateDbContext())
        {
            for (var i = 0; i < 25; i++) Audit.Add(db, "test", AuditEvents.LoginAuditSummary(i));
            await db.SaveChangesAsync();
        }
        Assert.True(new FileInfo(e.DbPath + "-wal").Length > 0);

        var r = await e.Service.RunAsync("test");

        Assert.Equal(BackupRunStatus.Ok, r.Status);
        Assert.Equal("app-daily-20261029-100000.db", r.File);   // local time of the app (Amsterdam, winter time)
        Assert.Equal([r.File!], e.BackupNames());               // no temporary file left behind
        using var copy = new SqliteConnection($"Data Source={Path.Combine(e.Backup, r.File!)};Mode=ReadOnly;Pooling=False");
        copy.Open();
        using var count = copy.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM AuditLog WHERE Action = 'login.audit-summary'";
        Assert.Equal(25L, count.ExecuteScalar());
    }

    [Fact]
    public async Task A_successful_run_records_the_status_and_one_audit_line()
    {
        using var e = new BackupEnv();
        var r = await e.Service.RunAsync("beheerder1");
        var status = await e.Settings.GetStatusAsync();
        Assert.True(status.LastOk);
        Assert.Equal(e.Time.Now.UtcDateTime, status.LastSuccessUtc);
        Assert.Equal(r.File, status.LastFile);
        var line = Assert.Single(await e.AuditAsync(AuditTexts.BackupMadeText));
        Assert.Equal("beheerder1", line.Who);
        Assert.Equal($"bestand {r.File}; verwijderd: geen oude kopieën", line.Details);
    }

    [Fact]
    public void A_truncated_copy_fails_the_check()
    {
        using var e = new BackupEnv();
        var copy = Path.Combine(e.Backup, "kopie.db");
        new SqliteDatabaseBackup(e.DbPath).CopyTo(copy);
        Assert.Null(new SqliteDatabaseBackup(e.DbPath).Verify(copy));
        using (var f = new FileStream(copy, FileMode.Open)) f.SetLength(f.Length / 2);
        Assert.NotNull(new SqliteDatabaseBackup(e.DbPath).Verify(copy));
    }

    [Fact]
    public void A_damaged_copy_fails_the_check()
    {
        using var e = new BackupEnv();
        var copy = Path.Combine(e.Backup, "kopie.db");
        new SqliteDatabaseBackup(e.DbPath).CopyTo(copy);
        var bytes = File.ReadAllBytes(copy);
        for (var i = 0; i < 64; i++) bytes[i] = 0x41;   // the header is gone
        File.WriteAllBytes(copy, bytes);
        Assert.NotNull(new SqliteDatabaseBackup(e.DbPath).Verify(copy));
    }

    [Fact]
    public void A_copy_with_far_fewer_rows_fails_the_check()
    {
        using var e = new BackupEnv();
        var copy = Path.Combine(e.Backup, "kopie.db");
        new SqliteDatabaseBackup(e.DbPath).CopyTo(copy);
        using (var c = new SqliteConnection($"Data Source={e.DbPath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 150) " +
                              "INSERT INTO AuditLog (WhenUtc, Who, Action, Details) SELECT '2026-10-29 09:00:00', 'test', 'extra', '' FROM n";
            cmd.ExecuteNonQuery();
        }
        Assert.Equal(string.Format(BackupTexts.CheckRows, "AuditLog", 0, 150), new SqliteDatabaseBackup(e.DbPath).Verify(copy));
    }

    [Fact]
    public async Task A_half_copy_never_stays_under_the_real_name()
    {
        using var e = new BackupEnv();
        e.Copier.AfterCopy = path => { using var f = new FileStream(path, FileMode.Open); f.SetLength(f.Length / 2); };

        var r = await e.Service.RunAsync("systeem");

        Assert.Equal(BackupRunStatus.Failed, r.Status);
        Assert.StartsWith("De controle van de kopie is mislukt: ", r.Reason);
        Assert.Empty(e.BackupNames());
        var status = await e.Settings.GetStatusAsync();
        Assert.False(status.LastOk);
        Assert.Null(status.LastSuccessUtc);
        Assert.Equal(r.Reason, status.LastReason);
    }

    [Fact]
    public async Task Too_little_free_space_starts_nothing_and_says_so()
    {
        using var e = new BackupEnv { Disk = { Free = 20L * 1024 * 1024 } };

        var r = await e.Service.RunAsync("systeem");

        Assert.Equal(BackupRunStatus.Failed, r.Status);
        Assert.Contains("Te weinig vrije schijfruimte", r.Reason);
        Assert.Contains("20 MB vrij, minstens 50 MB nodig", r.Reason);
        Assert.Equal(0, e.Copier.Copies);
        Assert.Empty(e.BackupNames());
    }

    [Fact]
    public async Task Unknown_free_space_does_not_stop_the_backup()
    {
        using var e = new BackupEnv { Disk = { Free = null } };
        Assert.Equal(BackupRunStatus.Ok, (await e.Service.RunAsync("systeem")).Status);
    }

    [Fact]
    public async Task No_write_rights_during_the_copy_gives_a_clear_message_and_leaves_nothing()
    {
        using var e = new BackupEnv();
        e.Copier.Throw = new UnauthorizedAccessException("Toegang geweigerd");

        var r = await e.Service.RunAsync("systeem");

        Assert.Equal(BackupRunStatus.Failed, r.Status);
        Assert.Equal(BackupFailure.CannotWrite, r.Failure);
        Assert.StartsWith($"De app kan geen bestanden maken in de map {e.Backup} (account ", r.Reason);
        Assert.DoesNotContain("Toegang geweigerd", r.Reason);                               // the raw text goes to the log only
        Assert.Contains(e.Log.Lines, l => l.Level == LogLevel.Warning && l.Message.Contains("Toegang geweigerd"));
        Assert.Empty(e.BackupNames());
    }

    [Fact]
    public async Task A_backup_folder_that_cannot_be_written_gives_a_clear_message()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var e = new BackupEnv();
        var me = WindowsIdentity.GetCurrent().User!;
        var deny = new FileSystemAccessRule(me, FileSystemRights.CreateFiles | FileSystemRights.WriteData, AccessControlType.Deny);
        var folder = new DirectoryInfo(e.Backup);
        var acl = folder.GetAccessControl();
        acl.AddAccessRule(deny);
        folder.SetAccessControl(acl);
        try
        {
            var r = await e.Service.RunAsync("systeem");
            Assert.Equal(BackupRunStatus.Failed, r.Status);
            Assert.Equal(string.Format(BackupTexts.CannotWrite, e.Backup, WindowsIdentity.GetCurrent().Name), r.Reason);
            Assert.Equal(0, e.Copier.Copies);
        }
        finally
        {
            acl.RemoveAccessRule(deny);
            folder.SetAccessControl(acl);
        }
        Assert.Empty(e.BackupNames());
    }

    [Fact]
    public async Task Never_two_at_the_same_time()
    {
        using var e = new BackupEnv();
        using var release = new ManualResetEventSlim();
        e.Copier.Block = release;
        var first = e.Service.RunAsync("systeem");
        Assert.True(e.Copier.Started.Wait(TimeSpan.FromSeconds(10)));
        Assert.True(e.Service.IsRunning);

        var second = await e.Service.RunAsync("beheerder1");

        Assert.Equal(BackupRunStatus.AlreadyRunning, second.Status);
        Assert.Equal(BackupTexts.AlreadyRunning, second.Reason);
        release.Set();
        Assert.Equal(BackupRunStatus.Ok, (await first).Status);
        Assert.Equal(1, e.Copier.Copies);
        Assert.False(e.Service.IsRunning);
    }

    [Fact]
    public async Task Two_backups_in_the_same_second_both_succeed_with_the_next_free_second_in_the_name()
    {
        // Found by the load test: the second backup in the same second ("Nu back-up maken" right after
        // another one) failed, because a file with that name already existed.
        using var e = new BackupEnv();
        var first = await e.Service.RunAsync("systeem");
        var second = await e.Service.RunAsync("beheerder1");
        var third = await e.Service.RunAsync("beheerder1");

        Assert.Equal(BackupRunStatus.Ok, first.Status);
        Assert.Equal(BackupRunStatus.Ok, second.Status);
        Assert.Equal(BackupRunStatus.Ok, third.Status);
        Assert.Equal(["app-daily-20261029-100000.db", "app-daily-20261029-100001.db", "app-daily-20261029-100002.db"], e.BackupNames());
        Assert.Empty(await e.AuditAsync(AuditTexts.BackupFailedText));
    }

    [Fact]
    public async Task A_failure_gives_at_most_one_audit_line_per_day()
    {
        using var e = new BackupEnv();
        e.Copier.Throw = new IOException("schijf weg");
        await e.Service.RunAsync("systeem");
        e.Time.Now = e.Time.Now.AddHours(5);
        await e.Service.RunAsync("systeem");
        Assert.Single(await e.AuditAsync(AuditTexts.BackupFailedText));
        e.Time.Now = e.Time.Now.AddDays(1);
        await e.Service.RunAsync("systeem");
        Assert.Equal(2, (await e.AuditAsync(AuditTexts.BackupFailedText)).Count);
        Assert.Equal(BackupTexts.CopyFailed, (await e.Settings.GetStatusAsync()).LastReason);   // No raw text
    }

    [Fact]
    public async Task After_a_backup_only_old_files_with_an_exact_name_are_removed()
    {
        using var e = new BackupEnv();
        string[] old = ["app-daily-20261001-013000.db", "app-before-migration-20260901-120000.db",
            "app-before-update-20260901-120000.db", "app-before-update-20260901-120000.db-wal"];
        string[] stay = ["app-daily-20261020-013000.db", "app-before-migration-20261010-120000.db", "app-daily-20261001-013000.db.bak",
            "handkopie.db", "app-before-migration-20260901-120000.db-wal", "leesmij.txt"];
        foreach (var n in old.Concat(stay)) e.Plant(n);
        Directory.CreateDirectory(Path.Combine(e.Backup, "app-daily-20250101-013000.db"));   // a folder with such a name stays
        // the age comes from the name: an old name with a new file date goes, a new name with an old file date stays
        File.SetLastWriteTime(Path.Combine(e.Backup, "app-daily-20261020-013000.db"), new DateTime(2020, 1, 1));

        var r = await e.Service.RunAsync("systeem");

        Assert.Equal(BackupRunStatus.Ok, r.Status);
        Assert.Equal(4, r.Deleted);
        Assert.Equal(stay.Append(r.File!).Append("app-daily-20250101-013000.db").Order(StringComparer.Ordinal), e.BackupNames());
        Assert.Contains("verwijderd: 4 oude kopieën", Assert.Single(await e.AuditAsync(AuditTexts.BackupMadeText)).Details);
    }

    [Fact]
    public async Task Nothing_is_removed_when_the_backup_fails()
    {
        using var e = new BackupEnv();
        e.Plant("app-daily-20250101-013000.db");
        e.Plant("app-daily-20250102-013000.db");
        e.Copier.Throw = new IOException("schijf weg");
        await e.Service.RunAsync("systeem");
        Assert.Equal(["app-daily-20250101-013000.db", "app-daily-20250102-013000.db"], e.BackupNames());
    }

    [Fact]
    public async Task A_temporary_file_of_our_own_left_behind_is_removed_at_the_next_run()
    {
        using var e = new BackupEnv();
        e.Plant("app-daily-20261028-013000.db.tmp");
        e.Plant("iets-anders.tmp");
        var r = await e.Service.RunAsync("systeem");
        Assert.Equal(new[] { r.File!, "iets-anders.tmp" }.Order(StringComparer.Ordinal), e.BackupNames());
    }

    [Fact]
    public async Task The_list_shows_names_dates_and_sizes_of_matching_files_only()
    {
        using var e = new BackupEnv();
        e.Plant("app-before-update-20261028-120000.db");
        e.Plant("handkopie.db");
        Directory.CreateDirectory(Path.Combine(e.Backup, "sub"));
        File.WriteAllText(Path.Combine(e.Backup, "sub", "app-daily-20261029-000000.db"), "x");
        var r = await e.Service.RunAsync("systeem");

        var listing = e.Service.List();
        Assert.Null(listing.Problem);
        var list = listing.Files;

        Assert.Equal([r.File!, "app-before-update-20261028-120000.db"], list.Select(f => f.Name));
        Assert.Equal(BackupKind.Daily, list[0].Kind);
        Assert.True(list[0].SizeBytes > 0);
        Assert.Equal(4, list[1].SizeBytes);
    }

    [Fact]
    public async Task Catch_up_at_startup_only_when_needed_and_when_on()
    {
        using var e = new BackupEnv();
        Assert.Equal(BackupRunStatus.Ok, (await e.Service.CatchUpIfNeededAsync())!.Status);   // never made: catch up
        e.Time.Now = e.Time.Now.AddHours(2);
        Assert.Null(await e.Service.CatchUpIfNeededAsync());                                  // made 2 hours ago
        e.Time.Now = e.Time.Now.AddDays(1);
        Assert.NotNull(await e.Service.CatchUpIfNeededAsync());                               // older than 24 hours

        using var off = new BackupEnv(new BackupOptions { Enabled = false });
        Assert.Null(await off.Service.CatchUpIfNeededAsync());
        Assert.Empty(off.BackupNames());
    }

    // Retries: a failed automatic backup is tried again up to three times, an hour apart; only then the audit line.
    [Fact]
    public async Task A_failed_planned_backup_is_tried_three_more_times_an_hour_apart_and_only_then_audited()
    {
        using var e = new BackupEnv();
        e.Copier.Throw = new IOException("schijf weg");
        var start = e.Time.Now;

        Assert.Equal(BackupRunStatus.Failed, (await e.Service.RunPlannedAsync()).Status);
        var status = await e.Settings.GetStatusAsync();
        Assert.Equal(0, status.RetriesDone);
        Assert.Equal(start.UtcDateTime.AddHours(1), status.NextRetryUtc);
        Assert.Empty(await e.AuditAsync(AuditTexts.BackupFailedText));

        e.Time.Now = start.AddMinutes(59);
        Assert.Null(await e.Service.RetryIfDueAsync());                                   // not yet
        for (var retry = 1; retry <= 3; retry++)
        {
            e.Time.Now = start.AddHours(retry);
            Assert.Equal(BackupRunStatus.Failed, (await e.Service.RetryIfDueAsync())!.Status);
            status = await e.Settings.GetStatusAsync();
            Assert.Equal(retry, status.RetriesDone);
            if (retry < 3) Assert.Empty(await e.AuditAsync(AuditTexts.BackupFailedText));
        }
        Assert.Null(status.NextRetryUtc);
        Assert.Equal(4, e.Copier.Copies);
        var line = Assert.Single(await e.AuditAsync(AuditTexts.BackupFailedText));
        Assert.Equal(AuditWho.System, line.Who);
        Assert.Contains(BackupTexts.CopyFailed, line.Details);   // No raw text
        Assert.Contains("na 4 pogingen", line.Details);

        e.Time.Now = start.AddHours(5);
        Assert.Null(await e.Service.RetryIfDueAsync());                                   // used up
        Assert.Equal(4, e.Copier.Copies);
        Assert.Empty(e.BackupNames());
    }

    [Fact]
    public async Task A_successful_retry_ends_the_series_without_a_failure_line()
    {
        using var e = new BackupEnv();
        e.Copier.Throw = new IOException("schijf weg");
        await e.Service.RunPlannedAsync();
        e.Copier.Throw = null;
        e.Time.Now = e.Time.Now.AddHours(1);

        Assert.Equal(BackupRunStatus.Ok, (await e.Service.RetryIfDueAsync())!.Status);

        var status = await e.Settings.GetStatusAsync();
        Assert.True(status.LastOk);
        Assert.Null(status.NextRetryUtc);
        Assert.Equal(0, status.RetriesDone);
        Assert.Empty(await e.AuditAsync(AuditTexts.BackupFailedText));
        Assert.Single(await e.AuditAsync(AuditTexts.BackupMadeText));
        Assert.Null(await e.Service.RetryIfDueAsync());
    }

    [Fact]
    public async Task A_retry_never_runs_next_to_make_a_backup_now_and_waits_for_it()
    {
        using var e = new BackupEnv();
        e.Copier.Throw = new IOException("schijf weg");
        await e.Service.RunPlannedAsync();
        e.Copier.Throw = null;
        e.Time.Now = e.Time.Now.AddHours(1);

        using var release = new ManualResetEventSlim();
        e.Copier.Block = release;
        e.Copier.Started.Reset();
        var now = e.Service.RunAsync("beheerder1");
        Assert.True(e.Copier.Started.Wait(TimeSpan.FromSeconds(10)));
        Assert.Equal(BackupRunStatus.AlreadyRunning, (await e.Service.RetryIfDueAsync())!.Status);
        Assert.NotNull((await e.Settings.GetStatusAsync()).NextRetryUtc);                // still waiting
        release.Set();
        Assert.Equal(BackupRunStatus.Ok, (await now).Status);

        // The backup of the admin succeeded: no retry is needed any more.
        Assert.Null(await e.Service.RetryIfDueAsync());
        Assert.Equal(2, e.Copier.Copies);
    }

    [Fact]
    public async Task A_failed_make_a_backup_now_is_not_retried_and_audited_at_once()
    {
        using var e = new BackupEnv();
        e.Copier.Throw = new IOException("schijf weg");
        await e.Service.RunAsync("beheerder1");
        Assert.Null((await e.Settings.GetStatusAsync()).NextRetryUtc);
        Assert.Equal("beheerder1", Assert.Single(await e.AuditAsync(AuditTexts.BackupFailedText)).Who);
        e.Time.Now = e.Time.Now.AddHours(1);
        Assert.Null(await e.Service.RetryIfDueAsync());
    }

    [Fact]
    public async Task No_retry_into_the_next_planned_backup()
    {
        // The planned time is 10:30 local (09:30 UTC); a failure at 09:00 UTC leaves no room for a retry an hour later.
        using var e = new BackupEnv(new BackupOptions { Time = "10:30" });
        e.Copier.Throw = new IOException("schijf weg");
        await e.Service.RunPlannedAsync();
        Assert.Null((await e.Settings.GetStatusAsync()).NextRetryUtc);
        Assert.Single(await e.AuditAsync(AuditTexts.BackupFailedText));                      // reported at once
    }

    [Fact]
    public async Task A_planned_backup_starts_a_new_series_and_a_lapsed_retry_does_not_run()
    {
        using var e = new BackupEnv();
        e.Copier.Throw = new IOException("schijf weg");
        await e.Service.RunPlannedAsync();
        // The app was off for a day: tomorrow's planned moment (00:30 UTC) has passed, so the old retry lapses.
        e.Time.Now = new DateTimeOffset(2026, 10, 30, 8, 0, 0, TimeSpan.Zero);
        Assert.Null(await e.Service.RetryIfDueAsync());
        Assert.Equal(1, e.Copier.Copies);
        // The catch-up is a new series: retry count back to 0, a new retry an hour later.
        Assert.Equal(BackupRunStatus.Failed, (await e.Service.CatchUpIfNeededAsync())!.Status);
        var status = await e.Settings.GetStatusAsync();
        Assert.Equal(0, status.RetriesDone);
        Assert.Equal(e.Time.Now.UtcDateTime.AddHours(1), status.NextRetryUtc);
    }

    [Fact]
    public async Task No_catch_up_at_startup_while_a_retry_is_waiting()
    {
        using var e = new BackupEnv();
        e.Copier.Throw = new IOException("schijf weg");
        await e.Service.RunPlannedAsync();
        e.Time.Now = e.Time.Now.AddMinutes(10);                                           // the app restarted
        Assert.Null(await e.Service.CatchUpIfNeededAsync());
        Assert.Equal(1, e.Copier.Copies);
        e.Time.Now = e.Time.Now.AddMinutes(50);
        Assert.NotNull(await e.Service.RetryIfDueAsync());
        Assert.Equal(2, e.Copier.Copies);
    }

    [Fact]
    public async Task A_switched_off_backup_does_no_retries()
    {
        using var e = new BackupEnv();
        e.Copier.Throw = new IOException("schijf weg");
        await e.Service.RunPlannedAsync();
        var o = await e.Settings.GetAsync();
        o.Enabled = false;
        await e.Settings.SaveAsync(o, "beheerder1");
        e.Time.Now = e.Time.Now.AddHours(1);
        Assert.Null(await e.Service.RetryIfDueAsync());
        Assert.Equal(1, e.Copier.Copies);
    }

    // A folder backup that cannot be read (icacls /deny with (W) or (RD)) must not make the list throw and the
    // whole block fail with a 500: the list is empty with a reason, and the rest keeps working.
    [Fact]
    public async Task A_folder_that_cannot_be_read_gives_an_empty_list_with_the_reason_and_the_backup_still_works()
    {
        var folder = new FakeFolder();
        using var e = new BackupEnv(folder: folder);
        e.Plant("app-daily-20261001-013000.db");                                           // old: would be cleaned up
        folder.ReadError = new UnauthorizedAccessException($"Access to the path '{e.Backup}' is denied.");

        var listing = e.Service.List();
        Assert.Empty(listing.Files);
        Assert.Equal(string.Format(BackupTexts.CannotRead, e.Backup, WriteCheck.CurrentAccount()), listing.Problem);
        Assert.DoesNotContain("Access to the path", listing.Problem);
        Assert.Contains(e.Log.Lines, l => l.Level == LogLevel.Warning && l.Message.Contains("Access to the path"));

        var r = await e.Service.RunAsync("beheerder1");
        Assert.Equal(BackupRunStatus.Ok, r.Status);
        Assert.Equal(BackupTexts.CleanupSkipped, r.Note);
        Assert.Equal(0, r.Deleted);
        Assert.Contains("app-daily-20261001-013000.db", e.BackupNames());                  // nothing cleaned up
        Assert.Contains(r.File!, e.BackupNames());
        var line = Assert.Single(await e.AuditAsync(AuditTexts.BackupMadeText));
        Assert.EndsWith(BackupTexts.AuditCleanupSkipped, line.Details);
        Assert.True((await e.Settings.GetStatusAsync()).LastOk);
    }

    [Fact]
    public async Task A_folder_that_cannot_be_written_fails_with_the_dutch_sentence_only()
    {
        var folder = new FakeFolder { WriteError = $"Access to the path '{Path.GetTempPath()}.write-test-0123.tmp' is denied." };
        using var e = new BackupEnv(folder: folder);

        var r = await e.Service.RunAsync("beheerder1");

        Assert.Equal(BackupRunStatus.Failed, r.Status);
        Assert.Equal(BackupFailure.CannotWrite, r.Failure);
        Assert.Equal(string.Format(BackupTexts.CannotWrite, e.Backup, WriteCheck.CurrentAccount()), r.Reason);
        Assert.DoesNotContain(".write-test", r.Reason);
        Assert.Equal(r.Reason, (await e.Settings.GetStatusAsync()).LastReason);
        Assert.Equal(r.Reason, Assert.Single(await e.AuditAsync(AuditTexts.BackupFailedText)).Details);
        Assert.Contains(e.Log.Lines, l => l.Level == LogLevel.Warning && l.Message.Contains(".write-test-0123.tmp"));
        Assert.Equal(0, e.Copier.Copies);
        Assert.Null(e.Service.List().Problem);                                              // reading still works
    }

    /// <summary>
    /// The raw text of Windows (an exception message) never in
    /// LastReason or the audit line, only a fixed sentence; the raw text goes to the log.
    /// </summary>
    [Fact]
    public async Task An_unexpected_error_and_a_failed_copy_store_only_a_fixed_sentence()
    {
        var folder = new FakeFolder();
        using var e = new BackupEnv(folder: folder);
        folder.ReadError = new InvalidOperationException(@"ruwe tekst van Windows met C:\geheim\pad");
        var unexpected = await e.Service.RunAsync("systeem");
        Assert.Equal(BackupTexts.Unexpected, unexpected.Reason);
        Assert.Equal(BackupTexts.Unexpected, (await e.Settings.GetStatusAsync()).LastReason);
        folder.ReadError = null;

        e.Copier.Throw = new IOException(@"de schijf meldt fout 0x80070015 op \\server\share");
        var copy = await e.Service.RunAsync("systeem");
        Assert.Equal(BackupTexts.CopyFailed, copy.Reason);
        Assert.Equal(BackupTexts.CopyFailed, (await e.Settings.GetStatusAsync()).LastReason);
        Assert.Contains(e.Log.Lines, l => l.Message.Contains("0x80070015"));

        var lines = await e.AuditAsync(AuditKeys.BackupFailed);
        Assert.NotEmpty(lines);
        Assert.All(lines, l => Assert.DoesNotContain("ruwe tekst", l.Details));
        Assert.All(lines, l => Assert.DoesNotContain("0x80070015", l.Details));
    }

    [Fact]
    public async Task Every_handled_failure_has_its_own_code()
    {
        var folder = new FakeFolder();
        using var e = new BackupEnv(folder: folder);
        e.Disk.Free = 1;
        Assert.Equal(BackupFailure.NotEnoughSpace, (await e.Service.RunAsync("systeem")).Failure);
        e.Disk.Free = null;
        e.Copier.Throw = new IOException("schijf weg");
        Assert.Equal(BackupFailure.CopyFailed, (await e.Service.RunAsync("systeem")).Failure);
        e.Copier.Throw = null;
        folder.ReadError = new InvalidOperationException("kapot");                         // not a handled kind of error
        var unexpected = await e.Service.RunAsync("systeem");
        Assert.Equal(BackupFailure.Unexpected, unexpected.Failure);
        Assert.Contains(e.Log.Lines, l => l.Level == LogLevel.Error && l.Message == BackupTexts.LogUnexpected);
        folder.ReadError = null;
        e.Copier.AfterCopy = path => File.WriteAllText(path, "geen database");
        Assert.Equal(BackupFailure.CheckFailed, (await e.Service.RunAsync("systeem")).Failure);
        e.Copier.AfterCopy = null;
        Assert.Equal(BackupFailure.None, (await e.Service.RunAsync("systeem")).Failure);
    }
}

/// <summary>
/// Real rights on a temporary folder, set with icacls (Windows only). Each case: the status
/// and the list stay usable, and "Nu back-up maken" gives a usable outcome, never an exception.
/// </summary>
public class BackupFolderRightsTests
{
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string Me => WindowsIdentity.GetCurrent().User!.Value;

    private static void Icacls(params string[] args)
    {
        var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("icacls.exe", args)
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, $"icacls {string.Join(' ', args)}: {output}");
    }

    /// <summary>Runs <paramref name="test"/> with a deny rule for the current account on the folder backup, and always removes it again.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static async Task WithDenied(BackupEnv e, string rights, Func<Task> test)
    {
        Icacls(e.Backup, "/deny", $"*{Me}:({rights})");
        try { await test(); }
        finally { Icacls(e.Backup, "/remove:d", $"*{Me}"); }
    }

    [Fact]
    public async Task Only_creating_files_denied_WD_AD_fails_clearly_and_the_list_still_works()
    {
        if (!OperatingSystem.IsWindows()) return;   // icacls and Windows rights; elsewhere FakeFolder covers it
        using var e = new BackupEnv();
        e.Plant("app-before-update-20261028-120000.db");
        await WithDenied(e, "WD,AD", async () =>
        {
            var listing = e.Service.List();
            Assert.Null(listing.Problem);
            Assert.Equal("app-before-update-20261028-120000.db", Assert.Single(listing.Files).Name);

            var r = await e.Service.RunAsync("beheerder1");
            Assert.Equal(BackupRunStatus.Failed, r.Status);
            Assert.Equal(BackupFailure.CannotWrite, r.Failure);
            Assert.Equal(string.Format(BackupTexts.CannotWrite, e.Backup, WriteCheck.CurrentAccount()), r.Reason);
            Assert.DoesNotContain(".write-test", r.Reason);
            var status = await e.Settings.GetStatusAsync();
            Assert.False(status.LastOk);
            Assert.Equal(r.Reason, status.LastReason);
        });
        Assert.Equal(["app-before-update-20261028-120000.db"], e.BackupNames());
    }

    [Fact]
    public async Task Reading_the_folder_denied_RD_gives_an_empty_list_with_the_reason_and_the_backup_is_made()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var e = new BackupEnv();
        e.Plant("app-daily-20261001-013000.db");
        BackupRunResult? r = null;
        await WithDenied(e, "RD", async () =>
        {
            var listing = e.Service.List();
            Assert.Empty(listing.Files);
            Assert.Equal(string.Format(BackupTexts.CannotRead, e.Backup, WriteCheck.CurrentAccount()), listing.Problem);

            r = await e.Service.RunAsync("beheerder1");
            Assert.Equal(BackupRunStatus.Ok, r.Status);
            Assert.Equal(BackupTexts.CleanupSkipped, r.Note);
            Assert.True((await e.Settings.GetStatusAsync()).LastOk);
        });
        Assert.Contains(r!.File!, e.BackupNames());
        Assert.Contains("app-daily-20261001-013000.db", e.BackupNames());                  // not cleaned up
    }

    [Fact]
    public async Task Write_denied_W_as_in_the_lab_also_blocks_reading_and_still_gives_usable_answers()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var e = new BackupEnv();
        await WithDenied(e, "W", async () =>
        {
            // (W) holds the general rights SYNCHRONIZE and READ_CONTROL, which every opening of the folder asks for.
            Assert.NotNull(e.Service.List().Problem);
            var r = await e.Service.RunAsync("beheerder1");
            Assert.Equal(BackupRunStatus.Failed, r.Status);
            Assert.Equal(BackupFailure.CannotWrite, r.Failure);
            Assert.DoesNotContain(".write-test", r.Reason);
        });
        Assert.Empty(e.BackupNames());
    }
}

public class BackupSettingsTests
{
    [Fact]
    public async Task Saving_checks_the_values_and_writes_old_and_new_in_the_audit_log()
    {
        using var e = new BackupEnv();
        var bad = await e.Settings.SaveAsync(new BackupOptions { Time = "25:00", DailyRetentionDays = 0 }, "beheerder1");
        Assert.False(bad.Ok);
        Assert.Equal(2, bad.Errors.Count);
        Assert.Empty(await e.AuditAsync(AuditTexts.BackupSettingsText));

        var ok = await e.Settings.SaveAsync(new BackupOptions { Enabled = false, Time = " 03:15 ", DailyRetentionDays = 7, CopyRetentionDays = 60 }, "beheerder1");

        Assert.True(ok.Ok);
        var line = Assert.Single(await e.AuditAsync(AuditTexts.BackupSettingsText));
        Assert.Equal("beheerder1", line.Who);
        Assert.Equal("dagelijkse back-up: aan → uit; tijdstip: 01:30 → 03:15; bewaartermijn dagelijkse back-ups: 14 → 7 dagen; " +
                     "bewaartermijn kopieën vóór migratie en update: 30 → 60 dagen", line.Details);
        var stored = await e.Settings.GetAsync();
        Assert.Equal("03:15", stored.Time);
        Assert.False(stored.Enabled);
        Assert.True(await e.Signal.WaitAsync(TimeSpan.Zero, default));   // the task is woken: direct effect

        Assert.Equal(BackupTexts.NoChanges, (await e.Settings.SaveAsync(stored, "beheerder1")).Changes);
        Assert.Single(await e.AuditAsync(AuditTexts.BackupSettingsText));
    }

    [Fact]
    public void The_initial_value_is_off_only_in_development()
    {
        Assert.True(BackupSettings.InitialFor(development: false).Enabled);
        Assert.False(BackupSettings.InitialFor(development: true).Enabled);
    }
}

public class BackupWorkerTests
{
    [Fact]
    public async Task The_task_catches_up_after_the_start_and_then_runs_at_the_planned_moment()
    {
        using var e = new BackupEnv();
        using var worker = new BackupWorker(e.Service, e.Signal, e.Time, NullLogger<BackupWorker>.Instance, TimeSpan.Zero, TimeSpan.FromMilliseconds(20));
        await worker.StartAsync(default);
        try
        {
            await Until(async () => (await e.Settings.GetStatusAsync()).LastOk);
            Assert.Single(e.BackupNames());

            // A new time a few minutes ahead applies at once; nothing happens before it.
            var o = await e.Settings.GetAsync();
            o.Time = "10:05";   // 09:05 UTC
            Assert.True((await e.Settings.SaveAsync(o, "beheerder1")).Ok);
            await Task.Delay(200);
            e.Time.Now = new DateTimeOffset(2026, 10, 29, 9, 4, 0, TimeSpan.Zero);
            await Task.Delay(200);
            Assert.Single(e.BackupNames());
            e.Time.Now = new DateTimeOffset(2026, 10, 29, 9, 5, 0, TimeSpan.Zero);
            await Until(() => Task.FromResult(e.BackupNames().Length == 2));
            await Task.Delay(200);
            Assert.Equal(2, e.BackupNames().Length);   // once, not on every round
        }
        finally { await worker.StopAsync(default); }
    }

    [Fact]
    public async Task The_task_tries_a_failed_backup_again_an_hour_later()
    {
        using var e = new BackupEnv();
        e.Copier.Throw = new IOException("schijf weg");
        using var worker = new BackupWorker(e.Service, e.Signal, e.Time, NullLogger<BackupWorker>.Instance, TimeSpan.Zero, TimeSpan.FromMilliseconds(20));
        await worker.StartAsync(default);
        try
        {
            await Until(async () => (await e.Settings.GetStatusAsync()).NextRetryUtc is not null);   // the catch-up failed
            await Task.Delay(200);
            Assert.Equal(1, e.Copier.Copies);                                              // no retry before the hour
            e.Copier.Throw = null;
            e.Time.Now = e.Time.Now.AddHours(1);
            await Until(async () => (await e.Settings.GetStatusAsync()).LastOk);
            await Task.Delay(200);
            Assert.Equal(2, e.Copier.Copies);
            Assert.Single(e.BackupNames());
            Assert.Empty(await e.AuditAsync(AuditTexts.BackupFailedText));
        }
        finally { await worker.StopAsync(default); }
    }

    [Fact]
    public async Task A_planned_backup_that_finds_another_one_running_is_not_skipped()
    {
        using var e = new BackupEnv(new BackupOptions { Time = "10:05" });                  // 09:05 UTC
        e.Time.Now = new DateTimeOffset(2026, 10, 29, 9, 4, 0, TimeSpan.Zero);
        // A recent successful backup, so there is no catch-up.
        Assert.Equal(BackupRunStatus.Ok, (await e.Service.RunAsync("beheerder1")).Status);
        using var worker = new BackupWorker(e.Service, e.Signal, e.Time, NullLogger<BackupWorker>.Instance, TimeSpan.Zero, TimeSpan.FromMilliseconds(20));
        await worker.StartAsync(default);
        try
        {
            await Task.Delay(100);
            using var release = new ManualResetEventSlim();
            e.Copier.Block = release;
            e.Copier.Started.Reset();
            var now = e.Service.RunAsync("beheerder2");                                    // "Nu back-up maken" is busy
            Assert.True(e.Copier.Started.Wait(TimeSpan.FromSeconds(10)));
            e.Time.Now = new DateTimeOffset(2026, 10, 29, 9, 5, 30, TimeSpan.Zero);          // the planned moment comes
            await Task.Delay(200);
            Assert.Equal(2, e.Copier.Copies);                                              // no second copy next to it
            e.Copier.Block = null;
            release.Set();
            await now;
            await Until(() => Task.FromResult(e.Copier.Copies == 3));                      // the planned one follows
            await Task.Delay(200);
            Assert.Equal(3, e.Copier.Copies);
        }
        finally { await worker.StopAsync(default); }
    }

    [Fact]
    public async Task Switched_off_the_task_makes_nothing()
    {
        using var e = new BackupEnv(new BackupOptions { Enabled = false, Time = "10:01" });
        using var worker = new BackupWorker(e.Service, e.Signal, e.Time, NullLogger<BackupWorker>.Instance, TimeSpan.Zero, TimeSpan.FromMilliseconds(20));
        await worker.StartAsync(default);
        try
        {
            e.Time.Now = e.Time.Now.AddMinutes(5);
            await Task.Delay(300);
            Assert.Empty(e.BackupNames());
        }
        finally { await worker.StopAsync(default); }
    }

    private static async Task Until(Func<Task<bool>> condition)
    {
        for (var i = 0; i < 200; i++)
        {
            if (await condition()) return;
            await Task.Delay(50);
        }
        Assert.Fail("De taak deed niet wat verwacht werd.");
    }
}
