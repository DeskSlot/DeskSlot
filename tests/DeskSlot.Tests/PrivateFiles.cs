namespace DeskSlot.Tests;

/// <summary>
/// The one list of the files and folders that stay in the private repository and never go into the public export. The
/// tests use it to skip those files (they are absent in the export), and the export script reads this list and stops when
/// its own rules differ from it. Only names: a private file is never read through this list.
/// </summary>
public static class PrivateFiles
{
    /// <summary>Single private files, relative to the repository root with forward slashes.</summary>
    public static readonly string[] Files =
    [
        "CLAUDE.md",
        "docs/GESCHIEDENIS.md",
        "docs/OPEN-PUNTEN.md",
        "docs/HERNOEMING-INVENTARIS.md",
        "docs/demo-reserveringssysteem.html",
        "tests/DeskSlot.Tests/ClaudeMdTests.cs",
        "tests/DeskSlot.Tests/ExportScriptTests.cs",
    ];

    /// <summary>The archive: frozen copies of old documents that are no longer maintained.</summary>
    public const string Archive = "docs/archief/";

    /// <summary>Private folders, with everything in them; each ends with a slash.</summary>
    public static readonly string[] Folders =
    [
        Archive,
        "tools/Export/",
    ];

    /// <summary>True for a private file or a file in a private folder (relative path, forward or back slashes).</summary>
    public static bool IsPrivate(string file)
    {
        var f = file.Replace('\\', '/');
        return Files.Contains(f, StringComparer.Ordinal) || Folders.Any(d => f.StartsWith(d, StringComparison.Ordinal));
    }
}
