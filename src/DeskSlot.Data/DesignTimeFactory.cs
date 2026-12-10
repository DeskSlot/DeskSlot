using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DeskSlot.Data;

/// <summary>
/// Only used by dotnet ef when creating migrations, so the startup code in Program.cs does not run.
/// The connection string is a placeholder; creating a migration does not open a database.
/// </summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=design-time.db").Options);
}
