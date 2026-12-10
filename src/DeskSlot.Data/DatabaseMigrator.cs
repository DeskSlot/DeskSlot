using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace DeskSlot.Data;

public enum MigrationStatus { Ready, OldDevelopmentDatabase, BackupFailed }

public record MigrationOutcome(MigrationStatus Status, bool CreatedNew = false, string? BackupPath = null, IReadOnlyList<string>? Applied = null, string? Error = null,
    JournalModeOutcome? JournalMode = null);

public enum JournalModeResult { AlreadyWal, Switched, Failed }

/// <summary>Outcome of the check on the journal mode at startup; <paramref name="Previous"/> is the mode found, <paramref name="Error"/> the reason of a failure.</summary>
public record JournalModeOutcome(JournalModeResult Result, string? Previous = null, string? Error = null);

/// <summary>
/// Brings the database to the latest migration. Never replaces or renames a database silently:
/// a database without migration history (made by EnsureCreated in an older development version) is refused unchanged,
/// and before pending migrations are applied to an existing database a consistent copy is made with VACUUM INTO.
/// </summary>
public static class DatabaseMigrator
{
    public const string BackupFolder = "backup";

    public static MigrationOutcome Migrate(AppDbContext db, DateTime now)
    {
        var path = DatabaseLocation.FilePath(db.Database.GetConnectionString()!);
        var tables = ExistingTables(path);
        if (tables.Count > 0 && !tables.Contains("__EFMigrationsHistory"))
            return new MigrationOutcome(MigrationStatus.OldDevelopmentDatabase);
        // Before EF opens (pooled) connections: switching to WAL is easiest while nothing else has the file open.
        var journal = tables.Count > 0 ? EnsureWalMode(path) : null;

        var pending = db.Database.GetPendingMigrations().ToList();
        string? backup = null;
        if (tables.Count > 0 && pending.Count > 0)
        {
            try { backup = Backup(path, now); }
            catch (Exception e) { return new MigrationOutcome(MigrationStatus.BackupFailed, Error: e.Message); }
        }
        if (pending.Count > 0) db.Database.Migrate();
        return new MigrationOutcome(MigrationStatus.Ready, CreatedNew: tables.Count == 0, BackupPath: backup, Applied: pending, JournalMode: journal);
    }

    /// <summary>
    /// Puts an existing database in WAL mode if it is not: a copy made with VACUUM INTO (the daily
    /// backup, the copy before a migration) is in the ordinary rollback journal mode, so after a restore from such a
    /// copy reading and writing would block each other more. A database already in WAL mode is left alone. Never
    /// throws: a failure is reported in the outcome, and the app starts anyway (it also works without WAL).
    /// </summary>
    public static JournalModeOutcome EnsureWalMode(string path)
    {
        try
        {
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
            c.Open();
            var current = JournalMode(c, "PRAGMA journal_mode");
            if (current == "wal") return new JournalModeOutcome(JournalModeResult.AlreadyWal, current);
            var now = JournalMode(c, "PRAGMA journal_mode = WAL");
            return now == "wal"
                ? new JournalModeOutcome(JournalModeResult.Switched, current)
                : new JournalModeOutcome(JournalModeResult.Failed, current, $"journal_mode = {now}");
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            return new JournalModeOutcome(JournalModeResult.Failed, Error: e.Message);
        }
    }

    private static string JournalMode(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return (Convert.ToString(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) ?? "").ToLowerInvariant();
    }

    /// <summary>Consistent copy (including what is still in the WAL file) in a backup folder next to the database.</summary>
    public static string Backup(string path, DateTime now)
    {
        var folder = Path.Combine(Path.GetDirectoryName(path)!, BackupFolder);
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(path)}-before-migration-{now:yyyyMMdd-HHmmss}.db");
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "VACUUM INTO $target";
        cmd.Parameters.AddWithValue("$target", target);
        cmd.ExecuteNonQuery();
        return target;
    }

    /// <summary>Table names in an existing file, read without creating or changing anything. ReadWrite (not
    /// ReadWriteCreate) so SQLite can remove its -wal and -shm side files again on closing; only sqlite_master is read.</summary>
    private static HashSet<string> ExistingTables(string path)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (path == ":memory:" || !File.Exists(path)) return result;
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'";
        using var r = cmd.ExecuteReader();
        while (r.Read()) result.Add(r.GetString(0));
        return result;
    }
}
