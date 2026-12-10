using Microsoft.Playwright;
using DeskSlot.Core;

namespace DeskSlot.UiTests;

/// <summary>
/// Pasting from Word and Google Docs into the editor under the enforced policy, with made-up HTML in the
/// shape these programs put on the clipboard: bold, italic and underline (as tags and only as a style attribute), links
/// and lists stay, also after the cleaning of the server (RichText.Clean); a pasted image falls away. Real Word and Google
/// Docs are tested by hand.
/// </summary>
public class CspPasteTests : UiTest
{
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

    // Word (Windows desktop): b/i/u tags, spans with only a style, mso classes, conditional comments, a bullet list and
    // a numbered list (the list type comes from @list in the style block), a link and an image as data: address.
    internal const string Word = """
        <html xmlns:v="urn:schemas-microsoft-com:vml" xmlns:o="urn:schemas-microsoft-com:office:office" xmlns:w="urn:schemas-microsoft-com:office:word" xmlns="http://www.w3.org/TR/REC-html40"><head><meta http-equiv=Content-Type content="text/html; charset=utf-8"><meta name=Generator content="Microsoft Word 15"><style><!--
        p.MsoNormal{margin:0cm;font-size:11.0pt;font-family:"Calibri",sans-serif;}
        @list l0:level1{mso-level-number-format:bullet;mso-level-text:\F0B7;}
        @list l1:level1{mso-level-tab-stop:none;}
        --></style><!--[if gte mso 9]><xml><o:shapedefaults v:ext="edit" spidmax="1026" /></xml><![endif]--></head><body lang=NL style='tab-interval:35.4pt'><!--StartFragment-->
        <p class=MsoNormal><b><span style='font-size:12.0pt'>WVET</span></b> <i>WCURSIEF</i> <u>WONDER</u> <span style='font-weight:bold;mso-bidi-font-weight:normal'>WSPANVET</span> <span style='font-weight:700'>WSPAN700</span> <span style='font-style:italic'>WSPANCURSIEF</span> <span style='text-decoration:underline'>WSPANONDER</span> <span style='mso-bidi-font-weight:bold'>WNIETVET</span> <span class=MsoHyperlink><a href="https://voorbeeld.nl/word">WLINK</a></span><o:p></o:p></p>
        <p class=MsoListParagraphCxSpFirst style='text-indent:-18.0pt;mso-list:l0 level1 lfo1'><![if !supportLists]><span style='font-family:Symbol;mso-list:Ignore'>·<span style='font:7.0pt "Times New Roman"'>&nbsp;&nbsp;&nbsp; </span></span><![endif]>WOPSOM1<o:p></o:p></p>
        <p class=MsoListParagraphCxSpLast style='text-indent:-18.0pt;mso-list:l0 level1 lfo1'><![if !supportLists]><span style='font-family:Symbol;mso-list:Ignore'>·<span style='font:7.0pt "Times New Roman"'>&nbsp;&nbsp;&nbsp; </span></span><![endif]><span lang=EN-US style='mso-ansi-language:EN-US'>WOPSOM2 </span><span style='font-weight:bold'>WLIJSTVET</span><o:p></o:p></p>
        <p class=MsoNormal>tussen</p>
        <p class=MsoListParagraphCxSpFirst style='text-indent:-18.0pt;mso-list:l1 level1 lfo2'><![if !supportLists]><span style='mso-list:Ignore'>1.<span style='font:7.0pt "Times New Roman"'>&nbsp; </span></span><![endif]>WNUM1<o:p></o:p></p>
        <p class=MsoNormal><!--[if gte vml 1]><v:shape id="Afbeelding_1" style='width:10pt;height:10pt'><v:imagedata src="file:///C:/Users/x/AppData/Local/Temp/msohtmlclip1/01/clip_image001.png" o:title=""/></v:shape><![endif]--><![if !vml]><img width=10 height=10 src="data:image/png;base64,PNG" v:shapes="Afbeelding_1"><![endif]>WNAPLAATJE</p>
        <!--EndFragment--></body></html>
        """;

    // Google Docs: everything in a <b style="font-weight:normal" id="docs-internal-guid-…"> wrapper, the formatting only as
    // style attributes (font-weight:700, font-style:italic, text-decoration:underline), lists as ul/ol, an image in a span.
    internal const string GoogleDocs = """
        <meta charset="utf-8"><b style="font-weight:normal;" id="docs-internal-guid-1a2b3c4d-7fff-0000-1111-222233334444"><p dir="ltr" style="line-height:1.38;margin-top:0pt;margin-bottom:0pt;"><span style="font-size:11pt;font-family:Arial,sans-serif;color:#000000;background-color:transparent;font-weight:700;font-style:normal;font-variant:normal;text-decoration:none;vertical-align:baseline;white-space:pre-wrap;">GVET</span><span style="font-size:11pt;font-family:Arial,sans-serif;color:#000000;font-weight:400;font-style:normal;text-decoration:none;white-space:pre-wrap;"> </span><span style="font-size:11pt;font-family:Arial,sans-serif;color:#000000;font-weight:400;font-style:italic;text-decoration:none;white-space:pre-wrap;">GCURSIEF</span><span style="font-size:11pt;font-weight:400;font-style:normal;white-space:pre-wrap;"> </span><span style="font-size:11pt;font-family:Arial,sans-serif;color:#000000;font-weight:400;font-style:normal;text-decoration:underline;-webkit-text-decoration-skip:none;text-decoration-skip-ink:none;white-space:pre-wrap;">GONDER</span><span style="font-size:11pt;font-weight:400;white-space:pre-wrap;"> GGEWOON </span><a href="https://voorbeeld.nl/docs" style="text-decoration:none;"><span style="font-size:11pt;font-family:Arial,sans-serif;color:#1155cc;font-weight:400;text-decoration:underline;white-space:pre-wrap;">GLINK</span></a></p><ul style="margin-top:0;margin-bottom:0;padding-inline-start:48px;"><li dir="ltr" style="list-style-type:disc;font-size:11pt;font-family:Arial,sans-serif;color:#000000;font-weight:400;" aria-level="1"><p dir="ltr" style="line-height:1.38;margin-top:0pt;margin-bottom:0pt;" role="presentation"><span style="font-size:11pt;font-weight:400;white-space:pre-wrap;">GOPSOM1</span></p></li><li dir="ltr" style="list-style-type:disc;font-size:11pt;font-weight:400;" aria-level="1"><p dir="ltr" style="line-height:1.38;margin-top:0pt;margin-bottom:0pt;" role="presentation"><span style="font-size:11pt;font-weight:400;white-space:pre-wrap;">GOPSOM2</span></p></li></ul><ol style="margin-top:0;margin-bottom:0;padding-inline-start:48px;"><li dir="ltr" style="list-style-type:decimal;font-size:11pt;font-weight:400;" aria-level="1"><p dir="ltr" style="line-height:1.38;margin-top:0pt;margin-bottom:0pt;" role="presentation"><span style="font-size:11pt;font-weight:400;white-space:pre-wrap;">GNUM1</span></p></li></ol><p dir="ltr" style="line-height:1.38;margin-top:0pt;margin-bottom:0pt;"><span style="font-size:11pt;font-weight:400;white-space:pre-wrap;"><span style="border:none;display:inline-block;overflow:hidden;width:10px;height:10px;"><img src="data:image/png;base64,PNG" width="10" height="10" style="margin-left:0px;margin-top:0px;" /></span></span><span style="font-size:11pt;font-weight:400;white-space:pre-wrap;">GNAPLAATJE</span></p></b><br class="Apple-interchange-newline">
        """;

    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    private const string Service = """[{"id":1,"name":"Laptop","subtitle":"","icon":"laptop","description":"","instructions":"","appointmentText":"","slotMinutes":25,"visibleFrom":null,"visibleUntil":null,"changeDeadlineHours":24,"reminderDays":1,"active":true,"futureReservations":0,"showWithoutAccess":false,"access":{"allow":[],"exclude":[]},"accessSummary":""}]""";

    /// <summary>The admin page under the enforced policy (Ui.Headers), with the editor of the appointment text of a service open.</summary>
    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page, List<string> Errors)> OpenAsync()
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var page = await Ui.NewPageAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = 1300, Height = 900 } });
        var errors = new List<string>();
        page.PageError += (_, e) => { lock (errors) errors.Add(e); };
        await page.RouteAsync("http://deskslot.test/**", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            var method = route.Request.Method;
            if (path.StartsWith("/api/"))
            {
                var (status, body) = (method, path) switch
                {
                    (_, "/api/auth/me") => (200, """{"name":"Proef","role":"Admin","mustChangePassword":false,"source":"local"}"""),
                    (_, "/api/announcement") => (204, ""),
                    ("GET", "/api/admin/services") => (200, Service),
                    ("GET", "/api/desk/day") => (200, AdminFrameTests.Day),
                    ("GET", "/api/admin/access/values") => (200, "null"),
                    ("POST", "/api/admin/access/check") => (200, "null"),
                    ("GET", "/api/admin/services/1/personal") => (200, "null"),
                    _ => (200, "{}")
                };
                await route.FulfillAsync(new() { Status = status, ContentType = "application/json", Body = body });
                return;
            }
            var file = Path.Combine(root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(file)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = file.EndsWith(".js") ? "text/javascript" : file.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(file), Headers = Ui.Headers(type) });
        });
        await page.GotoAsync("http://deskslot.test/admin/index.html");
        await page.WaitForSelectorAsync("#admin-nav", new() { State = WaitForSelectorState.Attached });
        await page.EvaluateAsync("""() => act("tab", "services")""");
        await page.ClickAsync("[data-a=editsvc][data-v='1']");
        await page.ClickAsync("#tab-svc-text");
        await page.WaitForSelectorAsync("#s-appt-editor .ql-editor");
        return (pw, browser, page, errors);
    }

    private static async Task PasteAsync(IPage page, string html, bool withImageFile = false)
    {
        await page.ClickAsync("#s-appt-editor .ql-editor");
        await page.EvaluateAsync("""
            ([html, png, file]) => {
              const dt = new DataTransfer();
              if (file) dt.items.add(new File([Uint8Array.from(atob(png), c => c.charCodeAt(0))], "a.png", { type: "image/png" }));
              dt.setData("text/html", html);
              dt.setData("text/plain", "platte tekst");
              document.querySelector("#s-appt-editor .ql-editor").dispatchEvent(new ClipboardEvent("paste", { clipboardData: dt, bubbles: true, cancelable: true }));
            }
            """, new object[] { html.Replace("PNG", Png), Png, withImageFile });
        await page.WaitForTimeoutAsync(500);
    }

    private static async Task<(string Editor, string Server)> ResultAsync(IPage page)
    {
        var editor = await page.EvaluateAsync<string>("() => editorHtml('s-appt')");
        return (editor, RichText.Clean(editor));
    }

    private static void AssertKeeps(string server, string p)
    {
        foreach (var (tag, word) in new[] { ("strong", p + "VET"), ("em", p + "CURSIEF"), ("u", p + "ONDER") })
            Assert.Matches($"<{tag}>[^<]*{word}[^<]*</{tag}>", server);
    }

    [Fact]
    public async Task Word_keeps_bold_italic_underline_links_and_lists_and_drops_the_image()
    {
        var p = await OpenAsync();
        try
        {
            await PasteAsync(p.Page, Word);
            var (editor, server) = await ResultAsync(p.Page);
            AssertKeeps(server, "W");
            AssertKeeps(server, "WSPAN");
            Assert.Contains("<strong>WSPAN700</strong>", server);
            Assert.Contains("<strong>WLIJSTVET</strong>", server);
            Assert.DoesNotMatch("<strong>[^<]*WNIETVET", server);   // mso-bidi-font-weight is not font-weight
            Assert.Matches("<a [^>]*href=\"https://voorbeeld.nl/word\"[^>]*>WLINK</a>", server);
            Assert.Matches(@"<ul><li>WOPSOM1</li><li>WOPSOM2\s*<strong>WLIJSTVET</strong></li></ul>", server);
            Assert.Matches("<ol><li>WNUM1</li></ol>", server);
            Assert.Contains("WNAPLAATJE", server);
            Assert.DoesNotContain("<img", editor);
            Assert.DoesNotContain("data:", editor);
            Assert.DoesNotContain("mso", editor, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("style=", server);
            // The list code of Quill for Word copies a list item with innerHTML into the page; the browser blocks the
            // inline style in it (style-src-attr). That is expected and harmless: the text and the list stay.
            Assert.All(Ui.TakeViolations(), v => Assert.StartsWith("style-src-attr | geblokkeerd inline", v));
            Assert.Empty(p.Errors);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }

    /// <summary>A pasted http:// link becomes text at once with a note under the editor; an https://
    /// link stays a link. No CSP violation.</summary>
    [Fact]
    public async Task A_pasted_http_link_becomes_text_with_a_note_and_an_https_link_stays()
    {
        var p = await OpenAsync();
        try
        {
            Assert.True(await p.Page.IsHiddenAsync("#s-appt-linknote"));
            await PasteAsync(p.Page, """<p>Zie <a href="http://voorbeeld.nl/oud">HTTPLINK</a> en <a href="https://voorbeeld.nl/nieuw"><b>HTTPSLINK</b></a>.</p>""");
            var (editor, server) = await ResultAsync(p.Page);
            Assert.Contains("HTTPLINK", editor);
            Assert.DoesNotContain("http://", editor);
            Assert.Matches("<a [^>]*href=\"https://voorbeeld.nl/nieuw\"[^>]*>(<strong>)?HTTPSLINK", server);
            Assert.Contains("<p>Zie HTTPLINK en ", server);
            Assert.True(await p.Page.IsVisibleAsync("#s-appt-linknote"));
            Assert.Equal("Een of meer geplakte koppelingen zijn weggehaald; de tekst is gebleven. Alleen adressen die beginnen met https:// of mailto: zijn toegestaan.",
                await p.Page.InnerTextAsync("#s-appt-linknote"));
            Assert.Equal("status", await p.Page.GetAttributeAsync("#s-appt-linknote", "role"));
            Assert.Empty(p.Errors);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }

    [Fact]
    public async Task Only_allowed_links_give_no_note()
    {
        var p = await OpenAsync();
        try
        {
            await PasteAsync(p.Page, """<p><a href="https://voorbeeld.nl/a">A</a> <a href="mailto:balie@voorbeeld.nl">B</a></p>""");
            Assert.True(await p.Page.IsHiddenAsync("#s-appt-linknote"));
            var (_, server) = await ResultAsync(p.Page);
            Assert.Contains("mailto:balie@voorbeeld.nl", server);
            Assert.Empty(p.Errors);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }

    [Fact]
    public async Task Google_Docs_keeps_bold_italic_underline_links_and_lists_and_drops_the_image()
    {
        var p = await OpenAsync();
        try
        {
            await PasteAsync(p.Page, GoogleDocs);
            var (editor, server) = await ResultAsync(p.Page);
            AssertKeeps(server, "G");
            // The wrapper <b style="font-weight:normal"> does not make everything bold.
            Assert.DoesNotMatch("<strong>[^<]*GGEWOON", server);
            Assert.DoesNotMatch("<strong>[^<]*GOPSOM", server);
            Assert.Matches("<a [^>]*href=\"https://voorbeeld.nl/docs\"[^>]*>(<u>)?GLINK(</u>)?</a>", server);
            Assert.Matches("<ul><li>GOPSOM1</li><li>GOPSOM2</li></ul>", server);
            Assert.Matches("<ol><li>GNUM1</li></ol>", server);
            Assert.Contains("GNAPLAATJE", server);
            Assert.DoesNotContain("<img", editor);
            Assert.DoesNotContain("data:", editor);
            Assert.DoesNotContain("style=", server);
            Assert.Empty(p.Errors);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }

    /// <summary>A pasted heading of another level (h1 from a website, h3 from Word) becomes h2, the
    /// level of the button Kop and the only one the server keeps, so it stays a heading after saving.</summary>
    [Fact]
    public async Task A_pasted_heading_of_any_level_becomes_h2_and_stays_after_cleaning()
    {
        var p = await OpenAsync();
        try
        {
            await PasteAsync(p.Page, "<h1>KOPEEN</h1><p>TUSSEN</p><h3>KOPDRIE</h3><h2>KOPTWEE</h2><h4><b>KOPVIER</b></h4>");
            var (editor, server) = await ResultAsync(p.Page);
            foreach (var w in new[] { "KOPEEN", "KOPDRIE", "KOPTWEE" }) Assert.Contains($"<h2>{w}</h2>", server);
            Assert.Matches("<h2>(<strong>)?KOPVIER(</strong>)?</h2>", server);
            Assert.DoesNotMatch("<h[13456]", editor);
            Assert.Contains("<p>TUSSEN</p>", server);
            Assert.Empty(p.Errors);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }

    [Fact]
    public async Task A_pasted_image_file_falls_away()
    {
        var p = await OpenAsync();
        try
        {
            await PasteAsync(p.Page, $"<p>TEKST</p><img src=\"data:image/png;base64,{Png}\">", withImageFile: true);
            var (editor, server) = await ResultAsync(p.Page);
            Assert.Contains("TEKST", server);
            Assert.DoesNotContain("<img", editor);
            Assert.DoesNotContain("data:", editor);
            Assert.Empty(p.Errors);
        }
        finally { await p.Browser.CloseAsync(); p.Pw.Dispose(); }
    }
}
