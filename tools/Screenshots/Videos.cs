using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace DeskSlot.Screenshots;

/// <summary>
/// The three videos of the site: recorded with the video recording of Playwright (WebM, 1280 × 720,
/// without sound), each in a fresh app with the example data. A pointer (a dot that follows the mouse, a ring at a click
/// and a frame around the element that is next) exists only in the recording. Every step writes its moment, from which
/// the captions (WebVTT) are made. Afterwards ffmpeg of Playwright (only file and pipe, nothing over the network) encodes
/// the video again, smaller and with a known length. The clock of the browser runs from the fixed moment, so the
/// countdown of a held time moves; the pictures keep the fixed clock.
/// </summary>
public sealed class Videos(IBrowser browser, string root, string mediaDir)
{
    private const int W = 1280, H = 720;

    /// <summary>The length of each video by id, measured after encoding.</summary>
    public Dictionary<string, TimeSpan> Lengths { get; } = new();

    /// <summary>The app of the video being recorded (a fresh one per video).</summary>
    private ShowcaseApp? _app;

    public async Task RecordAllAsync()
    {
        var ffmpeg = FindFfmpeg();
        await RecordAsync(SiteContent.BookingVideo, ffmpeg, BookingAsync, signIn: null);
        await RecordAsync(SiteContent.DeskVideo, ffmpeg, DeskAsync, signIn: ShowcaseData.DeskUser);
        await RecordAsync(SiteContent.ServiceVideo, ffmpeg, ServiceAsync, signIn: ShowcaseData.AdminUser);
    }

    private delegate Task Script(Director d, string baseUrl);

    private async Task RecordAsync(SiteVideo video, string ffmpeg, Script script, string? signIn)
    {
        using var app = new ShowcaseApp(root);
        _ = app.Services;
        await ShowcaseData.SeedAsync(app.Services);
        _app = app;
        var baseUrl = app.BaseUrl;

        string? state = null;
        if (signIn != null)
        {
            // Sign in without recording; the recording starts signed in.
            await using var login = await browser.NewContextAsync(new() { ViewportSize = new() { Width = W, Height = H }, Locale = "nl-NL" });
            await CspWatch.AttachAsync(login);
            var p = await login.NewPageAsync();
            await p.GotoAsync($"{baseUrl}/admin/");
            await p.FillAsync("#u", signIn);
            await p.FillAsync("#p", ShowcaseData.Password);
            await p.ClickAsync("[data-a=login]");
            await p.WaitForSelectorAsync("#admin-nav", new() { State = WaitForSelectorState.Attached });
            state = await login.StorageStateAsync();
        }

        var rawDir = Path.Combine(Path.GetTempPath(), "deskslot-videos", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rawDir);
        // The admin is recorded at 1600 × 900 and scaled down to 1280 × 720: list and panel fit side by side.
        var (vw, vh) = signIn == null ? (W, H) : (1600, 900);
        var context = await browser.NewContextAsync(new()
        {
            ViewportSize = new() { Width = vw, Height = vh }, Locale = "nl-NL", TimezoneId = ShowcaseData.TimeZone, ColorScheme = ColorScheme.Light,
            RecordVideoDir = rawDir, RecordVideoSize = new() { Width = W, Height = H }, StorageState = state
        });
        if (signIn == null)
            await context.AddCookiesAsync(new[] { new Cookie { Name = ShowcaseUserProvider.Cookie, Value = ShowcaseData.Jan.Id, Url = baseUrl } });
        await context.AddInitScriptAsync(Pointer);
        await CspWatch.AttachAsync(context);
        var page = await context.NewPageAsync();
        var watch = Stopwatch.StartNew();
        // The clock of the browser starts at the fixed moment of the server and then runs.
        await page.Clock.InstallAsync(new() { TimeDate = ShowcaseData.Now.UtcDateTime });
        var d = new Director(page, watch, Path.Combine(mediaDir, video.Poster));
        try
        {
            await script(d, baseUrl);
        }
        catch (Exception e) when (e is TimeoutException or PlaywrightException)
        {
            throw new InvalidOperationException($"De video {video.File} is mislukt bij stap {d.Cues.Count}: {e.Message}", e);
        }
        if (d.Cues.Count != video.Steps.Count)
            throw new InvalidOperationException($"De video {video.File} heeft {d.Cues.Count} stappen, de lijst {video.Steps.Count}.");
        await context.CloseAsync();
        CspWatch.ThrowIfAny("de video " + video.File);
        var raw = await page.Video!.PathAsync();

        var target = Path.Combine(mediaDir, video.File);
        // VP9 again with a constant quality: screen content gets much smaller, and the file gets its length.
        Run(ffmpeg, $"-y -hide_banner -loglevel error -i \"{raw}\" -an -c:v libvpx-vp9 -b:v 0 -crf 40 -deadline good -cpu-used 4 -row-mt 1 \"{target}\"");
        var length = Length(ffmpeg, target);
        Lengths[video.Id] = length;
        await File.WriteAllTextAsync(Path.Combine(mediaDir, video.Captions), Vtt(video, d.Cues, length), new UTF8Encoding(false));
        try { Directory.Delete(rawDir, true); } catch (IOException) { }
        var size = new FileInfo(target).Length;
        Console.WriteLine($"Video: {video.File}  {Site.Mb(size)}  {length.TotalSeconds:0.0} s{(length < SiteContent.MinVideoLength ? "  (korter dan 30 s)" : "")}");
        if (!File.Exists(Path.Combine(mediaDir, video.Poster))) throw new InvalidOperationException($"Geen poster voor {video.File}.");
    }

    /// <summary>The captions: every step from its moment until the next one (the last until the end).</summary>
    public static string Vtt(SiteVideo video, IReadOnlyList<TimeSpan> cues, TimeSpan length)
    {
        static string T(TimeSpan t) => t.ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);
        var b = new StringBuilder("WEBVTT\n\n");
        for (var i = 0; i < cues.Count; i++)
        {
            var end = i + 1 < cues.Count ? cues[i + 1] : length;
            if (end <= cues[i]) end = cues[i] + TimeSpan.FromSeconds(1);
            b.Append($"{i + 1}\n{T(cues[i])} --> {T(end)}\n{video.Steps[i]}\n\n");
        }
        return b.ToString();
    }

    // ---------------- the three scripts ----------------

    private async Task BookingAsync(Director d, string baseUrl)
    {
        var page = d.Page;
        var stage = File.ReadAllText(Path.Combine(root, "tools", "Screenshots", "SitePages", "phone-stage.html"))
            .Replace("{{TOKENS}}", File.ReadAllText(Path.Combine(root, "site", "css", "tokens.css")))
            .Replace("{{TITLE}}", System.Net.WebUtility.HtmlEncode(SiteContent.BookingVideo.Title));
        // The stage is served from the origin of the app; the app forbids framing (X-Frame-Options and CSP), so only in
        // this recording those headers are left off the page in the frame.
        await page.RouteAsync($"{baseUrl}/__stage", r => r.FulfillAsync(new() { Status = 200, ContentType = "text/html; charset=utf-8", Body = stage }));
        await page.RouteAsync($"{baseUrl}/**", async r =>
        {
            if (r.Request.ResourceType != "document" || r.Request.Frame.ParentFrame == null) { await r.FallbackAsync(); return; }
            var response = await r.FetchAsync();
            var headers = response.Headers.Where(h => h.Key.ToLowerInvariant() is not ("x-frame-options" or "content-security-policy" or "content-security-policy-report-only"))
                .ToDictionary(h => h.Key, h => h.Value);
            await r.FulfillAsync(new() { Response = response, Headers = headers });
        });
        await page.GotoAsync($"{baseUrl}/__stage");
        var app = page.FrameLocator("#app");
        await app.Locator(".tile[data-a=svc]").First.WaitForAsync();
        await d.IdleAsync();

        await d.StepAsync(0);
        await d.PauseAsync(5000);
        await d.StepAsync(1);
        await d.ClickAsync(app.Locator(".tile[data-a=svc]").First);
        await app.Locator(".d.on").First.WaitForAsync();
        await d.IdleAsync();
        await d.PauseAsync(800);

        await d.StepAsync(2);
        await d.HoverAsync(app.Locator(".d.on").First);
        await d.PauseAsync(3000);
        await d.ClickAsync(app.Locator(".d.on").First);
        await app.Locator(".slot").First.WaitForAsync();
        await d.IdleAsync();

        await d.StepAsync(3);
        await d.PauseAsync(3200);
        await d.ClickAsync(app.Locator(".slot").Nth(2));
        await app.Locator("[data-a=yes]").WaitForAsync();
        await d.IdleAsync();

        await d.StepAsync(4);
        await d.HighlightAsync(app.Locator("#hold-left"));
        await d.PauseAsync(4500);
        await d.PosterAsync();
        await d.ClearAsync();

        await d.StepAsync(5);
        await d.ClickAsync(app.Locator("[data-a=yes]"));
        await app.Locator(".box.ok").WaitForAsync();
        // The new appointment as processed in the calendar queue, as after a booking in the pictures.
        await ShowcaseData.MarkCalendarDoneAsync(_app!.Services);
        await d.IdleAsync();
        await d.PauseAsync(5500);
    }

    private static async Task DeskAsync(Director d, string baseUrl)
    {
        var page = d.Page;
        await page.GotoAsync($"{baseUrl}/admin/");
        await page.WaitForSelectorAsync("#day-table");
        await d.IdleAsync();

        await d.StepAsync(0);
        await d.PauseAsync(1500);
        await d.ScrollToAsync(page.Locator("#day-table"));
        await d.PauseAsync(2500);

        await d.StepAsync(1);
        await d.ClickAsync(page.Locator("tr:has-text('Kees Smit') [data-a=att][data-v$='|Attended']"));
        await page.Locator("tr:has-text('Kees Smit') .day-status:has-text('Verschenen')").WaitForAsync();
        await d.IdleAsync();
        await d.HighlightAsync(page.Locator("tr:has-text('Kees Smit')"));
        await d.PauseAsync(2200);
        await d.ClearAsync();

        await d.StepAsync(2);
        await d.ClickAsync(page.Locator("tr:has-text('Lisa de Boer') [data-a=att][data-v$='|NoShow']"));
        var dialog = page.Locator("dialog[open]");
        await dialog.WaitForAsync();
        await d.PauseAsync(2000);

        await d.StepAsync(3);
        await d.ClickAsync(dialog.GetByRole(AriaRole.Button, new() { Name = "Uitnodigen", Exact = true }));
        await dialog.WaitForAsync(new() { State = WaitForSelectorState.Detached });
        await d.IdleAsync();
        await d.HighlightAsync(page.Locator("tr:has-text('Lisa de Boer')"));
        await d.PauseAsync(2500);
        await d.PosterAsync();
        await d.ClearAsync();

        await d.StepAsync(4);
        await d.ClickAsync(page.Locator("tr:has-text('Tom Visser') [data-a=daycancel]"));
        await dialog.WaitForAsync();
        await d.TypeAsync(dialog.Locator("input, textarea").First, "De monteur kan vandaag niet komen.");
        await d.PauseAsync(800);
        await d.ClickAsync(dialog.GetByRole(AriaRole.Button, new() { Name = "Afspraak annuleren", Exact = true }));
        await dialog.WaitForAsync(new() { State = WaitForSelectorState.Detached });
        await d.IdleAsync();
        await d.PauseAsync(1200);

        await d.StepAsync(5);
        await d.ScrollToAsync(page.Locator("#day-cancelled"));
        await d.HighlightAsync(page.Locator("#day-cancelled"));
        await d.PauseAsync(4000);
        await d.ClearAsync();
    }

    private static async Task ServiceAsync(Director d, string baseUrl)
    {
        var page = d.Page;
        await page.GotoAsync($"{baseUrl}/admin/");
        await page.WaitForSelectorAsync("#admin-nav");
        await d.IdleAsync();

        await d.StepAsync(0);
        await d.ClickAsync(page.Locator(".nav-item[data-v=services]"));
        await page.Locator(".nav-item[data-v=services][aria-current=page]").WaitForAsync(new() { State = WaitForSelectorState.Attached });
        await d.IdleAsync();
        await d.PauseAsync(1200);
        await d.ClickAsync(page.Locator("[data-a=newsvc]"));
        await page.Locator("#svc-panel").WaitForAsync();
        await d.IdleAsync();

        await d.StepAsync(1);
        await d.TypeAsync(page.Locator("#s-name"), "Monitor ophalen");
        await d.TypeAsync(page.Locator("#s-sub"), "Voorjaar 2027");
        await d.PauseAsync(1000);

        await d.StepAsync(2);
        await d.ClickAsync(page.Locator("label.icon-opt:has(input[value=combo])"));
        await page.Locator("#s-combo").WaitForAsync();
        await d.SelectAsync(page.Locator("#s-icon1"), "monitor");
        await d.SelectAsync(page.Locator("#s-icon2"), "pickup");
        await d.HighlightAsync(page.Locator("#s-combo-prev"));
        await d.PauseAsync(2200);
        await d.ClearAsync();

        await d.StepAsync(3);
        await d.ClickAsync(page.Locator("[data-sub='svc:access']"));
        await page.Locator("#acc-editor").WaitForAsync();
        await d.IdleAsync();
        await d.ClickAsync(page.Locator("[data-a=accaddrule][data-v=allow]"));
        await page.Locator("#acc-allow-0-0-p").WaitForAsync();
        await d.IdleAsync();
        await d.SelectAsync(page.Locator("#acc-allow-0-0-p"), "Organisatie A");
        await page.Locator(".chip:has-text('Organisatie A')").WaitForAsync();
        await d.IdleAsync();
        await d.HighlightAsync(page.Locator(".acc-rule").First);
        await d.PauseAsync(2500);
        await d.PosterAsync();
        await d.ClearAsync();

        await d.StepAsync(4);
        await d.ClickAsync(page.Locator("#svc-panel [data-a=savesvc]"));
        await page.Locator("#svc-panel").WaitForAsync(new() { State = WaitForSelectorState.Detached });
        await d.IdleAsync();
        await d.HighlightAsync(page.Locator("tr:has-text('Monitor ophalen')"));
        await d.PauseAsync(3500);
        await d.ClearAsync();
    }

    // ---------------- ffmpeg ----------------

    /// <summary>The ffmpeg of Playwright (installed once with playwright.ps1 install ffmpeg, only on the development pc).</summary>
    public static string FindFfmpeg()
    {
        var store = Environment.GetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH") is { Length: > 0 } p ? p
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ms-playwright");
        var exe = Directory.Exists(store)
            ? Directory.GetDirectories(store, "ffmpeg-*").OrderByDescending(x => x).Select(x => Path.Combine(x, "ffmpeg-win64.exe")).FirstOrDefault(File.Exists)
            : null;
        return exe ?? throw new InvalidOperationException(
            "ffmpeg van Playwright ontbreekt. Installeer het eenmalig: pwsh tools\\Screenshots\\bin\\Debug\\net10.0\\playwright.ps1 install ffmpeg");
    }

    private static string Run(string exe, string args)
    {
        var p = Process.Start(new ProcessStartInfo(exe, args) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false })!;
        var err = p.StandardError.ReadToEndAsync();
        _ = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(TimeSpan.FromMinutes(10))) { p.Kill(); throw new TimeoutException("ffmpeg duurde langer dan 10 minuten."); }
        return $"{p.ExitCode}\n{err.Result}";
    }

    /// <summary>The length from the header of the file ("Duration: 00:00:37.48").</summary>
    public static TimeSpan Length(string ffmpeg, string file)
    {
        var output = Run(ffmpeg, $"-hide_banner -i \"{file}\"");
        var m = Regex.Match(output, @"Duration: (\d+):(\d+):(\d+(?:\.\d+)?)");
        if (!m.Success) throw new InvalidOperationException($"De duur van {Path.GetFileName(file)} is niet te lezen:\n{output}");
        return TimeSpan.FromHours(int.Parse(m.Groups[1].Value)) + TimeSpan.FromMinutes(int.Parse(m.Groups[2].Value))
             + TimeSpan.FromSeconds(double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture));
    }

    // ---------------- the pointer, only in the recording ----------------

    /// <summary>
    /// A dot, a ring and a frame in the top page, drawn where the director says (also above the frame of the phone).
    /// Colours from the tokens of the page (--pri of the app, --accent of the stage); a constructed style sheet, so no
    /// inline style that the policy of the app would report.
    /// </summary>
    private const string Pointer = """
(() => {
  if (window.top !== window) return;
  const sheet = new CSSStyleSheet();
  sheet.replaceSync(`
    #ds-dot { position: fixed; left: 0; top: 0; width: 22px; height: 22px; margin: -11px 0 0 -11px; border-radius: 50%;
      background: var(--pri, var(--accent)); border: 3px solid var(--onbtn, var(--accent-fg)); opacity: .85;
      z-index: 2147483647; pointer-events: none; }
    #ds-ring { position: fixed; left: 0; top: 0; width: 60px; height: 60px; margin: -30px 0 0 -30px; border-radius: 50%;
      border: 4px solid var(--pri, var(--accent)); opacity: 0; z-index: 2147483646; pointer-events: none; }
    #ds-ring.on { animation: ds-ring .7s ease-out; }
    @keyframes ds-ring { from { opacity: .9; scale: .3; } to { opacity: 0; scale: 1.3; } }
    #ds-box { position: fixed; display: none; border: 4px solid var(--pri, var(--accent)); border-radius: 8px;
      outline: 3px solid var(--onbtn, var(--accent-fg)); z-index: 2147483645; pointer-events: none; }`);
  const el = id => {
    let x = document.getElementById(id);
    if (!x) { x = document.createElement("div"); x.id = id; x.setAttribute("aria-hidden", "true"); document.documentElement.appendChild(x); }
    if (!document.adoptedStyleSheets.includes(sheet)) document.adoptedStyleSheets = [...document.adoptedStyleSheets, sheet];
    return x;
  };
  const at = (x, px, py) => { x.style.translate = px + "px " + py + "px"; };
  window.__ds = {
    move(x, y) { at(el("ds-dot"), x, y); },
    ring(x, y) { const r = el("ds-ring"); at(r, x, y); r.classList.remove("on"); void r.offsetWidth; r.classList.add("on"); },
    box(b) { const x = el("ds-box"); x.style.left = (b.x - 6) + "px"; x.style.top = (b.y - 6) + "px";
      x.style.width = (b.width + 12) + "px"; x.style.height = (b.height + 12) + "px"; x.style.display = "block"; },
    clear() { el("ds-box").style.display = "none"; },
    hide(h) { for (const id of ["ds-dot", "ds-box", "ds-ring"]) el(id).style.visibility = h ? "hidden" : ""; }
  };
})();
""";
}

/// <summary>Moves the mouse in small steps with short pauses, draws the pointer and notes the moment of each step.</summary>
public sealed class Director(IPage page, Stopwatch watch, string posterFile)
{
    public IPage Page => page;
    public List<TimeSpan> Cues { get; } = new();
    private float _x = 640, _y = 360;

    public Task StepAsync(int index)
    {
        if (index != Cues.Count) throw new InvalidOperationException($"Stap {index} komt na stap {Cues.Count - 1}.");
        Cues.Add(watch.Elapsed);
        return Task.CompletedTask;
    }

    public Task PauseAsync(int ms) => Task.Delay(ms);

    public async Task IdleAsync()
    {
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await page.EvaluateAsync("() => window.__ds && window.__ds.move(" + _x.ToString(CultureInfo.InvariantCulture) + "," + _y.ToString(CultureInfo.InvariantCulture) + ")");
    }

    private async Task<LocatorBoundingBoxResult> BoxAsync(ILocator l)
    {
        await l.ScrollIntoViewIfNeededAsync();
        return await l.BoundingBoxAsync() ?? throw new InvalidOperationException("Het element is niet zichtbaar.");
    }

    public async Task ScrollToAsync(ILocator l)
    {
        await l.EvaluateAsync("e => e.scrollIntoView({ behavior: 'smooth', block: 'start' })");
        await Task.Delay(900);
    }

    public async Task HighlightAsync(ILocator l)
    {
        var b = await BoxAsync(l);
        await page.EvaluateAsync("b => window.__ds.box(b)", new { x = b.X, y = b.Y, width = b.Width, height = b.Height });
    }

    public Task ClearAsync() => page.EvaluateAsync("() => window.__ds.clear()");

    private async Task MoveToAsync(LocatorBoundingBoxResult b)
    {
        float tx = b.X + b.Width / 2, ty = b.Y + b.Height / 2;
        const int steps = 18;
        for (var i = 1; i <= steps; i++)
        {
            var f = i / (float)steps;
            f = f * f * (3 - 2 * f);   // ease in and out
            float x = _x + (tx - _x) * f, y = _y + (ty - _y) * f;
            await page.Mouse.MoveAsync(x, y);
            await page.EvaluateAsync($"() => window.__ds.move({x.ToString(CultureInfo.InvariantCulture)}, {y.ToString(CultureInfo.InvariantCulture)})");
            await Task.Delay(22);
        }
        _x = tx; _y = ty;
    }

    public async Task HoverAsync(ILocator l) => await MoveToAsync(await BoxAsync(l));

    public async Task ClickAsync(ILocator l)
    {
        var b = await BoxAsync(l);
        await page.EvaluateAsync("b => window.__ds.box(b)", new { x = b.X, y = b.Y, width = b.Width, height = b.Height });
        await MoveToAsync(b);
        await Task.Delay(350);
        await page.EvaluateAsync($"() => window.__ds.ring({_x.ToString(CultureInfo.InvariantCulture)}, {_y.ToString(CultureInfo.InvariantCulture)})");
        await l.ClickAsync();
        await Task.Delay(400);
        await page.EvaluateAsync("() => window.__ds && window.__ds.clear()");
        await IdleAsync();
    }

    public async Task TypeAsync(ILocator l, string text)
    {
        await ClickAsync(l);
        await l.PressSequentiallyAsync(text, new() { Delay = 75 });
        await Task.Delay(300);
    }

    public async Task SelectAsync(ILocator l, string value)
    {
        var b = await BoxAsync(l);
        await page.EvaluateAsync("b => window.__ds.box(b)", new { x = b.X, y = b.Y, width = b.Width, height = b.Height });
        await MoveToAsync(b);
        await Task.Delay(350);
        await page.EvaluateAsync($"() => window.__ds.ring({_x.ToString(CultureInfo.InvariantCulture)}, {_y.ToString(CultureInfo.InvariantCulture)})");
        await l.SelectOptionAsync(value);
        await Task.Delay(500);
        await IdleAsync();
        await ClearAsync();
    }

    /// <summary>The poster: this moment of the recording, without the pointer.</summary>
    public async Task PosterAsync()
    {
        await page.EvaluateAsync("() => window.__ds.hide(true)");
        await page.ScreenshotAsync(new() { Path = posterFile });
        await page.EvaluateAsync("() => window.__ds.hide(false)");
    }
}
