using DeskSlot.Data;
using Microsoft.EntityFrameworkCore;

namespace DeskSlot.Tests;

/// <summary>The example services of a first installation: six, not active, and only in an empty database.</summary>
public class DbSeederTests
{
    [Fact]
    public void An_empty_database_gets_six_example_services_that_are_not_active()
    {
        using var env = new TestEnv();
        using (var db = env.Factory.CreateDbContext())
        {
            db.Services.RemoveRange(db.Services);
            db.SaveChanges();
            DbSeeder.Seed(db);
        }
        using var check = env.Factory.CreateDbContext();
        var services = check.Services.AsNoTracking().ToList();
        Assert.Equal(6, services.Count);
        Assert.All(services, s => Assert.False(s.Active, s.Name));
        Assert.All(services, s => Assert.Null(s.VisibleFrom));
        Assert.All(services, s => Assert.Null(s.VisibleUntil));
    }

    [Fact]
    public void A_database_with_services_gets_nothing_extra()
    {
        using var env = new TestEnv();
        using (var db = env.Factory.CreateDbContext()) DbSeeder.Seed(db);
        using var check = env.Factory.CreateDbContext();
        Assert.Single(check.Services.AsNoTracking().ToList());
    }
}
