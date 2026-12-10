using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.WebTests;

/// <summary>
/// Saving the booking window on the tab "Regels en capaciteit": an empty window is refused, 1 to 6 days
/// answers 409 until the admin confirms, 7 days or more saves as before. Every test ends with the defaults again.
/// </summary>
[Collection(WebCollection.Name)]
public class BookingWindowRulesTests : IClassFixture<DevelopmentApp>
{
    private readonly DevelopmentApp _app;
    public BookingWindowRulesTests(DevelopmentApp app) => _app = app;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DevelopmentApp, Task<HttpClient>> Admins = new();
    private Task<HttpClient> Admin() => Admins.GetValue(_app, a => AdminSession.LoginAsync(a, "vensterbeheer"));

    private async Task<JsonObject> GetRules() =>
        (await (await (await Admin()).SendAsync(Limits.Request(HttpMethod.Get, "/api/admin/rules", address: AdminSession.Address))).Content.ReadFromJsonAsync<JsonObject>())!;

    private async Task<HttpResponseMessage> Put(int minDays, int maxWeeks, bool? confirm = null)
    {
        var rules = await GetRules();
        var options = rules["options"]!.AsObject();
        options["minDaysAhead"] = minDays;
        options["maxWeeksAhead"] = maxWeeks;
        var body = new JsonObject { ["options"] = options.DeepClone(), ["overrides"] = rules["overrides"]!.DeepClone() };
        if (confirm is { } c) body["confirmShortWindow"] = c;
        return await (await Admin()).SendAsync(Limits.Request(HttpMethod.Put, "/api/admin/rules", body, AdminSession.Address));
    }

    private async Task<(int Min, int Weeks)> Saved()
    {
        var o = (await GetRules())["options"]!;
        return ((int)o["minDaysAhead"]!, (int)o["maxWeeksAhead"]!);
    }

    private async Task Defaults() => Assert.Equal(HttpStatusCode.OK, (await Put(1, 9)).StatusCode);

    [Fact]
    public async Task An_empty_window_is_refused_with_both_values_and_nothing_is_saved()
    {
        await Defaults();
        var r = await Put(14, 1);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("Maximaal weken vooruit (1 week, dus 7 dagen) is korter dan Minimaal dagen vooruit (14). Er zou dan niets te boeken zijn.", await r.Content.ReadAsStringAsync());
        // Also with the confirmation: an empty window is an error, not a warning.
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(14, 1, confirm: true)).StatusCode);
        Assert.Equal((1, 9), await Saved());
    }

    [Fact]
    public async Task A_short_window_answers_409_without_confirmation_and_saves_nothing()
    {
        await Defaults();
        var r = await Put(7, 1);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var d = (await r.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("ConfirmShortWindow", (string)d["error"]!);
        Assert.Equal(1, (int)d["days"]!);
        Assert.StartsWith("Met deze waarden kunnen gebruikers maar 1 dag vooruit kiezen (", (string)d["message"]!);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(2, 1, confirm: false)).StatusCode);
        Assert.Equal((1, 9), await Saved());
    }

    [Fact]
    public async Task With_confirmation_a_short_window_is_saved()
    {
        await Defaults();
        Assert.Equal(HttpStatusCode.OK, (await Put(7, 1, confirm: true)).StatusCode);
        Assert.Equal((7, 1), await Saved());
        await Defaults();
    }

    [Theory]
    [InlineData(1, 1)]   // 7 days: no warning
    [InlineData(1, 9)]   // the defaults
    [InlineData(14, 26)]
    public async Task A_window_of_seven_days_or_more_saves_without_confirmation(int minDays, int maxWeeks)
    {
        Assert.Equal(HttpStatusCode.OK, (await Put(minDays, maxWeeks)).StatusCode);
        Assert.Equal((minDays, maxWeeks), await Saved());
        await Defaults();
    }

    [Fact]
    public async Task An_empty_window_saved_before_is_kept_and_shown_on_the_tab()
    {
        await Defaults();
        Assert.Null((string?)(await GetRules())["windowWarning"]);
        // Saved without the new check, as an older version allowed it: the value stays, the tab says the window is empty.
        var settings = _app.Services.GetRequiredService<SchedulingSettings>();
        var old = SchedulingOptions.Standard();
        old.MinDaysAhead = 14;
        old.MaxWeeksAhead = 1;
        await settings.SaveAsync(old, await settings.GetOverridesAsync(), "test");
        Assert.Equal((14, 1), await Saved());
        var warning = (string?)(await GetRules())["windowWarning"];
        Assert.NotNull(warning);
        Assert.StartsWith("Het boekingsvenster is nu leeg: geen enkele dienst is te boeken. Maximaal weken vooruit (1 week, dus 7 dagen)", warning);
        await Defaults();
        Assert.Null((string?)(await GetRules())["windowWarning"]);
    }
}
