using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Topdesk;

namespace DeskSlot.Tests;

/// <summary>The rules of the TOPdesk filter on the tiles, without a database.</summary>
public class AssetMatchTests
{
    private static readonly TimeZoneInfo Ams = TimeZoneHelper.Find("Europe/Amsterdam");
    private const string Laptop = TopdeskSamples.Laptop, Phone = TopdeskSamples.Phone;

    private static AssetItem A(string name, string template, DateTime? utc) => new(name, template, utc);
    private static ServiceAssetType T(string template, int untilYear, int? fromYear = null) => new()
    {
        TemplateId = template, TemplateName = template == Laptop ? "Laptop" : "Smartphone",
        PurchasedUntil = new DateOnly(untilYear, 12, 31), PurchasedFrom = fromYear is { } f ? new DateOnly(f, 1, 1) : null
    };
    private static FilterCandidate C(int id, bool showWhenCombined = false, bool alwaysAllowed = false, bool allowed = true, params ServiceAssetType[] types) =>
        new(id, types, showWhenCombined, alwaysAllowed, allowed);
    private static FilterOutcome Apply(IReadOnlyList<FilterCandidate> tiles, IReadOnlyList<AssetItem> assets, params int[] running) =>
        AssetMatch.Apply(tiles, assets, running.ToHashSet(), Ams, yearFallback: true);

    [Theory]
    [InlineData("G22759", 2022)]
    [InlineData("W21001", 2021)]
    [InlineData("M05123", 2005)]
    public void The_year_is_the_two_digits_after_the_first_letter(string name, int year) => Assert.Equal(year, AssetMatch.YearFromName(name));

    [Theory]
    [InlineData("22759")]
    [InlineData("WX1001")]
    [InlineData("")]
    public void A_name_without_that_shape_has_no_year(string name) => Assert.Null(AssetMatch.YearFromName(name));

    [Fact]
    public void The_date_is_converted_from_UTC_first_in_winter_and_in_summer()
    {
        // The real samples: TOPdesk gives the moment in UTC without a Z.
        Assert.Equal(new DateOnly(2021, 1, 1), AssetMatch.DateOf(A("W21001", Laptop, new DateTime(2020, 12, 31, 23, 0, 0, DateTimeKind.Utc)), Ams, true)!.Value.Date);
        Assert.Equal(new DateOnly(2022, 7, 1), AssetMatch.DateOf(A("G22002", Phone, new DateTime(2022, 6, 30, 22, 0, 0, DateTimeKind.Utc)), Ams, true)!.Value.Date);
    }

    [Fact]
    public void A_purchase_on_1_January_does_not_fit_until_31_December_of_the_year_before()
    {
        // 31 December 2022 23:00 UTC is 1 January 2023 in the Netherlands.
        var asset = A("W23001", Laptop, new DateTime(2022, 12, 31, 23, 0, 0, DateTimeKind.Utc));
        Assert.Null(AssetMatch.Match([T(Laptop, 2022)], [asset], Ams, true));
        Assert.NotNull(AssetMatch.Match([T(Laptop, 2023)], [asset], Ams, true));
        // And in UTC it would have fitted: the conversion matters.
        Assert.NotNull(AssetMatch.Match([T(Laptop, 2022)], [asset], TimeZoneInfo.Utc, true));
    }

    [Fact]
    public void From_and_until_count_both_days()
    {
        var t = new ServiceAssetType { TemplateId = Laptop, PurchasedFrom = new DateOnly(2020, 3, 1), PurchasedUntil = new DateOnly(2020, 3, 31) };
        Assert.True(AssetMatch.Fits(t, new DateOnly(2020, 3, 1)));
        Assert.True(AssetMatch.Fits(t, new DateOnly(2020, 3, 31)));
        Assert.False(AssetMatch.Fits(t, new DateOnly(2020, 2, 29)));
        Assert.False(AssetMatch.Fits(t, new DateOnly(2020, 4, 1)));
        Assert.True(AssetMatch.Fits(new ServiceAssetType { TemplateId = Laptop, PurchasedUntil = new DateOnly(2020, 3, 31) }, new DateOnly(1999, 1, 1)));
    }

    [Fact]
    public void An_asset_without_a_date_counts_with_the_year_fallback_and_not_without()
    {
        var asset = A("W19003", Laptop, null);
        var m = AssetMatch.Match([T(Laptop, 2019)], [asset], Ams, true);
        Assert.Equal(new DateOnly(2019, 12, 31), Assert.Single(m!).Date);
        Assert.True(m![0].FromYear);
        Assert.Null(AssetMatch.Match([T(Laptop, 2019)], [asset], Ams, false));
        // Without a date and without a year in the name: never counts.
        Assert.Null(AssetMatch.Match([T(Laptop, 2030)], [A("LAPTOP-7", Laptop, null)], Ams, true));
    }

    [Fact]
    public void The_oldest_asset_of_a_Soort_counts()
    {
        var old = A("W18001", Laptop, new DateTime(2018, 5, 1, 0, 0, 0, DateTimeKind.Utc));
        var young = A("W25002", Laptop, new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal("W18001", AssetMatch.Oldest([young, old], Laptop, Ams, true)!.Name);
        Assert.NotNull(AssetMatch.Match([T(Laptop, 2022)], [young, old], Ams, true));
        // A service from 2020 on: the oldest (2018) does not fit, so the service does not fit (the young one does not count).
        Assert.Null(AssetMatch.Match([T(Laptop, 2026, fromYear: 2020)], [young, old], Ams, true));
    }

    [Fact]
    public void A_combined_service_fits_only_when_every_Soort_fits()
    {
        var laptop = A("W21001", Laptop, new DateTime(2021, 3, 1, 0, 0, 0, DateTimeKind.Utc));
        var phone = A("G25001", Phone, new DateTime(2025, 3, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Null(AssetMatch.Match([T(Laptop, 2022), T(Phone, 2022)], [laptop, phone], Ams, true));
        Assert.Null(AssetMatch.Match([T(Laptop, 2022), T(Phone, 2022)], [laptop], Ams, true));
        Assert.Equal(2, AssetMatch.Match([T(Laptop, 2022), T(Phone, 2026)], [laptop, phone], Ams, true)!.Count);
    }

    private static readonly AssetItem OldLaptop = A("W21001", Laptop, new DateTime(2021, 3, 1, 0, 0, 0, DateTimeKind.Utc));
    private static readonly AssetItem OldPhone = A("G21002", Phone, new DateTime(2021, 4, 1, 0, 0, 0, DateTimeKind.Utc));

    [Fact]
    public void Services_without_Soorten_stay_and_services_that_do_not_fit_go()
    {
        var o = Apply([C(1), C(2, types: T(Laptop, 2022)), C(3, types: T(Phone, 2020))], [OldLaptop, OldPhone]);
        Assert.Equal([3], o.Removed.Order());
        Assert.Equal("W21001", Assert.Single(o.Assets[2]).Name);
        Assert.False(o.Assets.ContainsKey(1));
    }

    [Fact]
    public void The_most_specific_service_wins()
    {
        var tiles = new[] { C(1, types: T(Laptop, 2022)), C(2, types: T(Phone, 2022)), C(3, types: [T(Laptop, 2022), T(Phone, 2022)]) };
        var o = Apply(tiles, [OldLaptop, OldPhone]);
        Assert.Equal([1, 2], o.Removed.Order());
        Assert.Equal(["W21001", "G21002"], o.Assets[3].Select(a => a.Name));
    }

    [Fact]
    public void Also_show_when_a_combined_service_fits_keeps_the_single_service()
    {
        var tiles = new[] { C(1, showWhenCombined: true, types: T(Laptop, 2022)), C(2, types: T(Phone, 2022)), C(3, types: [T(Laptop, 2022), T(Phone, 2022)]) };
        Assert.Equal([2], Apply(tiles, [OldLaptop, OldPhone]).Removed.Order());
    }

    [Fact]
    public void Only_one_device_old_enough_shows_the_single_service_and_not_the_combination()
    {
        var newPhone = A("G26001", Phone, new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc));
        var tiles = new[] { C(1, types: T(Laptop, 2022)), C(2, types: T(Phone, 2022)), C(3, types: [T(Laptop, 2022), T(Phone, 2022)]) };
        Assert.Equal([2, 3], Apply(tiles, [OldLaptop, newPhone]).Removed.Order());
    }

    [Fact]
    public void A_running_single_appointment_hides_the_combined_tile_and_keeps_its_own()
    {
        var tiles = new[] { C(1, types: T(Laptop, 2022)), C(2, types: T(Phone, 2022)), C(3, types: [T(Laptop, 2022), T(Phone, 2022)]) };
        var o = Apply(tiles, [OldLaptop, OldPhone], running: 1);
        Assert.Equal([3], o.Removed.Order());
        // And a running appointment for a service that no longer fits keeps that tile (to move or cancel it).
        var newLaptop = A("W26001", Laptop, new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.DoesNotContain(1, Apply([C(1, types: T(Laptop, 2022))], [newLaptop], running: 1).Removed);
    }

    [Fact]
    public void Always_allow_goes_before_the_filter_also_against_a_combination()
    {
        var newLaptop = A("W26001", Laptop, new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc));
        // Does not fit, but "altijd toelaten": stays.
        Assert.Empty(Apply([C(1, alwaysAllowed: true, types: T(Laptop, 2022))], [newLaptop]).Removed);
        // A fitting combination does not remove a single service with "altijd toelaten".
        var tiles = new[] { C(1, alwaysAllowed: true, types: T(Laptop, 2022)), C(2, types: T(Phone, 2022)), C(3, types: [T(Laptop, 2022), T(Phone, 2022)]) };
        Assert.Equal([2], Apply(tiles, [OldLaptop, OldPhone]).Removed.Order());
        // A combined service with "altijd toelaten" stays despite a running single appointment.
        var withRunning = new[] { C(1, types: T(Laptop, 2022)), C(3, alwaysAllowed: true, types: [T(Laptop, 2022), T(Phone, 2022)]) };
        Assert.Empty(Apply(withRunning, [OldLaptop, OldPhone], running: 1).Removed);
    }

    [Fact]
    public void A_combined_service_without_access_removes_no_single_service()
    {
        var tiles = new[] { C(1, types: T(Laptop, 2022)), C(3, allowed: false, types: [T(Laptop, 2022), T(Phone, 2022)]) };
        Assert.Empty(Apply(tiles, [OldLaptop, OldPhone]).Removed);
    }

    [Fact]
    public void The_lab_samples_go_through_the_real_reader_and_the_rules()
    {
        // assets-v2-three.json: W21001 (1 January 2021 in the Netherlands), G22002, W19003 without date or type_id.
        var assets = TopdeskClient.ReadAssets(TopdeskSamples.Parse("assets-v2-three.json"), "purchase-date")!;
        var laptop = AssetMatch.Oldest(assets, Laptop, Ams, yearFallback: true)!;
        Assert.Equal("W19003", laptop.Name);
        Assert.True(laptop.FromYear);
        Assert.Equal(new DateOnly(2021, 1, 1), AssetMatch.Oldest(assets, Laptop, Ams, yearFallback: false)!.Date);
        Assert.Equal(new DateOnly(2022, 7, 1), AssetMatch.Oldest(assets, Phone, Ams, true)!.Date);
        // c-assets-of-person.json: a real answer, one laptop from 2026: no tile for an action up to 2022.
        var real = TopdeskClient.ReadAssets(TopdeskSamples.Parse("c-assets-of-person.json"), "purchase-date")!;
        Assert.Null(AssetMatch.Match([T(Laptop, 2022)], real, Ams, true));
        Assert.NotNull(AssetMatch.Match([T(Laptop, 2026)], real, Ams, true));
    }

    [Fact]
    public void The_Soorten_of_a_service_are_checked()
    {
        ServiceAssetType Ok(string id) => new() { TemplateId = id, TemplateName = "Laptop", PurchasedUntil = new DateOnly(2022, 12, 31) };
        Assert.Empty(TopdeskRules.ValidateAssetTypes([Ok(Laptop), Ok(Phone)]));
        Assert.Contains(TopdeskTexts.TypeTwice, TopdeskRules.ValidateAssetTypes([Ok(Laptop), Ok(Laptop.ToUpperInvariant())]));
        Assert.Contains(TopdeskTexts.TypeTemplate, TopdeskRules.ValidateAssetTypes([Ok("geen-guid")]));
        Assert.Contains(TopdeskRules.ValidateAssetTypes([new ServiceAssetType { TemplateId = Laptop, TemplateName = "Laptop", PurchasedFrom = new DateOnly(2023, 1, 1), PurchasedUntil = new DateOnly(2022, 12, 31) }]),
            e => e.Contains("Aangeschaft vanaf", StringComparison.Ordinal));
        Assert.NotEmpty(TopdeskRules.ValidateAssetTypes(Enumerable.Range(0, 11).Select(i => Ok($"00000000-0000-4000-8000-0000000001{i:D2}")).ToList()));
        Assert.NotNull(TopdeskRules.FilterError(new TopdeskFilterOptions { DateField = "aanschaf datum" }));
        Assert.Null(TopdeskRules.FilterError(new TopdeskFilterOptions()));
    }
}

/// <summary>The filter with the database, the settings, the memory of the lookups and the health check.</summary>
public class TopdeskFilterStoreTests
{
    private const string Address = "https://topdesk.voorbeeld.nl", Login = "api-deskslot", Password = "app-wachtwoord-voorbeeld";

    private static TopdeskSettings Settings(TestEnv env) =>
        new(env.Factory, new SecretProtector(new EphemeralDataProtectionProvider(), NullLogger<SecretProtector>.Instance), env.Time);

    private static async Task<TopdeskSettings> ConfiguredAsync(TestEnv env, bool filterOn = true)
    {
        var s = Settings(env);
        Assert.True((await s.SaveAsync(new TopdeskOptions { Address = Address, LoginName = Login }, Password, "beheerder")).Ok);
        await s.RecordTestAsync(Address, true, AuditEvents.TopdeskTestOk(Address), "beheerder");
        if (filterOn) Assert.True((await s.SaveFilterAsync(new TopdeskFilterOptions { Enabled = true }, "beheerder")).Ok);
        return s;
    }

    private static void Types(TestEnv env, int serviceId, params (string Template, int UntilYear)[] types)
    {
        using var db = env.Factory.CreateDbContext();
        var i = 0;
        foreach (var (t, y) in types)
            db.ServiceAssetTypes.Add(new ServiceAssetType { ServiceId = serviceId, SortOrder = ++i, TemplateId = t, TemplateName = t, PurchasedUntil = new DateOnly(y, 12, 31) });
        db.SaveChanges();
    }

    private static int AddService(TestEnv env, string name)
    {
        using var db = env.Factory.CreateDbContext();
        var s = new Service { Name = name, SlotMinutes = 25, ChangeDeadlineHours = 24, Active = true, SortOrder = 10 };
        db.Services.Add(s);
        db.SaveChanges();
        return s.Id;
    }

    private static AssetLookup Found(params AssetItem[] assets) => new(AssetLookupOutcome.Found, assets);
    private static readonly AssetItem NewLaptop = new("W26001", TopdeskSamples.Laptop, new DateTime(2026, 9, 1, 22, 0, 0, DateTimeKind.Utc));
    private static readonly AssetItem OldPhone = new("G21002", TopdeskSamples.Phone, new DateTime(2021, 4, 1, 0, 0, 0, DateTimeKind.Utc));

    [Fact]
    public async Task Switching_the_filter_on_needs_a_successful_test_with_the_current_address()
    {
        using var env = new TestEnv();
        var s = Settings(env);
        var refused = await s.SaveFilterAsync(new TopdeskFilterOptions { Enabled = true }, "beheerder");
        Assert.False(refused.Ok);
        Assert.Contains(TopdeskTexts.FilterNeedsTest, refused.Errors);
        Assert.True((await s.SaveAsync(new TopdeskOptions { Address = Address, LoginName = Login }, Password, "beheerder")).Ok);
        Assert.False((await s.SaveFilterAsync(new TopdeskFilterOptions { Enabled = true }, "beheerder")).Ok);
        await s.RecordTestAsync(Address, true, AuditEvents.TopdeskTestOk(Address), "beheerder");
        var ok = await s.SaveFilterAsync(new TopdeskFilterOptions { Enabled = true, ShowAllLink = true }, "beheerder");
        Assert.True(ok.Ok);
        Assert.True((await s.GetFilterAsync()).Enabled);
        using var db = env.Factory.CreateDbContext();
        Assert.Single(db.AuditLog.Where(a => a.Action == AuditKeys.TopdeskFilterChanged));
        // The same again: nothing changed, no second line; switching off always works.
        Assert.Equal(TopdeskTexts.NoChanges, (await s.SaveFilterAsync(new TopdeskFilterOptions { Enabled = true, ShowAllLink = true }, "beheerder")).Changes);
        Assert.True((await s.SaveFilterAsync(new TopdeskFilterOptions(), "beheerder")).Ok);
    }

    [Fact]
    public async Task The_tiles_are_filtered_only_with_the_switch_on_and_a_found_person()
    {
        using var env = new TestEnv();
        Types(env, env.ServiceId, (TopdeskSamples.Laptop, 2022));
        var phone = AddService(env, "Telefoon vervangen");
        Types(env, phone, (TopdeskSamples.Phone, 2022));
        var plain = AddService(env, "Pas ophalen");
        var who = new AccessSubject("U1", null, null);

        // Filter off: everything, even with a found person.
        Assert.Equal(3, (await env.Booking.GetFilteredTilesAsync(who, Found(NewLaptop, OldPhone))).Tiles.Count);
        await ConfiguredAsync(env);
        var r = await env.Booking.GetFilteredTilesAsync(who, Found(NewLaptop, OldPhone));
        Assert.True(r.Applied);
        Assert.True(r.Filtered);
        Assert.Equal([phone, plain], r.Tiles.Select(t => t.Service.Id).Order());
        Assert.Equal("G21002", Assert.Single(r.Tiles.First(t => t.Service.Id == phone).Assets).Name);
        // Person unknown, no answer, not configured: all tiles.
        foreach (var l in new[] { AssetLookup.Unknown, AssetLookup.NoAnswer("timeout"), AssetLookup.NotConfigured, null })
        {
            var all = await env.Booking.GetFilteredTilesAsync(who, l);
            Assert.Equal(3, all.Tiles.Count);
            Assert.False(all.Applied);
        }
    }

    [Fact]
    public async Task Always_allow_and_a_running_appointment_keep_a_tile_that_does_not_fit()
    {
        using var env = new TestEnv();
        Types(env, env.ServiceId, (TopdeskSamples.Laptop, 2022));
        await ConfiguredAsync(env);
        var who = new AccessSubject("U2", null, null);
        Assert.Empty((await env.Booking.GetFilteredTilesAsync(who, Found(NewLaptop))).Tiles);
        using (var db = env.Factory.CreateDbContext())
        {
            db.PersonalAccess.Add(new PersonalAccess { ServiceId = env.ServiceId, UserId = "U2", PersonKey = PersonalAccessRules.UserKey("U2"), Kind = PersonalAccessKind.Allow, Remark = "Test", CreatedBy = "beheerder" });
            db.SaveChanges();
        }
        Assert.Single((await env.Booking.GetFilteredTilesAsync(who, Found(NewLaptop))).Tiles);

        var other = new AccessSubject("U3", null, null);
        using (var db = env.Factory.CreateDbContext())
        {
            db.Reservations.Add(new Reservation { Id = Guid.NewGuid(), Sam = "U3", Name = "Test", ServiceId = env.ServiceId, Status = ReservationStatus.Booked,
                StartUtc = env.Time.Now.UtcDateTime.AddDays(7), EndUtc = env.Time.Now.UtcDateTime.AddDays(7).AddMinutes(25), TokenHash = Guid.NewGuid().ToString("N"),
                CreatedUtc = env.Time.Now.UtcDateTime, ModifiedUtc = env.Time.Now.UtcDateTime });
            db.SaveChanges();
        }
        Assert.Single((await env.Booking.GetFilteredTilesAsync(other, Found(NewLaptop))).Tiles);
    }

    [Fact]
    public async Task Test_a_user_shows_the_filter_also_while_it_is_off()
    {
        using var env = new TestEnv();
        Types(env, env.ServiceId, (TopdeskSamples.Laptop, 2022));
        var who = new AccessSubject("U4", null, null);
        Assert.Single((await env.Booking.GetFilteredTilesAsync(who, Found(NewLaptop))).Tiles);
        Assert.Empty((await env.Booking.GetFilteredTilesAsync(who, Found(NewLaptop), evenWhenOff: true)).Tiles);
    }

    [Fact]
    public async Task Soorten_are_saved_copied_and_deleted_with_the_service_with_an_audit_line()
    {
        using var env = new TestEnv();
        var catalog = new ServiceCatalog(env.Factory, env.Time);
        var svc = (await catalog.ListAllAsync()).Single().Service;
        svc.ShowWhenCombined = true;
        var types = new List<ServiceAssetType> { new() { TemplateId = TopdeskSamples.Laptop, TemplateName = "Laptop", PurchasedFrom = new DateOnly(2019, 1, 1), PurchasedUntil = new DateOnly(2022, 12, 31) } };
        Assert.Null((await catalog.SaveAsync(svc, "beheerder", assetTypes: types)).Error);
        var saved = Assert.Single(await catalog.GetAssetTypesAsync(svc.Id));
        Assert.Equal(new DateOnly(2019, 1, 1), saved.PurchasedFrom);
        using (var db = env.Factory.CreateDbContext())
            Assert.Single(db.AuditLog.Where(a => a.Action == AuditKeys.ServiceAssetTypesChanged));
        // Saving without the list leaves them as they are, and writes no second line.
        Assert.Null((await catalog.SaveAsync(svc, "beheerder")).Error);
        Assert.Single(await catalog.GetAssetTypesAsync(svc.Id));
        using (var db = env.Factory.CreateDbContext())
            Assert.Single(db.AuditLog.Where(a => a.Action == AuditKeys.ServiceAssetTypesChanged));

        var copy = (await catalog.PrepareCopyAsync(svc.Id))!.Value;
        Assert.True(copy.Service.ShowWhenCombined);
        Assert.Equal("Laptop", Assert.Single(copy.AssetTypes).TemplateName);

        svc.Active = false;
        Assert.Null((await catalog.SaveAsync(svc, "beheerder")).Error);
        var deleted = await env.Booking.DeleteServiceAsync(svc.Id, ServiceNaming.Label(svc.Name, svc.Subtitle), "beheerder");
        using (var db = env.Factory.CreateDbContext())
            Assert.Empty(db.ServiceAssetTypes);
    }

    [Fact]
    public async Task Two_failures_in_a_row_write_1008_once_and_an_answer_ends_it_with_1900()
    {
        var time = new FixedTime(new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero));
        var log = new FakeEvents();
        var health = new TopdeskHealth(time, new ProblemTracker(log, time));
        health.Record(false, "timeout");
        Assert.Empty(log.Written);
        Assert.False(health.State().Down);
        health.Record(false, "http-401");
        Assert.Equal([1008], log.Ids);
        Assert.Contains("http-401", log.Written[0].Message);
        var state = health.State();
        Assert.True(state.Down);
        Assert.Equal(time.Now.UtcDateTime, state.SinceUtc);
        health.Record(false, "http-401");
        Assert.Equal([1008], log.Ids);
        time.Now = time.Now.AddMinutes(3);
        health.Record(true);
        Assert.Equal([1008, 1900], log.Ids);
        Assert.False(health.State().Down);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task The_light_check_asks_version_only_with_the_filter_on_and_when_it_is_due()
    {
        using var env = new TestEnv();
        var fake = new FakeTopdesk();
        var s = await ConfiguredAsync(env, filterOn: false);
        var health = new TopdeskHealth(env.Time);
        var client = new TopdeskClient(fake, s, new TopdeskGate(env.Time), health: health);
        var monitor = new TopdeskMonitor(client, s, health, env.Time);
        await monitor.RoundAsync(default);
        Assert.Empty(fake.Requests);
        Assert.True((await s.SaveFilterAsync(new TopdeskFilterOptions { Enabled = true }, "beheerder")).Ok);
        await monitor.RoundAsync(default);
        Assert.Equal("/tas/api/version", Assert.Single(fake.Requests).RequestUri!.AbsolutePath);
        // Not due again within 5 minutes.
        await monitor.RoundAsync(default);
        Assert.Single(fake.Requests);
        env.Time.Now = env.Time.Now.AddMinutes(5);
        fake.Answer = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        await monitor.RoundAsync(default);
        env.Time.Now = env.Time.Now.AddMinutes(5);
        await monitor.RoundAsync(default);
        Assert.Equal(3, fake.Requests.Count);
        Assert.True(health.State().Down);
    }

    [Fact]
    public async Task A_usable_lookup_is_kept_ten_minutes_and_a_failure_is_not_kept()
    {
        using var env = new TestEnv();
        Types(env, env.ServiceId, (TopdeskSamples.Laptop, 2022));
        var fake = new FakeTopdesk();
        var s = await ConfiguredAsync(env);
        var client = new TopdeskClient(fake, s, new TopdeskGate(env.Time));
        var lookups = new TopdeskLookups(client, env.Factory, env.Time);

        Assert.Equal(AssetLookupOutcome.Found, (await lookups.GetAsync("U5", "jvoorbeeld", default)).Outcome);
        Assert.Equal(2, fake.Requests.Count);
        await lookups.GetAsync("U5", "jvoorbeeld", default);
        Assert.Equal(2, fake.Requests.Count);
        env.Time.Now = env.Time.Now.Add(TopdeskLookups.CacheTime);
        await lookups.GetAsync("U5", "jvoorbeeld", default);
        Assert.Equal(4, fake.Requests.Count);

        // A failure is not kept (the gate then waits 5 minutes after the failure, so the next try comes after that).
        fake.Answer = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        Assert.Equal(AssetLookupOutcome.NoAnswer, (await lookups.GetAsync("U6", "ander", default)).Outcome);
        env.Time.Now = env.Time.Now.Add(TopdeskGate.DefaultBackOff);
        fake.Answer = FakeTopdesk.Standard;
        Assert.Equal(AssetLookupOutcome.Found, (await lookups.GetAsync("U6", "ander", default)).Outcome);

        // "Test een gebruiker" never uses the memory.
        var before = fake.Requests.Count;
        await lookups.FreshAsync("jvoorbeeld", default);
        Assert.Equal(before + 2, fake.Requests.Count);
        // A user without a usable user name is never asked.
        Assert.Equal(AssetLookupOutcome.PersonUnknown, (await lookups.GetAsync("U7", null, default)).Outcome);
        Assert.Equal(AssetLookupOutcome.PersonUnknown, (await lookups.GetAsync("U7", "naam met spatie", default)).Outcome);
        Assert.Equal(before + 2, fake.Requests.Count);
    }

    [Fact]
    public async Task The_lookup_at_sign_in_runs_in_the_background_and_the_tiles_use_it()
    {
        using var env = new TestEnv();
        Types(env, env.ServiceId, (TopdeskSamples.Laptop, 2022));
        var fake = new FakeTopdesk();
        var s = await ConfiguredAsync(env);
        var lookups = new TopdeskLookups(new TopdeskClient(fake, s, new TopdeskGate(env.Time)), env.Factory, env.Time);
        lookups.Start("U8", "jvoorbeeld");
        for (var i = 0; i < 100 && fake.Requests.Count < 2; i++) await Task.Delay(20);
        await Task.Delay(50);
        Assert.Equal(2, fake.Requests.Count);
        Assert.Equal(AssetLookupOutcome.Found, (await lookups.GetAsync("U8", "jvoorbeeld", default)).Outcome);
        Assert.Equal(2, fake.Requests.Count);
    }

    [Fact]
    public async Task The_tiles_wait_at_most_five_seconds_for_TOPdesk()
    {
        using var env = new TestEnv();
        Types(env, env.ServiceId, (TopdeskSamples.Laptop, 2022));
        // A real clock here: the wait is a real delay. The person answers at once; the assets only answer when the
        // test releases them, after the tiles have their answer and without the time-out of the client. So the
        // lookup cannot finish first, however busy the machine is: only the wait of the tiles can end the request.
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fake = new FakeTopdesk { Before = q => q.RequestUri!.AbsolutePath == "/tas/api/assetmgmt/assets" ? release.Task : Task.CompletedTask };
        var s = await ConfiguredAsync(env);
        var lookups = new TopdeskLookups(new TopdeskClient(fake, s, new TopdeskGate(TimeProvider.System)), env.Factory, TimeProvider.System);
        try
        {
            var started = DateTime.UtcNow;
            var r = await lookups.GetAsync("U9", "jvoorbeeld", default);
            // The outcome and the reason prove that the tiles do not wait for TOPdesk. The upper bound of the time is
            // wide: the test projects run at the same time, on a machine with 2 processors.
            Assert.Equal(AssetLookupOutcome.NoAnswer, r.Outcome);
            Assert.Equal("waiting-for-lookup", r.Reason);
            Assert.InRange(DateTime.UtcNow - started, TimeSpan.FromSeconds(4.5), TimeSpan.FromSeconds(15));
        }
        finally { release.TrySetResult(); }
    }

    /// <summary>
    /// The wait of the tiles does not depend on the start of the lookup: a lookup that first works for a long time
    /// without giving the thread back still gives the tiles their answer after the wait.
    /// </summary>
    [Fact]
    public async Task The_wait_of_the_tiles_does_not_depend_on_the_start_of_the_lookup()
    {
        using var env = new TestEnv();
        Types(env, env.ServiceId, (TopdeskSamples.Laptop, 2022));
        await ConfiguredAsync(env);
        var lookups = new TopdeskLookups(new BlockingDirectory(TimeSpan.FromSeconds(10)), env.Factory, TimeProvider.System);
        var started = DateTime.UtcNow;
        var r = await lookups.GetAsync("U9", "jvoorbeeld", default);
        Assert.Equal(AssetLookupOutcome.NoAnswer, r.Outcome);
        Assert.Equal("waiting-for-lookup", r.Reason);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(9.5), $"{(DateTime.UtcNow - started).TotalSeconds:0.0} s");
    }

    /// <summary>A source of assets that blocks its thread before it answers, as a lookup that starts with heavy work.</summary>
    private sealed class BlockingDirectory(TimeSpan block) : IAssetDirectory
    {
        public Task<AssetLookup> FindAsync(AssetQuery query, CancellationToken ct)
        {
            Thread.Sleep(block);
            return Task.FromResult(new AssetLookup(AssetLookupOutcome.Found, Array.Empty<AssetItem>()));
        }

        public Task<IReadOnlyList<AssetTemplate>?> TemplatesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<AssetTemplate>?>(null);
    }
}
