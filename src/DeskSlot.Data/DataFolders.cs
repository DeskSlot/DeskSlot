using System.Security.Principal;

namespace DeskSlot.Data;

/// <summary>The folders the app writes in, all derived from the database path: the data folder itself,
/// backup (copies before a migration) and keys (Data Protection keys). No setting of their own.</summary>
public sealed record DataFolders(string Data, string Backup, string Keys)
{
    public const string KeysFolder = "keys";

    public static DataFolders For(string databasePath)
    {
        var data = Path.GetDirectoryName(Path.GetFullPath(databasePath))!;
        return new DataFolders(data, Path.Combine(data, DatabaseMigrator.BackupFolder), Path.Combine(data, KeysFolder));
    }

    public IEnumerable<string> All => [Data, Backup, Keys];
}

public sealed record WriteProblem(string Folder, string Error);

/// <summary>Checks at startup that the app can write in its folders, without touching the database:
/// create the folder if needed, then create and remove a temporary file.</summary>
public static class WriteCheck
{
    public static WriteProblem? FirstProblem(IEnumerable<string> folders)
    {
        foreach (var folder in folders)
        {
            try
            {
                Directory.CreateDirectory(folder);
                var probe = Path.Combine(folder, $".write-test-{Guid.NewGuid():N}.tmp");
                using (var f = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
                    f.WriteByte(0);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException)
            {
                return new WriteProblem(folder, e.Message);
            }
        }
        return null;
    }

    /// <summary>The account the process runs as, as Windows shows it (for example IIS APPPOOL\DeskSlot).</summary>
    public static string CurrentAccount() =>
        OperatingSystem.IsWindows() ? WindowsIdentity.GetCurrent().Name : Environment.UserName;
}
