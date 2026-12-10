using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Backups;
using DeskSlot.Data.Reminders;

namespace DeskSlot.Tests;

/// <summary>Cancelling by the desk: the rules, the reason and the mail.</summary>
public class DeskCancellationRulesTests
{
    private static readonly DateTime Now = new(2026, 10, 12, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Only_booked_and_not_started_may_be_cancelled_whatever_the_change_deadline()
    {
        Assert.Null(CancellationRules.Check(ReservationStatus.Booked, false, Now.AddMinutes(1), Now));
        Assert.Equal("Started", CancellationRules.Check(ReservationStatus.Booked, false, Now, Now));   // starting now = started
        Assert.Equal("Cancelled", CancellationRules.Check(ReservationStatus.Cancelled, false, Now.AddDays(1), Now));
        Assert.Equal("NotBooked", CancellationRules.Check(ReservationStatus.Attended, false, Now.AddDays(1), Now));
        Assert.Equal("NotBooked", CancellationRules.Check(ReservationStatus.Unregistered, false, Now.AddDays(1), Now));
        Assert.Equal("Anonymous", CancellationRules.Check(ReservationStatus.Booked, true, Now.AddDays(1), Now));
    }

    [Fact]
    public void The_reason_is_plain_text_on_one_line_of_at_most_200_characters()
    {
        Assert.Equal("De balie is dicht.", CancellationRules.CleanReason("  De balie\r\n  is\tdicht.\u0007 "));
        Assert.Equal("NoReason", CancellationRules.CheckReason(CancellationRules.CleanReason(" \n ")));
        Assert.Null(CancellationRules.CheckReason(new string('a', 200)));
        Assert.Equal("ReasonTooLong", CancellationRules.CheckReason(new string('a', 201)));
        Assert.Equal("De reden mag maximaal 200 tekens hebben.", CancellationTexts.Message("ReasonTooLong"));
    }

    [Fact]
    public void No_mail_when_switched_off_or_not_configured_but_without_the_web_address_the_mail_goes()
    {
        var cal = new CalendarOptions { ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl" };
        Assert.Null(CancellationRules.NoMail(new CancellationOptions(), cal));
        Assert.True(new CancellationOptions().Enabled);   // standard on
        Assert.Equal("Off", CancellationRules.NoMail(new CancellationOptions { Enabled = false }, cal));
        Assert.Equal("MailNotConfigured", CancellationRules.NoMail(new CancellationOptions(), new CalendarOptions { Mailbox = "balie@voorbeeld.nl" }));
    }

    [Fact]
    public void The_mail_has_the_reason_encoded_the_time_and_the_link_and_no_link_sentence_without_the_web_address()
    {
        var svc = new Service { Name = "Laptop vervangen", Subtitle = "2022" };
        var start = new DateTime(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);
        var cal = "https://deskslot.example.nl/";
        var (subject, html) = CancellationMail.Build("Jan <b>Voorbeeld</b>", svc, start, "Europe/Amsterdam", "Gesloten <script>x</script> {link}", cal, new CancellationOptions(), "[DeskSlot] ");
        Assert.Equal("[DeskSlot] Afspraak geannuleerd: Laptop vervangen (2022) op maandag 12 oktober 2026", subject);
        Assert.Contains("maandag 12 oktober 2026 om 10:00", html);
        Assert.Contains("Reden: Gesloten &lt;script&gt;x&lt;/script&gt; {link}", html);   // the reason is text; {link} in it stays text
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("Jan &lt;b&gt;Voorbeeld&lt;/b&gt;", html);
        Assert.Contains(">" + CancellationTexts.LinkText + "</a>", html);
        Assert.Contains(CancellationTexts.Footer, html);

        var (_, without) = CancellationMail.Build("Jan", svc, start, "Europe/Amsterdam", "Gesloten.", "", new CancellationOptions(), "");
        Assert.DoesNotContain("Je kunt een nieuwe afspraak maken", without);
        Assert.Contains("Reden: Gesloten.", without);
    }

    [Fact]
    public void Reden_is_only_a_placeholder_in_this_mail()
    {
        var html = AppointmentHtml.Build(MailFrame.Default, "<p>[{reden}]</p>", new AppointmentValues("Jan", "Laptop", "maandag", "10:00", "", ""));
        Assert.Contains("[{reden}]", html);
    }

    [Fact]
    public void The_text_of_the_closed_days_points_to_the_page_Afspraken()
    {
        Assert.Contains("pagina Afspraken", ClosedDayTexts.Footer);
        Assert.Contains("Alle afspraken van deze dag annuleren", ClosedDayTexts.Footer);
    }
}

public class DeskCancellationServiceTests
{
    private sealed class Env : IDisposable
    {
        public OutboxEnv O { get; } = new();
        public TestEnv E => O.E;
        public FakeMailService Mail { get; } = new();
        public StaticCalendarOptions Calendar { get; } = new(new CalendarOptions
        {
            Enabled = false,   // the mail does not wait for the calendar link (like "Opnieuw uitnodigen")
            ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl",
            AllowedDomains = new() { "voorbeeld.nl" }
        });
        public StaticAppUrl AppUrl { get; } = new("https://deskslot.example.nl/");
        public CancellationSettings Settings { get; }
        public CancellationService Service { get; }

        public Env()
        {
            Settings = new CancellationSettings(E.Factory);
            Service = new CancellationService(E.Factory, Settings, new ReminderSettings(E.Factory, new ReminderSignal()), Calendar, AppUrl,
                new StaticSchedulingOptions(E.Opt), Mail, O.Outbox, new MaintenanceGate(), E.Time);
        }

        public async Task<Guid> Book(string sam = "ABCD", int slot = 2)
        {
            var r = await E.BookFor(sam, E.Slot(slot));
            Assert.True(r.Ok, r.Error);
            return r.Reservation!.Id;
        }

        public async Task<(string? Error, List<Guid> Cancelled)> Cancel(Guid id, string reason = "De balie is gesloten.") =>
            await E.Booking.CancelByDeskAsync(new[] { id }, reason, await Service.NoMailAsync(), "balie", all: false);

        public DeskCancellation Row(Guid id)
        {
            using var db = E.Factory.CreateDbContext();
            return db.DeskCancellations.AsNoTracking().Single(x => x.ReservationId == id);
        }

        public Reservation Reservation(Guid id)
        {
            using var db = E.Factory.CreateDbContext();
            return db.Reservations.AsNoTracking().Single(x => x.Id == id);
        }

        public List<AuditEntry> Audit(string key)
        {
            using var db = E.Factory.CreateDbContext();
            return db.AuditLog.AsNoTracking().Where(a => a.Action == key).OrderBy(a => a.Id).ToList();
        }

        public void Dispose() => O.Dispose();
    }

    [Fact]
    public async Task The_desk_cancels_until_the_start_also_within_the_change_deadline_with_the_cancellation_of_Exchange()
    {
        using var env = new Env();
        var id = await env.Book();
        var version = env.O.Row(id).DesiredVersion;
        // One hour before the start: the colleague may no longer (24 hours), the desk may.
        env.E.Time.Now = new DateTimeOffset(env.E.Slot(2).StartUtc.AddHours(-1), TimeSpan.Zero);
        Assert.Equal("TooLateToChange", (await env.E.Booking.CancelAsync(id, "ABCD")).Error);

        var (error, done) = await env.Cancel(id, "  De balie is\ngesloten.  ");
        Assert.Null(error);
        Assert.Equal(new[] { id }, done);
        Assert.Equal(ReservationStatus.Cancelled, env.Reservation(id).Status);
        Assert.Equal(CalendarSyncState.Pending, env.O.Row(id).State);   // the cancellation of Exchange, through the outbox
        Assert.True(env.O.Row(id).DesiredVersion > version);
        var row = env.Row(id);
        Assert.Equal("De balie is gesloten.", row.Reason);
        Assert.Equal(ReminderState.Pending, row.State);

        var line = Assert.Single(env.Audit(AuditKeys.DeskCancelled)).Shown();
        Assert.Equal("balie", line.Who);
        Assert.Contains(id.ToString(), line.Details);
        Assert.DoesNotContain("gesloten", line.Details);   // never the reason
        Assert.DoesNotContain("ABCD", line.Details);

        Assert.Equal("Cancelled", (await env.Cancel(id)).Error);
        // The colleague can book the service again (one active appointment per service: the cancelled one does not count).
        env.E.Time.Now = new DateTimeOffset(2026, 10, 5, 6, 0, 0, TimeSpan.Zero);
        Assert.True((await env.E.BookFor("ABCD", env.E.Slot(5))).Ok);
    }

    [Fact]
    public async Task Refusals_started_no_reason_too_long_and_unknown()
    {
        using var env = new Env();
        var id = await env.Book();
        Assert.Equal("NoReason", (await env.Cancel(id, "   ")).Error);
        Assert.Equal("ReasonTooLong", (await env.Cancel(id, new string('x', 201))).Error);
        Assert.Equal("NotFound", (await env.Cancel(Guid.NewGuid())).Error);
        env.E.Time.Now = new DateTimeOffset(env.E.Slot(2).StartUtc, TimeSpan.Zero);
        Assert.Equal("Started", (await env.Cancel(id)).Error);
        Assert.Equal(ReservationStatus.Booked, env.Reservation(id).Status);
        Assert.Empty(env.Audit(AuditKeys.DeskCancelled));
    }

    [Fact]
    public async Task All_of_a_day_takes_only_what_may_be_cancelled_with_one_audit_line_and_no_mail_when_switched_off()
    {
        using var env = new Env();
        var a = await env.Book("ABCD", 2);
        var b = await env.Book("EFGH", 4);
        var c = await env.Book("IJKL", 6);
        Assert.Null((await env.Cancel(c)).Error);   // already cancelled: stays out
        Assert.True((await env.Settings.SaveAsync(new CancellationOptions { Enabled = false }, "beheerder")).Errors.Count == 0);

        var (error, done) = await env.E.Booking.CancelByDeskAsync(new[] { a, b, c, Guid.NewGuid() }, "Storing.", await env.Service.NoMailAsync(), "balie", all: true);
        Assert.Null(error);
        Assert.Equal(new[] { a, b }, done);
        Assert.Equal(ReminderState.Skipped, env.Row(a).State);
        Assert.Equal(CancellationTexts.SkippedOff, env.Row(a).LastErrorText);
        var lines = env.Audit(AuditKeys.DeskCancelled);
        Assert.Equal(2, lines.Count);
        Assert.Contains("2 afspraken, met reden; geen e-mail: de e-mail bij annuleren staat uit", lines[1].Shown().Details);

        Assert.Equal("NoneToCancel", (await env.E.Booking.CancelByDeskAsync(new[] { a, b }, "Storing.", null, "balie", all: true)).Error);
        Assert.Equal(0, (await env.Service.RunOnceAsync()).Sent + env.Mail.Sent.Count);
    }

    [Fact]
    public async Task One_mail_per_appointment_with_the_reason_and_the_link()
    {
        using var env = new Env();
        var id = await env.Book();
        Assert.Null((await env.Cancel(id, "De balie is op deze dag gesloten.")).Error);
        var run = await env.Service.RunOnceAsync();
        Assert.Equal(1, run.Sent);
        var (mail, _) = Assert.Single(env.Mail.Sent);
        Assert.Equal("abcd@voorbeeld.nl", mail.To);
        Assert.Equal("Afspraak geannuleerd: Laptop vervangen (Test) op maandag 12 oktober 2026", mail.Subject);
        Assert.Contains("Reden: De balie is op deze dag gesloten.", mail.HtmlBody);
        Assert.Contains("https://deskslot.example.nl/", mail.HtmlBody);
        Assert.Equal(ReminderState.Sent, env.Row(id).State);
        Assert.Single(env.Audit(AuditKeys.DeskCancelMailSent));
        Assert.Equal(0, (await env.Service.RunOnceAsync()).Sent);
        Assert.Single(env.Mail.Sent);
    }

    [Fact]
    public async Task Send_as_missing_fails_and_can_be_tried_again_and_switching_off_before_sending_skips()
    {
        using var env = new Env();
        var id = await env.Book();
        Assert.Null((await env.Cancel(id)).Error);
        env.Mail.Results.Enqueue(FakeMailService.SendAsDenied());
        Assert.Equal(1, (await env.Service.RunOnceAsync()).Failed);
        Assert.Equal(ReminderState.Failed, env.Row(id).State);
        Assert.Equal(ReminderTexts.SendAsDenied, env.Row(id).LastErrorText);

        Assert.Equal("NotFound", (await env.Service.RetryAsync(Guid.NewGuid(), "balie")).Error);
        Assert.True((await env.Service.RetryAsync(id, "balie")).Ok);
        Assert.Equal(ReminderState.Pending, env.Row(id).State);
        Assert.Equal("NotFailed", (await env.Service.RetryAsync(id, "balie")).Error);

        Assert.True((await env.Settings.SaveAsync(new CancellationOptions { Enabled = false }, "beheerder")).Errors.Count == 0);
        Assert.Equal(1, (await env.Service.RunOnceAsync()).Skipped);
        Assert.Equal(ReminderState.Skipped, env.Row(id).State);
        Assert.Contains("draft-1", env.Mail.Deleted);
        Assert.Empty(env.Mail.Sent);
        Assert.Equal("Off", (await env.Service.RetryAsync(id, "balie")).Error);
    }

    [Fact]
    public async Task An_address_outside_the_allowed_domains_gets_no_mail()
    {
        using var env = new Env();
        env.Calendar.Current.AllowedDomains = new() { "example.nl" };
        var id = await env.Book();
        Assert.Null((await env.Cancel(id)).Error);
        Assert.Equal(1, (await env.Service.RunOnceAsync()).Skipped);
        Assert.Equal(CancellationTexts.SkippedDomain, env.Row(id).LastErrorText);
        Assert.Empty(env.Mail.Sent);
    }

    [Fact]
    public async Task The_day_list_shows_the_cancelled_appointments_with_the_reason()
    {
        using var env = new Env();
        var id = await env.Book();
        await env.Book("EFGH", 4);
        Assert.Null((await env.Cancel(id, "Ziek.")).Error);
        var list = await env.Service.GetForDayAsync(env.E.Day, null);
        var x = Assert.Single(list);
        Assert.Equal(id, x.Id);
        Assert.Equal("Ziek.", x.Reason);
        Assert.Equal("Laptop vervangen (Test)", x.Service);
        Assert.Empty(await env.Service.GetForDayAsync(env.E.Day, new HashSet<int> { env.E.ServiceId + 1000 }));
        Assert.Empty(await env.Service.GetForDayAsync(env.E.Day.AddDays(1), null));
    }

    [Fact]
    public async Task The_settings_save_with_an_audit_line_without_the_text()
    {
        using var env = new Env();
        Assert.Equal(CancellationTexts.NoChanges, (await env.Settings.SaveAsync(new CancellationOptions(), "beheerder")).Changes);
        var (errors, changes) = await env.Settings.SaveAsync(new CancellationOptions { Enabled = false, Text = "<p>Geheim {reden}</p>" }, "beheerder");
        Assert.Empty(errors);
        Assert.Equal("e-mail bij annuleren: aan → uit; tekst: gewijzigd", changes);
        Assert.DoesNotContain("Geheim", Assert.Single(env.Audit(AuditKeys.DeskCancelSettingsChanged)).Shown().Details);
        Assert.False((await env.Settings.GetAsync()).Enabled);
    }
}

/// <summary>The reason goes with the anonymisation of the clean-up task.</summary>
public class DeskCancellationRetentionTests
{
    [Fact]
    public async Task Anonymising_removes_the_row_with_the_reason()
    {
        using var e = new RetentionEnv();
        await e.SetAsync();
        var old = e.AddReservation("ABCD", e.Cutoff.AddDays(-1), ReservationStatus.Cancelled);
        var young = e.AddReservation("EFGH", e.Now.AddDays(-1), ReservationStatus.Cancelled);
        using (var db = e.Db())
        {
            foreach (var r in new[] { old, young })
                db.DeskCancellations.Add(new DeskCancellation { ReservationId = r.Id, Reason = "Ziek.", RequestedUtc = e.Now, NextAttemptUtc = e.Now, UpdatedUtc = e.Now, State = ReminderState.Sent });
            db.SaveChanges();
        }
        await e.Service.RunAsync("beheerder1");
        using var check = e.Db();
        Assert.Equal(new[] { young.Id }, check.DeskCancellations.Select(x => x.ReservationId).ToArray());
    }
}
