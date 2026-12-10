using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Alerts;
using DeskSlot.Data.Reminders;
using DeskSlot.Data.Topdesk;

namespace DeskSlot.Tests;

/// <summary>
/// The alerts by e-mail. The moment comes from ProblemTracker (the same as the Windows event log: 1008 at
/// the start and every 4 hours, 1900 at the end), through a bounded queue that never makes the caller wait, with a fake
/// mail service and a fixed clock (now Monday 5 October 2026 06:00 UTC, 08:00 in Amsterdam).
/// </summary>
public class AlertTests
{
    private sealed class Env : IDisposable
    {
        public TestEnv E { get; } = new();
        public FakeMailService Mail { get; } = new();
        public FakeEvents Events { get; } = new();
        public ListLogger<AlertQueue> QueueLog { get; } = new();
        public AlertQueue Queue { get; }
        public ProblemTracker Tracker { get; }
        public TopdeskHealth Health { get; }
        public StaticCalendarOptions Calendar { get; } = new(new CalendarOptions
        {
            ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl", AllowedDomains = new() { "voorbeeld.nl" }
        });
        public StaticAppUrl AppUrl { get; }
        public AlertSettings Settings { get; }
        public AlertService Service { get; }

        public Env(bool enabled = true, string appUrl = "https://deskslot.example.nl/", int capacity = AlertQueue.Capacity)
        {
            Queue = new AlertQueue(QueueLog, capacity);
            Tracker = new ProblemTracker(Events, E.Time, Queue);
            Health = new TopdeskHealth(E.Time, Tracker);
            AppUrl = new StaticAppUrl(appUrl);
            Settings = new AlertSettings(E.Factory, Calendar);
            var (errors, _) = Settings.SaveAsync(new AlertOptions { Enabled = enabled, Recipients = new() { "beheer@voorbeeld.nl", "ICT@Voorbeeld.nl" } }, "beheerder").Result;
            Assert.Empty(errors);
            Service = new AlertService(E.Factory, Settings, Queue, Calendar, AppUrl, new StaticSchedulingOptions(E.Opt), Mail,
                new ReminderSettings(E.Factory, new ReminderSignal()), new SendRateLimiter(), E.Time);
        }

        public void Advance(TimeSpan t) => E.Time.Now += t;
        /// <summary>Two failed attempts in a row: the threshold of TopdeskHealth, so event 1008.</summary>
        public void Down(string code = "timeout") { Health.Record(false, code); Health.Record(false, code); }
        public Task Run() => Service.RunOnceAsync();
        public List<string> Subjects => Mail.Sent.Select(s => s.Mail.Subject).ToList();
        public List<AuditEntry> Audit()
        {
            using var db = E.Factory.CreateDbContext();
            return db.AuditLog.AsNoTracking().Where(a => a.Action.StartsWith("alert.") && a.Action != AuditKeys.AlertSettingsChanged).OrderBy(a => a.Id).ToList();
        }
        public void Dispose() => E.Dispose();
    }

    private const string Started = "Storing: TOPdesk geeft geen antwoord";
    private const string Repeated = "Nog steeds een storing: TOPdesk geeft geen antwoord";
    private const string Recovered = "Opgelost: TOPdesk geeft weer antwoord";

    [Fact]
    public async Task A_fault_gives_one_mail_to_all_recipients_together()
    {
        using var env = new Env();
        env.Down();
        await env.Run();
        var (mail, _) = Assert.Single(env.Mail.Sent);
        Assert.Equal(Started, mail.Subject);
        Assert.Equal("beheer@voorbeeld.nl", mail.To);
        Assert.Equal(new[] { "ict@voorbeeld.nl" }, mail.MoreTo);
        Assert.Equal(AlertRules.DraftMarker, mail.Marker);
        Assert.Equal(new[] { 1008 }, env.Events.Ids);   // the event log has it too

        // The audit line: the event, the moment and the number of recipients; never an address.
        var line = Assert.Single(env.Audit());
        Assert.Equal(AuditKeys.AlertSent, line.Action);
        Assert.DoesNotContain("@", line.Details);
        Assert.Contains("\"recipients\":2", line.Details);
    }

    [Fact]
    public async Task One_failed_attempt_gives_no_mail()
    {
        using var env = new Env();
        env.Health.Record(false, "timeout");
        await env.Run();
        Assert.Empty(env.Mail.Sent);
        Assert.Empty(env.Events.Ids);
    }

    [Fact]
    public async Task Within_four_hours_no_second_mail_after_four_hours_one_that_it_still_lasts()
    {
        using var env = new Env();
        env.Down();
        await env.Run();
        env.Advance(TimeSpan.FromHours(1));
        env.Health.Record(false, "timeout");
        await env.Run();
        Assert.Equal(new[] { Started }, env.Subjects);

        env.Advance(TimeSpan.FromHours(3));
        env.Health.Record(false, "timeout");
        await env.Run();
        Assert.Equal(new[] { Started, Repeated }, env.Subjects);
        Assert.Contains("De storing duurt nu 4 uur.", env.Mail.Sent[1].Mail.HtmlBody);
        Assert.Equal(new[] { 1008, 1008 }, env.Events.Ids);
    }

    [Fact]
    public async Task The_recovery_gives_a_mail_with_the_duration()
    {
        using var env = new Env();
        env.Down();
        await env.Run();
        env.Advance(TimeSpan.FromMinutes(95));
        env.Health.Record(true);
        await env.Run();
        Assert.Equal(new[] { Started, Recovered }, env.Subjects);
        var html = env.Mail.Sent[1].Mail.HtmlBody;
        Assert.Contains("duurde 1 uur en 35 minuten", html);
        Assert.Equal(new[] { 1008, 1900 }, env.Events.Ids);
        Assert.Equal(2, env.Audit().Count);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task With_the_switch_or_the_kind_off_no_mail(bool enabled, bool kindOn)
    {
        using var env = new Env(enabled);
        var o = await env.Settings.GetAsync();
        o.Off = kindOn ? new() : new() { 1008 };
        Assert.Empty((await env.Settings.SaveAsync(o, "beheerder")).Errors);
        env.Down();
        await env.Run();
        env.Advance(TimeSpan.FromMinutes(5));
        env.Health.Record(true);
        await env.Run();
        Assert.Empty(env.Mail.Sent);
        Assert.Equal(new[] { 1008, 1900 }, env.Events.Ids);   // the event log goes on as before
        Assert.Equal(0, env.Service.Waiting);
    }

    // ---- the observer never makes the caller wait ----

    private sealed class ThrowingObserver : IOperationalEventObserver
    {
        public void Seen(OperationalNotice notice) => throw new InvalidOperationException("waarnemer stuk");
    }

    [Fact]
    public void An_observer_that_throws_does_not_break_the_tracker_or_the_event_log()
    {
        using var e = new TestEnv();
        var events = new FakeEvents();
        var health = new TopdeskHealth(e.Time, new ProblemTracker(events, e.Time, new ThrowingObserver()));
        health.Record(false, "timeout");
        health.Record(false, "timeout");
        health.Record(true);
        Assert.Equal(new[] { 1008, 1900 }, events.Ids);
    }

    [Fact]
    public async Task A_slow_mail_service_or_a_full_queue_never_makes_Record_wait_and_a_full_queue_logs_once()
    {
        // Nobody reads the queue (the worker hangs on a slow Exchange): Record still returns at once, the notices that
        // do not fit are dropped with one log line, and the event log has every event.
        using var env = new Env(capacity: 1);
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 5; i++)
        {
            env.Down();
            env.Advance(TimeSpan.FromMinutes(1));
            env.Health.Record(true);
            env.Advance(TimeSpan.FromMinutes(1));
        }
        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds < 2000, $"Record wachtte {watch.ElapsedMilliseconds} ms");
        Assert.Equal(10, env.Events.Ids.Length);
        Assert.Single(env.QueueLog.Lines);
        Assert.Equal(AlertTexts.LogQueueFull, env.QueueLog.Lines[0]);

        // The one notice that fitted is sent.
        await env.Run();
        Assert.Single(env.Mail.Sent);
    }

    [Fact]
    public async Task A_failed_mail_is_tried_again_after_1_5_and_15_minutes_then_given_up_with_an_audit_line()
    {
        using var env = new Env();
        for (var i = 0; i < 4; i++) env.Mail.Results.Enqueue(new MailSendResult(CalendarOutcome.Transient, null, "Timeout"));
        env.Down();
        await env.Run();                                    // try 1
        Assert.Equal(1, env.Service.Waiting);
        env.Advance(TimeSpan.FromSeconds(59));
        await env.Run();                                    // not yet
        Assert.Equal(3, env.Mail.Results.Count);
        foreach (var wait in new[] { 1, 5, 15 })
        {
            env.Advance(TimeSpan.FromMinutes(wait));
            await env.Run();
        }
        Assert.Empty(env.Mail.Results);
        Assert.Empty(env.Mail.Sent);
        Assert.Equal(0, env.Service.Waiting);
        var line = Assert.Single(env.Audit());
        Assert.Equal(AuditKeys.AlertFailed, line.Action);
        Assert.Contains("Timeout", line.Details);
        Assert.DoesNotContain("@", line.Details);
        Assert.False(env.Service.Last!.Ok);
        Assert.Equal(new[] { 1008 }, env.Events.Ids);       // no event of its own: a failed alert never gives another alert
    }

    [Fact]
    public async Task A_newer_notice_of_the_same_kind_makes_an_older_retry_void()
    {
        using var env = new Env();
        env.Mail.Results.Enqueue(new MailSendResult(CalendarOutcome.Transient, null, "Timeout"));
        env.Down();
        await env.Run();                                    // "Storing" failed once, waits for a retry
        env.Advance(TimeSpan.FromSeconds(20));
        env.Health.Record(true);                            // over before the retry
        await env.Run();
        Assert.Equal(new[] { Recovered }, env.Subjects);
        Assert.Equal(0, env.Service.Waiting);
    }

    [Fact]
    public async Task A_lasting_error_such_as_send_as_is_not_tried_again()
    {
        using var env = new Env();
        env.Mail.Results.Enqueue(FakeMailService.SendAsDenied(null));
        env.Down();
        await env.Run();
        Assert.Equal(0, env.Service.Waiting);
        Assert.Equal(ReminderTexts.SendAsDenied, env.Service.Last!.Reason);
    }

    // ---- the content ----

    [Fact]
    public async Task The_mail_says_the_kind_of_fault_in_words_the_time_of_the_app_and_the_link_to_the_admin_pages()
    {
        using var env = new Env();
        env.Down("http-401");
        await env.Run();
        var html = env.Mail.Sent[0].Mail.HtmlBody;
        Assert.Contains("TOPdesk weigerde de aanmelding (401)", html);
        Assert.DoesNotContain("http-401", html);
        // 06:00 UTC is 08:00 in Amsterdam (summer time).
        Assert.Contains("maandag 5 oktober 2026 om 08:00", html);
        Assert.DoesNotContain("06:00", html);
        Assert.Contains("Gebruikers zien zolang alle tegels", html);
        Assert.Contains(AlertTexts.NoCampaigns, html);
        Assert.Contains("href=\"https://deskslot.example.nl/admin/\"", html);
        Assert.Contains(AlertTexts.Footer, html);
        Assert.DoesNotContain("@voorbeeld.nl", html);
    }

    [Fact]
    public async Task Without_a_web_address_the_sentence_with_the_link_is_left_out()
    {
        using var env = new Env(appUrl: "");
        env.Down();
        await env.Run();
        var html = env.Mail.Sent[0].Mail.HtmlBody;
        Assert.DoesNotContain(AlertTexts.SeePage, html);
        Assert.DoesNotContain("/admin/", html);
    }

    [Fact]
    public void An_unknown_code_is_never_shown_as_itself()
    {
        var (_, html) = AlertMail.Build(AlertKinds.Topdesk, AlertPhase.Started, DateTime.UtcNow, DateTime.UtcNow, ["iets-nieuws"],
            TimeZoneInfo.Utc, "", "", MailFrame.Default, null);
        Assert.DoesNotContain("iets-nieuws", html);
        Assert.Contains(AlertTexts.UnknownFault, html);
    }

    [Theory]
    [InlineData(1, "1 minuut")]
    [InlineData(40, "40 minuten")]
    [InlineData(60, "1 uur")]
    [InlineData(301, "5 uur en 1 minuut")]
    [InlineData(150, "2 uur en 30 minuten")]
    public void The_duration_in_words(int minutes, string expected) => Assert.Equal(expected, AlertRules.Duration(TimeSpan.FromMinutes(minutes)));

    // ---- the test alert ----

    [Fact]
    public async Task The_test_alert_goes_to_the_saved_recipients_also_with_the_switch_off()
    {
        using var env = new Env(enabled: false);
        var (ok, message) = await env.Service.SendTestAsync("beheerder");
        Assert.True(ok, message);
        Assert.Equal(Started + " (test)", Assert.Single(env.Subjects));
        Assert.Contains(AlertTexts.TestNote, env.Mail.Sent[0].Mail.HtmlBody);
        Assert.Equal(AuditKeys.AlertTestSent, Assert.Single(env.Audit()).Action);
        Assert.True(env.Service.Last!.Test);
    }

    [Fact]
    public async Task A_failed_test_alert_gives_the_sentence_of_a_failed_mail()
    {
        using var env = new Env();
        env.Mail.Results.Enqueue(new MailSendResult(CalendarOutcome.Permanent, null, MailFailure.IrresolvableConflict));
        var (ok, message) = await env.Service.SendTestAsync("beheerder");
        Assert.False(ok);
        Assert.Contains(MailFailure.ConflictText, message);
        var line = Assert.Single(env.Audit());
        Assert.Equal(AuditKeys.AlertTestFailed, line.Action);
        Assert.DoesNotContain("@", line.Details);
    }

    [Fact]
    public async Task Without_the_EWS_address_no_mail_and_the_reason_in_the_status()
    {
        using var env = new Env();
        env.Calendar.Current.ServiceUrl = "";
        env.Down();
        await env.Run();
        Assert.Empty(env.Mail.Sent);
        Assert.Equal(AlertTexts.NotConfigured, env.Service.Last!.Reason);
        Assert.Equal((false, AlertTexts.NotConfigured), await env.Service.SendTestAsync("beheerder"));
    }

    // ---- the recipients (the same check as the day report) ----

    [Fact]
    public void The_recipients_are_checked_like_those_of_the_day_report()
    {
        var domains = new[] { "voorbeeld.nl" };
        var outside = AlertRules.Validate(AlertRules.Clean(new AlertOptions { Recipients = new() { "iemand@example.nl" } }), domains);
        Assert.Equal(DayReportMailRules.Validate(DayReportMailRules.Clean(new DayReportMailOptions { Recipients = new() { "iemand@example.nl" } }), domains), outside);
        Assert.Contains(outside, e => e.Contains("buiten de toegestane ontvangstdomeinen"));
        Assert.Single(AlertRules.Validate(AlertRules.Clean(new AlertOptions { Recipients = new() { "geen-adres" } }), domains));
        var many = Enumerable.Range(1, 11).Select(i => $"b{i}@voorbeeld.nl").ToList();
        Assert.Contains(AlertRules.Validate(AlertRules.Clean(new AlertOptions { Recipients = many }), domains), e => e.Contains("Hooguit 10"));
        Assert.Equal(new[] { AlertTexts.NoRecipients }, AlertRules.Validate(new AlertOptions { Enabled = true }, domains));
        Assert.Empty(AlertRules.Validate(new AlertOptions(), domains));
        Assert.Equal(new[] { "a@voorbeeld.nl" }, AlertRules.Clean(new AlertOptions { Recipients = new() { " A@Voorbeeld.nl ", "", "a@voorbeeld.nl" } }).Recipients);
    }

    [Fact]
    public async Task The_audit_line_of_the_settings_names_only_the_number_of_recipients()
    {
        using var env = new Env();
        var o = await env.Settings.GetAsync();
        o.Recipients = new() { "een@voorbeeld.nl" };
        o.Off = new() { 1008 };
        var (errors, changes) = await env.Settings.SaveAsync(o, "beheerder");
        Assert.Empty(errors);
        Assert.Equal("ontvangers: 2 → 1; Storing van TOPdesk: aan → uit", changes);
        using (var db = env.E.Factory.CreateDbContext())
            Assert.All(db.AuditLog.AsNoTracking().Where(a => a.Action == AuditKeys.AlertSettingsChanged).ToList(), a => Assert.DoesNotContain("@", a.Details));
        Assert.Equal(AlertTexts.NoChanges, (await env.Settings.SaveAsync(o, "beheerder")).Changes);
    }
}
