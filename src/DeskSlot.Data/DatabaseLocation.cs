using Microsoft.Data.Sqlite;

namespace DeskSlot.Data;

/// <summary>
/// Decides where the database file is, so the app and the emergency commands always use the same file.
/// Development (dotnet run): relative to the project folder, as dotnet run sets it. Elsewhere: relative to the
/// program folder, whatever folder a command is started from. An absolute path always wins.
/// </summary>
public static class DatabaseLocation
{
    public const string DefaultConnectionString = "Data Source=data/app.db";

    /// <summary>Content root to use: null in Development (keep the default), otherwise the program folder.</summary>
    public static string? ContentRootFor(string? environmentName) =>
        string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase) ? null : AppContext.BaseDirectory;

    /// <summary>The connection string with an absolute Data Source, anchored to the content root if it was relative.</summary>
    public static string Resolve(string? connectionString, string contentRoot)
    {
        var csb = new SqliteConnectionStringBuilder(connectionString ?? DefaultConnectionString);
        if (csb.DataSource != ":memory:" && !string.IsNullOrEmpty(csb.DataSource))
            csb.DataSource = Path.GetFullPath(Path.IsPathRooted(csb.DataSource) ? csb.DataSource : Path.Combine(contentRoot, csb.DataSource));
        return csb.ToString();
    }

    public static string FilePath(string connectionString) => new SqliteConnectionStringBuilder(connectionString).DataSource;
}
