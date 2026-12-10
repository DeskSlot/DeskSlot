namespace DeskSlot.Data.Backups;

/// <summary>
/// Reading and the write check of the folder backup, behind an interface so the web tests can make the folder
/// unwritable or unreadable without real rights. Not provider-specific (only files and folders).
/// </summary>
public interface IBackupFolder
{
    /// <summary>Null if the app can create a file in <paramref name="folder"/>; otherwise the raw error (for the log only).</summary>
    string? WriteProblem(string folder);

    /// <summary>The names of the files directly in <paramref name="folder"/> (empty if it does not exist). Throws
    /// UnauthorizedAccessException or IOException when the folder cannot be read; the caller handles that.</summary>
    IReadOnlyList<string> FileNames(string folder);
}

public sealed class FileSystemBackupFolder : IBackupFolder
{
    public string? WriteProblem(string folder) => WriteCheck.FirstProblem([folder])?.Error;

    public IReadOnlyList<string> FileNames(string folder) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder).Select(Path.GetFileName).OfType<string>().ToList() : [];
}
