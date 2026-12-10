using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using DeskSlot.Core;

namespace DeskSlot.Data.Backups;

/// <summary>
/// Copying and checking the database file: the provider-specific part of the daily backup (section 5.3), so the rest
/// of the backup knows nothing about SQLite. Synchronous on purpose; the caller runs it on a worker thread.
/// </summary>
public interface IDatabaseBackup
{
    /// <summary>Full path of the database file.</summary>
    string DatabasePath { get; }
    /// <summary>Size of the database in bytes, with what is still in the WAL file.</summary>
    long SizeBytes();
    /// <summary>A consistent copy to <paramref name="targetPath"/> (which must not exist yet), while the app keeps working.</summary>
    void CopyTo(string targetPath);
    /// <summary>Null if the copy is sound and matches the database; otherwise the reason (Dutch).</summary>
    string? Verify(string copyPath);
}

/// <summary>SQLite: VACUUM INTO (like the copy before a migration), checked with integrity_check, the same tables and
/// about the same number of rows per table.</summary>
public sealed class SqliteDatabaseBackup(string databasePath, ILogger? log = null) : IDatabaseBackup
{
    /// <summary>The app keeps working during the copy, so a table may have changed a little between copy and check.</summary>
    public const int RowMargin = 100;

    public string DatabasePath { get; } = databasePath;

    public long SizeBytes()
    {
        var wal = new FileInfo(DatabasePath + "-wal");
        return new FileInfo(DatabasePath).Length + (wal.Exists ? wal.Length : 0);
    }

    public void CopyTo(string targetPath)
    {
        using var c = Open(DatabasePath, SqliteOpenMode.ReadWrite);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "VACUUM INTO $target";
        cmd.Parameters.AddWithValue("$target", targetPath);
        cmd.ExecuteNonQuery();
    }

    public string? Verify(string copyPath)
    {
        try
        {
            Dictionary<string, long> copy, original;
            using (var c = Open(copyPath, SqliteOpenMode.ReadOnly))
            {
                var check = Scalar(c, "PRAGMA integrity_check");
                if (check != "ok") return string.Format(BackupTexts.CheckIntegrity, check);
                copy = Counts(c);
            }
            using (var o = Open(DatabasePath, SqliteOpenMode.ReadWrite)) original = Counts(o);
            if (!copy.Keys.Order(StringComparer.Ordinal).SequenceEqual(original.Keys.Order(StringComparer.Ordinal))) return BackupTexts.CheckTables;
            foreach (var (table, n) in original)
                if (Math.Abs(copy[table] - n) > Math.Max(RowMargin, n / 10))
                    return string.Format(BackupTexts.CheckRows, table, copy[table], n);
            return null;
        }
        catch (SqliteException e)
        {
            log?.LogWarning(BackupTexts.LogCheckUnreadable, e.Message);
            return BackupTexts.CheckUnreadable;
        }
    }

    // ReadWrite (not ReadWriteCreate) never creates a database; no pooling, so the file is released at once for renaming or deleting.
    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());
        c.Open();
        return c;
    }

    private static string? Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToString(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static Dictionary<string, long> Counts(SqliteConnection c)
    {
        var tables = new List<string>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'";
            using var r = cmd.ExecuteReader();
            while (r.Read()) tables.Add(r.GetString(0));
        }
        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var t in tables)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM \"{t.Replace("\"", "\"\"")}\"";
            result[t] = (long)cmd.ExecuteScalar()!;
        }
        return result;
    }
}

/// <summary>Free disk space, behind an interface so the tests can make it too small.</summary>
public interface IDiskSpace
{
    /// <summary>Free bytes for this process on the drive of <paramref name="folder"/>, or null if unknown (then no check).</summary>
    long? FreeBytes(string folder);
}

public sealed class DriveDiskSpace : IDiskSpace
{
    public long? FreeBytes(string folder)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace; }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return null; }
    }
}
