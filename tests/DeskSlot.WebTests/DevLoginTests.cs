using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>The fake user for development (/api/dev/login, cookie dev_sam) must not exist outside Development.</summary>
[Collection(WebCollection.Name)]
public class DevLoginOutsideDevelopmentTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;
    private readonly HttpClient _client;

    public DevLoginOutsideDevelopmentTests(ProductionApp app)
    {
        _app = app;
        _client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task Dev_login_does_not_exist_outside_development()
    {
        var response = await _client.GetAsync("/api/dev/login?sam=ABCD");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task A_dev_sam_cookie_gives_no_user_outside_development()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Add("Cookie", "dev_sam=ABCD");
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_booking_api_also_refuses_a_dev_sam_cookie_outside_development()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/my-reservations");
        request.Headers.Add("Cookie", "dev_sam=ABCD");
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_app_uses_the_temporary_database_of_the_test()
    {
        await _client.GetAsync("/api/organization");   // makes sure the app has started
        var factory = _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        var used = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(db.Database.GetConnectionString()).DataSource;
        Assert.Equal(Path.GetFullPath(_app.DatabasePath), Path.GetFullPath(used));
        Assert.True(File.Exists(_app.DatabasePath));
        Assert.True(Directory.Exists(Path.Combine(_app.Folder, "data", "keys")));
    }
}

/// <summary>Control: in Development the same requests do work, so the tests above can tell the difference.</summary>
[Collection(WebCollection.Name)]
public class DevLoginInDevelopmentTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    private readonly HttpClient _client;

    public DevLoginInDevelopmentTests(DevelopmentApp app)
    {
        _app = app;
        _client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task Dev_login_exists_in_development()
    {
        var response = await _client.GetAsync("/api/dev/login?sam=ABCD");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("dev_sam=ABCD", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_dev_sam_cookie_gives_the_fake_user_in_development()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Add("Cookie", "dev_sam=ABCD");
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"ABCD\"", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("user1", "USER1")]
    [InlineData("j.de-vries_2", "J.DE-VRIES_2")]
    [InlineData("abcdefghij0123456789", "ABCDEFGHIJ0123456789")]   // 20 characters, the longest user name from AD
    public async Task Dev_login_accepts_user_names_with_digits_and_stores_them_in_upper_case(string name, string stored)
    {
        var response = await _client.GetAsync("/api/dev/login?sam=" + Uri.EscapeDataString(name));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("dev_sam=" + stored + ";", StringComparison.Ordinal));

        var me = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        me.Headers.Add("Cookie", "dev_sam=" + stored);
        var body = await (await _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false }).SendAsync(me)).Content.ReadAsStringAsync();
        Assert.Contains($"\"sam\":\"{stored}\"", body);
    }

    [Theory]
    [InlineData("abcdefghij01234567890")]   // 21 characters
    [InlineData("user 1")]
    [InlineData("user1!")]
    [InlineData("user@1")]
    public async Task Dev_login_refuses_other_names(string name)
    {
        var response = await _client.GetAsync("/api/dev/login?sam=" + Uri.EscapeDataString(name));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_invalid_dev_sam_cookie_gives_the_demo_user()
    {
        var me = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        me.Headers.Add("Cookie", "dev_sam=abcdefghij01234567890");
        var body = await (await _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false }).SendAsync(me)).Content.ReadAsStringAsync();
        Assert.Contains("\"sam\":\"DEMO\"", body);
    }

    [Fact]
    public async Task Development_also_uses_the_temporary_database_of_the_test()
    {
        await _client.GetAsync("/api/organization");
        var factory = _app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        var used = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(db.Database.GetConnectionString()).DataSource;
        Assert.Equal(Path.GetFullPath(_app.DatabasePath), Path.GetFullPath(used));
    }
}
