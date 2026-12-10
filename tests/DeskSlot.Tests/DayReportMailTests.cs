using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Backups;
using DeskSlot.Data.Ews;
using DeskSlot.Data.Reminders;
using DeskSlot.Data.Reports;

namespace DeskSlot.Tests;

/// <summary>
/// The day report by e-mail with a fixed clock: the schedule (workdays, from the set time to the end of
/// that day, once per date), the fixed rule for closed days and days without appointments, the retries with event 1006,
/// Send As missing, Nu mailen, the validation of the recipients, and the attachment through EWS.
/// Friday 9 October 2026 16:00 local is 14:00 UTC; the next workday is Monday 12 October.
/// </summary>
public class DayReportMailTests
{
    private static readonly DateOnly Monday = new(2026, 10, 12);
    private static readonly DateTimeOffset FridayAtFour = new(2026, 10, 9, 14, 0, 0, TimeSpan.Zero);

    private sealed class Env : IDisposable
    {
        public DayEnv Day { get; } = new();
        public TestEnv E => Day.E;
        public FakeMailService Mail { get; } = new();
        public FakeEvents Events { get; } = new();
        public StaticCalendarOptions Calendar { get; } = new(new CalendarOptions
        {
            ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl",
            AllowedDomains = new() { "voorbeeld.nl" }
        });
        public StaticAppUrl AppUrl { get; } = new("https://deskslot.example.nl/");
        public DayReportSettings Settings { get; }
        public DayReportService Service { get; private set; }

        public Env(bool enabled = true, DayReportTarget target = DayReportTarget.NextWorkday)
        {
            Settings = new DayReportSettings(E.Factory, Calendar);
            var (errors, _) = Settings.SaveAsync(new DayReportMailOptions
            {
                Enabled = enabled, Recipients = new() { "balie@voorbeeld.nl", "Coordinator@Voorbeeld.nl" }, SendTime = "16:00", For = target
            }, "beheerder").Result;
            Assert.Empty(errors);
            Service = New();
        }

        /// <summary>A new instance, as after a restart of the app (nothing in memory).</summary>
        public DayReportService New() => Service = new DayReportService(E.Factory, Settings, Calendar, AppUrl, new StaticSchedulingOptions(E.Opt), Mail, Day.Store,
            new LogoSettings(E.Factory), new ReportColors(), new MaintenanceGate(), E.Time, problems: new ProblemTracker(Events, E.Time));

        public void At(DateTimeOffset t) => E.Time.Now = t;
        public Task Run() => Service.RunOnceAsync();

        public DayReportSend? Row(DateOnly d)
        {
            using var db = E.Factory.CreateDbContext();
            return db.DayReports.AsNoTracking().FirstOrDefault(x => x.ReportDate == d);
        }

        public List<AuditEntry> Audit(string action)
        {
            using var db = E.Factory.CreateDbContext();
            return db.AuditLog.AsNoTracking().OrderBy(x => x.Id).ToList().Where(a => a.Action == action || a.ActionText() == action).Select(a => a.Shown()).ToList();
        }

        public void Dispose() => Day.Dispose();
    }

    // ---------- the schedule ----------

    [Fact]
    public void Due_on_a_workday_from_the_set_time_until_the_end_of_that_day()
    {
        var opt = SchedulingOptions.Standard();
        var tz = TimeZoneHelper.Find(opt.TimeZoneId);
        var o = new DayReportMailOptions { Enabled = true, SendTime = "16:00" };
        DateOnly? At(int day, int hourUtc, int minute = 0) => DayReportMailRules.Due(new DateTime(2026, 10, day, hourUtc, minute, 0, DateTimeKind.Utc), o, opt, tz);
        Assert.Null(At(9, 13, 59));              // Friday 15:59
        Assert.Equal(Monday, At(9, 14));          // Friday 16:00: the report of Monday
        Assert.Equal(Monday, At(9, 21, 59));      // Friday 23:59: still caught up
        Assert.Null(At(9, 22, 1));                // Saturday 00:01: never a day later
        Assert.Null(At(10, 14));                  // Saturday
        Assert.Equal(new DateOnly(2026, 10, 13), At(12, 14));   // Monday for Tuesday
        o.For = DayReportTarget.Today;
        Assert.Equal(new DateOnly(2026, 10, 9), At(9, 14));
        o.Enabled = false;
        Assert.Null(At(9, 14));
        // The next workday skips a closed day of the settings, like the button "Volgende werkdag".
        opt.ClosedDates.Add("2026-10-12");
        o.Enabled = true; o.For = DayReportTarget.NextWorkday;
        Assert.Equal(new DateOnly(2026, 10, 13), At(9, 14));
    }

    [Fact]
    public void Next_shows_the_coming_moment_and_its_report()
    {
        var opt = SchedulingOptions.Standard();
        var tz = TimeZoneHelper.Find(opt.TimeZoneId);
        var o = new DayReportMailOptions { Enabled = true, SendTime = "16:00" };
        var next = DayReportMailRules.Next(new DateTime(2026, 10, 9, 15, 0, 0, DateTimeKind.Utc), o, opt, tz)!.Value;   // Friday 17:00
        Assert.Equal(new DateTime(2026, 10, 12, 14, 0, 0, DateTimeKind.Utc), next.AtUtc);   // Monday 16:00
        Assert.Equal(new DateOnly(2026, 10, 13), next.Report);
    }

    // ---------- validation ----------

    [Fact]
    public void Recipients_must_be_valid_addresses_within_the_allowed_domains()
    {
        var domains = new List<string> { "voorbeeld.nl" };
        var o = DayReportMailRules.Clean(new DayReportMailOptions
        {
            Enabled = true, Recipients = new() { " Balie@Voorbeeld.nl ", "balie@voorbeeld.nl", "", "iemand@elders.example.com", "geen-adres" }, SendTime = "16:00"
        });
        Assert.Equal(["balie@voorbeeld.nl", "iemand@elders.example.com", "geen-adres"], o.Recipients);
        var errors = DayReportMailRules.Validate(o, domains);
        Assert.Contains("Het adres iemand@elders.example.com valt buiten de toegestane ontvangstdomeinen op het tabblad Verbinding.", errors);
        Assert.Contains("Geen geldig e-mailadres: geen-adres.", errors);
        Assert.Contains(DayReportMailTexts.NoRecipients, DayReportMailRules.Validate(new DayReportMailOptions { Enabled = true }, domains));
        Assert.Contains(DayReportMailTexts.BadTime, DayReportMailRules.Validate(new DayReportMailOptions { SendTime = "25:00" }, domains));
        Assert.Contains("Hooguit 10 ontvangers.", DayReportMailRules.Validate(new DayReportMailOptions
            { Recipients = Enumerable.Range(1, 11).Select(i => $"b{i}@voorbeeld.nl").ToList() }, domains));
        Assert.Empty(DayReportMailRules.Validate(new DayReportMailOptions(), domains));   // off and empty: fine
    }

    [Fact]
    public async Task The_audit_line_of_the_settings_names_what_changed_without_the_addresses()
    {
        using var env = new Env();
        var (errors, changes) = await env.Settings.SaveAsync(new DayReportMailOptions
        {
            Enabled = true, Recipients = new() { "balie@voorbeeld.nl" }, SendTime = "15:30", For = DayReportTarget.Today, Subject = "Lijst {datum}"
        }, "beheerder");
        Assert.Empty(errors);
        Assert.Equal("ontvangers: 2 → 1; tijdstip: 16:00 → 15:30; voor: volgende werkdag → vandaag; onderwerp: gewijzigd", changes);
        Assert.All(env.Audit(AuditTexts.DayReportSettingsText), a => Assert.DoesNotContain("@", a.Details));
        Assert.Equal(DayReportMailTexts.NoChanges, (await env.Settings.SaveAsync(await env.Settings.GetAsync(), "beheerder")).Changes);
    }

    // ---------- sending ----------

    [Fact]
    public async Task Sent_once_per_date_with_the_pdf_to_all_recipients_also_after_a_restart()
    {
        using var env = new Env();
        env.Day.Add(Monday, "09:00", "Jan Voorbeeld");
        env.Day.Add(Monday, "10:00", "Piet Proef", env.Day.Phone, minutes: 15);
        env.At(FridayAtFour.AddMinutes(-1));
        await env.Run();
        Assert.Empty(env.Mail.Sent);
        Assert.Null(env.Row(Monday));

        env.At(FridayAtFour);
        await env.Run();
        var (mail, draft) = Assert.Single(env.Mail.Sent);
        Assert.Null(draft);
        Assert.Equal("balie@voorbeeld.nl", mail.To);
        Assert.Equal(["coordinator@voorbeeld.nl"], mail.MoreTo);
        Assert.Equal("[DeskSlot] Afspraken voor maandag 12 oktober 2026", mail.Subject);
        Assert.Contains("Hierbij de afspraken voor maandag 12 oktober 2026: 2 afspraken.", MailText.Of(mail.HtmlBody));
        Assert.Contains("https://deskslot.example.nl/admin/", mail.HtmlBody);
        var pdf = Assert.Single(mail.Attachments!);
        Assert.Equal("afspraken-2026-10-12.pdf", pdf.Name);
        Assert.Equal("application/pdf", pdf.ContentType);
        Assert.Contains("Jan Voorbeeld", string.Join(" ", PdfText.Pages(pdf.Content)));
        Assert.Equal(ReminderState.Sent, env.Row(Monday)!.State);
        Assert.Equal(2, env.Row(Monday)!.Recipients);

        await env.Run();
        env.New();   // a restart
        env.At(FridayAtFour.AddHours(3));
        await env.Run();
        Assert.Single(env.Mail.Sent);
        var audit = Assert.Single(env.Audit(AuditTexts.DayReportSentText));
        Assert.Equal("datum 2026-10-12; 2 ontvangers", audit.Details);
        Assert.Equal(AuditWho.System, audit.Who);
    }

    [Fact]
    public async Task A_missed_moment_is_caught_up_the_same_day_but_never_the_next()
    {
        using var env = new Env();
        env.Day.Add(Monday, "09:00", "Jan Voorbeeld");
        env.At(FridayAtFour.AddHours(6));   // the app was down at 16:00 and is back at 22:00
        await env.Run();
        Assert.Single(env.Mail.Sent);

        using var late = new Env();
        late.Day.Add(Monday, "09:00", "Jan Voorbeeld");
        late.At(FridayAtFour.AddHours(9));   // Saturday 01:00: too late, and no report on a Saturday
        await late.Run();
        Assert.Empty(late.Mail.Sent);
        Assert.Null(late.Row(Monday));
    }

    [Fact]
    public async Task Nothing_goes_on_a_closed_day_or_a_day_without_appointments()
    {
        using (var env = new Env())
        {
            env.At(FridayAtFour);   // Monday has no appointments
            await env.Run();
            Assert.Empty(env.Mail.Sent);
            Assert.Equal(ReminderState.Skipped, env.Row(Monday)!.State);
            Assert.Equal(DayReportMailTexts.SkippedEmpty, env.Row(Monday)!.LastErrorText);
            Assert.Equal("datum 2026-10-12; 2 ontvangers; " + DayReportMailTexts.SkippedEmpty, Assert.Single(env.Audit(AuditTexts.DayReportSkippedText)).Details);
            // An appointment booked later that day does not bring it back: once per date.
            env.Day.Add(Monday, "09:00", "Laat Geboekt");
            env.At(FridayAtFour.AddHours(1));
            await env.Run();
            Assert.Empty(env.Mail.Sent);
        }
        using (var env = new Env())
        {
            env.Day.Add(Monday, "09:00", "Jan Voorbeeld");
            env.E.AddOverride(new CapacityOverride { Date = Monday, Places = 0, Reason = "Verhuizing" });   // the desk is closed that day
            env.At(FridayAtFour);
            await env.Run();
            Assert.Empty(env.Mail.Sent);
            Assert.Equal(DayReportMailTexts.SkippedClosed, env.Row(Monday)!.LastErrorText);
        }
    }

    [Fact]
    public async Task A_failure_is_tried_again_and_then_reported_with_event_1006()
    {
        using var env = new Env();
        env.Day.Add(Monday, "09:00", "Jan Voorbeeld");
        for (var i = 0; i < DayReportMailRules.MaxAttempts; i++) env.Mail.Results.Enqueue(new MailSendResult(CalendarOutcome.Transient, null, "ErrorServerBusy", "bezet"));
        env.At(FridayAtFour);
        await env.Run();
        Assert.Equal(ReminderState.Pending, env.Row(Monday)!.State);
        Assert.Equal(1, env.Row(Monday)!.Attempts);
        foreach (var minutes in new[] { 1, 6, 21 })
        {
            env.At(FridayAtFour.AddMinutes(minutes));
            await env.Run();
        }
        var row = env.Row(Monday)!;
        Assert.Equal(ReminderState.Failed, row.State);
        Assert.StartsWith("Na de herhaalpogingen niet verstuurd:", row.LastErrorText);
        Assert.Empty(env.Mail.Sent);
        var (id, message) = Assert.Single(env.Events.Written);
        Assert.Equal(1006, id);
        Assert.Equal("Het dagrapport per e-mail voor 2026-10-12 is niet verstuurd. Soort fout: ErrorServerBusy. Zie de pagina Agenda en e-mail, tabblad Dagrapport, en de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange.", message);
        Assert.Single(env.Audit(AuditTexts.DayReportFailedText));
        // Failed stays failed: no new mail for this date.
        env.At(FridayAtFour.AddHours(2));
        await env.Run();
        Assert.Empty(env.Mail.Sent);
    }

    [Fact]
    public async Task Without_send_as_only_this_report_fails_at_once_with_the_reason_of_decision_61()
    {
        using var env = new Env();
        env.Day.Add(Monday, "09:00", "Jan Voorbeeld");
        env.Mail.Results.Enqueue(FakeMailService.SendAsDenied());
        env.At(FridayAtFour);
        await env.Run();
        var row = env.Row(Monday)!;
        Assert.Equal(ReminderState.Failed, row.State);
        Assert.Equal(ReminderTexts.SendAsDenied, row.LastErrorText);
        Assert.Equal(["draft-1"], env.Mail.Deleted);   // the draft is removed, nothing stays in the desk mailbox
        Assert.Equal(1006, Assert.Single(env.Events.Written).Id);
    }

    [Fact]
    public async Task Nothing_is_planned_without_the_mail_settings()
    {
        using var env = new Env();
        env.Day.Add(Monday, "09:00", "Jan Voorbeeld");
        env.AppUrl.Current = "";
        env.At(FridayAtFour);
        await env.Run();
        Assert.Empty(env.Mail.Sent);
        Assert.Null(env.Row(Monday));
        Assert.Equal(DayReportMailTexts.NotConfigured, (await env.Service.GetStatusAsync()).NotPossible);
    }

    // ---------- Nu mailen ----------

    [Fact]
    public async Task Nu_mailen_sends_also_for_a_day_without_appointments_and_says_so()
    {
        using var env = new Env(enabled: false);
        env.At(FridayAtFour);
        var r = await env.Service.SendNowAsync(Monday, "balie@voorbeeld.nl", "baliemedewerker1");
        Assert.True(r.Ok, r.Message);
        var (mail, _) = Assert.Single(env.Mail.Sent);
        Assert.Contains("0 afspraken", MailText.Of(mail.HtmlBody));
        Assert.Contains(ReportTexts.Empty, MailText.Of(mail.HtmlBody));
        Assert.Contains(ReportTexts.Empty, string.Join(" ", PdfText.Pages(mail.Attachments![0].Content)));
        Assert.Null(env.Row(Monday));   // the planned report of that date is not touched
        var audit = Assert.Single(env.Audit(AuditTexts.DayReportNowText));
        Assert.Equal("datum 2026-10-12; 1 ontvanger", audit.Details);
        Assert.Equal("baliemedewerker1", audit.Who);

        Assert.Equal(DayReportMailTexts.NowOutsideDomains, (await env.Service.SendNowAsync(Monday, "iemand@elders.example.com", "x")).Message);
        Assert.Equal(DayReportMailTexts.NowBadAddress, (await env.Service.SendNowAsync(Monday, "geen adres", "x")).Message);
        env.Mail.Results.Enqueue(FakeMailService.SendAsDenied());
        var failed = await env.Service.SendNowAsync(Monday, "balie@voorbeeld.nl", "x");
        Assert.False(failed.Ok);
        Assert.Contains("Send As", failed.Message);
    }

    [Fact]
    public void The_text_fills_day_date_count_and_leaves_them_alone_elsewhere()
    {
        var (subject, html) = DayReportMail.Build(Monday, 1, null, new DayReportMailOptions { Subject = "Lijst {dag} {datum}: {aantal}" },
            "https://deskslot.example.nl/");
        Assert.Equal("Lijst maandag 12 oktober 2026: 1 afspraak", subject);
        Assert.Contains("Hierbij de afspraken voor maandag 12 oktober 2026: 1 afspraak.", MailText.Of(html));
        // In the appointment text {dag} and {aantal} are not placeholders: they stay as typed.
        var appt = AppointmentHtml.Content("<p>{dag} {aantal} {naam}</p>", new AppointmentValues("Jan", "", "", "", "", ""), new MailColors());
        Assert.Contains("{dag} {aantal} Jan", appt);
    }

    // ---------- EWS ----------

    [Fact]
    public async Task Through_ews_the_attachment_goes_on_the_draft_before_it_is_sent_to_all_recipients()
    {
        var exchange = new FakeExchange();
        var options = new StaticCalendarOptions(new CalendarOptions { ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl" });
        var service = new EwsMailService(new EwsClient(exchange, new FakeProbes(), new FakeKerberos(), TimeProvider.System), options);
        var mail = new MailData("balie@voorbeeld.nl", "", "Afspraken", "<p>x</p>", ["coordinator@voorbeeld.nl"],
            [new MailAttachment("afspraken-2026-10-12.pdf", "application/pdf", "%PDF-1.4"u8.ToArray())]);
        var r = await service.SendAsync(mail, null, default);
        Assert.True(r.Outcome == CalendarOutcome.Ok, r.ErrorCode);
        Assert.Equal(["CreateItem", "CreateAttachment", "GetItem", "SendItem"], exchange.Operations);
        Assert.Contains("<t:EmailAddress>coordinator@voorbeeld.nl</t:EmailAddress>", exchange.Bodies[0]);
        Assert.Contains("<t:Name>afspraken-2026-10-12.pdf</t:Name>", exchange.Bodies[1]);
        Assert.Contains("<t:Content>" + Convert.ToBase64String("%PDF-1.4"u8.ToArray()) + "</t:Content>", exchange.Bodies[1]);
        Assert.Contains("ChangeKey=\"ck-1-2\"", exchange.Bodies[3]);   // the new ChangeKey after the attachment
        Assert.Single(exchange.Sent);

        // A failed attachment removes the draft: nothing half is kept or sent.
        exchange.FailNextAttachment = "ErrorAttachmentSizeLimitExceeded";
        var failed = await service.SendAsync(mail, null, default);
        Assert.NotEqual(CalendarOutcome.Ok, failed.Outcome);
        Assert.Null(failed.DraftId);
        Assert.Equal("DeleteItem", exchange.Operations[^1]);
        Assert.Empty(exchange.Drafts);
    }

    // ---------- never a draft left behind, and clearer messages ----------

    private static (FakeExchange Exchange, EwsMailService Service) Ews()
    {
        var exchange = new FakeExchange();
        var options = new StaticCalendarOptions(new CalendarOptions { ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl" });
        var time = new FixedTime(new DateTimeOffset(exchange.Now));
        return (exchange, new EwsMailService(new EwsClient(exchange, new FakeProbes(), new FakeKerberos(), TimeProvider.System), options, time));
    }

    private static MailData ReportMail() => new("balie@voorbeeld.nl", "", "Afspraken", "<p>x</p>", ["coordinator@voorbeeld.nl"],
        [new MailAttachment("afspraken-2026-10-12.pdf", "application/pdf", "%PDF-1.4"u8.ToArray())], DayReportMailRules.DraftMarker);

    [Theory]
    [InlineData("CreateAttachment", "ErrorSendAsDenied")]
    [InlineData("CreateAttachment", "ErrorIrresolvableConflict")]
    [InlineData("CreateAttachment", "Timeout")]
    [InlineData("GetItem", "ErrorSendAsDenied")]
    [InlineData("GetItem", "ErrorIrresolvableConflict")]
    [InlineData("GetItem", "Timeout")]
    [InlineData("SendItem", "ErrorSendAsDenied")]
    [InlineData("SendItem", "ErrorIrresolvableConflict")]
    [InlineData("SendItem", "Timeout")]
    public async Task After_any_failure_once_the_draft_is_made_the_draft_is_removed(string step, string failure)
    {
        var (exchange, service) = Ews();
        if (failure == "Timeout") exchange.TimeoutNext.Add(step); else exchange.FailNext[step] = failure;
        var r = await service.SendOnceAsync(ReportMail(), default);
        Assert.NotEqual(CalendarOutcome.Ok, r.Outcome);
        Assert.Equal(failure, r.ErrorCode);
        Assert.False(r.DraftLeft);
        Assert.Null(r.DraftId);
        Assert.Empty(exchange.Drafts);                    // nothing left in Concepten
        Assert.Empty(exchange.Sent);
        Assert.Equal("DeleteItem", exchange.Operations[^1]);
        // The marker of the app is on the draft (to find drafts left behind), nothing else.
        Assert.Contains($"PropertyName=\"{EwsSoap.DraftProperty}\"", exchange.Bodies.First(b => b.Contains("<m:CreateItem")));
    }

    [Theory]
    [InlineData("ErrorSendAsDenied")]
    [InlineData("ErrorIrresolvableConflict")]
    [InlineData("Timeout")]
    public async Task A_failure_when_making_the_draft_leaves_nothing_to_remove(string failure)
    {
        var (exchange, service) = Ews();
        if (failure == "Timeout") exchange.TimeoutNext.Add("CreateItem"); else exchange.FailNext["CreateItem"] = failure;
        var r = await service.SendOnceAsync(ReportMail(), default);
        Assert.Equal(failure, r.ErrorCode);
        Assert.Empty(exchange.Drafts);
        Assert.DoesNotContain("DeleteItem", exchange.Operations);
    }

    [Fact]
    public async Task A_send_whose_answer_got_lost_counts_as_sent_and_never_goes_twice()
    {
        var (exchange, service) = Ews();
        exchange.TimeoutNext.Add("SendItem");
        exchange.AfterWork = true;                         // Exchange sent it, the answer did not come
        var r = await service.SendOnceAsync(ReportMail(), default);
        Assert.Equal(CalendarOutcome.Ok, r.Outcome);
        Assert.Single(exchange.Sent);
        Assert.Empty(exchange.Drafts);
    }

    [Theory]
    [InlineData("CreateAttachment")]
    [InlineData("GetItem")]
    [InlineData("SendItem")]
    public async Task When_the_app_stops_the_draft_is_still_removed(string step)
    {
        var (exchange, service) = Ews();
        using var cts = new CancellationTokenSource();
        exchange.StopAt = (step, cts);
        var r = await service.SendOnceAsync(ReportMail(), cts.Token);
        Assert.Equal(MailFailure.Cancelled, r.ErrorCode);
        Assert.Empty(exchange.Drafts);
        Assert.Empty(exchange.Sent);
    }

    [Fact]
    public async Task A_draft_that_cannot_be_removed_is_reported()
    {
        var (exchange, service) = Ews();
        exchange.FailNext["SendItem"] = "ErrorIrresolvableConflict";
        exchange.FailNext["DeleteItem"] = "ErrorInternalServerError";
        var r = await service.SendOnceAsync(ReportMail(), default);
        Assert.True(r.DraftLeft);
        Assert.Single(exchange.Drafts);
    }

    [Fact]
    public async Task Drafts_of_the_day_report_left_behind_are_removed_at_the_next_send_and_no_other_drafts()
    {
        var (exchange, service) = Ews();
        var old = exchange.AddDraft(exchange.Now.AddMinutes(-11), DayReportMailRules.DraftMarker);
        var young = exchange.AddDraft(exchange.Now.AddMinutes(-5), DayReportMailRules.DraftMarker);   // perhaps still being sent
        var desk = exchange.AddDraft(exchange.Now.AddDays(-3), null);                                 // a draft of the desk itself
        var other = exchange.AddDraft(exchange.Now.AddDays(-3), "herinnering");                        // another kind (never cleaned)
        var r = await service.SendOnceAsync(ReportMail(), default);
        Assert.Equal(CalendarOutcome.Ok, r.Outcome);
        Assert.Equal(1, r.Cleaned);
        Assert.DoesNotContain(old, exchange.Drafts.Keys);
        Assert.Contains(young, exchange.Drafts.Keys);
        Assert.Contains(desk, exchange.Drafts.Keys);
        Assert.Contains(other, exchange.Drafts.Keys);
        var find = exchange.Bodies.First(b => b.Contains("<m:FindItem"));
        Assert.Contains("Id=\"drafts\"", find);
        Assert.Contains($"PropertySetId=\"{EwsSoap.PropertySetId}\"", find);
    }

    [Fact]
    public async Task A_draft_left_behind_gives_an_audit_line_and_event_1007_without_addresses()
    {
        using var env = new Env();
        env.Day.Add(Monday, "09:00", "Jan Voorbeeld");
        env.Mail.Results.Enqueue(new MailSendResult(CalendarOutcome.Transient, "draft-9", "ErrorIrresolvableConflict"));
        env.Mail.FailDelete = true;
        env.At(FridayAtFour);
        await env.Run();
        var line = Assert.Single(env.Audit(AuditTexts.DraftLeftText));
        Assert.Equal("dagrapport datum 2026-10-12; ErrorIrresolvableConflict; het concept staat nog in Concepten van de balie-postbus", line.Details);
        Assert.Contains(env.Events.Written, w => w.Id == 1007 && w.Message.Contains("2026-10-12") && w.Message.Contains("ErrorIrresolvableConflict"));
        Assert.DoesNotContain(env.Events.Written, w => w.Message.Contains('@'));
        // The status says what to check: Send As.
        Assert.Equal(MailFailure.ConflictText, env.Row(Monday)!.LastErrorText);
        Assert.Null(env.Row(Monday)!.DraftId);            // never kept for a next try
    }

    [Fact]
    public async Task Nu_mailen_explains_a_conflict_and_a_time_out_in_the_message_and_the_audit_line()
    {
        using var env = new Env();
        env.Mail.Results.Enqueue(new MailSendResult(CalendarOutcome.Transient, null, "ErrorIrresolvableConflict"));
        var conflict = await env.Service.SendNowAsync(Monday, "balie@voorbeeld.nl", "beheerder");
        Assert.False(conflict.Ok);
        Assert.Contains("Send As", conflict.Message);
        Assert.Contains("kopje 4a. De rechten in Exchange", conflict.Message);

        env.Mail.Results.Enqueue(new MailSendResult(CalendarOutcome.Transient, null, "Timeout"));
        var timeout = await env.Service.SendNowAsync(Monday, "balie@voorbeeld.nl", "beheerder");
        Assert.Equal("Het dagrapport is niet verstuurd: Exchange reageerde niet op tijd; probeer het opnieuw.", timeout.Message);
        Assert.DoesNotContain("Send As", timeout.Message);

        var lines = env.Audit(AuditTexts.DayReportNowFailedText);
        Assert.Equal(2, lines.Count);
        Assert.Equal("datum 2026-10-12; 1 ontvanger; ErrorIrresolvableConflict: " + MailFailure.ConflictText, lines[0].Details);
        Assert.Equal("datum 2026-10-12; 1 ontvanger; Timeout: " + MailFailure.TimeoutText, lines[1].Details);
        Assert.All(lines, l => Assert.DoesNotContain("@", l.Details));
    }

    [Fact]
    public async Task The_planned_report_explains_a_time_out_and_tries_again()
    {
        using var env = new Env();
        env.Day.Add(Monday, "09:00", "Jan Voorbeeld");
        env.Mail.Results.Enqueue(new MailSendResult(CalendarOutcome.Transient, null, "Timeout"));
        env.At(FridayAtFour);
        await env.Run();
        var row = env.Row(Monday)!;
        Assert.Equal(ReminderState.Pending, row.State);
        Assert.Equal(MailFailure.TimeoutRetryText, row.LastErrorText);
        Assert.DoesNotContain("Send As", row.LastErrorText);
    }
}
