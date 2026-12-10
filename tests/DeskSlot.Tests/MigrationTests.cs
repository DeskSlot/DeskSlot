using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>A database file in its own temporary folder, removed afterwards.</summary>
internal sealed class TempDatabase : IDisposable
{
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), $"deskslot-mig-{Guid.NewGuid():N}");
    public string DbPath => Path.Combine(Folder, "app.db");

    public TempDatabase() => Directory.CreateDirectory(Folder);

    public AppDbContext Context() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(new SqliteConnectionStringBuilder { DataSource = DbPath, Pooling = false }.ToString()).Options);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Folder, true); } catch (IOException) { }
    }
}

public class MigrationTests
{
    private static readonly DateTime Now = new(2026, 10, 10, 14, 30, 5);

    [Fact]
    public void Migrations_run_on_an_empty_database_and_create_the_expected_tables()
    {
        using var t = new TempDatabase();
        using (var db = t.Context())
        {
            var outcome = DatabaseMigrator.Migrate(db, Now);
            Assert.Equal(MigrationStatus.Ready, outcome.Status);
            Assert.True(outcome.CreatedNew);
            Assert.Null(outcome.BackupPath);
            Assert.Empty(db.Database.GetPendingMigrations());
        }
        var tables = Query(t.DbPath, "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'");
        foreach (var expected in new[] { "Services", "Reservations", "Holds", "Settings", "CapacityOverrides", "LocalUsers", "AuditLog", "__EFMigrationsHistory" })
            Assert.Contains(expected, tables);
        Assert.False(File.Exists(Path.Combine(t.Folder, DatabaseMigrator.BackupFolder)));
    }

    [Fact]
    public void The_model_has_no_changes_without_a_migration()
    {
        using var t = new TempDatabase();
        using var db = t.Context();
        Assert.False(db.Database.HasPendingModelChanges(),
            "Het model is gewijzigd zonder migratie. Maak er een met: dotnet ef migrations add <Naam> --project src/DeskSlot.Data --startup-project src/DeskSlot.Web");
    }

    [Fact]
    public void An_old_development_database_is_refused_and_not_changed()
    {
        using var t = new TempDatabase();
        using (var db = t.Context()) db.Database.EnsureCreated();   // as the older development versions did
        SqliteConnection.ClearAllPools();
        var before = File.ReadAllBytes(t.DbPath);
        var filesBefore = Directory.GetFileSystemEntries(t.Folder).Order().ToArray();

        using (var db = t.Context())
            Assert.Equal(MigrationStatus.OldDevelopmentDatabase, DatabaseMigrator.Migrate(db, Now).Status);
        SqliteConnection.ClearAllPools();

        Assert.Equal(before, File.ReadAllBytes(t.DbPath));
        Assert.Equal(filesBefore, Directory.GetFileSystemEntries(t.Folder).Order().ToArray());
        Assert.DoesNotContain("__EFMigrationsHistory", Query(t.DbPath, "SELECT name FROM sqlite_master WHERE type = 'table'"));
    }

    [Fact]
    public void A_backup_is_made_before_pending_migrations_and_keeps_the_data()
    {
        using var t = new TempDatabase();
        using (var db = t.Context())
        {
            // An existing database that is one migration behind (or only has the history table if there is just one).
            var all = db.Database.GetMigrations().ToList();
            db.GetService<IMigrator>().Migrate(all.Count > 1 ? all[^2] : "0");
            db.Database.ExecuteSqlRaw("CREATE TABLE IF NOT EXISTS ProofMarker (Value TEXT)");
            db.Database.ExecuteSqlRaw("INSERT INTO ProofMarker VALUES ('kept')");
        }
        using (var db = t.Context())
        {
            var outcome = DatabaseMigrator.Migrate(db, Now);
            Assert.Equal(MigrationStatus.Ready, outcome.Status);
            Assert.NotNull(outcome.BackupPath);
            Assert.Equal(Path.Combine(t.Folder, "backup", "app-before-migration-20261010-143005.db"), outcome.BackupPath);
            Assert.True(File.Exists(outcome.BackupPath));
            Assert.Equal(new[] { "kept" }, Query(outcome.BackupPath!, "SELECT Value FROM ProofMarker"));
            Assert.Empty(db.Database.GetPendingMigrations());
        }
    }

    [Fact]
    public void No_backup_without_pending_migrations()
    {
        using var t = new TempDatabase();
        using (var db = t.Context()) DatabaseMigrator.Migrate(db, Now);
        using (var db = t.Context())
        {
            var outcome = DatabaseMigrator.Migrate(db, Now.AddMinutes(1));
            Assert.Equal(MigrationStatus.Ready, outcome.Status);
            Assert.False(outcome.CreatedNew);
            Assert.Null(outcome.BackupPath);
        }
        Assert.False(Directory.Exists(Path.Combine(t.Folder, DatabaseMigrator.BackupFolder)));
    }

    // A copy made with VACUUM INTO is in rollback mode; restored as app.db, the app puts it back in WAL.
    [Fact]
    public void A_database_restored_from_a_vacuum_into_copy_starts_in_wal_mode()
    {
        using var t = new TempDatabase();
        using (var db = t.Context()) DatabaseMigrator.Migrate(db, Now);
        var copy = DatabaseMigrator.Backup(t.DbPath, Now);
        Assert.Equal(1, HeaderJournalByte(copy));                       // 1 = rollback journal, 2 = WAL
        Assert.Equal("delete", Query(copy, "PRAGMA journal_mode").Single());

        // The restore of TECHNISCHE-NASLAG 8.9: database and side files aside, the copy as app.db.
        SqliteConnection.ClearAllPools();
        foreach (var f in new[] { t.DbPath, t.DbPath + "-wal", t.DbPath + "-shm" }) File.Delete(f);
        File.Copy(copy, t.DbPath);

        using (var db = t.Context())
        {
            var outcome = DatabaseMigrator.Migrate(db, Now.AddMinutes(1));
            Assert.Equal(MigrationStatus.Ready, outcome.Status);
            Assert.Equal(JournalModeResult.Switched, outcome.JournalMode!.Result);
            Assert.Equal("delete", outcome.JournalMode.Previous);
        }
        Assert.Equal("wal", Query(t.DbPath, "PRAGMA journal_mode").Single());
        SqliteConnection.ClearAllPools();
        Assert.Equal(2, HeaderJournalByte(t.DbPath));
    }

    [Fact]
    public void A_database_already_in_wal_mode_is_left_alone()
    {
        using var t = new TempDatabase();
        using (var db = t.Context()) DatabaseMigrator.Migrate(db, Now);
        SqliteConnection.ClearAllPools();
        Assert.Equal(2, HeaderJournalByte(t.DbPath));
        var before = File.ReadAllBytes(t.DbPath);
        using (var db = t.Context())
        {
            var outcome = DatabaseMigrator.Migrate(db, Now.AddMinutes(1));
            Assert.Equal(JournalModeResult.AlreadyWal, outcome.JournalMode!.Result);
        }
        SqliteConnection.ClearAllPools();
        Assert.Equal(before, File.ReadAllBytes(t.DbPath));
    }

    [Fact]
    public void A_new_database_gets_wal_mode_from_ef_without_a_journal_check()
    {
        using var t = new TempDatabase();
        using (var db = t.Context()) Assert.Null(DatabaseMigrator.Migrate(db, Now).JournalMode);
        Assert.Equal("wal", Query(t.DbPath, "PRAGMA journal_mode").Single());
    }

    [Fact]
    public void A_database_that_cannot_be_switched_gives_a_failed_outcome_and_no_exception()
    {
        using var t = new TempDatabase();
        using (var db = t.Context()) DatabaseMigrator.Migrate(db, Now);
        var copy = DatabaseMigrator.Backup(t.DbPath, Now);
        SqliteConnection.ClearAllPools();
        File.SetAttributes(copy, FileAttributes.ReadOnly);
        try
        {
            var outcome = DatabaseMigrator.EnsureWalMode(copy);
            Assert.Equal(JournalModeResult.Failed, outcome.Result);
            Assert.False(string.IsNullOrEmpty(outcome.Error));
            Assert.Equal(1, HeaderJournalByte(copy));
            Assert.Equal(JournalModeResult.Failed, DatabaseMigrator.EnsureWalMode(Path.Combine(t.Folder, "bestaat-niet.db")).Result);
        }
        finally { File.SetAttributes(copy, FileAttributes.Normal); }
    }

    /// <summary>Byte 18 of the SQLite header: the file format for writing, 1 = rollback journal, 2 = WAL.</summary>
    private static int HeaderJournalByte(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var header = new byte[20];
        f.ReadExactly(header);
        return header[18];
    }

    private static List<string> Query(string path, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var result = new List<string>();
        while (r.Read()) result.Add(r.GetString(0));
        return result;
    }
}

public class DatabaseLocationTests
{
    private static readonly string AppFolder = Path.Combine(Path.GetTempPath(), "deskslot-app");

    [Fact]
    public void Outside_development_the_content_root_is_the_program_folder()
    {
        Assert.Equal(AppContext.BaseDirectory, DatabaseLocation.ContentRootFor("Production"));
        Assert.Equal(AppContext.BaseDirectory, DatabaseLocation.ContentRootFor(null));   // no environment set = Production
        Assert.Null(DatabaseLocation.ContentRootFor("Development"));                     // dotnet run: keep the project folder
    }

    [Fact]
    public void A_relative_path_is_anchored_to_the_content_root_not_the_working_folder()
    {
        var resolved = DatabaseLocation.FilePath(DatabaseLocation.Resolve("Data Source=data/app.db", AppFolder));
        Assert.Equal(Path.Combine(AppFolder, "data", "app.db"), resolved);
        Assert.True(Path.IsPathRooted(resolved));
        Assert.False(resolved.StartsWith(Directory.GetCurrentDirectory(), StringComparison.OrdinalIgnoreCase) && Directory.GetCurrentDirectory() != AppFolder);
    }

    [Fact]
    public void Without_a_connection_string_the_default_is_used()
    {
        Assert.Equal(Path.Combine(AppFolder, "data", "app.db"), DatabaseLocation.FilePath(DatabaseLocation.Resolve(null, AppFolder)));
    }

    [Fact]
    public void An_absolute_path_wins()
    {
        var absolute = Path.Combine(Path.GetTempPath(), "elders", "app.db");
        Assert.Equal(absolute, DatabaseLocation.FilePath(DatabaseLocation.Resolve($"Data Source={absolute}", AppFolder)));
    }
}
