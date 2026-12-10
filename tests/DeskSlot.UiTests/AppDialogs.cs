using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The dialog of the app (js/dialog.js, BE3) in the screen tests: it replaced confirm(), alert() and
/// prompt(), so a test answers it by clicking a button in it instead of handling page.Dialog.
/// </summary>
internal static class AppDialogs
{
    public const string Open = "dialog.app-dialog[open]";

    /// <summary>
    /// For tests that used to accept every browser window: confirms every dialog of the app with its action button
    /// (not with a button that needs a typed text first) and remembers the texts in window.__dialogs.
    /// Add with page.AddInitScriptAsync before the page is opened.
    /// </summary>
    public const string AutoAccept = """
        (() => {
          window.__dialogs = [];
          new MutationObserver(() => {
            const d = document.querySelector("dialog.app-dialog[open]:not([data-seen])");
            if (!d) return;
            d.dataset.seen = "1";
            window.__dialogs.push(d.querySelector(".dialog-text").innerText);
            setTimeout(() => { const b = d.querySelector("[data-dialog=yes],[data-dialog=ok]"); if (b && !b.disabled) b.click(); }, 0);
          }).observe(document, { childList: true, subtree: true });
        })();
        """;

    /// <summary>The texts of the dialogs that <see cref="AutoAccept"/> confirmed.</summary>
    public static Task<string[]> SeenAsync(IPage page) => page.EvaluateAsync<string[]>("() => window.__dialogs || []");

    /// <summary>Waits for the dialog, returns its title and text, and clicks the button with this text.</summary>
    public static async Task<(string Title, string Text)> AnswerAsync(IPage page, string button)
    {
        var d = page.Locator(Open);
        await d.WaitForAsync();
        var title = await d.Locator("h2").InnerTextAsync();
        var text = await d.Locator(".dialog-text").InnerTextAsync();
        await d.GetByRole(AriaRole.Button, new() { Name = button, Exact = true }).ClickAsync();
        await page.Locator("dialog.app-dialog").WaitForAsync(new() { State = WaitForSelectorState.Detached });
        return (title, text);
    }

    /// <summary>The texts on the buttons of the open dialog, in their order.</summary>
    public static async Task<IReadOnlyList<string>> ButtonsAsync(IPage page)
    {
        // The dialog may come after an answer of the server: wait for it first.
        await page.Locator(Open).WaitForAsync();
        return await page.Locator($"{Open} .row button").AllInnerTextsAsync();
    }
}
