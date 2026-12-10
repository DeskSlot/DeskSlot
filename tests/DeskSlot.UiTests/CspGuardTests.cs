using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The shared setup itself: a page with an inline style or inline script under the enforced policy of the
/// app gives a violation, and the end of the test (UiTest.DisposeAsync) then fails with the directive in the message.
/// </summary>
public class CspGuardTests : UiTest
{
    private sealed class Probe : UiTest;

    [Fact]
    public async Task A_violation_under_the_policy_of_the_app_fails_the_test()
    {
        // A separate UiTest with its own list; afterwards this test gets its own list back.
        var mine = Ui.Current.Value;
        var probe = new Probe();
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await Ui.NewPageAsync(browser);
        await page.RouteAsync("http://deskslot.test/**", r => r.FulfillAsync(new()
        {
            Status = 200, ContentType = "text/html; charset=utf-8", Headers = Ui.Headers("text/html"),
            Body = "<!doctype html><p style=\"color:red\">x</p><script>document.title='y'</script>"
        }));
        await page.GotoAsync("http://deskslot.test/proef.html");
        await page.WaitForTimeoutAsync(300);
        Assert.NotEqual("y", await page.TitleAsync());   // the inline script was blocked
        var e = await Assert.ThrowsAsync<Xunit.Sdk.XunitException>(probe.DisposeAsync);
        Assert.Contains("style-src-attr", e.Message);
        Assert.Contains("script-src-elem", e.Message);
        Ui.Current.Value = mine;
    }
}
