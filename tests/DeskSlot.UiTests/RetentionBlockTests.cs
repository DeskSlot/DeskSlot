namespace DeskSlot.UiTests;

/// <summary>
/// The block "Bewaartermijn" on the Settings tab: "Nu uitvoeren" only after "Voorbeeld", and only after a
/// confirmation; the preview shows numbers per kind. Simulated answers of the server (TimeFieldTests.OpenAsync).
/// </summary>
public class RetentionBlockTests : UiTest
{
    [Fact]
    public async Task Run_now_needs_a_preview_first_and_a_confirmation()
    {
        if (!OperatingSystem.IsWindows()) return;
        var sent = new List<(string Method, string Path, string Body)>();
        var p = await TimeFieldTests.OpenAsync("settings:retention", sent);
        var page = p.Item3;
        try
        {
            Assert.True(await page.IsDisabledAsync("[data-a=retrun]"));
            Assert.Contains("Bekijk eerst het voorbeeld.", await page.Locator("#retention-form").InnerTextAsync());

            await page.ClickAsync("[data-a=retpreview]");
            await page.WaitForSelectorAsync("text=Voorbeeld: dit zou nu worden opgeruimd");
            var text = await page.Locator("#retention-form").InnerTextAsync();
            Assert.Contains("Afspraken anonimiseren\t4", text);
            Assert.Contains("Auditregels verwijderen\t7", text);
            Assert.False(await page.IsDisabledAsync("[data-a=retrun]"));

            // Cancelling the confirmation sends nothing.
            await page.ClickAsync("[data-a=retrun]");
            Assert.Equal("Nu opschonen", (await AppDialogs.AnswerAsync(page, "Annuleren")).Title);
            await page.WaitForTimeoutAsync(200);
            Assert.DoesNotContain(sent, s => s.Path == "/api/admin/retention/run");

            await page.ClickAsync("[data-a=retrun]");
            await AppDialogs.AnswerAsync(page, "Nu opschonen");
            await page.WaitForFunctionAsync("() => document.body.innerText.includes('Het opschonen is klaar.')");
            var run = Assert.Single(sent, s => s.Path == "/api/admin/retention/run");
            Assert.Equal("POST", run.Method);
            Assert.Contains("\"confirm\":true", run.Body);
            // After a run the preview is gone: look again before the next run.
            Assert.True(await page.IsDisabledAsync("[data-a=retrun]"));
        }
        finally { await TimeFieldTests.CloseAsync(p); }
    }
}
