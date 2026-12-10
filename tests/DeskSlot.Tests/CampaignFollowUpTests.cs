using DeskSlot.Core;

namespace DeskSlot.Tests;

/// <summary>
/// The invitation campaign: "niet gereageerd", the outlook of the free places
/// and adding new participants without doubles or participants who dropped out earlier.
/// </summary>
public class CampaignFollowUpTests
{
    private static readonly TimeZoneInfo Zone = TimeZoneHelper.Find("Europe/Amsterdam");
    private static readonly DateOnly Tuesday = new(2026, 12, 1);

    private static Campaign C(int every = 7, int max = 2, int deadlineDays = 30) => new()
    {
        Id = 1, Name = "Laptops", StartDate = Tuesday, Deadline = Tuesday.AddDays(deadlineDays), ReminderEveryDays = every, MaxReminders = max,
        SendDays = "2,3,4", SendFrom = "09:00", SendUntil = "11:00"
    };

    /// <summary>A participant whose last mail went on this local day at 10:00.</summary>
    private static CampaignPerson P(CampaignPersonState state, DateOnly? lastMail = null, int reminders = 0) => new()
    {
        Id = 1, CampaignId = 1, State = state, RemindersSent = reminders,
        LastMailUtc = lastMail is { } d ? TimeZoneInfo.ConvertTimeToUtc(d.ToDateTime(new TimeOnly(10, 0)), Zone) : null
    };

    // ---------- niet gereageerd ----------

    [Fact]
    public void Not_all_reminders_sent_is_no_no_response()
    {
        var c = C();
        Assert.False(CampaignFollowUp.NoResponse(c, P(CampaignPersonState.Invited, Tuesday, 1), Tuesday.AddDays(20), Zone));
    }

    [Fact]
    public void All_reminders_sent_counts_only_one_term_after_the_last_mail()
    {
        var c = C(every: 7, max: 2);
        var last = Tuesday.AddDays(14);
        var p = P(CampaignPersonState.Invited, last, 2);
        Assert.False(CampaignFollowUp.NoResponse(c, p, last, Zone));
        Assert.False(CampaignFollowUp.NoResponse(c, p, last.AddDays(6), Zone));
        Assert.True(CampaignFollowUp.NoResponse(c, p, last.AddDays(7), Zone));
    }

    [Fact]
    public void A_maximum_of_zero_counts_one_term_after_the_invitation()
    {
        var c = C(every: 5, max: 0);
        var p = P(CampaignPersonState.Invited, Tuesday, 0);
        Assert.False(CampaignFollowUp.NoResponse(c, p, Tuesday.AddDays(4), Zone));
        Assert.True(CampaignFollowUp.NoResponse(c, p, Tuesday.AddDays(5), Zone));
    }

    [Fact]
    public void A_passed_deadline_counts_also_with_reminders_left()
    {
        var c = C(deadlineDays: 10);
        var p = P(CampaignPersonState.Invited, Tuesday, 0);
        Assert.False(CampaignFollowUp.NoResponse(c, p, Tuesday.AddDays(10), Zone));
        Assert.True(CampaignFollowUp.NoResponse(c, p, Tuesday.AddDays(11), Zone));
    }

    [Theory]
    [InlineData(CampaignPersonState.Waiting)]
    [InlineData(CampaignPersonState.Booked)]
    [InlineData(CampaignPersonState.BookedLate)]
    [InlineData(CampaignPersonState.Dropped)]
    [InlineData(CampaignPersonState.Failed)]
    public void Other_states_never_count_also_after_the_deadline(CampaignPersonState state)
    {
        var c = C(max: 0, deadlineDays: 5);
        Assert.False(CampaignFollowUp.NoResponse(c, P(state, Tuesday, 0), Tuesday.AddDays(60), Zone));
    }

    [Fact]
    public void Invited_without_a_last_mail_counts_only_after_the_deadline()
    {
        var c = C(max: 0, deadlineDays: 5);
        Assert.False(CampaignFollowUp.NoResponse(c, P(CampaignPersonState.Invited), Tuesday.AddDays(5), Zone));
        Assert.True(CampaignFollowUp.NoResponse(c, P(CampaignPersonState.Invited), Tuesday.AddDays(6), Zone));
    }

    [Fact]
    public void The_filter_knows_the_states_and_no_response()
    {
        var c = C(max: 0);
        var p = P(CampaignPersonState.Invited, Tuesday, 0);
        Assert.True(CampaignFollowUp.Matches("", c, p, Tuesday, Zone));
        Assert.True(CampaignFollowUp.Matches("Invited", c, p, Tuesday, Zone));
        Assert.False(CampaignFollowUp.Matches("Booked", c, p, Tuesday, Zone));
        Assert.False(CampaignFollowUp.Matches("NoResponse", c, p, Tuesday, Zone));
        Assert.True(CampaignFollowUp.Matches("NoResponse", c, p, Tuesday.AddDays(7), Zone));
        Assert.True(CampaignFollowUp.IsFilter(null));
        Assert.True(CampaignFollowUp.IsFilter("NoResponse"));
        Assert.False(CampaignFollowUp.IsFilter("Anything"));
    }

    [Fact]
    public void The_search_ignores_case_and_accents_as_typed_and_has_no_wildcards()
    {
        var r = new ParticipantRow("Proef, Émile", "PROEF1", "proef1@voorbeeld.nl", "Laptop vervangen", "Laptop W21001", "", "", "", "", "0");
        Assert.True(CampaignFollowUp.Found(r, "émile"));
        Assert.True(CampaignFollowUp.Found(r, "w21001"));
        Assert.False(CampaignFollowUp.Found(r, "%"));
        Assert.True(CampaignFollowUp.Found(r, null));
        Assert.Null(CampaignFollowUp.CleanSearch("  \t "));
        Assert.Equal(CampaignFollowUp.MaxSearchLength, CampaignFollowUp.CleanSearch(new string('a', 300))!.Length);
    }

    [Fact]
    public void A_row_shows_the_reason_only_when_dropped_or_failed_and_the_dates_local()
    {
        var p = P(CampaignPersonState.Dropped, Tuesday, 1);
        p.DisplayName = "Proef, Anna"; p.Username = "PROEF1"; p.Email = "proef1@voorbeeld.nl"; p.Reason = nameof(CampaignReason.NoFittingAsset);
        p.Assets = BookedAssets.Serialize([new BookedAsset("Laptop", "W21001")]);
        var invited = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 12, 1, 0, 30, 0), Zone);   // 23:30 UTC on 30 November
        var r = ParticipantTable.Row(p, "Laptop vervangen", invited, Zone);
        Assert.Equal("2026-12-01", r.InvitedOn);
        Assert.Equal("Laptop W21001", r.Assets);
        Assert.Equal("Afgevallen", r.State);
        Assert.Equal(CampaignTexts.Reason(CampaignReason.NoFittingAsset), r.Reason);
        Assert.Equal("1", r.Reminders);
        p.State = CampaignPersonState.Invited;
        Assert.Equal("", ParticipantTable.Row(p, "", null, Zone).Reason);
        Assert.Equal(ParticipantTable.Columns.Count, ParticipantTable.Values(r).Count);
        Assert.Equal(ParticipantTable.Columns.Count, ParticipantTable.Kinds.Count);
    }

    [Fact]
    public void In_an_ended_campaign_waiting_is_shown_as_never_invited_and_nothing_else_changes()
    {
        // Only the text; the stored state, the filter code and "niet gereageerd" stay the same.
        var p = P(CampaignPersonState.Waiting, Tuesday, 0);
        Assert.Equal("Wacht op de uitnodiging", ParticipantTable.Row(p, "Laptop vervangen", null, Zone).State);
        Assert.Equal(CampaignFollowUpTexts.WaitingEnded, ParticipantTable.Row(p, "Laptop vervangen", null, Zone, ended: true).State);
        Assert.Equal("Niet uitgenodigd (campagne beëindigd)", CampaignFollowUpTexts.WaitingEnded);
        Assert.Equal(CampaignPersonState.Waiting, p.State);
        foreach (var s in Enum.GetValues<CampaignPersonState>().Where(x => x != CampaignPersonState.Waiting))
            Assert.Equal(CampaignFollowUpTexts.State(s), CampaignFollowUpTexts.State(s, ended: true));
        Assert.Equal("niet uitgenodigd (campagne beëindigd)", CampaignFollowUpTexts.FilterLabel("Waiting", ended: true));
        Assert.Equal("wacht op de uitnodiging", CampaignFollowUpTexts.FilterLabel("Waiting"));
    }

    // ---------- the outlook of the free places ----------

    /// <summary>Open 09:00–10:00, 2 places, margin 0; the booking window from tomorrow, 9 weeks.</summary>
    private static SchedulingOptions Opt(int places = 2, int margin = 0) => new()
    {
        TimeZoneId = "Europe/Amsterdam", OpeningStart = "09:00", OpeningEnd = "10:00", Capacity = places, MarginMinutes = margin,
        MinDaysAhead = 1, MaxWeeksAhead = 9, Breaks = new()
    };

    private static readonly DateOnly Wednesday = Tuesday.AddDays(1);
    private static Interval At(DateOnly day, int h, int m, int minutes)
    {
        var start = TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(h, m)), Zone);
        return new Interval(start, start.AddMinutes(minutes));
    }

    [Fact]
    public void One_open_day_gives_the_place_minutes_divided_by_the_duration()
    {
        // The deadline is tomorrow (Wednesday): one day of 60 minutes × 2 places = 120; 30 minutes each: 4.
        Assert.Equal(120, CampaignRoom.FreePlaceMinutes(Wednesday, Wednesday, Opt(), Zone, [], []));
        Assert.Equal(4, CampaignRoom.Estimate(Tuesday, Wednesday, Opt(), Zone, [], [], [new RoomWeight(30, 1)]));
        // The margin counts in the length of an appointment: 25 + 5.
        Assert.Equal(4, CampaignRoom.Estimate(Tuesday, Wednesday, Opt(margin: 5), Zone, [], [], [new RoomWeight(25, 1)]));
    }

    [Fact]
    public void The_period_starts_after_the_minimum_days_and_stops_at_the_deadline_or_the_window()
    {
        Assert.Null(CampaignRoom.Period(Tuesday, Tuesday, Opt()));   // only today: cannot be booked
        Assert.Equal((Wednesday, Wednesday), CampaignRoom.Period(Tuesday, Wednesday, Opt()));
        Assert.Equal(Tuesday.AddDays(63), CampaignRoom.Period(Tuesday, Tuesday.AddYears(1), Opt())!.Value.To);
        Assert.Equal(0, CampaignRoom.Estimate(Tuesday, Tuesday, Opt(), Zone, [], [], [new RoomWeight(30, 1)]));
    }

    [Fact]
    public void Weekend_and_closed_days_have_no_room()
    {
        var opt = Opt();
        opt.ClosedDates = new() { Wednesday.ToString("yyyy-MM-dd") };
        // Wednesday closed, Thursday and Friday open, Saturday and Sunday not: 2 days × 120.
        Assert.Equal(240, CampaignRoom.FreePlaceMinutes(Wednesday, Wednesday.AddDays(4), opt, Zone, [], []));
    }

    [Fact]
    public void A_break_is_not_open()
    {
        var opt = Opt();
        opt.Breaks = new() { new BreakRange { From = "09:30", To = "09:45" } };
        Assert.Equal(90, CampaignRoom.FreePlaceMinutes(Wednesday, Wednesday, opt, Zone, [], []));
    }

    [Fact]
    public void A_deviation_per_part_of_the_day_counts_per_moment()
    {
        var overrides = new List<CapacityOverride>
        {
            new() { Date = Wednesday, From = new TimeOnly(9, 0), To = new TimeOnly(9, 30), Places = 1 },
            new() { Weekday = (int)DayOfWeek.Thursday, Places = 0 }
        };
        // Wednesday: 30 × 1 + 30 × 2 = 90; Thursday closed by 0 places.
        Assert.Equal(90, CampaignRoom.FreePlaceMinutes(Wednesday, Wednesday.AddDays(1), Opt(), Zone, overrides, []));
    }

    [Fact]
    public void Existing_appointments_with_their_margin_take_room()
    {
        // 09:00–09:25 plus a margin of 5: one place taken for 30 minutes.
        Assert.Equal(90, CampaignRoom.FreePlaceMinutes(Wednesday, Wednesday, Opt(margin: 5), Zone, [], [At(Wednesday, 9, 0, 25)]));
        // Three at once: never below 0.
        Assert.Equal(60, CampaignRoom.FreePlaceMinutes(Wednesday, Wednesday, Opt(), Zone, [],
            [At(Wednesday, 9, 0, 30), At(Wednesday, 9, 0, 30), At(Wednesday, 9, 0, 30)]));
    }

    [Fact]
    public void The_average_is_weighted_by_the_invited_per_service()
    {
        Assert.Equal(27.5, CampaignRoom.AverageMinutes([new RoomWeight(25, 3), new RoomWeight(15, 1)], 5));
        Assert.Equal(25, CampaignRoom.AverageMinutes([new RoomWeight(25, 0), new RoomWeight(15, 0)], 5));   // without counts each once
        Assert.Equal(0, CampaignRoom.AverageMinutes([], 5));
        // 120 place-minutes / 27.5 = 4.36: rounded down.
        Assert.Equal(4, CampaignRoom.Estimate(Tuesday, Wednesday, Opt(margin: 5), Zone, [], [], [new RoomWeight(25, 3), new RoomWeight(15, 1)]));
    }

    [Fact]
    public void The_sentence_has_singular_and_plural_and_a_warning_when_short()
    {
        Assert.Equal("Tot de uiterste datum is er ongeveer plaats voor 12 afspraken; 3 uitgenodigden hebben nog geen afspraak.", CampaignFollowUpTexts.RoomText(12, 3));
        Assert.Equal("Tot de uiterste datum is er ongeveer plaats voor 1 afspraak; 1 uitgenodigde heeft nog geen afspraak.", CampaignFollowUpTexts.RoomText(1, 1));
        Assert.Contains("plaats voor 1 afspraak; 2 uitgenodigden hebben", CampaignFollowUpTexts.RoomText(1, 2));
        Assert.Contains("plaats voor 0 afspraken; 1 uitgenodigde heeft", CampaignFollowUpTexts.RoomText(0, 1));
        Assert.True(CampaignFollowUpTexts.RoomShort(3, 4));
        Assert.False(CampaignFollowUpTexts.RoomShort(4, 4));
        Assert.StartsWith("Let op", CampaignFollowUpTexts.RoomWarning);
    }

    // ---------- Nieuwe deelnemers zoeken ----------

    private static CampaignCandidate Cand(string id, string username, CampaignReason reason = CampaignReason.Invited) =>
        new(id, "Naam " + id, username, username.ToLowerInvariant() + "@voorbeeld.nl", reason, reason == CampaignReason.Invited ? 12 : null, [], false);

    private static CampaignPerson Existing(string id, string username, CampaignPersonState state) =>
        new() { TopdeskId = id, Username = username, UsernameKey = username.ToLowerInvariant(), State = state };

    [Fact]
    public void Only_new_invited_people_are_added_and_dropped_ones_are_counted_apart()
    {
        var candidates = new[]
        {
            Cand("1", "NIEUW1"), Cand("1", "NIEUW1"),                         // new, twice in the selection: once
            Cand("2", "WACHT"),                                               // already a participant (waiting)
            Cand("3", "WEG"),                                                 // dropped out earlier: not again
            Cand("9", "ANDERID"),                                             // same user name as a dropped participant with another id
            Cand("5", "GEBOEKT"),                                             // booked participant
            Cand("6", "NIETUIT", CampaignReason.NoFittingAsset)               // not invited at all
        };
        var existing = new List<CampaignPerson>
        {
            Existing("2", "WACHT", CampaignPersonState.Waiting), Existing("3", "WEG", CampaignPersonState.Dropped),
            Existing("8", "anderid", CampaignPersonState.Dropped), Existing("5", "GEBOEKT", CampaignPersonState.Booked)
        };
        var (fresh, dropped) = CampaignFollowUp.NewPeople(candidates, existing);
        Assert.Equal(new[] { "1" }, fresh.Select(x => x.PersonId));
        Assert.Equal(2, dropped);
    }

    [Fact]
    public void A_person_skipped_at_start_was_never_stored_so_he_is_new()
    {
        var (fresh, dropped) = CampaignFollowUp.NewPeople([Cand("7", "LATER")], [Existing("2", "WACHT", CampaignPersonState.Invited)]);
        Assert.Single(fresh);
        Assert.Equal(0, dropped);
    }

    [Fact]
    public void The_export_has_a_file_name_without_personal_data()
    {
        Assert.Equal("deskslot-campagne-7-deelnemers.csv", CampaignFollowUp.FileName(7, "csv"));
        Assert.Equal("deskslot-campagne-7-deelnemers.xlsx", CampaignFollowUp.FileName(7, "xlsx"));
    }
}
