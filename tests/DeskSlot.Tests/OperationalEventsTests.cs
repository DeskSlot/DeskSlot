using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Backups;
using DeskSlot.Data.Health;
using DeskSlot.Data.Retention;

namespace DeskSlot.Tests;

/// <summary>Collects the events in memory; can also fail, to show that writing never stops the app.</summary>
internal sealed class FakeEvents : IOperationalEventLog
{
    public readonly List<(int Id, string Message)> Written = new();
    public bool Throw { get; set; }
    public void Write(OperationalEvent e, string message)
    {
        if (Throw) throw new InvalidOperationException("logboek weg");
        lock (Written) Written.Add((e.Id, message));
    }
    public int[] Ids => Written.Select(w => w.Id).ToArray();
}

/// <summary>The fixed events of the Windows event log and the health check.</summary>
public class OperationalEventsTests
{
    [Fact]
    public void The_numbers_levels_and_texts_are_the_agreed_ones()
    {
        var table = OperationalEvents.All.ToDictionary(e => e.Id);
        Assert.Equal([1001, 1002, 1003, 1004, 1005, 1006, 1007, 1008, 1009, 1100, 1900], table.Keys.Order());
        Assert.Equal(OperationalEventLevel.Warning, table[1009].Level);
        Assert.Equal(OperationalEventLevel.Error, table[1001].Level);
        Assert.Equal(OperationalEventLevel.Error, table[1002].Level);
        Assert.Equal(OperationalEventLevel.Error, table[1003].Level);
        Assert.Equal(OperationalEventLevel.Warning, table[1004].Level);
        Assert.Equal(OperationalEventLevel.Warning, table[1005].Level);
        Assert.Equal(OperationalEventLevel.Error, table[1006].Level);
        Assert.Equal(OperationalEventLevel.Warning, table[1007].Level);
        Assert.Equal(OperationalEventLevel.Warning, table[1008].Level);
        Assert.Equal(OperationalEventLevel.Information, table[1100].Level);
        Assert.Equal(OperationalEventLevel.Information, table[1900].Level);
        Assert.Equal("De automatische back-up is mislukt, ook na de herhaalpogingen. Soort fout: {0}. De oorzaak staat in het log van de applicatie en op de pagina Instellingen, tabblad Back-up.", table[1001].Text);
        Assert.Equal("De opschoontaak voor de bewaartermijn is mislukt. Soort fout: {0}. De oorzaak staat in het log van de applicatie en op de pagina Instellingen, tabblad Bewaartermijn.", table[1002].Text);
        Assert.Equal("De database of de datamap is niet beschikbaar: {0}. /health antwoordt 503.", table[1003].Text);
        Assert.Equal("De agendakoppeling werkt al {0} uur niet: {1} en {2}. Zie de pagina Agenda en e-mail.", table[1004].Text);
        Assert.Equal("Herinneringen per e-mail worden niet verstuurd: het serviceaccount mag niet versturen als de balie-postbus (Send As ontbreekt). {0}. Zie de pagina Agenda en e-mail, tabblad Herinneringen, en de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange.", table[1005].Text);
        Assert.Equal("Het dagrapport per e-mail voor {0} is niet verstuurd. Soort fout: {1}. Zie de pagina Agenda en e-mail, tabblad Dagrapport, en de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange.", table[1006].Text);
        Assert.Equal("TOPdesk geeft geen bruikbaar antwoord: twee pogingen op rij zijn mislukt. Soort fout: {0}. Gebruikers zien zolang alle tegels, en de mails van lopende campagnes wachten. Zie de pagina TOPdesk, tabblad Verbinding.", table[1008].Text);
        Assert.Equal("Uitnodigingscampagnes worden niet verstuurd: het serviceaccount mag niet versturen als de balie-postbus (Send As ontbreekt). {0}. Zie de pagina Campagnes en de handleiding inrichting en overdracht, kopje 4a. De rechten in Exchange.", table[1009].Text);
        Assert.Equal("DeskSlot is gestart. Versie {0}, commit {1}.", table[1100].Text);
        Assert.Equal("Hersteld: het probleem van melding {0} is voorbij (na {1}).", table[1900].Text);
        Assert.Equal("DeskSlot", OperationalEvents.Source);
        Assert.Equal("Application", OperationalEvents.LogName);
        Assert.Equal(TimeSpan.FromHours(4), OperationalEvents.Interval);
        Assert.Equal(TimeSpan.FromSeconds(10), HealthRules.CacheFor);
    }

    [Theory]
    [InlineData(@"C:\DeskSlot\app\data\app.db")]
    [InlineData("jan.jansen@voorbeeld.nl")]
    [InlineData("Afspraak van Jan Jansen op 4 november")]
    [InlineData("Access to the path 'D:\\data' is denied.")]
    [InlineData("https://idp.voorbeeld.nl/adfs")]
    [InlineData("")]
    public void A_text_that_could_hold_personal_data_is_never_written(string text)
    {
        var m = OperationalEvents.Message(OperationalEvents.RetentionFailed, text);
        Assert.Contains(OperationalEvents.Dropped, m);
        if (text.Length > 0) Assert.DoesNotContain(text, m);
    }

    [Fact]
    public void Numbers_kinds_versions_and_the_fixed_reasons_are_written()
    {
        Assert.Contains("Soort fout: CopyFailed.", OperationalEvents.Message(OperationalEvents.BackupFailed, BackupFailure.CopyFailed));
        Assert.Contains("Soort fout: InvalidOperationException.", OperationalEvents.Message(OperationalEvents.RetentionFailed, nameof(InvalidOperationException)));
        Assert.Contains("de datamap is niet beschrijfbaar", OperationalEvents.Message(OperationalEvents.DataUnavailable, HealthTexts.DataFolderUnwritable));
        Assert.Equal("De agendakoppeling werkt al 5 uur niet: 12 afspraken wachten op Exchange en 3 afspraken zijn mislukt. Zie de pagina Agenda en e-mail.",
            OperationalEvents.Message(OperationalEvents.CalendarDown, 5, 12, 3));
        Assert.Equal("DeskSlot is gestart. Versie 0.1.0, commit a33eae3.", OperationalEvents.Message(OperationalEvents.Started, "0.1.0", "a33eae3"));
        Assert.Equal("DeskSlot is gestart. Versie 0.1.0, commit onbekend.", OperationalEvents.Message(OperationalEvents.Started, "0.1.0", null));
    }

    // ---------- repeating and recovering ----------

    private static readonly DateTimeOffset Start = new(2026, 11, 2, 7, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_problem_is_written_at_its_start_again_after_four_hours_and_recovered_once()
    {
        var log = new FakeEvents();
        var time = new FixedTime(Start);
        var t = new ProblemTracker(log, time);

        t.Problem(OperationalEvents.DataUnavailable, HealthTexts.DatabaseUnreadable);
        Assert.Equal([1003], log.Ids);
        time.Now = Start.AddHours(3).AddMinutes(59);
        t.Problem(OperationalEvents.DataUnavailable, HealthTexts.DatabaseUnreadable);
        Assert.Equal([1003], log.Ids);   // no new event within 4 hours
        time.Now = Start.AddHours(4);
        t.Problem(OperationalEvents.DataUnavailable, HealthTexts.DatabaseUnreadable);
        Assert.Equal([1003, 1003], log.Ids);
        time.Now = Start.AddHours(5);
        t.Recovered(OperationalEvents.DataUnavailable);
        Assert.Equal([1003, 1003, 1900], log.Ids);
        Assert.Equal("Hersteld: het probleem van melding 1003 is voorbij (na 300 minuten).", log.Written[^1].Message);
        t.Recovered(OperationalEvents.DataUnavailable);
        Assert.Equal(3, log.Written.Count);   // recovered once only
        Assert.False(t.IsActive(OperationalEvents.DataUnavailable));
    }

    [Fact]
    public void Without_a_problem_there_is_no_recovery_and_problems_are_kept_apart()
    {
        var log = new FakeEvents();
        var t = new ProblemTracker(log, new FixedTime(Start));
        t.Recovered(OperationalEvents.BackupFailed);
        Assert.Empty(log.Written);
        t.Problem(OperationalEvents.BackupFailed, BackupFailure.CopyFailed);
        t.Problem(OperationalEvents.RetentionFailed, "InvalidOperationException");
        t.Recovered(OperationalEvents.RetentionFailed);
        Assert.Equal([1001, 1002, 1900], log.Ids);
        Assert.Contains("melding 1002", log.Written[^1].Message);
        Assert.True(t.IsActive(OperationalEvents.BackupFailed));
    }

    [Fact]
    public void A_failing_event_log_never_stops_the_caller()
    {
        var log = new FakeEvents { Throw = true };
        var t = new ProblemTracker(log, new FixedTime(Start));
        t.Problem(OperationalEvents.DataUnavailable, HealthTexts.DatabaseUnreadable);
        t.Recovered(OperationalEvents.DataUnavailable);
        t.Note(OperationalEvents.Started, "0.1.0", "abc1234");
    }

    // ---------- health ----------

    [Theory]
    [InlineData(true, true, true, null)]
    [InlineData(false, true, true, HealthProblem.DatabaseUnreadable)]
    [InlineData(true, false, true, HealthProblem.DatabaseUnwritable)]
    [InlineData(true, true, false, HealthProblem.DataFolderUnwritable)]
    [InlineData(false, false, false, HealthProblem.DatabaseUnreadable)]
    public void Only_the_database_and_the_data_folder_decide(bool read, bool write, bool folder, HealthProblem? expected) =>
        Assert.Equal(expected, HealthRules.Decide(read, write, folder));

    private sealed class FakeProbe : IHealthProbe
    {
        public bool Read = true, Write = true, Folder = true;
        public int Checks;
        public Task<bool> DatabaseReadableAsync(CancellationToken ct) { Checks++; return Task.FromResult(Read); }
        public bool DatabaseWritable() => Write;
        public bool DataFolderWritable() => Folder;
    }

    [Fact]
    public async Task The_outcome_is_remembered_for_ten_seconds_and_reports_1003_and_1900()
    {
        var probe = new FakeProbe();
        var log = new FakeEvents();
        var time = new FixedTime(Start);
        var m = new HealthMonitor(probe, new ProblemTracker(log, time), time);

        Assert.Null(await m.CheckAsync());
        Assert.Null(await m.CheckAsync());
        Assert.Equal(1, probe.Checks);   // remembered
        probe.Folder = false;
        time.Now = Start.AddSeconds(9);
        Assert.Null(await m.CheckAsync());   // still the remembered outcome
        time.Now = Start.AddSeconds(10);
        Assert.Equal(HealthProblem.DataFolderUnwritable, await m.CheckAsync());
        Assert.Equal([1003], log.Ids);
        Assert.Contains(HealthTexts.DataFolderUnwritable, log.Written[0].Message);
        time.Now = Start.AddSeconds(20);
        Assert.Equal(HealthProblem.DataFolderUnwritable, await m.CheckAsync());
        Assert.Equal([1003], log.Ids);   // not again within 4 hours
        probe.Folder = true;
        time.Now = Start.AddSeconds(30);
        Assert.Null(await m.CheckAsync());
        Assert.Equal([1003, 1900], log.Ids);
    }

    [Fact]
    public async Task The_real_probe_finds_a_missing_database_file_and_a_readable_one()
    {
        using var e = new TestEnv();
        var probe = new HealthProbe(e.Factory, e.DbPath, Microsoft.Extensions.Logging.Abstractions.NullLogger<HealthProbe>.Instance);
        Assert.True(await probe.DatabaseReadableAsync(default));
        Assert.True(probe.DatabaseWritable());
        Assert.True(probe.DataFolderWritable());
        var missing = new HealthProbe(e.Factory, e.DbPath + ".bestaat-niet", Microsoft.Extensions.Logging.Abstractions.NullLogger<HealthProbe>.Instance);
        Assert.False(missing.DatabaseWritable());
    }

    // ---------- calendar link ----------

    [Fact]
    public void The_calendar_link_is_down_only_when_on_with_waiting_appointments_and_no_success_for_four_hours()
    {
        var now = Start.UtcDateTime;
        Assert.Null(CalendarHealthRules.DownFor(false, now, 5, now.AddHours(-10), null));          // off
        Assert.Null(CalendarHealthRules.DownFor(true, now, 0, null, now.AddHours(-10)));           // nothing waiting
        Assert.Null(CalendarHealthRules.DownFor(true, now, 3, now.AddHours(-3), null));            // not long enough
        Assert.Equal(TimeSpan.FromHours(4), CalendarHealthRules.DownFor(true, now, 3, now.AddHours(-4), null));
        Assert.Null(CalendarHealthRules.DownFor(true, now, 3, now.AddHours(-10), now.AddHours(-1)));   // something worked since
        Assert.Equal(TimeSpan.FromHours(5), CalendarHealthRules.DownFor(true, now, 3, now.AddHours(-10), now.AddHours(-5)));
    }

    // ---------- 1001 and 1002 through the real tasks ----------

    [Fact]
    public async Task Event_1001_comes_only_after_the_last_retry_of_an_automatic_backup_and_1900_after_a_success()
    {
        using var e = new BackupEnv();
        var log = new FakeEvents();
        var service = new BackupService(e.Settings, e.Copier, e.Disk, e.Time, new StaticSchedulingOptions(SchedulingOptions.Standard()), e.Log,
            problems: new ProblemTracker(log, e.Time));
        e.Copier.Throw = new IOException(@"schijf D:\geheim weg");

        await service.RunPlannedAsync();
        Assert.Empty(log.Written);   // a retry follows
        for (var retry = 1; retry <= BackupSchedule.MaxRetries; retry++)
        {
            e.Time.Now = e.Time.Now.AddHours(1).AddMinutes(1);
            Assert.NotNull(await service.RetryIfDueAsync());
            if (retry < BackupSchedule.MaxRetries) Assert.Empty(log.Written);
        }
        var (id, message) = Assert.Single(log.Written);
        Assert.Equal(1001, id);
        Assert.DoesNotContain("geheim", message);   // the text of the exception never goes to the event log

        e.Copier.Throw = null;
        e.Time.Now = e.Time.Now.AddMinutes(5);
        await service.RunAsync("beheerder1");
        Assert.Equal([1001, 1900], log.Ids);
    }

    [Fact]
    public async Task A_failed_Nu_back_up_maken_writes_nothing()
    {
        using var e = new BackupEnv();
        var log = new FakeEvents();
        var service = new BackupService(e.Settings, e.Copier, e.Disk, e.Time, new StaticSchedulingOptions(SchedulingOptions.Standard()), e.Log,
            problems: new ProblemTracker(log, e.Time));
        e.Copier.Throw = new IOException("schijf weg");
        Assert.Equal(BackupRunStatus.Failed, (await service.RunAsync("beheerder1")).Status);
        Assert.Empty(log.Written);
    }

    [Fact]
    public async Task Event_1002_comes_only_for_the_automatic_clean_up_with_only_the_type_of_the_exception()
    {
        var fail = new FailOn("DELETE FROM \"Holds\"");
        using var e = new RetentionEnv(fail);
        var log = new FakeEvents();
        var service = new RetentionService(e.E.Factory, e.Settings, e.Gate, e.E.Time, new StaticSchedulingOptions(e.E.Opt), e.Log, new ProblemTracker(log, e.E.Time));
        e.AddHold("ABCD", e.Now.AddHours(-1));
        fail.Active = true;

        Assert.Equal(RetentionRunStatus.Failed, (await service.RunAsync("beheerder1")).Status);
        Assert.Empty(log.Written);   // "Nu uitvoeren": the admin sees it on the screen
        Assert.Equal(RetentionRunStatus.Failed, (await service.RunPlannedAsync()).Status);
        var (id, message) = Assert.Single(log.Written);
        Assert.Equal(1002, id);
        Assert.Contains("Soort fout: InvalidOperationException.", message);
        Assert.DoesNotContain("SQLite", message);

        fail.Active = false;
        Assert.Equal(RetentionRunStatus.Ok, (await service.RunPlannedAsync()).Status);
        Assert.Equal([1002, 1900], log.Ids);
    }
}
