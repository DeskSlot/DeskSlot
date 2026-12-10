using DeskSlot.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DeskSlot.WebTests;

/// <summary>An app on an empty database, without the test setting that sets the example services active.</summary>
public sealed class FreshInstallApp : AppFactory
{
    public FreshInstallApp() : base("Development") { }
    protected override bool ActiveExampleServices => false;
}

/// <summary>
/// A first installation gets six example services that are not active: no user sees a tile until an administrator
/// adapts them and sets them active, or deletes them.
/// </summary>
[Collection(WebCollection.Name)]
public class ExampleServicesTests : IClassFixture<FreshInstallApp>
{
    private readonly FreshInstallApp _app;
    public ExampleServicesTests(FreshInstallApp app) => _app = app;

    [Fact]
    public async Task A_fresh_database_has_six_example_services_that_are_not_active_and_no_tiles()
    {
        var client = _app.CreateClient();
        using (var db = _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext())
        {
            var services = await db.Services.AsNoTracking().ToListAsync();
            Assert.Equal(6, services.Count);
            Assert.All(services, s => Assert.False(s.Active, s.Name));
            Assert.All(services, s => Assert.Null(s.VisibleFrom));
        }
        Assert.Empty(await UserBooking.Tiles(client, "VERS1"));
    }
}
