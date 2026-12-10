using Microsoft.Playwright;

namespace DeskSlot.UiTests;

/// <summary>
/// The TOPdesk filter on the screens, in Edge with the real wwwroot files and a simulated
/// server: the tab Middelen of a service, the tab Filter with "Test een gebruiker" on the page TOPdesk, and on the
/// user page the link "Mijn apparaat staat er niet bij", the sentence without tiles and the asset ids on the summary.
/// </summary>
public class TopdeskFilterScreenTests : UiTest
{
    private const string Laptop = "00000000-0000-4000-8000-0000000000a1";
    private const string Phone = "00000000-0000-4000-8000-0000000000a3";
    private const string Services = """
        [{"id":1,"name":"Laptop vervangen","subtitle":"","icon":"laptop","description":"","instructions":"","appointmentText":"","slotMinutes":25,"visibleFrom":null,"visibleUntil":null,"changeDeadlineHours":24,"reminderDays":1,"active":true,"assetTypes":[],"showWhenCombined":false,"futureReservations":0,"showWithoutAccess":false,"access":{"allow":[],"exclude":[]},"accessSummary":""},
         {"id":2,"name":"Laptop en telefoon","subtitle":"","icon":"laptop&phone","description":"","instructions":"","appointmentText":"","slotMinutes":25,"visibleFrom":null,"visibleUntil":null,"changeDeadlineHours":24,"reminderDays":1,"active":true,"assetTypes":[{"templateId":"00000000-0000-4000-8000-0000000000a1","templateName":"Laptop","purchasedFrom":null,"purchasedUntil":"2021-12-31"},{"templateId":"00000000-0000-4000-8000-0000000000a3","templateName":"Smartphone","purchasedFrom":"2018-01-01","purchasedUntil":"2021-12-31"}],"showWhenCombined":false,"futureReservations":0,"showWithoutAccess":false,"access":{"allow":[],"exclude":[]},"accessSummary":""}]
        """;
    private const string Templates = $$"""{"ok":true,"templates":[{"id":"{{Laptop}}","name":"Laptop"},{"id":"{{Phone}}","name":"Smartphone"}]}""";
    private const string Topdesk = """
        {"address":"https://topdesk.voorbeeld.nl","loginName":"api","password":"set","configured":true,"tested":"2026-11-30 09:00","waitUntil":null,
         "filter":{"enabled":true,"showAllLink":false,"dateField":"purchase-date","yearFallback":true},"health":null,"usernameClaimMissing":true,"madeUp":false}
        """;
    private const string UserTest = """
        {"outcome":"Found","reason":null,"knownInApp":true,"filterEnabled":true,
         "assets":[{"id":"W21001","template":"Laptop","purchased":"2021-03-01","year":null},{"id":"G19002","template":"Smartphone","purchased":null,"year":2019}],
         "applied":true,"tiles":[{"name":"Laptop en telefoon","assets":["W21001","G19002"],"noAccess":false},{"name":"Monitor vervangen","assets":[],"noAccess":false}]}
        """;

    private static string Wwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot");
    }

    private sealed class Fake
    {
        public List<(string Method, string Path, string Body)> Sent { get; } = new();
        public List<string> Errors { get; } = new();
        public bool TemplatesDown { get; set; }
        public Func<string, string> TilesFor { get; set; } = _ => Ui.TileList("[]");
        public string TopdeskState { get; set; } = Topdesk;
        public string Day { get; set; } = AdminPanelTests.Day;
        public string StartPage { get; set; } = """{"title":"Afspraak maken","subtitle":"","body":""}""";
        public string AppUrl { get; set; } = "";
        public int PreviewCalls;
        public bool Started;
        // A running campaign with participants, Nieuwe deelnemers zoeken and Toevoegen.
        public bool Live;
        public string NewState = "none";
        public string? PartsBody;
        public string? CampaignsBody;
        public string? SendingBody;
        public bool EndedDeleted;
        public bool MailedToday;   // The check says mails of the campaign went today
    }

    private static async Task<(IPlaywright Pw, IBrowser Browser, IPage Page)> OpenAsync(Fake fake, string path, int width = 1500)
    {
        var root = Wwwroot();
        var pw = await Playwright.CreateAsync();
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge" });
        var context = await Ui.NewContextAsync(browser, new() { Locale = "nl-NL", ViewportSize = new() { Width = width, Height = 1000 } });
        var page = await context.NewPageAsync();
        page.PageError += (_, e) => { lock (fake.Errors) fake.Errors.Add(e); };
        await page.AddInitScriptAsync(AppDialogs.AutoAccept);
        await context.RouteAsync("http://deskslot.test/**", async route =>
        {
            var uri = new Uri(route.Request.Url);
            var p = uri.AbsolutePath;
            var method = route.Request.Method;
            if (p.StartsWith("/api/"))
            {
                lock (fake.Sent) fake.Sent.Add((method, uri.PathAndQuery, route.Request.PostData ?? ""));
                if (p == "/api/admin/campaigns/7/participants/export")
                {
                    await route.FulfillAsync(new()
                    {
                        Status = 200, ContentType = "text/csv; charset=utf-8", Body = "Naam\r\n",
                        Headers = new Dictionary<string, string> { ["Content-Disposition"] = "attachment; filename=deskslot-campagne-7-deelnemers.csv" }
                    });
                    return;
                }
                var (status, body) = (method, p) switch
                {
                    (_, "/api/auth/me") => (200, """{"name":"Proef","role":"Admin","mustChangePassword":false,"source":"local"}"""),
                    (_, "/api/announcement") => (204, ""),
                    ("GET", "/api/desk/day") => (200, fake.Day),
                    ("GET", "/api/admin/services") => (200, Services),
                    ("PUT", "/api/admin/services/1") => (200, "{}"),
                    ("GET", "/api/admin/topdesk/templates") => fake.TemplatesDown ? (200, """{"ok":false,"templates":[]}""") : (200, Templates),
                    ("GET", "/api/admin/topdesk") => (200, fake.TopdeskState),
                    ("GET", "/api/admin/campaigns") => (200, fake.CampaignsBody ?? (fake.Live ? Campaigns.Replace("\"campaigns\":[]", "\"campaigns\":[" + LiveCampaign + "]") : Campaigns)),
                    ("POST", "/api/admin/campaigns/7/participants") => (200, fake.PartsBody ?? ((route.Request.PostData ?? "").Contains("NoResponse") ? PartsNoResponse : Parts)),
                    ("POST", "/api/admin/campaigns/7/newpeople") => NewSearch(fake),
                    ("POST", "/api/admin/campaigns/7/newpeople/add") => NewAdd(fake),
                    ("POST", "/api/admin/campaigns") => (200, """{"message":"De campagne is opgeslagen.","campaign":""" + Campaign + "}"),
                    ("POST", "/api/admin/campaigns/7/preview") => (200, """{"started":true}"""),
                    ("GET", "/api/admin/campaigns/7/preview") => (200, fake.NewState == "search" ? NewFound : fake.NewState == "added" ? NewAdded : fake.Live ? """{"status":"none"}""" : fake.Started ? """{"status":"started","start":true,"pages":2,"started":1,"message":"De campagne is gestart met 1 deelnemer."}"""
                        : Interlocked.Increment(ref fake.PreviewCalls) <= 1 ? """{"status":"running","pages":3}""" : Preview),
                    ("POST", "/api/admin/campaigns/7/start") => Start(fake),
                    ("POST", "/api/admin/campaigns/7/ended/check") => (200, """{"name":"Laptops proef","allowed":true,"message":null,"people":3,"mails":4,"mailedToday":""" + (fake.MailedToday ? "true" : "false") + "}"),
                    ("POST", "/api/admin/campaigns/7/ended/delete") => EndedDelete(fake, route.Request.PostData ?? ""),
                    ("GET", "/api/admin/campaigns/7/sending") => (200, fake.SendingBody ?? (fake.Live ? SendingLive : fake.Started ? Sending : SendingConcept)),
                    ("PUT", "/api/admin/campaigns/7/texts") => (200, """{"message":"De teksten zijn opgeslagen.","campaign":""" + Campaign + "}"),
                    ("POST", "/api/admin/campaigns/7/mailpreview") => (200, """{"url":"/api/admin/calendar/preview/00000000-0000-4000-8000-000000000001","subject":"[DeskSlot] Kies een tijd voor de vervanging van: Laptop W22001 en Smartphone G21001","note":null}"""),
                    ("POST", "/api/admin/campaigns/7/testmail") => (200, """{"message":"De testmail is verstuurd."}"""),
                    ("GET", "/api/admin/settings") => (200, "{\"appUrl\":\"" + fake.AppUrl + "\"}"),
                    ("POST", "/api/admin/topdesk/test") => (200, """{"ok":true,"note":"","steps":[]}"""),
                    ("PUT", "/api/admin/topdesk/filter") => (200, "{\"changes\":\"\",\"topdesk\":" + Topdesk + "}"),
                    ("POST", "/api/admin/topdesk/usertest") => (200, UserTest),
                    ("GET", "/api/admin/access/values") => (200, "null"),
                    ("POST", "/api/admin/access/check") => (200, "null"),
                    ("GET", "/api/admin/services/1/personal") or ("GET", "/api/admin/services/2/personal") => (200, "null"),
                    ("GET", "/api/me") => (200, """{"name":"Testgebruiker","sam":"USER1","source":"dev"}"""),
                    ("GET", "/api/start-page") => (200, fake.StartPage),
                    ("GET", "/api/services") => (200, fake.TilesFor(uri.Query)),
                    ("GET", "/api/my-reservations") => (200, "[]"),
                    ("GET", "/api/availability") => (200, """{"year":2026,"month":12,"days":["2026-12-01"],"from":"2026-12-01","to":"2027-02-01","noFreeDays":false}"""),
                    ("GET", "/api/slots") => (200, """[{"startUtc":"2026-12-01T08:00:00Z","label":"09:00 – 09:25"}]"""),
                    ("POST", "/api/hold") => (200, """{"holdId":"a1b2c3d4-0000-4000-8000-000000000001","expiresUtc":"2099-12-01T08:10:00Z","nowUtc":"2099-12-01T08:00:00Z"}"""),
                    ("POST", "/api/book") => (200, """{"id":"a1b2c3d4-0000-4000-8000-000000000002","invitation":true,"assets":[{"type":"Laptop","id":"W21001"},{"type":"Smartphone","id":"G19002"}]}"""),
                    _ => (200, "{}")
                };
                await route.FulfillAsync(new() { Status = status, ContentType = "application/json", Body = body });
                return;
            }
            var f = p == "/" ? Path.Combine(root, "index.html") : Path.Combine(root, p.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(f)) { await route.FulfillAsync(new() { Status = 404 }); return; }
            var type = f.EndsWith(".js") ? "text/javascript" : f.EndsWith(".css") ? "text/css" : "text/html";
            await route.FulfillAsync(new() { Status = 200, ContentType = type + "; charset=utf-8", BodyBytes = await File.ReadAllBytesAsync(f), Headers = Ui.Headers(type) });
        });
        await page.GotoAsync("http://deskslot.test" + path);
        if (path.StartsWith("/admin"))
        {
            try { await page.WaitForSelectorAsync("#admin-nav", new() { State = WaitForSelectorState.Attached, Timeout = 10000 }); }
            catch (TimeoutException) { throw new TimeoutException("admin.js: " + string.Join(" | ", fake.Errors)); }
            await page.WaitForFunctionAsync("() => !!window.Quill");
        }
        return (pw, browser, page);
    }

    private static async Task CloseAsync((IPlaywright Pw, IBrowser Browser, IPage) p)
    {
        await p.Browser.CloseAsync();
        p.Pw.Dispose();
    }

    private static async Task GoAsync(IPage page, string id)
    {
        await page.EvaluateAsync("id => act('tab', id)", id);
        await page.WaitForSelectorAsync($".nav-item[data-v={id}][aria-current=page]", new() { State = WaitForSelectorState.Attached });
    }

    [Fact]
    public async Task The_tab_Middelen_adds_a_Soort_and_saves_it_with_the_service()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, "/admin/index.html");
        try
        {
            var page = p.Page;
            await GoAsync(page, "services");
            // The column Middelen in the list.
            Assert.Contains("Laptop + Smartphone", await page.InnerTextAsync("table"));
            await page.ClickAsync("[data-a=editsvc][data-v='1']");
            await page.ClickAsync("#svc-form [role=tab]:has-text('Middelen')");
            Assert.True(await page.IsVisibleAsync("#s-assets-none"));
            await page.ClickAsync("[data-a=svcassetadd]");
            Assert.Equal("s-at-0", await page.EvaluateAsync<string>("() => document.activeElement.id"));
            await page.SelectOptionAsync("#s-at-0", Laptop);
            await page.FillAsync("#s-au-0", "2022-12-31");
            await page.CheckAsync("#s-combined");
            var response = page.WaitForRequestAsync(r => r.Method == "PUT" && r.Url.EndsWith("/api/admin/services/1"));
            await page.ClickAsync("[data-a=savesvc]");
            var body = (await response).PostData!;
            Assert.Contains($"\"templateId\":\"{Laptop}\"", body);
            Assert.Contains("\"templateName\":\"Laptop\"", body);
            Assert.Contains("\"purchasedUntil\":\"2022-12-31\"", body);
            Assert.Contains("\"showWhenCombined\":true", body);
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    private const string Campaign = """{"id":7,"name":"Laptops proef","status":"Concept","startDate":"2026-12-01","deadline":"2027-02-26","perSendDay":100,"sendDays":[2,3,4],"sendFrom":"09:00","sendUntil":"11:00","reminderEveryDays":7,"maxReminders":2,"serviceIds":[1],"services":["Laptop vervangen"],"pauseReason":null,"subjectPrefix":"[DeskSlot] ","invitationSubject":"","invitationText":"","reminderSubject":"","reminderText":""}""";
    private const string Campaigns = """{"campaigns":[],"services":[{"id":1,"name":"Laptop vervangen"},{"id":2,"name":"Laptop en telefoon"}],"texts":{"prefix":"[DeskSlot] ","maxPrefix":40,"maxSubject":150,"invitationSubject":"Kies een tijd voor de vervanging van: {middelen}","invitationText":"<p>{aanhef}</p><p>Het is tijd om deze apparaten te vervangen: {middelen}.</p><p>Kies een tijd waarop je bij de Servicedesk langskomt: {link}</p>","reminderSubject":"Herinnering: kies een tijd voor de vervanging van: {middelen}","reminderText":"<p>{aanhef}</p><p>Herinnering: {link}</p>"},"defaults":{"perSendDay":100,"sendDays":[2,3,4],"sendFrom":"09:00","sendUntil":"11:00","reminderEveryDays":7,"maxReminders":2}}""";
    private const string SendingConcept = """{"status":"Concept","pauseReason":null,"waiting":0,"invited":0,"booked":0,"bookedLate":0,"dropped":0,"failed":0,"invitationsSent":0,"remindersSent":0,"sentToday":0,"noResponse":0,"reasons":[],"nextDay":null,"nextCount":0,"window":"09:00–11:00","notice":null}""";
    private const string Sending = """{"status":"Running","pauseReason":null,"waiting":1,"invited":0,"booked":0,"bookedLate":0,"dropped":0,"failed":0,"invitationsSent":0,"remindersSent":0,"sentToday":0,"noResponse":0,"reasons":[],"nextDay":"dinsdag 1 december 2026","nextCount":1,"nextAt":"09:00","nextNow":false,"window":"09:00–11:00","notice":null}""";

    private static readonly string LiveCampaign = Campaign.Replace("\"status\":\"Concept\"", "\"status\":\"Running\"");
    private const string SendingLive = """{"status":"Running","pauseReason":null,"waiting":0,"invited":2,"booked":1,"bookedLate":0,"dropped":1,"failed":0,"invitationsSent":3,"remindersSent":2,"sentToday":0,"noResponse":1,"reasons":[],"nextDay":null,"nextCount":0,"window":"09:00–11:00","notice":null,"room":"Tot de uiterste datum is er ongeveer plaats voor 1 afspraak; 2 uitgenodigden hebben nog geen afspraak.","roomWarning":"Let op: er zijn minder vrije plekken dan uitgenodigden zonder afspraak. Overweeg meer plekken, een latere uiterste datum of minder deelnemers.","canSearchNew":true}""";
    private const string PartsColumns = """["Naam","Gebruikersnaam","E-mailadres","Dienst","Middelen","Stand","Reden","Uitgenodigd op","Laatste mail","Herinneringen"]""";
    private const string Parts = """{"status":"Running","cleaned":false,"total":2,"page":1,"pageSize":50,"pages":1,"maxExportRows":50000,"columns":""" + PartsColumns + ""","filters":["Waiting","Invited","NoResponse","Booked","BookedLate","Dropped","Failed"],"rows":[["Proef, Anna","PROEF1","proef1@voorbeeld.nl","Laptop vervangen","Laptop W21001","Uitgenodigd, nog geen afspraak","","2026-12-01","2026-12-15","2"],["Proef, Bram","PROEF2","proef2@voorbeeld.nl","Laptop vervangen","Laptop W21002","Afgevallen","Geen middel tussen de datums van de Soorten","2026-12-01","2026-12-01","0"]]}""";
    private const string PartsNoResponse = """{"status":"Running","cleaned":false,"total":1,"page":1,"pageSize":50,"pages":1,"maxExportRows":50000,"columns":""" + PartsColumns + ""","filters":["Waiting","Invited","NoResponse","Booked","BookedLate","Dropped","Failed"],"rows":[["Proef, Anna","PROEF1","proef1@voorbeeld.nl","Laptop vervangen","Laptop W21001","Uitgenodigd, nog geen afspraak","","2026-12-01","2026-12-15","2"]]}""";
    private const string NewFound = """{"status":"done","mode":"search","pages":2,"personsRead":5,"found":1,"previouslyDropped":1,"room":"Tot de uiterste datum is er ongeveer plaats voor 40 afspraken; 3 uitgenodigden hebben nog geen afspraak.","roomWarning":null,"list":[{"name":"Proef, Dirk","username":"PROEF4","email":"proef4@voorbeeld.nl","service":"Laptop vervangen","assets":"Laptop W26005"}]}""";
    private const string NewAdded = """{"status":"added","mode":"add","pages":2,"error":null,"added":1,"message":"1 nieuwe deelnemer is toegevoegd; de uitnodiging gaat mee in de gewone verzending."}""";

    private static (int, string) NewSearch(Fake fake)
    {
        fake.NewState = "search";
        return (200, """{"started":true}""");
    }

    private static (int, string) NewAdd(Fake fake)
    {
        fake.NewState = "added";
        return (200, """{"started":true}""");
    }

    [Fact]
    public async Task The_tab_Deelnemers_filters_and_exports_and_new_people_are_added_after_a_confirmation()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { Live = true };
        var p = await OpenAsync(fake, "/admin/index.html");
        try
        {
            var page = p.Page;
            await GoAsync(page, "campaigns");
            await page.ClickAsync("[data-a=cmpopen][data-v='7']");

            // Verzending: the outlook of the free places with its warning, a sentence apart from the forecast.
            await page.ClickAsync("#cmp-form [role=tab]:has-text('Verzending')");
            Assert.Contains("plaats voor 1 afspraak; 2 uitgenodigden", await page.InnerTextAsync("#cm-room"));
            Assert.Contains("Let op", await page.InnerTextAsync("#cm-room-warn"));
            Assert.Equal("Niet gereageerd: 1.", await page.InnerTextAsync("#cm-noresponse"));

            // Deelnemers: the list from the server, the filter Niet gereageerd, the search text in the body, the export.
            await page.ClickAsync("#cmp-form [role=tab]:has-text('Deelnemers')");
            await page.WaitForSelectorAsync("#cm-parts");
            Assert.Equal("2 deelnemers gevonden.", await page.InnerTextAsync("#cm-parts-total"));
            Assert.Contains("Uitgenodigd op", await page.InnerTextAsync("#cm-parts thead"));
            Assert.Contains("Geen middel tussen de datums van de Soorten", await page.InnerTextAsync("#cm-parts"));
            var filtered = page.WaitForRequestAsync(r => r.Method == "POST" && r.Url.EndsWith("/api/admin/campaigns/7/participants"));
            await page.SelectOptionAsync("#cm-pstate", "NoResponse");
            Assert.Contains("\"state\":\"NoResponse\"", (await filtered).PostData!);
            await page.WaitForSelectorAsync("text=1 deelnemer gevonden.");
            Assert.Equal("NoResponse", await page.InputValueAsync("#cm-pstate"));
            await page.FillAsync("#cm-psearch", "anna");
            var searched = page.WaitForRequestAsync(r => r.Method == "POST" && r.Url.EndsWith("/api/admin/campaigns/7/participants"));
            await page.ClickAsync("[data-a=cmppartsearch]");
            var body = (await searched).PostData!;
            Assert.Contains("\"search\":\"anna\"", body);
            Assert.Contains("\"state\":\"NoResponse\"", body);
            Assert.DoesNotContain(fake.Sent, x => x.Path.Contains("anna"));
            var export = page.WaitForRequestAsync(r => r.Method == "POST" && r.Url.EndsWith("/participants/export"));
            var download = page.WaitForDownloadAsync();
            await page.ClickAsync("[data-a=cmpexport][data-v=xlsx]");
            var exportBody = (await export).PostData!;
            Assert.Contains("\"format\":\"xlsx\"", exportBody);
            Assert.Contains("\"state\":\"NoResponse\"", exportBody);
            Assert.Equal("deskslot-campagne-7-deelnemers.csv", (await download).SuggestedFilename);

            // Nieuwe deelnemers zoeken: the result with the dropped ones apart, then Toevoegen after a confirmation.
            await page.ClickAsync("#cmp-form [role=tab]:has-text('Verzending')");
            await page.ClickAsync("[data-a=cmpnewsearch]");
            await page.WaitForSelectorAsync("#cm-new-list", new() { Timeout = 15000 });
            Assert.Equal("1 nieuwe deelnemer gevonden.", await page.InnerTextAsync("#cm-new-state"));
            Assert.Contains("Eerder afgevallen en nu weer passend", await page.InnerTextAsync("#cm-new-dropped"));
            Assert.Contains("PROEF4", await page.InnerTextAsync("#cm-new-list"));
            Assert.Contains("plaats voor 40 afspraken", await page.InnerTextAsync("#cm-new-room"));
            var add = page.WaitForRequestAsync(r => r.Method == "POST" && r.Url.EndsWith("/api/admin/campaigns/7/newpeople/add"));
            await page.ClickAsync("[data-a=cmpnewadd]");
            Assert.Contains("\"confirm\":true", (await add).PostData!);
            Assert.Contains(await AppDialogs.SeenAsync(page), t => t.Contains("komt er 1 nieuwe deelnemer bij"));
            await page.WaitForSelectorAsync("text=1 nieuwe deelnemer is toegevoegd", new() { Timeout = 15000 });
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    // On 1366 pixels the table Deelnemers fits its box, and Reden does not break per word.
    private const string PartsLong = """{"status":"Running","cleaned":false,"total":3,"page":1,"pageSize":50,"pages":1,"maxExportRows":50000,"columns":""" + PartsColumns + ""","filters":["Waiting","Invited","NoResponse","Booked","BookedLate","Dropped","Failed"],"rows":[["Voorbeeld-de Groot, Annemarie","VOORB1","annemarie.voorbeeld-degroot@voorbeeld.nl","Laptop en telefoon vervangen (Uitgifte 2021 en eerder)","Laptop W21001 en Smartphone G19002","Uitgenodigd, nog geen afspraak","","2026-12-01","2026-12-15","2"],["Proef, Bram","PROEF2","proef2@voorbeeld.nl","Laptop vervangen","Laptop W21002","Afgevallen","Geen bruikbaar e-mailadres, of buiten de toegestane ontvangstdomeinen","2026-12-01","2026-12-01","0"],["Proef, Carla","PROEF3","proef3@voorbeeld.nl","Telefoon vervangen","Smartphone G20003","Geboekt (na de uiterste datum)","","2026-12-01","2026-12-08","1"]]}""";

    [Fact]
    public async Task The_table_Deelnemers_fits_its_box_on_1366_pixels()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { Live = true, PartsBody = PartsLong };
        var p = await OpenAsync(fake, "/admin/index.html", 1366);
        try
        {
            var page = p.Page;
            await GoAsync(page, "campaigns");
            Assert.True(await page.EvaluateAsync<bool>("() => document.querySelector('.admin-content').classList.contains('wide')"));
            await page.ClickAsync("[data-a=cmpopen][data-v='7']");
            await page.ClickAsync("#cmp-form [role=tab]:has-text('Deelnemers')");
            await page.WaitForSelectorAsync("#cm-parts");
            var m = await page.EvaluateAsync<double[]>(@"() => {
                const t = document.querySelector('#cm-parts'), box = t.parentElement;
                const reason = t.querySelector('tbody tr:nth-child(2) td.p-reason');
                const date = t.querySelector('tbody tr td.nowrap');
                return [t.getBoundingClientRect().width, box.clientWidth, reason.getBoundingClientRect().width, (() => { const r = document.createRange(); r.selectNodeContents(date); return r.getClientRects().length; })()];
            }");
            Assert.True(m[0] <= m[1] + 0.5, $"De tabel is {m[0]} pixels breed, het vak {m[1]}.");
            Assert.True(m[2] >= 140, $"Reden is maar {m[2]} pixels breed.");
            Assert.True(m[3] == 1, "Een datum staat op meer dan één regel.");
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    // Three campaigns with the same name, running and ended mixed.
    private static string ListItem(int id, string status) =>
        "{\"id\":" + id + ",\"name\":\"Laptops en telefoons\",\"status\":\"" + status + "\",\"startDate\":\"2026-12-01\",\"deadline\":\"2027-02-26\",\"services\":[\"Laptop vervangen\"]}";
    private static readonly string MixedCampaigns = Campaigns.Replace("\"campaigns\":[]",
        "\"campaigns\":[" + string.Join(",", ListItem(1, "Ended"), ListItem(2, "Concept"), ListItem(3, "Ended"), ListItem(4, "Running"), ListItem(5, "Paused")) + "]");

    [Fact]
    public async Task Ended_campaigns_are_in_their_own_closed_block_below_the_others()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { CampaignsBody = MixedCampaigns };
        var p = await OpenAsync(fake, "/admin/index.html");
        try
        {
            var page = p.Page;
            await GoAsync(page, "campaigns");
            await page.WaitForSelectorAsync("#cmp-list");
            var live = await page.EvalOnSelectorAllAsync<string[]>("#cmp-list tbody tr td:nth-child(2)", "els => els.map(e => e.textContent)");
            Assert.Equal(new[] { "Loopt", "Gepauzeerd", "Concept" }, live);
            Assert.Equal("Beëindigd (2)", (await page.InnerTextAsync("#cmp-ended summary")).Trim());
            Assert.False(await page.EvaluateAsync<bool>("() => document.querySelector('#cmp-ended').open"));
            Assert.False(await page.IsVisibleAsync("#cmp-ended-list"));
            await page.ClickAsync("#cmp-ended summary");
            Assert.Equal(2, await page.Locator("#cmp-ended-list tbody tr").CountAsync());
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    private static (int, string) EndedDelete(Fake fake, string body)
    {
        if (!body.Contains("\"name\":\"Laptops proef\"")) return (400, """{"message":"De getypte naam klopt niet.","errors":["De getypte naam klopt niet."]}""");
        fake.EndedDeleted = true;
        return (200, """{"message":"De campagne Laptops proef is verwijderd. Deelnemers verwijderd: 3. Mails verwijderd: 4.","people":3,"mails":4}""");
    }

    private static readonly string EndedCampaign = Campaign.Replace("\"status\":\"Concept\"", "\"status\":\"Ended\"");
    private static readonly string SendingEnded = SendingLive.Replace("\"status\":\"Running\"", "\"status\":\"Ended\"");

    [Fact]
    public async Task An_ended_campaign_has_Verwijderen_with_the_typed_name_and_a_running_one_does_not()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { Live = true };
        var p = await OpenAsync(fake, "/admin/index.html");
        try
        {
            var page = p.Page;
            // A running campaign: no Verwijderen at all.
            await GoAsync(page, "campaigns");
            await page.ClickAsync("[data-a=cmpopen][data-v='7']");
            await page.WaitForSelectorAsync("[data-a=cmpsave]");
            Assert.Equal(0, await page.Locator("[data-a=cmpdeleteended], [data-a=cmpdelete]").CountAsync());

            // An ended one: Verwijderen, with the numbers, the export and the appointments in the dialog.
            fake.CampaignsBody = Campaigns.Replace("\"campaigns\":[]", "\"campaigns\":[" + EndedCampaign + "]");
            fake.SendingBody = SendingEnded;
            await page.ClickAsync("[data-a=cmpback]");
            await GoAsync(page, "day");
            await GoAsync(page, "campaigns");
            await page.ClickAsync("#cmp-ended summary");
            await page.ClickAsync("[data-a=cmpopen][data-v='7']");
            await page.ClickAsync("[data-a=cmpdeleteended]");
            var dialog = page.Locator(AppDialogs.Open);
            await dialog.WaitForAsync();
            var text = await dialog.InnerTextAsync();
            Assert.Contains("Deelnemers die verdwijnen: 3. Mails die verdwijnen: 4.", text);
            Assert.Contains("Exporteer eerst de deelnemers", text);
            Assert.Contains("De afspraken zelf blijven staan", text);
            Assert.DoesNotContain("Vandaag zijn nog mails van deze campagne verstuurd", text);   // No mail today
            var ok = dialog.GetByRole(AriaRole.Button, new() { Name = "Definitief verwijderen", Exact = true });
            Assert.True(await ok.IsDisabledAsync());
            await dialog.Locator("input").FillAsync("laptops proef");
            Assert.True(await ok.IsDisabledAsync());
            await dialog.Locator("input").FillAsync("Laptops proef");
            Assert.False(await ok.IsDisabledAsync());
            await ok.ClickAsync();
            await page.WaitForSelectorAsync("text=Deelnemers verwijderd: 3. Mails verwijderd: 4.");
            Assert.True(fake.EndedDeleted);
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task Deleting_an_ended_campaign_that_mailed_today_warns_about_one_mail_per_person_per_day()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { MailedToday = true, CampaignsBody = Campaigns.Replace("\"campaigns\":[]", "\"campaigns\":[" + EndedCampaign + "]"), SendingBody = SendingEnded };
        var p = await OpenAsync(fake, "/admin/index.html");
        try
        {
            var page = p.Page;
            await GoAsync(page, "campaigns");
            await page.ClickAsync("#cmp-ended summary");
            await page.ClickAsync("[data-a=cmpopen][data-v='7']");
            await page.ClickAsync("[data-a=cmpdeleteended]");
            var dialog = page.Locator(AppDialogs.Open);
            await dialog.WaitForAsync();
            var text = await dialog.InnerTextAsync();
            Assert.Contains("Vandaag zijn nog mails van deze campagne verstuurd. Na het verwijderen weet de app niet meer wie vandaag al een mail kreeg: een andere campagne kan deze mensen vandaag dan nog een mail sturen.", text);
            Assert.Contains("Dit kan niet ongedaan worden gemaakt.", text);
            // Deleting stays possible, as before.
            await dialog.Locator("input").FillAsync("Laptops proef");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Definitief verwijderen", Exact = true }).ClickAsync();
            await page.WaitForSelectorAsync("text=Deelnemers verwijderd: 3. Mails verwijderd: 4.");
            Assert.True(fake.EndedDeleted);
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_tab_Deelnemers_of_a_concept_says_there_are_participants_only_after_starting()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, "/admin/index.html");
        try
        {
            var page = p.Page;
            await GoAsync(page, "campaigns");
            await page.ClickAsync("[data-a=cmpnew]");
            await page.FillAsync("#cm-name", "Laptops proef");
            await page.CheckAsync(".cm-svc[value='1']");
            await page.FillAsync("#cm-start", "2026-12-01");
            await page.FillAsync("#cm-deadline", "2027-02-26");
            await page.ClickAsync("[data-a=cmpsave]");
            await page.WaitForSelectorAsync("[data-a=cmpdelete]");
            await page.ClickAsync("#cmp-form [role=tab]:has-text('Deelnemers')");
            Assert.Contains("pas deelnemers na Starten", await page.InnerTextAsync("#cm-parts-state"));
            Assert.DoesNotContain(fake.Sent, x => x.Path.EndsWith("/participants"));
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    private static (int, string) Start(Fake fake)
    {
        fake.Started = true;
        return (200, """{"started":true,"message":"De campagne wordt gestart: TOPdesk wordt opnieuw gelezen."}""");
    }
    private const string Preview = """{"status":"done","pages":4,"personsRead":5,"personsWithAssets":4,"assetsRead":8,"invited":1,"perService":[{"service":"Laptop vervangen","count":1}],"reasons":[{"reason":"NoFittingAsset","text":"Geen middel tussen de datums van de Soorten","count":1},{"reason":"NoAssetOfTypes","text":"Geen middel van de Soorten","count":1}],"onlyLocation":"273 middelen hangen alleen aan een locatie (of aan niets) en tellen niet mee.","assetCounts":[{"text":"Middel zonder actieve persoon (de persoon is gearchiveerd of onbekend)","count":1}],"forecast":"Met 100 mails per verzenddag gaan de uitnodigingen uit op 1 verzenddagen; de laatste op dinsdag 1 december 2026. Herinneringen tellen hier niet mee.","differences":[],"list":[{"name":"Proef, Anna","username":"PROEF1","email":"proef1@voorbeeld.nl","service":"Laptop vervangen","assets":"Laptop W21001","reason":"Invited","reasonText":"Uitgenodigd","known":false},{"name":"Proef, Dirk","username":"PROEF4","email":"proef4@voorbeeld.nl","service":"","assets":"","reason":"NoFittingAsset","reasonText":"Geen middel tussen de datums van de Soorten","known":true},{"name":"Proef, Erik","username":"PROEF5","email":"proef5@voorbeeld.nl","service":"","assets":"","reason":"NoAssetOfTypes","reasonText":"Geen middel van de Soorten","known":false}]}""";

    [Fact]
    public async Task A_campaign_is_set_up_and_its_preview_shows_the_counts_and_the_list()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, "/admin/index.html");
        try
        {
            var page = p.Page;
            await GoAsync(page, "campaigns");
            Assert.Contains("Er zijn nog geen campagnes.", await page.InnerTextAsync("main"));
            await page.ClickAsync("[data-a=cmpnew]");
            await page.FillAsync("#cm-name", "Laptops proef");
            await page.CheckAsync(".cm-svc[value='1']");
            await page.FillAsync("#cm-start", "2026-12-01");
            await page.FillAsync("#cm-deadline", "2027-02-26");
            // Before saving there is no preview yet.
            await page.ClickAsync("#cmp-form [role=tab]:has-text('Voorbeeld')");
            Assert.Contains("Sla de campagne eerst op", await page.InnerTextAsync("#cmp-form"));
            await page.ClickAsync("#cmp-form [role=tab]:has-text('Instellingen')");
            var post = page.WaitForRequestAsync(r => r.Method == "POST" && r.Url.EndsWith("/api/admin/campaigns"));
            await page.ClickAsync("[data-a=cmpsave]");
            var body = (await post).PostData!;
            Assert.Contains("\"name\":\"Laptops proef\"", body);
            Assert.Contains("\"serviceIds\":[1]", body);
            Assert.Contains("\"sendDays\":[2,3,4]", body);
            Assert.Contains("\"sendFrom\":\"09:00\"", body);
            await page.WaitForSelectorAsync("[data-a=cmpdelete]");

            await page.ClickAsync("#cmp-form [role=tab]:has-text('Voorbeeld')");
            await page.ClickAsync("[data-a=cmppreview]");
            await page.WaitForSelectorAsync("#cmp-forecast", new() { Timeout = 15000 });
            Assert.Contains("5 personen gelezen, waarvan 4 met een middel van de Soorten, en 8 middelen. 1 uitgenodigd.", await page.InnerTextAsync("#cmp-preview-state"));
            Assert.Contains("Geen middel tussen de datums van de Soorten", await page.InnerTextAsync("#cmp-reasons"));
            // Assets at a location only: an information line, not a reason.
            Assert.Contains("273 middelen hangen alleen aan een locatie", await page.InnerTextAsync("#cmp-only-location"));
            Assert.DoesNotContain("locatie", await page.InnerTextAsync("#cmp-reasons"));
            Assert.Contains("Laptop W21001", await page.InnerTextAsync("#cmp-people"));
            // Searching in the list.
            await page.FillAsync("#cm-search", "dirk");
            await page.ClickAsync("[data-a=cmpsearch]");
            var people = await page.InnerTextAsync("#cmp-people");
            Assert.Contains("PROEF4", people);
            Assert.DoesNotContain("PROEF1", people);
            // The outcome filters the list at once, also with the search.
            await page.FillAsync("#cm-search", "");
            await page.ClickAsync("[data-a=cmpsearch]");
            await page.SelectOptionAsync("#cm-outcome", "Invited");
            people = await page.InnerTextAsync("#cmp-people");
            Assert.Contains("PROEF1", people);
            Assert.DoesNotContain("PROEF4", people);
            await page.SelectOptionAsync("#cm-outcome", "NoAssetOfTypes");
            people = await page.InnerTextAsync("#cmp-people");
            Assert.Contains("PROEF5", people);
            Assert.DoesNotContain("PROEF1", people);
            Assert.Equal("NoAssetOfTypes", await page.EvalOnSelectorAsync<string>("#cm-outcome", "e => e.value"));
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_texts_are_saved_and_a_campaign_starts_after_its_preview()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, "/admin/index.html");
        try
        {
            var page = p.Page;
            await GoAsync(page, "campaigns");
            await page.ClickAsync("[data-a=cmpnew]");
            await page.FillAsync("#cm-name", "Laptops proef");
            await page.CheckAsync(".cm-svc[value='1']");
            await page.FillAsync("#cm-start", "2026-12-01");
            await page.FillAsync("#cm-deadline", "2027-02-26");
            await page.ClickAsync("[data-a=cmpsave]");
            await page.WaitForSelectorAsync("[data-a=cmpdelete]");

            // Teksten: the prefix, the text of the app with the paragraph about phones, the preview and saving.
            await page.ClickAsync("#cmp-form [role=tab]:has-text('Teksten')");
            Assert.Equal("[DeskSlot] ", await page.InputValueAsync("#cm-prefix"));
            await page.ClickAsync("[data-a=cmpdefault][data-v=invitation]");
            Assert.Contains("Het is tijd om deze apparaten te vervangen", await page.InnerTextAsync("#cm-inv-editor"));
            await page.FillAsync("#cm-isub", "Je {dienst}: kies een tijd");
            await page.ClickAsync("[data-a=cmpmailpreview][data-v=invitation]");
            await page.WaitForSelectorAsync("#cm-mail-subject");
            Assert.Contains("Kies een tijd voor de vervanging van: Laptop W22001", await page.InnerTextAsync("#cm-mail-subject"));
            var put = page.WaitForRequestAsync(r => r.Method == "PUT" && r.Url.EndsWith("/api/admin/campaigns/7/texts"));
            await page.ClickAsync("[data-a=cmptextsave]");
            var body = (await put).PostData!;
            Assert.Contains("\"invitationSubject\":\"Je {dienst}: kies een tijd\"", body);
            Assert.Contains("Het is tijd om deze apparaten te vervangen", body);

            // Verzending: starting asks for a preview first.
            await page.ClickAsync("#cmp-form [role=tab]:has-text('Verzending')");
            Assert.Contains("Status: Concept.", await page.InnerTextAsync("#cm-state"));
            await page.ClickAsync("[data-a=cmpstart]");
            Assert.Contains("Maak eerst een voorbeeld", await page.InnerTextAsync("main"));
            Assert.DoesNotContain(fake.Sent, x => x.Path.EndsWith("/start"));

            await page.ClickAsync("#cmp-form [role=tab]:has-text('Voorbeeld')");
            await page.ClickAsync("[data-a=cmppreview]");
            await page.WaitForSelectorAsync("#cmp-forecast", new() { Timeout = 15000 });
            await page.ClickAsync("#cmp-form [role=tab]:has-text('Verzending')");
            var start = page.WaitForRequestAsync(r => r.Method == "POST" && r.Url.EndsWith("/api/admin/campaigns/7/start"));
            await page.ClickAsync("[data-a=cmpstart]");
            Assert.Contains("\"confirm\":true", (await start).PostData!);
            // The confirmation named the number of the preview (1 person).
            Assert.Contains(await AppDialogs.SeenAsync(page), t => t.Contains("wordt 1 persoon uitgenodigd"));
            await page.WaitForSelectorAsync("text=De campagne is gestart met 1 deelnemer.", new() { Timeout = 15000 });
            Assert.Contains("Volgende verzending: dinsdag 1 december 2026 vanaf 09:00, ongeveer 1 mail.", await page.InnerTextAsync("#cm-next"));
            Assert.Contains("Verzendvenster: 09:00–11:00.", await page.InnerTextAsync("#cm-window"));
            Assert.Contains("Verstuurde uitnodigingen: 0. Verstuurde herinneringen: 0. Vandaag verstuurd: 0.", await page.InnerTextAsync("#cm-sent"));

            // The test mail.
            await page.FillAsync("#cm-testaddress", "test@voorbeeld.nl");
            var test = page.WaitForRequestAsync(r => r.Method == "POST" && r.Url.EndsWith("/api/admin/campaigns/7/testmail"));
            await page.ClickAsync("[data-a=cmptest]");
            Assert.Contains("\"address\":\"test@voorbeeld.nl\"", (await test).PostData!);
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_tab_Filter_saves_the_fields_for_the_campaign()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, "/admin/index.html");
        try
        {
            var page = p.Page;
            await GoAsync(page, "topdesk");
            await page.ClickAsync("#td-form [role=tab]:has-text('Filter')");
            await page.FillAsync("#tf-org", "department");
            await page.FillAsync("#tf-dept", "personExtraFieldB");
            var put = page.WaitForRequestAsync(r => r.Method == "PUT" && r.Url.EndsWith("/api/admin/topdesk/filter"));
            await page.ClickAsync("[data-a=tdfiltersave]");
            var body = (await put).PostData!;
            Assert.Contains("\"organizationField\":\"department\"", body);
            Assert.Contains("\"departmentField\":\"personExtraFieldB\"", body);
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Theory]
    [InlineData("https://deskslot.voorbeeld.nl/")]
    [InlineData("")]
    public async Task The_panel_of_a_service_shows_its_direct_link(string appUrl)
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { AppUrl = appUrl };
        var p = await OpenAsync(fake, "/admin/index.html");
        try
        {
            var page = p.Page;
            await GoAsync(page, "services");
            await page.ClickAsync("[data-a=editsvc][data-v='1']");
            await page.WaitForSelectorAsync("#s-link-label");
            if (appUrl.Length > 0)
            {
                // The web address of the app with the id of the service, read-only, with a copy button.
                Assert.Equal("https://deskslot.voorbeeld.nl/?service=1", await page.InputValueAsync("#s-link"));
                Assert.Equal("Link kopiëren", (await page.InnerTextAsync("[data-a=svclinkcopy]")).Trim());
            }
            else
            {
                Assert.Equal(0, await page.Locator("#s-link").CountAsync());
                Assert.Contains("Stel eerst het webadres van de app in", await page.InnerTextAsync("#svc-panel"));
            }
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task Without_templates_from_TOPdesk_the_stored_Soorten_keep_their_names_with_a_message()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { TemplatesDown = true };
        var p = await OpenAsync(fake, "/admin/index.html");
        try
        {
            var page = p.Page;
            await GoAsync(page, "services");
            await page.ClickAsync("[data-a=editsvc][data-v='2']");
            await page.ClickAsync("#svc-form [role=tab]:has-text('Middelen')");
            Assert.True(await page.IsVisibleAsync("#s-assets-down"));
            Assert.Equal("Laptop", await page.EvaluateAsync<string>("() => document.querySelector('#s-at-0').selectedOptions[0].textContent"));
            Assert.Equal("2018-01-01", await page.InputValueAsync("#s-af-1"));
            // Verwijderen takes the row away and the focus goes to the next one.
            await page.ClickAsync("[data-a=svcassetdel][data-v='0']");
            Assert.Equal("Smartphone", await page.EvaluateAsync<string>("() => document.querySelector('#s-at-0').selectedOptions[0].textContent"));
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task The_tab_Filter_saves_the_switches_and_tests_a_user()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake();
        var p = await OpenAsync(fake, "/admin/index.html");
        try
        {
            var page = p.Page;
            await GoAsync(page, "topdesk");
            Assert.Equal(0, await page.Locator("#td-health").CountAsync());   // no fault, no message
            await page.ClickAsync("#td-form [role=tab]:has-text('Filter')");
            Assert.True(await page.IsVisibleAsync("#td-username-missing"));
            Assert.True(await page.IsCheckedAsync("#tf-enabled"));
            await page.CheckAsync("#tf-link");
            var put = page.WaitForRequestAsync(r => r.Method == "PUT" && r.Url.EndsWith("/api/admin/topdesk/filter"));
            await page.ClickAsync("[data-a=tdfiltersave]");
            Assert.Contains("\"showAllLink\":true", (await put).PostData!);
            // The answer redraws the page with the fields as they were when Opslaan was clicked, so wait for
            // it before typing; otherwise a busy pc can empty the field of the user name just before Test een gebruiker.
            await page.WaitForSelectorAsync("[role=status]:has-text('Het filter is opgeslagen.')");

            await page.FillAsync("#tf-user", "jvoorbeeld");
            var test = page.WaitForRequestAsync(r => r.Method == "POST" && r.Url.EndsWith("/api/admin/topdesk/usertest"));
            await page.ClickAsync("[data-a=tdusertest]");
            Assert.Contains("\"username\":\"jvoorbeeld\"", (await test).PostData!);
            await page.WaitForSelectorAsync("#td-usertest");
            var text = await page.InnerTextAsync("#td-usertest");
            Assert.Contains("W21001", text);
            Assert.Contains("2019 (uit de Middel-ID)", text);
            // No second pair of brackets after the name of the service.
            Assert.Contains("Laptop en telefoon: past door W21001, G19002", text);
            Assert.DoesNotContain("(past door", text);
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    private const string FilteredTiles = """[{"id":1,"name":"Laptop vervangen","subtitle":"","icon":"laptop","instructions":"","noAccess":null,"assets":[{"id":"W21001","purchased":"2021-03-01","year":null},{"id":"W19003","purchased":null,"year":2019}]}]""";
    private const string AllTiles = """[{"id":1,"name":"Laptop vervangen","subtitle":"","icon":"laptop","instructions":"","noAccess":null,"assets":[]},{"id":2,"name":"Telefoon vervangen","subtitle":"","icon":"phone","instructions":"","noAccess":null,"assets":[]}]""";

    [Fact]
    public async Task The_link_shows_all_tiles_and_the_summary_names_the_assets()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { TilesFor = q => q.Contains("all=1") ? Ui.TileList(AllTiles, showAllLink: true, all: true) : Ui.TileList(FilteredTiles, filtered: true, showAllLink: true) };
        var p = await OpenAsync(fake, "/", width: 1000);
        try
        {
            var page = p.Page;
            await page.WaitForSelectorAsync("[data-a=alltiles]");
            Assert.Equal("Mijn apparaat staat er niet bij", (await page.InnerTextAsync("[data-a=alltiles]")).Trim());
            Assert.Equal(1, await page.Locator(".tile").CountAsync());
            await page.ClickAsync("[data-a=alltiles]");
            await page.WaitForSelectorAsync(".tile >> nth=1");
            Assert.Contains(fake.Sent, s => s.Path == "/api/services?all=1");
            Assert.Contains("Je ziet nu alle diensten", await page.InnerTextAsync("main"));
            Assert.Equal("Alleen de diensten voor mijn apparaten tonen", (await page.InnerTextAsync("[data-a=alltiles]")).Trim());
            Assert.Equal("alltiles", await page.EvaluateAsync<string>("() => document.activeElement.dataset.a"));
            await page.ClickAsync("[data-a=alltiles]");
            await page.WaitForFunctionAsync("() => document.querySelectorAll('.tile').length === 1");

            // The summary: the asset ids with the purchase date in Dutch, or the year from the asset id.
            await page.ClickAsync(".tile");
            await page.ClickAsync("button.d.on");
            await page.ClickAsync("button.slot");
            await page.WaitForSelectorAsync("[data-a=yes]");
            Assert.Contains("Het gaat om: W21001 (aangeschaft op 1 maart 2021), W19003 (uit 2019).", await page.InnerTextAsync("main"));
            // After booking: what to bring, from the answer of the server (the assets stored with the appointment).
            await page.ClickAsync("[data-a=yes]");
            await page.WaitForSelectorAsync("#done-assets");
            Assert.Equal("Neem mee: Laptop W21001 en Smartphone G19002.", (await page.InnerTextAsync("#done-assets")).Trim());
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task Without_any_tile_the_page_says_so()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { StartPage = Home, TilesFor = _ => Ui.TileList("[]", applied: true, filtered: true, nothingFits: true) };
        var p = await OpenAsync(fake, "/", width: 390);
        try
        {
            var page = p.Page;
            await page.WaitForSelectorAsync(".note[role=status]");
            Assert.Contains("Er is op dit moment geen afspraak voor je te maken. Denk je dat dit niet klopt? Neem contact op met de Servicedesk.", await page.InnerTextAsync("main"));
            // The link is off: not there.
            Assert.Equal(0, await page.Locator("[data-a=alltiles]").CountAsync());
            // The subtitle and the body of the start page would contradict the sentence: only the title.
            Assert.Equal("Afspraak maken", (await page.InnerTextAsync("main h1")).Trim());
            Assert.Equal(0, await page.Locator("main .lead").CountAsync());
            Assert.Equal(0, await page.Locator("main .box.rich").CountAsync());
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    private const string Home = """{"title":"Afspraak maken","subtitle":"Kies de dienst die bij jouw apparaat past.","body":"<p>Kies hieronder de dienst.</p>"}""";

    [Theory]
    [InlineData(1000)]
    [InlineData(1366)]
    public async Task One_tile_is_as_wide_as_with_more_tiles_and_says_that_it_fits(int width)
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { StartPage = Home, TilesFor = q => q.Contains("all=1") ? Ui.TileList(AllTiles, showAllLink: true, all: true) : Ui.TileList(FilteredTiles, applied: true, filtered: true, showAllLink: true) };
        var p = await OpenAsync(fake, "/", width: width);
        try
        {
            var page = p.Page;
            await page.WaitForSelectorAsync(".tile");
            var one = await page.Locator(".tile").First.BoundingBoxAsync();
            var row = await page.Locator(".tiles").BoundingBoxAsync();
            // One tile keeps the width of a column, at the left.
            Assert.True(one!.Width < row!.Width / 2, $"tegel {one.Width} in een rij van {row.Width}");
            Assert.True(Math.Abs(one.X - row.X) < 1);
            Assert.Equal("Deze dienst past bij jouw apparaat.", (await page.InnerTextAsync("main .lead")).Trim());
            Assert.Contains("Kies hieronder de dienst.", await page.InnerTextAsync("main"));
            // With all tiles the same width per tile as one, and the subtitle of the start page again.
            await page.ClickAsync("[data-a=alltiles]");
            await page.WaitForSelectorAsync(".tile >> nth=1");
            var first = await page.Locator(".tile").First.BoundingBoxAsync();
            Assert.True(Math.Abs(first!.Width - one.Width) < 1, $"{first.Width} tegenover {one.Width}");
            Assert.Equal("Kies de dienst die bij jouw apparaat past.", (await page.InnerTextAsync("main .lead")).Trim());
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    private const string TopdeskDown = """
        {"address":"https://topdesk.voorbeeld.nl","loginName":"api","password":"set","configured":true,"tested":"2026-11-30 09:00","waitUntil":"2026-11-30 10:05",
         "filter":{"enabled":true,"showAllLink":false,"dateField":"purchase-date","yearFallback":true},
         "health":{"down":true,"since":"2026-11-30 09:53","next":"2026-11-30 10:03","code":"timeout"},"usernameClaimMissing":false,"madeUp":false}
        """;

    [Fact]
    public async Task A_fault_is_one_message_at_the_top_and_a_successful_test_takes_it_away()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { TopdeskState = TopdeskDown };
        var p = await OpenAsync(fake, "/admin/index.html");
        try
        {
            var page = p.Page;
            await GoAsync(page, "topdesk");
            Assert.Equal(1, await page.Locator("#td-health").CountAsync());
            Assert.Equal(0, await page.Locator("#td-waiting").CountAsync());
            var text = await page.InnerTextAsync("#td-health");
            Assert.Contains("Storing sinds 2026-11-30 09:53", text);
            Assert.Contains("Volgende poging om 2026-11-30 10:03", text);
            Assert.DoesNotContain("eerder geen bruikbaar antwoord", await page.InnerTextAsync("main"));
            // At the top, above the tabs, not at the button.
            Assert.Equal(0, await page.Locator("#td-form #td-health").CountAsync());

            fake.TopdeskState = Topdesk;
            await page.ClickAsync("[data-a=tdtest]");
            await page.WaitForFunctionAsync("() => !document.querySelector('#td-health')");
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    private const string DayWithAssets = """{"date":"2026-11-09","label":"maandag 9 november 2026","today":"2026-11-09","tomorrow":"2026-11-10","nextWorkday":"2026-11-10","outsideRetention":false,"retentionNote":null,"closed":false,"closedReason":"","empty":false,"filtered":false,"maxAppointments":1000,"services":[{"id":1,"label":"Laptop vervangen"}],"shown":[{"label":"Laptop vervangen","count":2}],"invitePossible":false,"inviteNote":null,"unrecorded":{"total":0,"days":[]},"entries":[{"id":"r1","time":"09:00","name":"Jan Voorbeeld","organization":"Organisatie A","assets":"Laptop W22001, Smartphone G21001-MET-EEN-HEEL-LANGE-MIDDEL-ID-ZONDER-SPATIES","service":"Laptop vervangen","status":"Booked","mark":null,"actions":["Attended","NoShow"],"invite":null,"canInvite":false},{"id":"r2","time":"09:30","name":"Piet Proef","organization":"Organisatie B","assets":"","service":"Laptop vervangen","status":"Booked","mark":null,"actions":["Attended","NoShow"],"invite":null,"canInvite":false}]}""";

    [Theory]
    [InlineData(1366)]
    [InlineData(390)]
    public async Task The_desk_sees_the_assets_in_a_column_that_stays_within_its_cell(int width)
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { Day = DayWithAssets };
        var p = await OpenAsync(fake, "/admin/index.html", width: width);
        try
        {
            var page = p.Page;
            await page.WaitForSelectorAsync("#day-table");
            var heads = await page.Locator("#day-table th").AllInnerTextsAsync();
            Assert.Equal(["Tijd", "Naam", "Organisatie", "Dienst", "Middelen", "Status", "Aanwezigheid"], heads.Select(h => h.Trim()));
            Assert.Contains("Laptop W22001", await page.InnerTextAsync("#day-table tr[data-id=r1] .day-assets"));
            Assert.Equal("", (await page.InnerTextAsync("#day-table tr[data-id=r2] .day-assets")).Trim());
            // A long value breaks within its cell, not over the border.
            var fits = await page.EvaluateAsync<bool>("() => [...document.querySelectorAll('.day-assets')].every(c => c.scrollWidth <= c.clientWidth + 1)");
            Assert.True(fits);
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }

    [Fact]
    public async Task Without_assets_the_desk_page_has_no_column_Middelen()
    {
        if (!OperatingSystem.IsWindows()) return;
        var fake = new Fake { Day = DayWithAssets.Replace("Laptop W22001, Smartphone G21001-MET-EEN-HEEL-LANGE-MIDDEL-ID-ZONDER-SPATIES", "") };
        var p = await OpenAsync(fake, "/admin/index.html");
        try
        {
            var page = p.Page;
            await page.WaitForSelectorAsync("#day-table");
            Assert.DoesNotContain("Middelen", await page.Locator("#day-table th").AllInnerTextsAsync());
            Assert.Empty(fake.Errors);
        }
        finally { await CloseAsync(p); }
    }
}
