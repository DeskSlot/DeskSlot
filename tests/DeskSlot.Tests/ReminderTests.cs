using System.Net;
using System.Xml;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Backups;
using DeskSlot.Data.Ews;
using DeskSlot.Data.Reminders;

namespace DeskSlot.Tests;

/// <summary>Mail in memory, only for tests: records every mail and can fail on request.</summary>
internal sealed class FakeMailService : IMailService
{
    private int _next;
    public List<(MailData Mail, string? Draft)> Sent { get; } = new();
    public List<string> Deleted { get; } = new();
    /// <summary>Outcomes for the next calls, before anything is sent.</summary>
    public Queue<MailSendResult> Results { get; } = new();

    public Task<MailSendResult> SendAsync(MailData mail, string? draftId, CancellationToken ct)
    {
        if (Results.Count > 0) return Task.FromResult(Results.Dequeue());
        Sent.Add((mail, draftId));
        _next++;
        return Task.FromResult(MailSendResult.Sent);
    }

    /// <summary>Removing a draft fails: SendOnceAsync then reports DraftLeft.</summary>
    public bool FailDelete { get; set; }

    public Task DeleteDraftAsync(string draftId, CancellationToken ct)
    {
        if (FailDelete) throw new HttpRequestException("weg");
        Deleted.Add(draftId);
        return Task.CompletedTask;
    }

    public static MailSendResult SendAsDenied(string? draft = "draft-1") =>
        new(CalendarOutcome.Permanent, draft, "ErrorSendAsDenied", ReminderTexts.SendAsDenied);
}

/// <summary>
/// The booking environment (now Monday 5 October 2026 08:00 local, appointments on Monday 12 October) with the outbox,
/// the reminders switched on and a fake mail service. Slot 2 is 10:00 local (08:00 UTC); with ReminderDays 1 the
/// reminder day is Friday 9 October (Sunday 11 is a weekend), 09:00 local = 07:00 UTC.
/// </summary>
internal sealed class ReminderEnv : IDisposable
{
    public OutboxEnv O { get; } = new();
    public TestEnv E => O.E;
    public FakeMailService Mail { get; } = new();
    public FakeEvents Events { get; } = new();
    public MaintenanceGate Gate { get; } = new();
    public ReminderSettings Settings { get; }
    public ReminderService Service { get; private set; }
    public static readonly DateTimeOffset Moment = new(2026, 10, 9, 7, 0, 0, TimeSpan.Zero);

    public ReminderEnv(int reminderDays = 1)
    {
        Settings = new ReminderSettings(E.Factory, new ReminderSignal());
        Assert.True(Settings.SaveAsync(new ReminderOptions { Enabled = true }, "test").Result.Ok);
        SetReminderDays(reminderDays);
        Service = New();
    }

    /// <summary>A new instance, as after a restart of the app (nothing in memory).</summary>
    public ReminderService New() => Service = new ReminderService(E.Factory, Settings, O.Options, O.AppUrl, new StaticSchedulingOptions(E.Opt), Mail,
        O.Outbox, Gate, E.Time, problems: new ProblemTracker(Events, E.Time));

    public void SetReminderDays(int days)
    {
        using var db = E.Factory.CreateDbContext();
        db.Services.Single(s => s.Id == E.ServiceId).ReminderDays = days;
        db.SaveChanges();
    }

    public void At(DateTimeOffset t) => E.Time.Now = t;
    public Task<ReminderRunResult> Run() => Service.RunOnceAsync();

    public Reminder? Row(Guid id)
    {
        using var db = E.Factory.CreateDbContext();
        return db.Reminders.AsNoTracking().SingleOrDefault(x => x.ReservationId == id);
    }

    public List<AuditEntry> Audit(string action)
    {
        using var db = E.Factory.CreateDbContext();
        return db.AuditLog.AsNoTracking().OrderBy(x => x.Id).ToList().Where(a => a.Action == action || a.ActionText() == action).Select(a => a.Shown()).ToList();
    }

    public void Dispose() => O.Dispose();
}

/// <summary>The default prefix is empty; a prefix that was saved, also the old default, stays as it is.</summary>
public class ReminderPrefixTests
{
    [Fact]
    public async Task An_installation_that_never_saved_has_no_prefix_and_a_saved_prefix_stays()
    {
        using var env = new TestEnv();
        var settings = new ReminderSettings(env.Factory, new ReminderSignal());
        Assert.Equal("", (await settings.GetAsync()).SubjectPrefix);
        using (var db = env.Factory.CreateDbContext())
        {
            db.Settings.Add(new Setting { Key = "reminders", Value = """{"Enabled":true,"Time":"09:00","PerMinute":30,"SubjectPrefix":"[DeskSlot] ","Text":""}""" });
            db.SaveChanges();
        }
        Assert.Equal("[DeskSlot] ", (await settings.GetAsync()).SubjectPrefix);
    }

    [Fact]
    public void A_new_campaign_has_no_prefix()
    {
        Assert.Equal("", new Campaign().SubjectPrefix);
    }
}
public class ReminderRulesTests
{
    private static readonly SchedulingOptions Opt = SchedulingOptions.Standard();
    private static readonly TimeZoneInfo Zone = TimeZoneHelper.Find("Europe/Amsterdam");
    private static readonly TimeOnly Nine = new(9, 0);

    [Fact]
    public void Zero_days_gives_no_reminder_and_one_and_three_days_count_back()
    {
        var thursday = new DateOnly(2026, 10, 15);
        Assert.Null(ReminderRules.Day(thursday, 0, Opt));
        Assert.Equal(new DateOnly(2026, 10, 14), ReminderRules.Day(thursday, 1, Opt));
        Assert.Equal(new DateOnly(2026, 10, 12), ReminderRules.Day(thursday, 3, Opt));
    }

    [Fact]
    public void A_weekend_or_a_closed_day_moves_the_reminder_to_the_last_open_day_before()
    {
        var monday = new DateOnly(2026, 10, 12);
        Assert.Equal(new DateOnly(2026, 10, 9), ReminderRules.Day(monday, 1, Opt));   // Sunday -> Friday
        var closed = SchedulingOptions.Standard();
        closed.ClosedDates = new() { "2026-10-09" };
        Assert.Equal(new DateOnly(2026, 10, 8), ReminderRules.Day(monday, 1, closed));   // Friday closed -> Thursday
        Assert.Equal(new DateOnly(2026, 10, 9), ReminderRules.Day(new DateOnly(2026, 10, 13), 2, Opt));   // Tuesday - 2 = Sunday 11 -> Friday 9
    }

    [Fact]
    public void The_moment_follows_summer_and_winter_time()
    {
        // Monday 26 October (winter time since Sunday 25): the reminder on Friday 23 October, still summer time.
        var monday = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 10, 26, 10, 0, 0), Zone);
        Assert.Equal(new DateTime(2026, 10, 23, 7, 0, 0, DateTimeKind.Utc), ReminderRules.MomentUtc(monday, 1, Nine, Opt, Zone));
        // Tuesday 27 October: the reminder on Monday 26 at 09:00 winter time = 08:00 UTC.
        var tuesday = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 10, 27, 10, 0, 0), Zone);
        Assert.Equal(new DateTime(2026, 10, 26, 8, 0, 0, DateTimeKind.Utc), ReminderRules.MomentUtc(tuesday, 1, Nine, Opt, Zone));
        // A time that does not exist on the day of summer time moves to after the jump (like the backup).
        Assert.Equal(new DateTime(2026, 3, 30, 1, 30, 0, DateTimeKind.Utc),
            ReminderRules.MomentUtc(TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 3, 31, 10, 0, 0), Zone), 1, new TimeOnly(3, 30), Opt, Zone));
        Assert.Null(ReminderRules.MomentUtc(monday, 0, Nine, Opt, Zone));
    }

    [Fact]
    public void Due_only_after_the_moment_when_booked_before_it_and_until_an_hour_before_the_appointment()
    {
        var moment = new DateTime(2026, 10, 9, 7, 0, 0, DateTimeKind.Utc);
        var start = new DateTime(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);
        var booked = new DateTime(2026, 10, 5, 6, 0, 0, DateTimeKind.Utc);
        Assert.False(ReminderRules.IsDue(moment, booked, start, moment.AddMinutes(-1)));
        Assert.True(ReminderRules.IsDue(moment, booked, start, moment));
        // Booked or moved after the moment: no reminder.
        Assert.False(ReminderRules.IsDue(moment, moment.AddMinutes(1), start, moment.AddHours(1)));
        Assert.False(ReminderRules.IsDue(moment, moment, start, moment.AddHours(1)));
        // Caught up until an hour before the appointment, not after.
        Assert.Equal(TimeSpan.FromHours(1), ReminderRules.CatchUpMargin);
        Assert.True(ReminderRules.IsDue(moment, booked, start, start.AddHours(-1)));
        Assert.False(ReminderRules.IsDue(moment, booked, start, start.AddMinutes(-59)));
    }

    [Fact]
    public void The_subject_has_the_prefix_the_service_and_the_day_and_a_long_service_is_cut_off()
    {
        Assert.Equal("[Servicedesk] Herinnering: Laptop vervangen (2021) op vrijdag 9 oktober 2026",
            ReminderRules.Subject("[Servicedesk] ", "Laptop vervangen (2021)", "vrijdag 9 oktober 2026"));
        // By default there is no prefix: users do not know the name of the app.
        Assert.Equal("", ReminderRules.DefaultPrefix);
        Assert.Equal("Herinnering: Laptop vervangen (2021) op vrijdag 9 oktober 2026",
            ReminderRules.Subject(ReminderRules.DefaultPrefix, "Laptop vervangen (2021)", "vrijdag 9 oktober 2026"));
        Assert.Equal("Herinnering: Laptop op maandag 12 oktober 2026", ReminderRules.Subject("", "Laptop", "maandag 12 oktober 2026"));
        var subject = ReminderRules.Subject("", new string('x', 200), "dag");
        Assert.Equal("Herinnering: " + new string('x', ReminderRules.MaxServiceInSubject - 1) + "… op dag", subject);
    }

    [Fact]
    public void The_settings_are_checked()
    {
        Assert.Empty(ReminderRules.Validate(ReminderRules.Clean(new ReminderOptions())));
        Assert.Equal("09:00", new ReminderOptions().Time);
        Assert.Equal(30, new ReminderOptions().PerMinute);
        Assert.False(new ReminderOptions().Enabled);
        Assert.Contains(ReminderTexts.InvalidTime, ReminderRules.Validate(new ReminderOptions { Time = "25:00" }));
        Assert.NotEmpty(ReminderRules.Validate(new ReminderOptions { PerMinute = 0 }));
        Assert.NotEmpty(ReminderRules.Validate(new ReminderOptions { PerMinute = 61 }));
        Assert.NotEmpty(ReminderRules.Validate(new ReminderOptions { SubjectPrefix = new string('x', 41) }));
        Assert.Empty(ReminderRules.Validate(new ReminderOptions { SubjectPrefix = "" }));
        // A space at the end belongs to the prefix; leading spaces and line breaks go.
        Assert.Equal("[X] ", ReminderRules.Clean(new ReminderOptions { SubjectPrefix = "  [X]\r\n " }).SubjectPrefix);
        Assert.Equal("<p>tekst</p>", ReminderRules.Clean(new ReminderOptions { Text = "<p onclick=\"x\">tekst</p><script>x</script>" }).Text);
    }
}

public class ReminderMailTests
{
    private static readonly Service Svc = new() { Name = "Laptop vervangen", Subtitle = "2021", Instructions = "<p>Neem je <strong>lader</strong> mee.</p>" };
    private static readonly DateTime Start = new(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);
    private const string Cal = "https://deskslot.example.nl/";   // The web address of the app

    [Fact]
    public void The_default_text_fills_in_every_placeholder_in_the_frame()
    {
        var (subject, html) = ReminderMail.Build("Jan Voorbeeld", Svc, Start, "Europe/Amsterdam", Cal, new ReminderOptions());
        Assert.Equal("Herinnering: Laptop vervangen (2021) op maandag 12 oktober 2026", subject);
        Assert.Contains("Beste Jan Voorbeeld, dit is een herinnering aan je afspraak voor Laptop vervangen (2021) op maandag 12 oktober 2026 om 10:00.", html);
        Assert.Contains("<strong>lader</strong>", html);
        Assert.Contains("<a href=\"https://deskslot.example.nl/\"", html);
        Assert.Contains(ReminderTexts.Footer, html);
        Assert.DoesNotContain(AppointmentTexts.Footer, html);
        Assert.Contains("max-width:600px", html);
        Assert.DoesNotContain("{", html);
    }

    [Fact]
    public void A_name_with_html_or_a_placeholder_stays_text()
    {
        var (_, html) = ReminderMail.Build("<script>alert(1)</script>{link}{instructies}", Svc, Start, "Europe/Amsterdam", Cal, new ReminderOptions());
        Assert.DoesNotContain("<script", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;{link}{instructies}", html);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<a href"));
    }

    [Fact]
    public void Own_text_is_cleaned_first_and_then_filled_in()
    {
        var own = new ReminderOptions { Text = "<p onclick=\"x\">Hallo {naam}, morgen {dienst} om {tijd}.</p><script>x</script><p>{onbekend}</p>" };
        var (_, html) = ReminderMail.Build("Piet", Svc, Start, "Europe/Amsterdam", Cal, own);
        Assert.Contains("Hallo Piet, morgen Laptop vervangen (2021) om 10:00.", html);
        Assert.DoesNotContain("onclick", html);
        Assert.DoesNotContain("<script", html);
        Assert.Contains("{onbekend}", html);
    }

    [Fact]
    public void Without_a_web_address_the_sentence_with_the_link_is_left_out()
    {
        var (_, html) = ReminderMail.Build("Jan", Svc, Start, "Europe/Amsterdam", "", new ReminderOptions());
        Assert.DoesNotContain("Gebruik deze link", html);
        Assert.DoesNotContain("<a ", html);
        Assert.Equal("Het webadres van de app is niet ingesteld: de zin met de link wordt weggelaten.", AppointmentTexts.NoAppUrl);
    }
}

public class SendRateLimiterTests
{
    [Fact]
    public void At_most_thirty_per_minute_then_again_after_the_minute()
    {
        var l = new SendRateLimiter();
        var t = new DateTime(2026, 10, 9, 7, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 30; i++) Assert.True(l.TryTake(t.AddSeconds(i), 30));
        Assert.False(l.TryTake(t.AddSeconds(59), 30));
        Assert.True(l.TryTake(t.AddSeconds(60), 30));    // the first has left the window
        Assert.False(l.TryTake(t.AddSeconds(60.5), 30));
    }
}

public class EwsGateTests
{
    [Fact]
    public async Task Never_more_than_two_calls_at_the_same_time()
    {
        var gate = new EwsGate(TimeProvider.System);
        var running = 0;
        var max = 0;
        await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            using var slot = await gate.EnterAsync(default);
            var now = Interlocked.Increment(ref running);
            lock (gate) max = Math.Max(max, now);
            await Task.Delay(5);
            Interlocked.Decrement(ref running);
        }));
        Assert.Equal(2, EwsGate.MaxConcurrent);
        Assert.True(max <= 2, $"max {max}");
        Assert.True(gate.MaxSeenConcurrent <= 2);
    }

    [Fact]
    public async Task After_server_busy_nothing_goes_until_the_back_off_has_passed()
    {
        var time = new FixedTime(new DateTimeOffset(2026, 10, 9, 7, 0, 0, TimeSpan.Zero));
        var waits = new List<TimeSpan>();
        var gate = new EwsGate(time, (t, _) => { waits.Add(t); time.Now += t; return Task.CompletedTask; });
        gate.ServerBusy(2000);
        using (await gate.EnterAsync(default)) { }
        Assert.Equal(TimeSpan.FromSeconds(2), Assert.Single(waits));

        // Without BackOffMilliseconds: the default of 30 seconds; a very long back-off is capped.
        waits.Clear();
        gate.ServerBusy(null);
        using (await gate.EnterAsync(default)) { }
        Assert.Equal(EwsGate.DefaultBackOff, Assert.Single(waits));
        waits.Clear();
        gate.ServerBusy(int.MaxValue);
        using (await gate.EnterAsync(default)) { }
        Assert.Equal(EwsGate.MaxBackOff, Assert.Single(waits));
        // Not busy: no waiting.
        waits.Clear();
        using (await gate.EnterAsync(default)) { }
        Assert.Empty(waits);
    }

    private const string Busy = """<?xml version="1.0" encoding="utf-8"?><s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body><m:CreateItemResponse xmlns:m="http://schemas.microsoft.com/exchange/services/2006/messages" xmlns:t="http://schemas.microsoft.com/exchange/services/2006/types"><m:ResponseMessages><m:CreateItemResponseMessage ResponseClass="Error"><m:MessageText>The server cannot service this request right now. Try again later.</m:MessageText><m:ResponseCode>ErrorServerBusy</m:ResponseCode><m:DescriptiveLinkKey>0</m:DescriptiveLinkKey><m:MessageXml><t:Value Name="BackOffMilliseconds">4500</t:Value></m:MessageXml><m:Items/></m:CreateItemResponseMessage></m:ResponseMessages></m:CreateItemResponse></s:Body></s:Envelope>""";

    [Fact]
    public async Task Server_busy_is_read_with_its_back_off_and_stays_a_temporary_error()
    {
        Assert.Equal(4500, EwsSoap.Parse(Busy).BackOffMilliseconds);
        var time = new FixedTime(new DateTimeOffset(2026, 10, 9, 7, 0, 0, TimeSpan.Zero));
        var handler = new FakeEwsHandler { Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, Busy) };
        var client = new EwsClient(handler, new FakeProbes(), new FakeKerberos(), time);
        var o = new StaticCalendarOptions(new CalendarOptions { ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl" });
        var data = new AppointmentData(Guid.NewGuid(), "Onderwerp", time.Now.UtcDateTime.AddDays(1), time.Now.UtcDateTime.AddDays(1).AddMinutes(25),
            "Europe/Amsterdam", "", "", "Tekst", null);
        var r = await new EwsCalendarService(client, o).CreateAsync(data, default);
        Assert.Equal(CalendarOutcome.Transient, r.Outcome);
        Assert.Equal("ErrorServerBusy", r.ErrorCode);
        Assert.Equal(time.Now.UtcDateTime.AddMilliseconds(4500), client.Gate.BusyUntilUtc);
    }
}

public class EwsMailTests
{
    private static readonly MailData Mail = new("abcd@voorbeeld.nl", "Naam <x> ]]> & co", "[DeskSlot] Herinnering: <dienst>", "<p>Beste ]]> <b>Jan</b> &amp; co</p>");

    [Fact]
    public void The_draft_is_a_message_in_the_drafts_of_the_desk_mailbox_with_the_desk_as_from_and_one_recipient()
    {
        var xml = EwsSoap.CreateDraft(Mail, "balie@voorbeeld.nl");
        var doc = new XmlDocument();
        doc.LoadXml(xml);
        var ns = new XmlNamespaceManager(doc.NameTable);
        ns.AddNamespace("m", "http://schemas.microsoft.com/exchange/services/2006/messages");
        ns.AddNamespace("t", "http://schemas.microsoft.com/exchange/services/2006/types");
        Assert.Equal("SaveOnly", doc.SelectSingleNode("//m:CreateItem/@MessageDisposition", ns)!.Value);
        Assert.Equal("drafts", doc.SelectSingleNode("//m:SavedItemFolderId/t:DistinguishedFolderId/@Id", ns)!.Value);
        Assert.Equal("balie@voorbeeld.nl", doc.SelectSingleNode("//m:SavedItemFolderId//t:EmailAddress", ns)!.InnerText);
        Assert.Equal("balie@voorbeeld.nl", doc.SelectSingleNode("//t:Message/t:From/t:Mailbox/t:EmailAddress", ns)!.InnerText);
        Assert.Equal("abcd@voorbeeld.nl", doc.SelectSingleNode("//t:Message/t:ToRecipients/t:Mailbox/t:EmailAddress", ns)!.InnerText);
        Assert.Equal("SMTP", doc.SelectSingleNode("//t:ToRecipients/t:Mailbox/t:RoutingType", ns)!.InnerText);
        Assert.Equal("Naam <x> ]]> & co", doc.SelectSingleNode("//t:ToRecipients/t:Mailbox/t:Name", ns)!.InnerText);
        Assert.Single(doc.SelectNodes("//t:Mailbox", ns)!.Cast<XmlNode>(), n => n.ParentNode!.LocalName == "ToRecipients");
        Assert.Null(doc.SelectSingleNode("//t:CcRecipients", ns));
        Assert.Null(doc.SelectSingleNode("//t:BccRecipients", ns));
        Assert.Null(doc.SelectSingleNode("//t:Attachments", ns));
        // The HTML as text: < and ]]> in a name or the text break nothing.
        var body = doc.SelectSingleNode("//t:Message/t:Body", ns)!;
        Assert.Equal("HTML", body.Attributes!["BodyType"]!.Value);
        Assert.Equal(Mail.HtmlBody, body.InnerText);
        Assert.Equal(Mail.Subject, doc.SelectSingleNode("//t:Message/t:Subject", ns)!.InnerText);
        // The order of the schema: Subject, Body, ToRecipients, From.
        var order = doc.SelectSingleNode("//t:Message", ns)!.ChildNodes.Cast<XmlNode>().Select(n => n.LocalName).ToList();
        Assert.Equal(new[] { "Subject", "Body", "ToRecipients", "From" }, order);
    }

    [Fact]
    public void The_draft_is_sent_with_id_and_change_key_and_without_a_copy()
    {
        var xml = EwsSoap.SendDraft("AAMkconcept=", "CQAA");
        Assert.Contains("<m:SendItem SaveItemToFolder=\"false\">", xml);
        Assert.Contains("<t:ItemId Id=\"AAMkconcept=\" ChangeKey=\"CQAA\" />", xml);
        Assert.DoesNotContain("SavedItemFolderId", xml);
        Assert.Contains("<t:BaseShape>IdOnly</t:BaseShape>", EwsSoap.GetItemId("AAMkconcept="));
        Assert.Contains("DeleteType=\"HardDelete\"", EwsSoap.DeleteDraft("AAMkconcept="));
    }

    private sealed class Env
    {
        public FakeExchange Exchange { get; } = new();
        public StaticCalendarOptions Options { get; } = new(new CalendarOptions { ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl" });
        public EwsMailService Service => new(new EwsClient(Exchange, new FakeProbes(), new FakeKerberos(), TimeProvider.System), Options);
    }

    [Fact]
    public void The_fake_exchange_is_as_strict_as_exchange()
    {
        // The error of Exchange: SendItem with only the Id.
        var ex = new FakeExchange();
        var draft = ex.Answer(EwsSoap.CreateDraft(Mail, "balie@voorbeeld.nl"));
        var id = EwsSoap.Parse(draft).ItemId!;
        var withoutKey = EwsSoap.Parse(ex.Answer(EwsSoap.SendDraft(id, "x").Replace(" ChangeKey=\"x\"", "")));
        Assert.Equal("ErrorChangeKeyRequiredForWriteOperations", withoutKey.ResponseCode);
        Assert.Equal("ErrorIrresolvableConflict", EwsSoap.Parse(ex.Answer(EwsSoap.SendDraft(id, "oud"))).ResponseCode);
        Assert.Empty(ex.Sent);
        // UpdateItem without a ChangeKey only with AlwaysOverwrite, DeleteItem without one: as the real requests show.
        Assert.Equal("ErrorChangeKeyRequiredForWriteOperations",
            EwsSoap.Parse(ex.Answer(EwsSoap.UpdateAppointment(id, Appointment()).Replace("AlwaysOverwrite", "AutoResolve"))).ResponseCode);
        Assert.True(EwsSoap.Parse(ex.Answer(EwsSoap.UpdateAppointment(id, Appointment()))).IsSuccess);
        Assert.True(EwsSoap.Parse(ex.Answer(EwsSoap.DeleteDraft(id))).IsSuccess);
        Assert.Empty(ex.Drafts);
    }

    private static AppointmentData Appointment() => new(Guid.NewGuid(), "Onderwerp", new DateTime(2026, 11, 9, 9, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 11, 9, 9, 25, 0, DateTimeKind.Utc), "Europe/Amsterdam", "", "", "Tekst", null);

    [Fact]
    public async Task A_mail_is_a_draft_and_then_sent_with_its_change_key_and_nothing_stays_behind()
    {
        var env = new Env();
        var r = await env.Service.SendAsync(Mail, null, default);
        Assert.True(r.Outcome == CalendarOutcome.Ok, r.ErrorCode + " " + r.ErrorText);
        Assert.Equal(["CreateItem", "SendItem"], env.Exchange.Operations);
        Assert.Single(env.Exchange.Sent);
        Assert.Empty(env.Exchange.Drafts);
        Assert.Contains("<m:CreateItem MessageDisposition=\"SaveOnly\"", env.Exchange.Bodies[0]);
        Assert.Contains("ChangeKey=\"ck-1-1\"", env.Exchange.Bodies[1]);
    }

    [Fact]
    public async Task Without_send_as_the_error_is_lasting_with_the_dutch_text_and_the_draft_is_kept_for_the_next_try()
    {
        var env = new Env();
        env.Exchange.FailNextSend = "ErrorSendAsDenied";
        var r = await env.Service.SendAsync(Mail, null, default);
        Assert.Equal(CalendarOutcome.Permanent, r.Outcome);
        Assert.Equal("ErrorSendAsDenied", r.ErrorCode);
        Assert.Equal("Het serviceaccount mag niet versturen als de balie-postbus. Vraag de Exchange-beheerder om Send As voor het serviceaccount op de balie-postbus; zie de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange.", r.ErrorText);
        Assert.Equal("draft-1", r.DraftId);
        Assert.Single(env.Exchange.Drafts);
    }

    [Fact]
    public async Task A_retry_reads_the_current_change_key_of_the_kept_draft_and_sends_it_once()
    {
        var env = new Env();
        env.Exchange.FailNextSend = "ErrorServerBusy";
        var first = await env.Service.SendAsync(Mail, null, default);
        Assert.Equal(CalendarOutcome.Transient, first.Outcome);
        // Meanwhile the draft changed (its ChangeKey is new): the retry asks it first and never makes a second draft.
        env.Exchange.Touch("draft-1");
        var again = await env.Service.SendAsync(Mail, first.DraftId, default);
        Assert.True(again.Outcome == CalendarOutcome.Ok, again.ErrorCode);
        Assert.Equal(["CreateItem", "SendItem", "GetItem", "SendItem"], env.Exchange.Operations);
        Assert.Contains("ChangeKey=\"ck-1-2\"", env.Exchange.Bodies[^1]);
        Assert.Equal(["draft-1"], env.Exchange.Sent);
        Assert.Empty(env.Exchange.Drafts);
    }

    [Fact]
    public async Task A_kept_draft_that_is_gone_was_sent_then_and_is_not_sent_again()
    {
        var env = new Env();
        Assert.Equal(CalendarOutcome.Ok, (await env.Service.SendAsync(Mail, "draft-weg", default)).Outcome);
        Assert.Equal(["GetItem"], env.Exchange.Operations);
        Assert.Empty(env.Exchange.Sent);
    }

    [Theory]
    [InlineData("ErrorIrresolvableConflict", true)]
    [InlineData("Timeout", false)]
    public async Task A_failed_test_mail_explains_a_conflict_or_a_time_out_on_screen_and_in_the_audit_line(string code, bool sendAsHint)
    {
        // ErrorIrresolvableConflict points to Send As; a time-out only says to try again.
        using var r = new ReminderEnv();
        r.O.Options.Current.ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx";
        r.O.Options.Current.Mailbox = "balie@voorbeeld.nl";
        r.Mail.Results.Enqueue(new MailSendResult(CalendarOutcome.Transient, null, code));
        var result = await r.Service.SendTestAsync(r.E.ServiceId, "proef@voorbeeld.nl", "beheerder1");
        Assert.False(result.Ok);
        Assert.Equal(sendAsHint, result.Message.Contains("Send As"));
        if (!sendAsHint) Assert.Contains("Exchange reageerde niet op tijd; probeer het opnieuw.", result.Message);
        var line = Assert.Single(r.Audit(AuditTexts.ReminderTestFailedText));
        Assert.Contains(code + ": " + MailFailure.Explain(code), line.Details);
        Assert.DoesNotContain("proef@", line.Details);
    }

    [Fact]
    public async Task A_failed_test_mail_leaves_no_draft_in_the_desk_mailbox()
    {
        using var r = new ReminderEnv();
        r.O.Options.Current.ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx";
        r.O.Options.Current.Mailbox = "balie@voorbeeld.nl";
        var exchange = new FakeExchange { FailNextSend = "ErrorSendAsDenied" };
        var mail = new EwsMailService(new EwsClient(exchange, new FakeProbes(), new FakeKerberos(), TimeProvider.System), r.O.Options);
        var service = new ReminderService(r.E.Factory, r.Settings, r.O.Options, r.O.AppUrl, new StaticSchedulingOptions(r.E.Opt), mail, r.O.Outbox, r.Gate, r.E.Time);
        var result = await service.SendTestAsync(r.E.ServiceId, "proef@voorbeeld.nl", "beheerder1");
        Assert.False(result.Ok);
        Assert.Equal(["CreateItem", "SendItem", "DeleteItem"], exchange.Operations);
        Assert.Contains("DeleteType=\"HardDelete\"", exchange.Bodies[^1]);
        Assert.Empty(exchange.Drafts);

        // And a good test mail: draft, send with the ChangeKey, nothing left.
        var ok = await service.SendTestAsync(r.E.ServiceId, "proef@voorbeeld.nl", "beheerder1");
        Assert.True(ok.Ok, ok.Message);
        Assert.Single(exchange.Sent);
        Assert.Empty(exchange.Drafts);
    }
}

/// <summary>
/// A small Exchange for the mail tests, as strict as the real one: drafts get an Id and a
/// ChangeKey; SendItem without a ChangeKey gives ErrorChangeKeyRequiredForWriteOperations, with
/// an old one ErrorIrresolvableConflict; UpdateItem without a ChangeKey only with AlwaysOverwrite and DeleteItem
/// without one (both as the real, anonymised requests in Samples/Ews).
/// </summary>
internal sealed class FakeExchange : HttpMessageHandler
{
    private const string M = "http://schemas.microsoft.com/exchange/services/2006/messages";
    private const string T = "http://schemas.microsoft.com/exchange/services/2006/types";
    private int _next;
    public Dictionary<string, (int Number, int Version)> Drafts { get; } = new();
    public List<string> Sent { get; } = new();
    public List<string> Operations { get; } = new();
    public List<string> Bodies { get; } = new();
    /// <summary>The next SendItem fails with this code (after the checks on the ChangeKey).</summary>
    public string? FailNextSend { get; set; }
    /// <summary>The next CreateAttachment fails with this code.</summary>
    public string? FailNextAttachment { get; set; }
    /// <summary>The next call of this operation (CreateItem, CreateAttachment, GetItem, SendItem, DeleteItem) answers with this code.</summary>
    public Dictionary<string, string> FailNext { get; } = new();
    /// <summary>The next call of this operation gets no answer in time (a time-out; with AfterWork the operation is done first, then the answer is lost).</summary>
    public HashSet<string> TimeoutNext { get; } = new();
    public bool AfterWork { get; set; }
    /// <summary>At the next call of this operation the app stops (the token is cancelled).</summary>
    public (string Op, CancellationTokenSource Cts)? StopAt { get; set; }
    /// <summary>The clock of the drafts (DateTimeCreated), for FindItem on drafts left behind.</summary>
    public DateTime Now { get; set; } = new(2026, 10, 9, 14, 0, 0, DateTimeKind.Utc);
    /// <summary>Per draft when it was made and the marker in the hidden property of the app (or null: a draft of the desk itself).</summary>
    public Dictionary<string, (DateTime Created, string? Marker)> Meta { get; } = new();

    /// <summary>A draft as if made earlier, by an earlier try or by the desk itself (no marker).</summary>
    public string AddDraft(DateTime created, string? marker)
    {
        var id = "draft-" + ++_next;
        Drafts[id] = (_next, 1);
        Meta[id] = (created, marker);
        return id;
    }

    private string Key(string id) => $"ck-{Drafts[id].Number}-{Drafts[id].Version}";

    /// <summary>The draft changed (for example opened and saved): it gets a new ChangeKey.</summary>
    public void Touch(string id) => Drafts[id] = (Drafts[id].Number, Drafts[id].Version + 1);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = await request.Content!.ReadAsStringAsync(ct);
        var op = OperationOf(body);
        if (StopAt is { } stop && stop.Op == op)
        {
            StopAt = null;
            stop.Cts.Cancel();
            ct.ThrowIfCancellationRequested();
        }
        if (TimeoutNext.Remove(op))
        {
            if (AfterWork) Answer(body);
            throw new TaskCanceledException("time-out");   // as HttpClient on its time-out (EwsClient: Timeout)
        }
        return FakeEwsHandler.Xml(HttpStatusCode.OK, Answer(body));
    }

    private static string OperationOf(string body)
    {
        var doc = new XmlDocument();
        doc.LoadXml(body);
        return doc.SelectSingleNode("//*[local-name()='Body']/*")!.LocalName;
    }

    public string Answer(string body)
    {
        Bodies.Add(body);
        var doc = new XmlDocument();
        doc.LoadXml(body);
        var ns = new XmlNamespaceManager(doc.NameTable);
        ns.AddNamespace("m", M);
        ns.AddNamespace("t", T);
        var op = doc.SelectSingleNode("//*[local-name()='Body']/*")!;
        Operations.Add(op.LocalName);
        if (FailNext.Remove(op.LocalName, out var failure)) return Reply(op.LocalName, failure);
        var item = (op.SelectSingleNode(".//t:ItemId", ns) ?? op.SelectSingleNode("m:ParentItemId", ns)) as XmlElement;
        var id = item?.GetAttribute("Id") ?? "";
        var key = item?.HasAttribute("ChangeKey") == true ? item.GetAttribute("ChangeKey") : null;
        switch (op.LocalName)
        {
            case "CreateItem":
                var made = "draft-" + ++_next;
                Drafts[made] = (_next, 1);
                Meta[made] = (Now, op.SelectSingleNode(".//t:ExtendedProperty/t:Value", ns)?.InnerText);
                return Reply(op.LocalName, "NoError", $"""<m:Items><t:Message><t:ItemId Id="{made}" ChangeKey="{Key(made)}"/></t:Message></m:Items>""");
            case "GetItem":
                return Drafts.ContainsKey(id) ? Reply(op.LocalName, "NoError", $"""<m:Items><t:Message><t:ItemId Id="{id}" ChangeKey="{Key(id)}"/></t:Message></m:Items>""")
                    : Reply(op.LocalName, "ErrorItemNotFound");
            case "SendItem":
                if (!Drafts.ContainsKey(id)) return Reply(op.LocalName, "ErrorItemNotFound");
                if (string.IsNullOrEmpty(key)) return Reply(op.LocalName, "ErrorChangeKeyRequiredForWriteOperations");
                if (key != Key(id)) return Reply(op.LocalName, "ErrorIrresolvableConflict");
                if (FailNextSend is { } fail) { FailNextSend = null; return Reply(op.LocalName, fail); }
                Drafts.Remove(id);
                Sent.Add(id);
                return Reply(op.LocalName, "NoError");
            case "UpdateItem":
                if (key is null && ((XmlElement)op).GetAttribute("ConflictResolution") != "AlwaysOverwrite")
                    return Reply(op.LocalName, "ErrorChangeKeyRequiredForWriteOperations");
                return Reply(op.LocalName, "NoError", $"""<m:Items><t:CalendarItem><t:ItemId Id="{id}" ChangeKey="nieuw"/></t:CalendarItem></m:Items>""");
            // An attachment on a draft gives the draft a new ChangeKey, like Exchange (RootItemChangeKey).
            case "CreateAttachment":
                if (!Drafts.ContainsKey(id)) return Reply(op.LocalName, "ErrorItemNotFound");
                if (FailNextAttachment is { } bad) { FailNextAttachment = null; return Reply(op.LocalName, bad); }
                Touch(id);
                return Reply(op.LocalName, "NoError", $"""<m:Attachments><t:FileAttachment><t:AttachmentId Id="att-{id}" RootItemId="{id}" RootItemChangeKey="{Key(id)}"/></t:FileAttachment></m:Attachments>""");
            case "DeleteItem":
                return Drafts.Remove(id) ? Reply(op.LocalName, "NoError") : Reply(op.LocalName, "ErrorItemNotFound");
            // Drafts with the marker of the app made before the moment in the restriction.
            case "FindItem":
                var marker = (op.SelectSingleNode(".//t:IsEqualTo/t:FieldURIOrConstant/t:Constant", ns) as XmlElement)?.GetAttribute("Value");
                var before = DateTime.Parse(((XmlElement)op.SelectSingleNode(".//t:IsLessThan/t:FieldURIOrConstant/t:Constant", ns)!).GetAttribute("Value"),
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal);
                var hits = Drafts.Keys.Where(d => Meta.TryGetValue(d, out var m) && m.Marker == marker && m.Created < before)
                    .Select(d => $"""<t:Message><t:ItemId Id="{d}" ChangeKey="{Key(d)}"/></t:Message>""");
                return Reply(op.LocalName, "NoError", $"""<m:RootFolder TotalItemsInView="1" IncludesLastItemInRange="true"><t:Items>{string.Concat(hits)}</t:Items></m:RootFolder>""");
            default:
                return Reply(op.LocalName, "ErrorInvalidRequest");
        }
    }

    private static string Reply(string op, string code, string items = "") =>
        $"""<?xml version="1.0" encoding="utf-8"?><s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body><m:{op}Response xmlns:m="{M}" xmlns:t="{T}"><m:ResponseMessages><m:{op}ResponseMessage ResponseClass="{(code == "NoError" ? "Success" : "Error")}"><m:ResponseCode>{code}</m:ResponseCode>{items}</m:{op}ResponseMessage></m:ResponseMessages></m:{op}Response></s:Body></s:Envelope>""";
}

public class ReminderServiceTests
{
    [Fact]
    public async Task Sent_once_at_the_moment_and_never_again_also_not_after_a_restart()
    {
        using var r = new ReminderEnv();
        var id = await r.O.Book();
        r.At(ReminderEnv.Moment.AddMinutes(-1));
        await r.Run();
        Assert.Empty(r.Mail.Sent);
        Assert.Null(r.Row(id));

        r.At(ReminderEnv.Moment);
        var result = await r.Run();
        Assert.Equal(1, result.Sent);
        var (mail, _) = Assert.Single(r.Mail.Sent);
        Assert.Equal("abcd@voorbeeld.nl", mail.To);
        Assert.Equal("Herinnering: Laptop vervangen (Test) op maandag 12 oktober 2026", mail.Subject);
        Assert.Equal(ReminderState.Sent, r.Row(id)!.State);

        await r.Run();
        r.New();   // a restart: nothing in memory
        r.At(ReminderEnv.Moment.AddHours(2));
        await r.Run();
        Assert.Single(r.Mail.Sent);
        // One audit line per run with only numbers; none when there was nothing to do.
        var audit = Assert.Single(r.Audit(AuditTexts.ReminderRunText));
        Assert.Equal("verstuurd: 1; mislukt: 0; overgeslagen: 0", audit.Details);
        Assert.Equal(AuditWho.System, audit.Who);
    }

    [Fact]
    public async Task Two_services_running_at_once_never_send_twice()
    {
        using var r = new ReminderEnv();
        await r.O.Book();
        r.At(ReminderEnv.Moment);
        var second = new ReminderService(r.E.Factory, r.Settings, r.O.Options, r.O.AppUrl, new StaticSchedulingOptions(r.E.Opt), r.Mail, r.O.Outbox, new MaintenanceGate(), r.E.Time);
        await Task.WhenAll(r.Run(), second.RunOnceAsync());
        Assert.Single(r.Mail.Sent);
    }

    [Fact]
    public async Task No_reminder_with_zero_days()
    {
        using var r = new ReminderEnv(reminderDays: 0);
        var id = await r.O.Book();
        r.At(ReminderEnv.Moment.AddDays(2));
        await r.Run();
        Assert.Empty(r.Mail.Sent);
        Assert.Null(r.Row(id));
    }

    [Fact]
    public async Task Booked_after_the_moment_gives_no_reminder()
    {
        using var r = new ReminderEnv();
        r.At(ReminderEnv.Moment.AddMinutes(5));
        var id = await r.O.Book();
        r.At(ReminderEnv.Moment.AddHours(1));
        await r.Run();
        Assert.Empty(r.Mail.Sent);
        Assert.Null(r.Row(id));
    }

    [Fact]
    public async Task A_missed_reminder_is_caught_up_until_an_hour_before_and_not_after()
    {
        using var r = new ReminderEnv();
        var start = r.E.Slot(2).StartUtc;
        var early = await r.O.Book("ABCD", 2);
        // The app was off: the run comes an hour and a minute before the appointment.
        r.At(new DateTimeOffset(start.AddMinutes(-61), TimeSpan.Zero));
        await r.Run();
        Assert.Equal(ReminderState.Sent, r.Row(early)!.State);

        using var late = new ReminderEnv();
        var id = await late.O.Book("EFGH", 2);
        late.At(new DateTimeOffset(start.AddMinutes(-59), TimeSpan.Zero));
        await late.Run();
        Assert.Empty(late.Mail.Sent);
        Assert.Null(late.Row(id));
    }

    [Fact]
    public async Task Moving_plans_the_reminder_again_for_the_new_day_but_not_again_for_the_same_day()
    {
        using var r = new ReminderEnv();
        var id = await r.O.Book("ABCD", 2);
        r.At(ReminderEnv.Moment);
        await r.Run();
        Assert.Single(r.Mail.Sent);

        // Moved to another time on the same day: the moment has passed, so no second reminder for that day.
        r.At(ReminderEnv.Moment.AddHours(1));
        var same = await r.O.Book("ABCD", 6, replace: id);
        r.At(ReminderEnv.Moment.AddHours(2));
        await r.Run();
        Assert.Single(r.Mail.Sent);
        Assert.Null(r.Row(same));

        // Moved to a later day: a reminder for the new day (Tuesday 13 October -> Monday 12 at 09:00 = 07:00 UTC).
        var tuesday = SlotGenerator.Generate(new DateOnly(2026, 10, 13), r.E.Svc, r.E.Opt, r.E.Tz)[2];
        var h = await r.E.Booking.CreateHoldAsync("ABCD", r.E.ServiceId, tuesday.StartUtc, same);
        var moved = await r.E.Booking.BookAsync(h.HoldId, "ABCD", "Naam ABCD", "abcd@voorbeeld.nl", "Organisatie");
        Assert.True(moved.Ok, moved.Error);
        r.At(new DateTimeOffset(2026, 10, 12, 6, 59, 0, TimeSpan.Zero));
        await r.Run();
        Assert.Single(r.Mail.Sent);
        r.At(new DateTimeOffset(2026, 10, 12, 7, 0, 0, TimeSpan.Zero));
        await r.Run();
        Assert.Equal(2, r.Mail.Sent.Count);
        Assert.Contains("dinsdag 13 oktober 2026", r.Mail.Sent[1].Mail.Subject);
    }

    [Fact]
    public async Task Cancelled_ended_and_anonymous_appointments_get_no_reminder()
    {
        using var r = new ReminderEnv();
        var cancelled = await r.O.Book("ABCD", 2);
        Assert.True((await r.E.Booking.CancelAsync(cancelled, "ABCD")).Ok);
        var anonymous = await r.O.Book("EFGH", 2);
        using (var db = r.E.Factory.CreateDbContext())
        {
            var x = db.Reservations.Single(z => z.Id == anonymous);
            x.Sam = ""; x.Name = ""; x.Email = "";
            db.SaveChanges();
        }
        r.At(ReminderEnv.Moment);
        await r.Run();
        Assert.Empty(r.Mail.Sent);
        Assert.Null(r.Row(cancelled));
        Assert.Null(r.Row(anonymous));
    }

    [Fact]
    public async Task A_planned_reminder_of_an_appointment_cancelled_meanwhile_is_skipped()
    {
        using var r = new ReminderEnv();
        var id = await r.O.Book();
        r.At(ReminderEnv.Moment);
        r.Mail.Results.Enqueue(new MailSendResult(CalendarOutcome.Transient, null, "Timeout", "x"));
        await r.Run();
        Assert.Equal(ReminderState.Pending, r.Row(id)!.State);
        Assert.True((await r.E.Booking.CancelAsync(id, "ABCD")).Ok);
        r.At(ReminderEnv.Moment.AddMinutes(2));
        var result = await r.Run();
        Assert.Equal(1, result.Skipped);
        Assert.Equal(ReminderState.Skipped, r.Row(id)!.State);
        Assert.Empty(r.Mail.Sent);
    }

    [Fact]
    public async Task Nothing_goes_with_the_link_or_the_reminders_off_or_the_link_paused_and_it_waits_without_loss()
    {
        using var r = new ReminderEnv();
        var id = await r.O.Book();
        r.At(ReminderEnv.Moment);
        r.O.Options.Current.Enabled = false;
        Assert.Equal(ReminderRunStatus.Disabled, (await r.Run()).Status);
        r.O.Options.Current.Enabled = true;
        await r.Settings.SaveAsync(new ReminderOptions { Enabled = false }, "test");
        Assert.Equal(ReminderRunStatus.Disabled, (await r.Run()).Status);
        await r.Settings.SaveAsync(new ReminderOptions { Enabled = true }, "test");
        r.O.Outbox.Pause(new CalendarResult(CalendarOutcome.ConnectionProblem, null, "DNS", "weg"));
        Assert.Equal(ReminderRunStatus.Paused, (await r.Run()).Status);
        Assert.Empty(r.Mail.Sent);
        r.O.Outbox.ResetPause();
        await r.Run();
        Assert.Single(r.Mail.Sent);
        Assert.Equal(ReminderState.Sent, r.Row(id)!.State);
    }

    [Fact]
    public async Task Never_at_the_same_time_as_a_backup()
    {
        using var r = new ReminderEnv();
        await r.O.Book();
        r.At(ReminderEnv.Moment);
        Assert.True(r.Gate.TryEnter(MaintenanceTask.Backup));
        Assert.Equal(ReminderRunStatus.Busy, (await r.Run()).Status);
        Assert.Empty(r.Mail.Sent);
        r.Gate.Release();
        await r.Run();
        Assert.Single(r.Mail.Sent);
        // And a backup finds the reminders' gate with its own message.
        Assert.True(r.Gate.TryEnter(MaintenanceTask.Reminders));
        Assert.Equal(MaintenanceTask.Reminders, r.Gate.Holder);
        r.Gate.Release();
    }

    [Fact]
    public async Task Without_send_as_all_reminders_wait_with_the_message_and_event_1005_and_go_once_it_is_solved()
    {
        using var r = new ReminderEnv();
        var id = await r.O.Book();
        r.At(ReminderEnv.Moment);
        r.Mail.Results.Enqueue(FakeMailService.SendAsDenied());
        Assert.Equal(ReminderRunStatus.Blocked, (await r.Run()).Status);
        var row = r.Row(id)!;
        Assert.Equal(ReminderState.Pending, row.State);   // nothing lost
        Assert.Equal(0, row.Attempts);
        Assert.Equal("draft-1", row.DraftId);
        Assert.Equal(ReminderTexts.SendAsDenied, (await r.Service.GetStatusAsync()).BlockedReason);
        Assert.Equal([1005], r.Events.Ids);
        Assert.Contains("1 herinnering wacht", r.Events.Written[0].Message);

        // Within 15 minutes nothing is tried.
        r.At(ReminderEnv.Moment.AddMinutes(10));
        Assert.Equal(ReminderRunStatus.Blocked, (await r.Run()).Status);
        Assert.Empty(r.Mail.Sent);

        // Solved: the same draft is sent, and 1900 follows.
        r.At(ReminderEnv.Moment.AddMinutes(16));
        await r.Run();
        var (_, draft) = Assert.Single(r.Mail.Sent);
        Assert.Equal("draft-1", draft);
        Assert.Equal(ReminderState.Sent, r.Row(id)!.State);
        Assert.Null((await r.Service.GetStatusAsync()).BlockedReason);
        Assert.Equal([1005, 1900], r.Events.Ids);
    }

    [Fact]
    public async Task A_temporary_error_is_retried_and_a_lasting_one_fails_with_a_reason_and_can_be_retried()
    {
        using var r = new ReminderEnv();
        var id = await r.O.Book();
        r.At(ReminderEnv.Moment);
        r.Mail.Results.Enqueue(new MailSendResult(CalendarOutcome.Transient, "draft-9", "ErrorServerBusy", "druk"));
        await r.Run();
        var row = r.Row(id)!;
        Assert.Equal(ReminderState.Pending, row.State);
        Assert.Equal(1, row.Attempts);
        Assert.Equal(ReminderEnv.Moment.UtcDateTime.AddMinutes(1), row.NextAttemptUtc);
        Assert.Equal("draft-9", row.DraftId);

        r.At(ReminderEnv.Moment.AddMinutes(1));
        r.Mail.Results.Enqueue(new MailSendResult(CalendarOutcome.Permanent, "draft-9", "ErrorInvalidRecipients", "abcd@voorbeeld.nl is ongeldig"));
        var result = await r.Run();
        Assert.Equal(1, result.Failed);
        row = r.Row(id)!;
        Assert.Equal(ReminderState.Failed, row.State);
        Assert.Equal("Exchange weigerde de herinnering (ErrorInvalidRecipients).", row.LastErrorText);
        var status = await r.Service.GetStatusAsync();
        var failed = Assert.Single(status.Failed);
        Assert.Equal("Laptop vervangen (Test)", failed.Service);
        Assert.DoesNotContain("@", failed.Reason);

        Assert.True(await r.Service.RetryAsync(id, "beheerder1"));
        Assert.False(await r.Service.RetryAsync(id, "beheerder1"));
        Assert.Equal("beheerder1", Assert.Single(r.Audit(AuditTexts.ReminderRetriedText)).Who);
        await r.Run();
        Assert.Single(r.Mail.Sent);
        Assert.Equal("draft-9", r.Mail.Sent[0].Draft);
    }

    [Fact]
    public async Task An_address_outside_the_allowed_domains_is_skipped()
    {
        using var r = new ReminderEnv();
        r.O.Options.Current.AllowedDomains = new() { "example.com" };
        var id = await r.O.Book();
        r.At(ReminderEnv.Moment);
        var result = await r.Run();
        Assert.Equal(1, result.Skipped);
        Assert.Equal(ReminderState.Skipped, r.Row(id)!.State);
        Assert.Equal(ReminderTexts.SkippedDomain, r.Row(id)!.LastErrorText);
        Assert.Empty(r.Mail.Sent);
        Assert.Equal("verstuurd: 0; mislukt: 0; overgeslagen: 1", Assert.Single(r.Audit(AuditTexts.ReminderRunText)).Details);
    }

    [Fact]
    public async Task At_most_the_set_number_per_minute()
    {
        using var r = new ReminderEnv();
        await r.Settings.SaveAsync(new ReminderOptions { Enabled = true, PerMinute = 2 }, "test");
        foreach (var sam in new[] { "AAAA", "BBBB", "CCCC" }) await r.O.Book(sam);
        r.At(ReminderEnv.Moment);
        await r.Run();
        Assert.Equal(2, r.Mail.Sent.Count);
        r.At(ReminderEnv.Moment.AddSeconds(30));
        await r.Run();
        Assert.Equal(2, r.Mail.Sent.Count);
        r.At(ReminderEnv.Moment.AddMinutes(1));
        await r.Run();
        Assert.Equal(3, r.Mail.Sent.Count);
    }

    [Fact]
    public async Task The_test_mail_goes_to_the_typed_address_within_the_allowed_domains_and_the_audit_line_has_no_address()
    {
        using var r = new ReminderEnv();
        r.O.Options.Current.ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx";
        r.O.Options.Current.Mailbox = "balie@voorbeeld.nl";
        Assert.Equal(ReminderTexts.TestMailDomain, (await r.Service.SendTestAsync(r.E.ServiceId, "iemand@example.com", "beheerder1")).Message);
        Assert.Equal(ReminderTexts.TestMailNoAddress, (await r.Service.SendTestAsync(r.E.ServiceId, "geen adres", "beheerder1")).Message);
        Assert.Empty(r.Mail.Sent);

        var ok = await r.Service.SendTestAsync(r.E.ServiceId, "proef@voorbeeld.nl", "beheerder1");
        Assert.True(ok.Ok, ok.Message);
        var (mail, _) = Assert.Single(r.Mail.Sent);
        Assert.Equal("proef@voorbeeld.nl", mail.To);
        Assert.Contains("Beste " + AppointmentTexts.PreviewGivenName + ", dit is een herinnering", mail.HtmlBody);   // test data with a first name
        var audit = Assert.Single(r.Audit(AuditTexts.ReminderTestSentText));
        Assert.DoesNotContain("@", audit.Details);

        // Without Send As: the same Dutch reason, event 1005, the draft removed.
        r.Mail.Results.Enqueue(FakeMailService.SendAsDenied("draft-test"));
        var failed = await r.Service.SendTestAsync(r.E.ServiceId, "proef@voorbeeld.nl", "beheerder1");
        Assert.False(failed.Ok);
        Assert.Equal("De testmail is niet verstuurd: " + ReminderTexts.SendAsDenied, failed.Message);
        Assert.Equal(["draft-test"], r.Mail.Deleted);
        Assert.Equal([1005], r.Events.Ids);
        Assert.DoesNotContain("@", Assert.Single(r.Audit(AuditTexts.ReminderTestFailedText)).Details);
    }

    [Fact]
    public async Task The_status_has_counts_and_the_next_planned_moment_and_no_names()
    {
        using var r = new ReminderEnv();
        await r.O.Book("ABCD");
        var s = await r.Service.GetStatusAsync();
        Assert.Equal(0, s.SentToday);
        Assert.Equal(ReminderEnv.Moment.UtcDateTime, s.NextPlannedUtc);
        r.At(ReminderEnv.Moment);
        await r.Run();
        s = await r.Service.GetStatusAsync();
        Assert.Equal(1, s.SentToday);
        Assert.Equal(0, s.Waiting);
        Assert.Null(s.NextPlannedUtc);
    }
}
