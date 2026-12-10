using DeskSlot.Core;

namespace DeskSlot.Tests;

/// <summary>
/// The invitation campaign: the spreading over the send window, the due day of the
/// next mail (invitation and reminders), ending by itself 30 days after the deadline, and the mails themselves.
/// </summary>
public class CampaignSendingTests
{
    private static readonly TimeZoneInfo Zone = TimeZoneHelper.Find("Europe/Amsterdam");
    private static readonly DateOnly Tuesday = new(2026, 12, 1);
    private static readonly IReadOnlySet<DateOnly> NoClosed = new HashSet<DateOnly>();

    private static Campaign C(int perDay = 100, string days = "2,3,4", int every = 7, int max = 2) => new()
    {
        Id = 1, Name = "Laptops", StartDate = Tuesday, Deadline = Tuesday.AddDays(30), PerSendDay = perDay, SendDays = days,
        SendFrom = "09:00", SendUntil = "11:00", ReminderEveryDays = every, MaxReminders = max, Services = { new CampaignService { CampaignId = 1, ServiceId = 12 } }
    };

    [Theory]
    [InlineData("08:59", 0)]
    [InlineData("09:00", 1)]
    [InlineData("10:00", 51)]
    [InlineData("10:59", 100)]
    [InlineData("11:00", 0)]
    public void The_mails_of_a_day_are_spread_evenly_over_the_window(string time, int allowed) =>
        Assert.Equal(allowed, CampaignSendRules.AllowedByNow(C(), Tuesday, TimeOnly.Parse(time), NoClosed));

    private static Campaign W(int perDay, string from, string until)
    {
        var c = C(perDay: perDay);
        c.SendFrom = from;
        c.SendUntil = until;
        return c;
    }

    [Theory]   // a small maximum, the last mail always within the window
    [InlineData(2, "05:30", "11:00", "05:30", 1)]
    [InlineData(2, "05:30", "11:00", "06:36", 1)]
    [InlineData(2, "05:30", "11:00", "08:14", 1)]
    [InlineData(2, "05:30", "11:00", "08:15", 2)]
    [InlineData(2, "05:30", "11:00", "10:59", 2)]
    [InlineData(3, "16:18", "18:00", "17:59", 3)]
    [InlineData(3, "16:18", "23:00", "21:15", 3)]   // the window made longer halfway: the third may go at once
    [InlineData(3, "16:18", "23:00", "16:18", 1)]
    [InlineData(120, "09:00", "10:00", "09:59", 120)] // more mails than minutes: all of them in the last minute
    public void A_small_maximum_spreads_and_everything_is_allowed_before_the_end_of_the_window(int perDay, string from, string until, string now, int allowed) =>
        Assert.Equal(allowed, CampaignSendRules.AllowedByNow(W(perDay, from, until), Tuesday, TimeOnly.Parse(now), NoClosed));

    [Fact]
    public void The_moment_of_each_mail_is_never_after_the_last_minute_of_the_window()
    {
        var c = W(2, "05:30", "11:00");
        Assert.Equal(0, CampaignSendRules.SlotMinute(c, 0));
        Assert.Equal(165, CampaignSendRules.SlotMinute(c, 1));
        var many = W(120, "09:00", "10:00");
        Assert.Equal(59, CampaignSendRules.SlotMinute(many, 119));
        for (var n = 1; n <= 30; n++)
        {
            var x = W(n, "16:18", "18:00");
            for (var k = 0; k < n; k++)
            {
                var at = new TimeOnly(16, 18).AddMinutes(CampaignSendRules.SlotMinute(x, k));
                Assert.True(at < new TimeOnly(18, 0));
                Assert.True(CampaignSendRules.AllowedByNow(x, Tuesday, at, NoClosed) > k);   // mail k may go at its moment
            }
        }
    }

    [Fact]
    public void The_next_sending_is_never_today_with_nothing_and_names_a_moment_that_holds()
    {
        var c = W(2, "05:30", "11:00");
        // Both of today went, one person waits: not today with 0 mails, but the next send day (Wednesday) from 05:30.
        var n = CampaignSendRules.Next(c, Tuesday, new TimeOnly(9, 0), NoClosed, 2, 1, _ => 1, 0, null)!;
        Assert.Equal(Tuesday.AddDays(1), n.Day);
        Assert.Equal(new TimeOnly(5, 30), n.At);
        Assert.Equal(1, n.Count);
        // One went, one due: the second at its moment (08:15).
        n = CampaignSendRules.Next(c, Tuesday, new TimeOnly(6, 36), NoClosed, 1, 1, _ => 0, 0, null)!;
        Assert.Equal((Tuesday, new TimeOnly(8, 15), 1), (n.Day, n.At!.Value, n.Count));
        // A mail that waits for a retry (after a pause): now, also when the number of the day is used.
        n = CampaignSendRules.Next(c, Tuesday, new TimeOnly(6, 36), NoClosed, 2, 0, _ => 0, 1, new TimeOnly(6, 0))!;
        Assert.Equal(Tuesday, n.Day);
        Assert.Null(n.At);
        // Before the window: today from the start.
        n = CampaignSendRules.Next(c, Tuesday, new TimeOnly(4, 0), NoClosed, 0, 2, _ => 2, 0, null)!;
        Assert.Equal((Tuesday, new TimeOnly(5, 30), 2), (n.Day, n.At!.Value, n.Count));
        // Nothing due at all: no next sending.
        Assert.Null(CampaignSendRules.Next(c, Tuesday, new TimeOnly(9, 0), NoClosed, 0, 0, _ => 0, 0, null));
    }

    private static CampaignPerson Waiting(int id) => new()
    {
        Id = id, CampaignId = 1, Username = $"PROEF{id}", UsernameKey = $"proef{id}", Email = $"proef{id}@voorbeeld.nl", AddedUtc = new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc)
    };

    [Fact]   // the tab must not say "now, about 3 mails" while all three had a mail today
    public void When_all_waiting_had_a_mail_today_the_next_sending_is_the_next_send_day()
    {
        var c = C();
        var people = new[] { Waiting(1), Waiting(2), Waiting(3) };
        // Today they had a mail from another campaign: other participant ids, the same user names.
        var mailed = new MailedToday(people.Select(p => (100 + p.Id, p.UsernameKey, "")));
        var due = CampaignSendRules.DueNow(c, people, Tuesday, Zone, new HashSet<int>(), mailed);
        Assert.Empty(due);
        var n = CampaignSendRules.Next(c, Tuesday, new TimeOnly(9, 30), NoClosed, 0, due.Count, _ => people.Length, 0, null)!;
        Assert.Equal(Tuesday.AddDays(1), n.Day);
        Assert.Equal(new TimeOnly(9, 0), n.At);
        Assert.Equal(3, n.Count);
    }

    [Fact]
    public void When_some_had_a_mail_today_only_the_others_go_now()
    {
        var c = C();
        var people = new[] { Waiting(1), Waiting(2), Waiting(3) };
        var mailed = new MailedToday(new[] { (100, "", "proef2@voorbeeld.nl") });   // the address counts too
        var due = CampaignSendRules.DueNow(c, people, Tuesday, Zone, new HashSet<int>(), mailed);
        Assert.Equal(new[] { 1, 3 }, due.Select(p => p.Id));
        var n = CampaignSendRules.Next(c, Tuesday, new TimeOnly(9, 30), NoClosed, 0, due.Count, _ => people.Length, 0, null)!;
        Assert.Equal(Tuesday, n.Day);
        Assert.Null(n.At);   // now
        Assert.Equal(2, n.Count);
        // A participant with a mail that waits for a retry is not fresh, and a mail of this campaign today blocks too.
        Assert.Equal(new[] { 3 }, CampaignSendRules.DueNow(c, people, Tuesday, Zone, new HashSet<int> { 1 }, mailed).Select(p => p.Id));
        var self = new MailedToday();
        self.Add(people[2]);
        Assert.Equal(new[] { 1, 2 }, CampaignSendRules.DueNow(c, people, Tuesday, Zone, new HashSet<int>(), self).Select(p => p.Id));
    }

    [Fact]
    public void When_the_daily_ceiling_is_reached_the_next_sending_is_the_next_send_day()
    {
        Assert.True(CampaignSendRules.CapReached(CampaignSendRules.DailyCap));
        Assert.False(CampaignSendRules.CapReached(CampaignSendRules.DailyCap - 1));
        var n = CampaignSendRules.Next(C(), Tuesday, new TimeOnly(9, 30), NoClosed, 0, 2, _ => 2, 1, null, todayStopped: true)!;
        Assert.Equal((Tuesday.AddDays(1), new TimeOnly(9, 0), 3), (n.Day, n.At!.Value, n.Count));
    }

    [Fact]
    public void Only_on_a_send_day_that_is_an_open_day_between_start_and_deadline()
    {
        var at = new TimeOnly(10, 0);
        Assert.Equal(0, CampaignSendRules.AllowedByNow(C(), Tuesday.AddDays(-1), at, NoClosed));            // Monday: not a send day (and before the start)
        Assert.Equal(0, CampaignSendRules.AllowedByNow(C(days: "1,2,3,4,5"), Tuesday.AddDays(-1), at, NoClosed)); // before the start
        Assert.Equal(0, CampaignSendRules.AllowedByNow(C(), Tuesday, at, new HashSet<DateOnly> { Tuesday }));  // the desk is closed
        Assert.Equal(0, CampaignSendRules.AllowedByNow(C(), Tuesday.AddDays(35), at, NoClosed));              // after the deadline
        Assert.Equal(0, CampaignSendRules.AllowedByNow(C(), new DateOnly(2026, 12, 5), at, NoClosed));         // a Saturday
        Assert.True(CampaignSendRules.AllowedByNow(C(), Tuesday.AddDays(1), at, NoClosed) > 0);                // Wednesday
    }

    [Fact]
    public void An_invitation_is_due_at_the_start_and_a_reminder_after_the_term_while_the_maximum_allows()
    {
        var c = C(every: 7, max: 2);
        var waiting = new CampaignPerson { State = CampaignPersonState.Waiting };
        Assert.Equal(Tuesday, CampaignSendRules.DueDate(c, waiting, Zone));
        var mailed = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 12, 1, 9, 30, 0), Zone);
        var invited = new CampaignPerson { State = CampaignPersonState.Invited, LastMailUtc = mailed };
        Assert.Equal(Tuesday.AddDays(7), CampaignSendRules.DueDate(c, invited, Zone));
        // A change of the term counts at once (from the last mail).
        c.ReminderEveryDays = 3;
        Assert.Equal(Tuesday.AddDays(3), CampaignSendRules.DueDate(c, invited, Zone));
        invited.RemindersSent = 2;
        Assert.Null(CampaignSendRules.DueDate(c, invited, Zone));
        foreach (var s in new[] { CampaignPersonState.Booked, CampaignPersonState.BookedLate, CampaignPersonState.Dropped, CampaignPersonState.Failed })
            Assert.Null(CampaignSendRules.DueDate(c, new CampaignPerson { State = s, LastMailUtc = mailed }, Zone));
    }

    [Fact]
    public void After_the_deadline_nothing_is_due_and_30_days_later_the_campaign_ends_by_itself()
    {
        var c = C(every: 7);
        var late = new CampaignPerson { State = CampaignPersonState.Invited, LastMailUtc = TimeZoneInfo.ConvertTimeToUtc(c.Deadline.AddDays(-2).ToDateTime(new TimeOnly(10, 0)), Zone) };
        Assert.Null(CampaignSendRules.DueDate(c, late, Zone));
        Assert.False(CampaignSendRules.EndsBySelf(c, c.Deadline.AddDays(30)));
        Assert.True(CampaignSendRules.EndsBySelf(c, c.Deadline.AddDays(31)));
        Assert.Equal(CampaignPersonState.Booked, CampaignSendRules.BookedState(c, c.Deadline));
        Assert.Equal(CampaignPersonState.BookedLate, CampaignSendRules.BookedState(c, c.Deadline.AddDays(1)));
    }

    [Fact]
    public void After_a_cancellation_reminders_come_back_or_the_invitation_waits()
    {
        Assert.Equal(CampaignPersonState.Invited, CampaignSendRules.AfterCancel(new CampaignPerson { LastMailUtc = DateTime.UtcNow }));
        Assert.Equal(CampaignPersonState.Waiting, CampaignSendRules.AfterCancel(new CampaignPerson()));
    }

    [Fact]
    public void The_next_send_day_skips_days_that_are_no_send_day_and_today_after_the_window()
    {
        var c = C();
        Assert.Equal(Tuesday, CampaignSendRules.NextSendDay(c, Tuesday, new TimeOnly(8, 0), NoClosed));
        Assert.Equal(Tuesday.AddDays(1), CampaignSendRules.NextSendDay(c, Tuesday, new TimeOnly(11, 0), NoClosed));
        Assert.Equal(Tuesday.AddDays(7), CampaignSendRules.NextSendDay(c, Tuesday.AddDays(3), new TimeOnly(8, 0), NoClosed));   // Friday to Tuesday
        Assert.Null(CampaignSendRules.NextSendDay(c, c.Deadline.AddDays(1), new TimeOnly(8, 0), NoClosed));
    }

    [Fact]
    public void The_link_opens_the_calendar_of_the_service()
    {
        Assert.Equal("https://deskslot.example.nl/?service=12", CampaignSendRules.Link("https://deskslot.example.nl/", 12));
        Assert.Equal("", CampaignSendRules.Link("", 12));
    }

    private static readonly IReadOnlyList<BookedAsset> Two = [new("Laptop", "W22007"), new("Smartphone", "G20005")];

    [Fact]
    public void The_invitation_of_the_app_has_the_list_the_link_the_service_and_the_deadline_as_labels()
    {
        var c = C();
        var (subject, html) = CampaignMailBuilder.Build(CampaignMailKind.Invitation, c, "Vries, Jan de", "Jan", "Laptop vervangen", 12, Two, "https://deskslot.example.nl/");
        // The default subject with the prefix.
        Assert.Equal("Kies een tijd voor de vervanging van: Laptop W22007 en Smartphone G20005", subject);
        Assert.Contains("Beste Jan,", html);
        Assert.Contains("Het is tijd om deze apparaten te vervangen: Laptop W22007 en Smartphone G20005.", html);
        Assert.Contains("Kies een tijd waarop je bij de Servicedesk langskomt:", html);
        Assert.Contains("Afspraak: Laptop vervangen", html);
        Assert.Contains("Kies uiterlijk: " + ReportTexts.LongDate(c.Deadline), html);
        Assert.Contains("Deze uitnodiging is automatisch verstuurd door het reserveringssysteem.", html);
        Assert.DoesNotContain("Neem mee", html);
        Assert.Contains("href=\"https://deskslot.example.nl/?service=12\"", html);
        // No paragraph about phones: it only held for one environment (handleiding D says how to add it).
        Assert.DoesNotContain("NetScaler", html);
        Assert.DoesNotContain("telefoon", html);
        Assert.DoesNotContain("{", html);
    }

    [Fact]
    public void Without_assets_the_sentence_with_the_assets_goes_and_the_subject_names_the_service()
    {
        var c = C();
        var (subject, html) = CampaignMailBuilder.Build(CampaignMailKind.Invitation, c, "Jan", "Jan", "Laptop vervangen", 12, [], "https://deskslot.example.nl/");
        Assert.Equal("Kies een tijd voor de vervanging van: Laptop vervangen", subject);
        Assert.DoesNotContain("Het is tijd om deze apparaten te vervangen", html);
        Assert.Contains("Afspraak: Laptop vervangen", html);
        var (rsubject, rhtml) = CampaignMailBuilder.Build(CampaignMailKind.Reminder, c, "Jan", "Jan", "Laptop vervangen", 12, [], "https://deskslot.example.nl/");
        Assert.Equal("Herinnering: kies een tijd voor de vervanging van: Laptop vervangen", rsubject);
        Assert.DoesNotContain("We hebben nog geen afspraak", rhtml);
    }

    [Fact]
    public void The_reminder_of_the_app_has_its_own_sentences_and_its_own_closing_line()
    {
        var (_, html) = CampaignMailBuilder.Build(CampaignMailKind.Reminder, C(), "Jan", "Jan", "Laptop vervangen", 12, Two, "https://deskslot.example.nl/");
        Assert.Contains("We hebben nog geen afspraak van je gezien voor de vervanging van: Laptop W22007 en Smartphone G20005.", html);
        Assert.Contains("Kies hier een tijd:", html);
        Assert.Contains("Afspraak: Laptop vervangen", html);
        Assert.Contains("Deze herinnering is automatisch verstuurd door het reserveringssysteem.", html);
        Assert.DoesNotContain("Deze uitnodiging is automatisch", html);
    }

    [Fact]
    public void The_reminder_and_an_own_text_and_subject_of_the_campaign()
    {
        var c = C();
        var (subject, _) = CampaignMailBuilder.Build(CampaignMailKind.Reminder, c, "Jan", null, "Laptop vervangen", 12, [new("Laptop", "W22007")], "https://deskslot.example.nl/");
        Assert.Equal("Herinnering: kies een tijd voor de vervanging van: Laptop W22007", subject);

        c.SubjectPrefix = "";
        c.InvitationSubject = "Je {dienst} uiterlijk {uiterlijk}";
        c.InvitationText = "<p>Hallo {naam}, kies vóór {uiterlijk}: {link}</p>";
        var (own, html) = CampaignMailBuilder.Build(CampaignMailKind.Invitation, c, "Jan Voorbeeld", null, "Laptop vervangen", 12, Two, "https://deskslot.example.nl/");
        Assert.Equal("Je Laptop vervangen uiterlijk " + ReportTexts.LongDate(c.Deadline), own);
        Assert.Contains("Hallo Jan Voorbeeld", html);
        // Without assets {middelen} in the subject becomes the service.
        c.InvitationSubject = "";
        Assert.Equal("Kies een tijd voor de vervanging van: Laptop vervangen", CampaignMailBuilder.Subject(CampaignMailKind.Invitation, c, "Jan", "Laptop vervangen", [], c.Deadline));
    }

    [Fact]
    public void The_deadline_is_only_filled_in_in_the_mails_of_a_campaign()
    {
        var html = AppointmentHtml.Build(MailFrame.Default, "<p>Tot {uiterlijk}</p>", new AppointmentValues("Jan", "Dienst", "", "", "", ""), "voet");
        Assert.Contains("{uiterlijk}", html);
    }

    [Fact]
    public void The_texts_are_cleaned_and_checked()
    {
        var clean = CampaignSendRules.Clean(new CampaignTextsInput("  [Pr]\n ", " Onder\twerp ", "<p>Tekst<script>x</script></p>", null, null));
        Assert.Equal("[Pr] ", clean.SubjectPrefix);
        Assert.Equal("Onder werp", clean.InvitationSubject);
        Assert.DoesNotContain("script", clean.InvitationText);
        Assert.Empty(CampaignSendRules.ValidateTexts(clean));
        Assert.NotEmpty(CampaignSendRules.ValidateTexts(clean with { SubjectPrefix = new string('x', 41) }));
        Assert.NotEmpty(CampaignSendRules.ValidateTexts(clean with { ReminderSubject = new string('x', 151) }));
    }

    [Fact]
    public void Every_reason_of_a_participant_has_a_text()
    {
        Assert.Equal("Niet (meer) in TOPdesk", CampaignSendTexts.Reason(CampaignSendTexts.NotInTopdesk));
        Assert.Equal(CampaignTexts.Reason(CampaignReason.NoFittingAsset), CampaignSendTexts.Reason(nameof(CampaignReason.NoFittingAsset)));
        foreach (var s in Enum.GetValues<CampaignPersonState>()) Assert.NotEqual(s.ToString(), CampaignSendTexts.State(s));
    }
}
