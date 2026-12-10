using DeskSlot.Core;

namespace DeskSlot.Tests;

/// <summary>Which backup files may go: pure functions on names, without files.</summary>
public class BackupCleanupTests
{
    private static readonly DateTime Now = new(2026, 10, 29, 1, 30, 5);
    private static readonly BackupOptions Standard = new();

    private static string Daily(DateTime t) => BackupFiles.DailyName("app", t);
    private static IReadOnlyList<string> Delete(params string[] names) => BackupFiles.ToDelete(names, "app", Now, Standard);

    [Fact]
    public void A_daily_backup_older_than_14_days_goes_and_a_younger_one_stays()
    {
        var old = Daily(Now.AddDays(-14).AddMinutes(-1));
        var young = Daily(Now.AddDays(-14).AddMinutes(1));
        var newest = Daily(Now);
        Assert.Equal([old], Delete(old, young, newest));
    }

    [Fact]
    public void Copies_before_a_migration_or_an_update_keep_30_days()
    {
        var names = new[]
        {
            "app-before-migration-20260928-120000.db", "app-before-migration-20260930-120000.db",
            "app-before-update-20260928-120000.db", "app-before-update-20260930-120000.db", Daily(Now)
        };
        Assert.Equal(["app-before-migration-20260928-120000.db", "app-before-update-20260928-120000.db"], Delete(names));
    }

    [Fact]
    public void The_terms_come_from_the_settings()
    {
        var o = new BackupOptions { DailyRetentionDays = 3, CopyRetentionDays = 5 };
        var names = new[] { Daily(Now.AddDays(-4)), Daily(Now), "app-before-migration-20261025-010000.db", "app-before-migration-20261022-010000.db" };
        Assert.Equal(["app-before-migration-20261022-010000.db", Daily(Now.AddDays(-4))], BackupFiles.ToDelete(names, "app", Now, o));
    }

    [Fact]
    public void The_side_files_of_a_copy_before_an_update_go_with_it()
    {
        var names = new[] { "app-before-update-20260901-100000.db", "app-before-update-20260901-100000.db-wal", "app-before-update-20260901-100000.db-shm", Daily(Now) };
        Assert.Equal(["app-before-update-20260901-100000.db", "app-before-update-20260901-100000.db-shm", "app-before-update-20260901-100000.db-wal"], Delete(names));
    }

    [Theory]
    [InlineData("app-daily-20260101-013000.db.bak")]          // extra tail
    [InlineData("app-daily-20260101-013000.db.tmp")]          // our own temporary name
    [InlineData("app-daily-20260101-013000.db-wal")]          // side files only for a copy before an update
    [InlineData("app-before-migration-20260101-013000.db-shm")]
    [InlineData("App-daily-20260101-013000.db")]              // other capitals
    [InlineData("app-daily-20260101-013000.DB")]
    [InlineData("app-daily-2026011-013000.db")]               // too few digits
    [InlineData("app-daily-20261332-013000.db")]              // no real date
    [InlineData("app-daily-20260101-253000.db")]              // no real time
    [InlineData("app-weekly-20260101-013000.db")]             // another kind
    [InlineData("kopie-app-daily-20260101-013000.db")]        // another start
    [InlineData("app-daily-20260101-013000.db ")]
    [InlineData("app-daily-20260101-013000 (1).db")]
    [InlineData("app.db")]
    [InlineData("handkopie-voor-herstel.db")]
    public void A_name_that_almost_matches_always_stays(string name)
    {
        Assert.Null(BackupFiles.Parse(name, "app"));
        Assert.Empty(Delete(name, Daily(Now)));
    }

    [Fact]
    public void The_newest_daily_backup_always_stays_even_when_everything_is_too_old()
    {
        var names = new[] { Daily(Now.AddDays(-40)), Daily(Now.AddDays(-30)), Daily(Now.AddDays(-20)), "app-before-migration-20250101-010000.db" };
        Assert.Equal(["app-before-migration-20250101-010000.db", Daily(Now.AddDays(-40)), Daily(Now.AddDays(-30))], Delete(names));
    }

    [Fact]
    public void Without_any_daily_backup_the_copies_follow_their_term()
    {
        Assert.Equal(["app-before-migration-20250101-010000.db"], Delete("app-before-migration-20250101-010000.db"));
    }

    [Fact]
    public void A_date_in_the_future_stays()
    {
        Assert.Empty(Delete(Daily(Now.AddDays(3)), Daily(Now)));
    }

    [Fact]
    public void The_start_of_the_name_follows_the_database_file()
    {
        var names = new[] { "app-daily-20250101-010000.db", "reserveringen-daily-20250101-010000.db", "reserveringen-daily-20261029-010000.db" };
        Assert.Equal(["reserveringen-daily-20250101-010000.db"], BackupFiles.ToDelete(names, "reserveringen", Now, Standard));
    }

    [Fact]
    public void Names_are_built_from_the_local_time_and_the_temporary_name_matches_no_pattern()
    {
        var name = BackupFiles.DailyName("app", new DateTime(2026, 3, 9, 1, 30, 7));
        Assert.Equal("app-daily-20260309-013007.db", name);
        Assert.Equal(new BackupFile(name, BackupKind.Daily, new DateTime(2026, 3, 9, 1, 30, 7), ""), BackupFiles.Parse(name, "app"));
        var temp = BackupFiles.TempName(name);
        Assert.Null(BackupFiles.Parse(temp, "app"));
        Assert.True(BackupFiles.IsOwnTemp(temp, "app"));
        Assert.False(BackupFiles.IsOwnTemp("app-before-update-20260309-013007.db.tmp", "app"));
        Assert.False(BackupFiles.IsOwnTemp("iets-anders.tmp", "app"));
    }

    [Fact]
    public void The_list_shows_the_newest_ten_main_files()
    {
        var names = Enumerable.Range(0, 12).Select(i => Daily(Now.AddDays(-i)))
            .Append("app-before-update-20261028-120000.db").Append("app-before-update-20261028-120000.db-wal").Append("notities.txt").ToList();
        var list = BackupFiles.Newest(names, "app", BackupRules.ListCount);
        Assert.Equal(10, list.Count);
        Assert.Equal(Daily(Now), list[0].Name);
        Assert.Equal("app-before-update-20261028-120000.db", list[1].Name);
        Assert.All(list, f => Assert.True(f.IsMainFile));
    }
}

public class BackupOptionsTests
{
    [Fact]
    public void The_defaults_are_the_agreed_values()
    {
        var o = new BackupOptions();
        Assert.True(o.Enabled);
        Assert.Equal("01:30", o.Time);
        Assert.Equal(14, o.DailyRetentionDays);
        Assert.Equal(30, o.CopyRetentionDays);
        Assert.Empty(BackupRules.Validate(o));
    }

    [Theory]
    [InlineData("2:30")]
    [InlineData("24:00")]
    [InlineData("01:30:00")]
    [InlineData("")]
    [InlineData("half twee")]
    public void A_time_must_be_hh_mm(string time) =>
        Assert.Equal([BackupTexts.InvalidTime], BackupRules.Validate(new BackupOptions { Time = time }));

    [Theory]
    [InlineData(0, 30, 1)]
    [InlineData(91, 30, 1)]
    [InlineData(14, 0, 1)]
    [InlineData(14, 366, 1)]
    [InlineData(0, 0, 2)]
    [InlineData(1, 1, 0)]
    [InlineData(90, 365, 0)]
    public void The_terms_have_limits(int daily, int copies, int errors) =>
        Assert.Equal(errors, BackupRules.Validate(new BackupOptions { DailyRetentionDays = daily, CopyRetentionDays = copies }).Count);

    [Fact]
    public void Free_space_twice_the_database_and_at_least_50_mb()
    {
        Assert.Equal(50L * 1024 * 1024, BackupRules.RequiredFreeBytes(1000));
        Assert.Equal(400L * 1024 * 1024, BackupRules.RequiredFreeBytes(200L * 1024 * 1024));
    }

    [Fact]
    public void Too_old_after_36_hours_or_never()
    {
        var now = new DateTime(2026, 10, 29, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(BackupRules.TooOld(null, now));
        Assert.False(BackupRules.TooOld(now.AddHours(-36), now));
        Assert.True(BackupRules.TooOld(now.AddHours(-36).AddMinutes(-1), now));
    }
}

/// <summary>The planned moment in the time zone of the app, also on the days the clock changes (Europe/Amsterdam).</summary>
public class BackupScheduleTests
{
    private static readonly TimeZoneInfo Zone = TimeZoneHelper.Find("Europe/Amsterdam");
    private static DateTime Utc(int y, int m, int d, int h, int min) => new(y, m, d, h, min, 0, DateTimeKind.Utc);
    private static DateTime Next(DateTime afterUtc, string time) => BackupSchedule.NextRunUtc(afterUtc, TimeOnly.Parse(time), Zone);

    [Fact]
    public void Later_today_or_else_tomorrow()
    {
        // 29 October 2026 is winter time (UTC+1): 01:30 local = 00:30 UTC.
        Assert.Equal(Utc(2026, 10, 29, 0, 30), Next(Utc(2026, 10, 28, 23, 0), "01:30"));
        Assert.Equal(Utc(2026, 10, 30, 0, 30), Next(Utc(2026, 10, 29, 0, 30), "01:30"));   // strictly after
        Assert.Equal(Utc(2026, 10, 30, 0, 30), Next(Utc(2026, 10, 29, 9, 0), "01:30"));
        Assert.Equal(Utc(2026, 7, 1, 21, 45), Next(Utc(2026, 7, 1, 12, 0), "23:45"));        // summer time (UTC+2)
    }

    [Fact]
    public void A_time_that_does_not_exist_moves_to_the_first_minute_after_the_jump()
    {
        // 29 March 2026: 02:00 becomes 03:00. 02:30 does not exist; the backup runs at 03:00 summer time = 01:00 UTC.
        Assert.Equal(Utc(2026, 3, 29, 1, 0), Next(Utc(2026, 3, 28, 12, 0), "02:30"));
        // and the next day normally at 02:30 summer time
        Assert.Equal(Utc(2026, 3, 30, 0, 30), Next(Utc(2026, 3, 29, 1, 0), "02:30"));
    }

    [Fact]
    public void A_time_that_occurs_twice_runs_once_the_first_time()
    {
        // 25 October 2026: 03:00 becomes 02:00 again. 02:30 occurs at 00:30 UTC and at 01:30 UTC; only the first counts.
        Assert.Equal(Utc(2026, 10, 25, 0, 30), Next(Utc(2026, 10, 24, 12, 0), "02:30"));
        Assert.Equal(Utc(2026, 10, 26, 1, 30), Next(Utc(2026, 10, 25, 0, 30), "02:30"));
        Assert.Equal(Utc(2026, 10, 26, 1, 30), Next(Utc(2026, 10, 25, 1, 0), "02:30"));
    }

    [Fact]
    public void The_default_time_is_not_touched_by_the_clock_change()
    {
        Assert.Equal(Utc(2026, 3, 29, 0, 30), Next(Utc(2026, 3, 28, 12, 0), BackupRules.DefaultTime));    // still winter time
        Assert.Equal(Utc(2026, 3, 29, 23, 30), Next(Utc(2026, 3, 29, 0, 30), BackupRules.DefaultTime));   // summer time
        Assert.Equal(Utc(2026, 10, 24, 23, 30), Next(Utc(2026, 10, 24, 12, 0), BackupRules.DefaultTime)); // still summer time
        Assert.Equal(Utc(2026, 10, 26, 0, 30), Next(Utc(2026, 10, 24, 23, 30), BackupRules.DefaultTime)); // winter time
    }

    [Fact]
    public void Catch_up_without_a_backup_after_24_hours_or_after_a_missed_moment()
    {
        var time = TimeOnly.Parse("01:30");
        var now = Utc(2026, 10, 29, 8, 0);
        Assert.True(BackupSchedule.CatchUpNeeded(null, now, time, Zone));
        Assert.True(BackupSchedule.CatchUpNeeded(now.AddHours(-25), now, time, Zone));
        // the app was off at 01:30 today: the last one was made yesterday at 10:00 (less than 24 hours ago)
        Assert.True(BackupSchedule.CatchUpNeeded(Utc(2026, 10, 28, 9, 0), now, time, Zone));
        // today's backup is there
        Assert.False(BackupSchedule.CatchUpNeeded(Utc(2026, 10, 29, 0, 30), now, time, Zone));
        // yesterday's backup, and today's moment has not come yet
        Assert.False(BackupSchedule.CatchUpNeeded(Utc(2026, 10, 28, 0, 30), Utc(2026, 10, 29, 0, 10), time, Zone));
    }

    [Fact]
    public void Due_only_once_the_moment_after_the_anchor_has_come()
    {
        var anchor = Utc(2026, 10, 29, 9, 0);   // 10:00 local
        Assert.False(BackupSchedule.Due(anchor, Utc(2026, 10, 29, 9, 4), TimeOnly.Parse("10:05"), Zone));
        Assert.True(BackupSchedule.Due(anchor, Utc(2026, 10, 29, 9, 5), TimeOnly.Parse("10:05"), Zone));
        // a time just before the anchor (for example just set) waits for the next day
        Assert.False(BackupSchedule.Due(anchor, Utc(2026, 10, 29, 20, 0), TimeOnly.Parse("09:55"), Zone));
        Assert.True(BackupSchedule.Due(anchor, Utc(2026, 10, 30, 8, 55), TimeOnly.Parse("09:55"), Zone));
    }

    // Retries of a failed automatic backup: up to three, an hour apart, never into the next planned backup.
    [Fact]
    public void A_retry_an_hour_later_at_most_three_times()
    {
        var failed = Utc(2026, 10, 29, 0, 31);
        var nextPlanned = Utc(2026, 10, 30, 0, 30);
        Assert.Equal(3, BackupSchedule.MaxRetries);
        Assert.Equal(failed.AddHours(1), BackupSchedule.NextRetryUtc(0, failed, nextPlanned));
        Assert.Equal(failed.AddHours(1), BackupSchedule.NextRetryUtc(2, failed, nextPlanned));
        Assert.Null(BackupSchedule.NextRetryUtc(3, failed, nextPlanned));
        Assert.Null(BackupSchedule.NextRetryUtc(4, failed, nextPlanned));
    }

    [Fact]
    public void No_retry_that_would_not_come_before_the_next_planned_backup()
    {
        var failed = Utc(2026, 10, 29, 9, 0);
        Assert.Null(BackupSchedule.NextRetryUtc(0, failed, failed.AddMinutes(30)));
        Assert.Null(BackupSchedule.NextRetryUtc(0, failed, failed.AddHours(1)));            // at the same moment: the planned one
        Assert.Equal(failed.AddHours(1), BackupSchedule.NextRetryUtc(0, failed, failed.AddHours(1).AddMinutes(1)));
    }

    [Fact]
    public void A_retry_is_due_at_its_time_and_lapses_once_a_planned_moment_has_passed()
    {
        var time = TimeOnly.Parse("01:30");                                                 // 00:30 UTC in winter time
        var attempt = Utc(2026, 10, 29, 0, 30);
        var retry = Utc(2026, 10, 29, 1, 31);
        Assert.False(BackupSchedule.RetryDue(retry, attempt, Utc(2026, 10, 29, 1, 30), time, Zone));
        Assert.True(BackupSchedule.RetryDue(retry, attempt, Utc(2026, 10, 29, 1, 31), time, Zone));
        Assert.True(BackupSchedule.RetryPending(retry, attempt, Utc(2026, 10, 29, 1, 0), time, Zone));
        // the next planned moment (tomorrow 01:30) has passed: that backup takes over, the old retry no longer counts
        Assert.False(BackupSchedule.RetryPending(retry, attempt, Utc(2026, 10, 30, 0, 30), time, Zone));
        Assert.False(BackupSchedule.RetryDue(retry, attempt, Utc(2026, 10, 30, 0, 30), time, Zone));
        Assert.False(BackupSchedule.RetryDue(null, attempt, Utc(2026, 10, 29, 2, 0), time, Zone));
        Assert.False(BackupSchedule.RetryDue(retry, null, Utc(2026, 10, 29, 2, 0), time, Zone));
    }
}
