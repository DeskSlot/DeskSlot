using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>Walks through the booking flow and saves screenshots. Only runs when the app is running and
/// DESKSLOT_URL is set (e.g. http://localhost:5080). Note: it books a real (test) appointment.
/// </summary>
public class ScreenshotTests : UiTest
{
    [Fact]
    public async Task Walkthrough_from_tiles_to_confirmation_with_screenshots()
    {
        var url = Environment.GetEnvironmentVariable("DESKSLOT_URL");
        if (string.IsNullOrWhiteSpace(url)) return;

        var dir = Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(dir);

        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync();
        var page = await Ui.NewPageAsync(browser, new BrowserNewContextOptions { ViewportSize = new ViewportSize { Width = 1000, Height = 900 } });

        await page.GotoAsync(url);
        await page.WaitForSelectorAsync(".tile");
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(dir, "01-tegels.png"), FullPage = true });

        await page.Locator(".tile").First.ClickAsync();
        await page.WaitForSelectorAsync(".cal");
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(dir, "02-kalender.png"), FullPage = true });

        await page.Locator(".d.on").First.ClickAsync();
        await page.WaitForSelectorAsync(".slot");
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(dir, "03-tijdsloten.png"), FullPage = true });

        await page.Locator(".slot").First.ClickAsync();
        await page.WaitForSelectorAsync("text=Controleer je reservering");
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(dir, "04-samenvatting.png"), FullPage = true });

        await page.GetByText("Ja, boeken").ClickAsync();
        await page.WaitForSelectorAsync("text=Je afspraak is geboekt.");
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(dir, "05-bevestiging.png"), FullPage = true });
    }
}
