using System.Net;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Topdesk;

namespace DeskSlot.Tests;

/// <summary>
/// The invitation campaign: reading the population in pages (with the anonymised
/// real answers), the selection with the rules of the tiles, and the rules of a campaign.
/// </summary>
public class CampaignTests
{
    private const string Address = "https://topdesk.voorbeeld.nl";

    // ---------------- reading the answers ----------------

    [Fact]
    public void A_page_of_persons_gives_the_persons_the_two_fields_and_next()
    {
        var page = TopdeskClient.ReadPersonsPage(TopdeskSamples.Parse("p-persons-page1.json"), "department", "personExtraFieldB")!.Value;
        Assert.Equal(2, page.Persons.Count);
        var p = page.Persons[0];
        Assert.Equal(("00000000-0000-4000-8000-000000000001", "usr1", "persoon1@voorbeeld.nl", "Voornaam1", "Waarde 2"), (p.Id, p.Username, p.Email, p.FirstName, p.Name));
        // department and personExtraFieldB are objects { id, name }: the name.
        Assert.Equal(("Waarde 3", "Waarde 4"), (p.Organization, p.Department));
        Assert.StartsWith("https://topdesk.voorbeeld.nl/tas/api/persons?", page.Next);
        // Without the fields chosen nothing is read.
        Assert.Null(TopdeskClient.ReadPersonsPage(TopdeskSamples.Parse("p-persons-page1.json"), "", "")!.Value.Persons[0].Organization);
    }

    [Fact]
    public void A_person_field_is_a_text_or_the_name_of_a_list_value_also_one_level_deep()
    {
        var p = System.Text.Json.JsonDocument.Parse("""{"a":" Tekst ","b":{"id":"x","name":"Naam"},"c":{"text1":"Diep"},"d":"","e":7}""").RootElement;
        Assert.Equal("Tekst", TopdeskClient.ReadField(p, "a"));
        Assert.Equal("Naam", TopdeskClient.ReadField(p, "b"));
        Assert.Equal("Diep", TopdeskClient.ReadField(p, "c.text1"));
        Assert.Null(TopdeskClient.ReadField(p, "d"));
        Assert.Null(TopdeskClient.ReadField(p, "e"));
        Assert.Null(TopdeskClient.ReadField(p, "x"));
        Assert.Null(TopdeskClient.ReadField(p, ""));
    }

    [Fact]
    public void Next_is_followed_only_to_the_persons_of_the_host_of_the_settings()
    {
        var next = TopdeskClient.ReadPersonsPage(TopdeskSamples.Parse("p-persons-page1.json"), "", "")!.Value.Next;
        Assert.StartsWith("/tas/api/persons?pageSize=2&_originalQuery=", TopdeskClient.NextPath(next, Address));
        Assert.Null(TopdeskClient.NextPath(next!.Replace("topdesk.voorbeeld.nl", "elders.voorbeeld.nl"), Address));
        Assert.Null(TopdeskClient.NextPath(next.Replace("https://", "http://"), Address));
        Assert.Null(TopdeskClient.NextPath(next.Replace("topdesk.voorbeeld.nl", "topdesk.voorbeeld.nl:8443"), Address));
        Assert.Null(TopdeskClient.NextPath(next.Replace("/tas/api/persons", "/tas/api/incidents"), Address));
        Assert.Null(TopdeskClient.NextPath("/tas/api/persons?x=1", Address));
        Assert.Null(TopdeskClient.NextPath(null, Address));
    }

    [Fact]
    public void A_page_of_assets_gives_the_persons_the_archived_ones_and_the_locations()
    {
        var page = TopdeskClient.ReadPopulationAssets(TopdeskSamples.Parse("q-assets-assignments-page1.json"), "purchase-date")!;
        Assert.Equal(2, page.Count);
        // The first hangs on an archived person, the second only on a location.
        Assert.Equal(("W20001", 0, 1, 0, false), (page[0].Name, page[0].PersonIds.Count, page[0].ArchivedPersons, page[0].Locations, page[0].ExcessLinks));
        Assert.Equal(("W20002", 0, 0, 1), (page[1].Name, page[1].PersonIds.Count, page[1].ArchivedPersons, page[1].Locations));
        Assert.Equal("00000000-0000-4000-8000-000000000011", page[0].TemplateId);
        Assert.Equal(new DateTime(2019, 9, 17, 22, 0, 0, DateTimeKind.Utc), page[0].PurchasedUtc);
        Assert.Equal(2, TopdeskClient.ReadPopulationAssets(TopdeskSamples.Parse("q-assets-assignments-page2.json"), "purchase-date")!.Count);
    }

    [Fact]
    public void An_asset_with_excess_links_is_marked()
    {
        var json = System.Text.Json.JsonDocument.Parse("""{"dataSet":[{"name":"W21001","type_id":"00000000-0000-4000-8000-000000000011","@assignments":{"locations":[],"persons":[{"person":{"id":"00000000-0000-4000-8000-000000000014","archived":false}}],"numberOfExcessLinks":3}}]}""").RootElement;
        var a = Assert.Single(TopdeskClient.ReadPopulationAssets(json, "")!);
        Assert.True(a.ExcessLinks);
        Assert.Single(a.PersonIds);
    }

    // ---------------- reading in pages ----------------

    private static async Task<(TopdeskClient Client, TestEnv Env)> ClientAsync(FakeTopdesk fake)
    {
        var env = new TestEnv();
        var settings = new TopdeskSettings(env.Factory, new SecretProtector(new EphemeralDataProtectionProvider(), NullLogger<SecretProtector>.Instance), env.Time);
        Assert.True((await settings.SaveAsync(new TopdeskOptions { Address = Address, LoginName = "api-deskslot" }, "verzonnen-applicatiewachtwoord-1", "beheerder")).Ok);
        return (new TopdeskClient(fake, settings, new TopdeskGate(env.Time)), env);
    }

    private static readonly PopulationQuery Query = new(["00000000-0000-4000-8000-000000000011"], "purchase-date", "department", "personExtraFieldB");

    private static string Query_(HttpRequestMessage r) => Uri.UnescapeDataString(r.RequestUri!.Query);

    /// <summary>Assets of a page: count items from pageStart, all on one made-up person.</summary>
    private static string AssetsPage(int start, int count) =>
        """{"dataSet":[""" + string.Join(",", Enumerable.Range(start, count).Select(i =>
            $$$"""{"name":"W21{{{i:D3}}}","type_id":"00000000-0000-4000-8000-000000000011","purchase-date":"2021-03-01T00:00:00.000","@assignments":{"locations":[],"persons":[{"person":{"id":"00000000-0000-4000-8000-000000000001","archived":false}}],"numberOfExcessLinks":0}}""")) + "]}";

    [Fact]
    public async Task The_persons_follow_next_until_it_is_gone_and_the_assets_go_by_page_start()
    {
        var fake = new FakeTopdesk();
        fake.Answer = r =>
        {
            var q = Query_(r);
            if (r.RequestUri!.AbsolutePath == "/tas/api/persons")
                return FakeTopdesk.Json(q.Contains("Waarde 7") ? """{"item":[],"size":0}"""
                    : q.Contains("Waarde 1") ? TopdeskSamples.Sample("p-persons-next.json") : TopdeskSamples.Sample("p-persons-page1.json"), HttpStatusCode.PartialContent);
            var start = int.Parse(System.Text.RegularExpressions.Regex.Match(q, @"pageStart=(\d+)").Groups[1].Value);
            return FakeTopdesk.Json(AssetsPage(start, start == 0 ? TopdeskClient.AssetsPageSize : 3), HttpStatusCode.PartialContent);
        };
        var (client, env) = await ClientAsync(fake);
        using (env)
        {
            var read = await client.ReadAsync(Query, null, default);
            Assert.True(read.Ok, read.Code);
            Assert.Equal(4, read.Persons.Count);
            Assert.Equal(TopdeskClient.AssetsPageSize + 3, read.Assets.Count);
            var persons = fake.Requests.Where(r => r.RequestUri!.AbsolutePath == "/tas/api/persons").ToList();
            Assert.Equal(3, persons.Count);
            // Only the fields the campaign needs, also the two chosen ones.
            Assert.Contains("fields=id,email,networkLoginName,firstName,dynamicName,department,personExtraFieldB", Query_(persons[0]));
            Assert.All(fake.Requests, r => Assert.Equal("topdesk.voorbeeld.nl", r.RequestUri!.Host));
            var assets = fake.Requests.Where(r => r.RequestUri!.AbsolutePath == "/tas/api/assetmgmt/assets").Select(Query_).ToList();
            Assert.Equal(2, assets.Count);
            Assert.Contains("pageStart=0", assets[0]);
            Assert.Contains($"pageStart={TopdeskClient.AssetsPageSize}", assets[1]);
            Assert.Contains("fields=name,purchase-date,@assignments", assets[0]);
            Assert.Contains("$filter=templateId in ['00000000-0000-4000-8000-000000000011']", assets[0]);
        }
    }

    [Fact]
    public async Task A_page_equal_to_the_previous_one_stops_the_reading()
    {
        // TOPdesk ignores an unknown parameter without an error: the same page again and again.
        var fake = new FakeTopdesk();
        fake.Answer = _ => FakeTopdesk.Json(TopdeskSamples.Sample("p-persons-unknown-parameter.json"), HttpStatusCode.PartialContent);
        var (client, env) = await ClientAsync(fake);
        using (env)
        {
            var read = await client.ReadAsync(Query, null, default);
            Assert.False(read.Ok);
            Assert.Equal("paging", read.Code);
            Assert.Equal(2, fake.Requests.Count);
        }
    }

    [Fact]
    public async Task The_same_page_of_assets_stops_the_reading_too()
    {
        var fake = new FakeTopdesk();
        fake.Answer = r => r.RequestUri!.AbsolutePath == "/tas/api/persons"
            ? FakeTopdesk.Json("""{"item":[]}""")
            : FakeTopdesk.Json(AssetsPage(0, TopdeskClient.AssetsPageSize), HttpStatusCode.PartialContent);
        var (client, env) = await ClientAsync(fake);
        using (env) Assert.Equal("paging", (await client.ReadAsync(Query, null, default)).Code);
    }

    [Fact]
    public async Task Next_to_another_host_is_never_followed()
    {
        var fake = new FakeTopdesk();
        fake.Answer = _ => FakeTopdesk.Json(TopdeskSamples.Sample("p-persons-page1.json").Replace("topdesk.voorbeeld.nl", "elders.voorbeeld.nl"), HttpStatusCode.PartialContent);
        var (client, env) = await ClientAsync(fake);
        using (env)
        {
            var read = await client.ReadAsync(Query, null, default);
            Assert.Equal("next-address", read.Code);
            Assert.All(fake.Requests, r => Assert.Equal("topdesk.voorbeeld.nl", r.RequestUri!.Host));
        }
    }

    [Fact]
    public async Task An_answer_above_one_megabyte_is_asked_again_with_half_the_page()
    {
        var fake = new FakeTopdesk();
        fake.Answer = r =>
        {
            if (r.RequestUri!.AbsolutePath == "/tas/api/persons") return FakeTopdesk.Json("""{"item":[]}""");
            var size = int.Parse(System.Text.RegularExpressions.Regex.Match(Query_(r), @"pageSize=(\d+)").Groups[1].Value);
            return size == TopdeskClient.AssetsPageSize ? FakeTopdesk.Json(new string(' ', TopdeskClient.MaxBytes + 10)) : FakeTopdesk.Json(AssetsPage(0, 3));
        };
        var (client, env) = await ClientAsync(fake);
        using (env)
        {
            var read = await client.ReadAsync(Query, null, default);
            Assert.True(read.Ok, read.Code);
            Assert.Equal(3, read.Assets.Count);
            var sizes = fake.Requests.Where(r => r.RequestUri!.AbsolutePath != "/tas/api/persons").Select(r => System.Text.RegularExpressions.Regex.Match(Query_(r), @"pageSize=(\d+)").Groups[1].Value).ToList();
            Assert.Equal(new[] { "500", "250" }, sizes);
        }
    }

    [Fact]
    public async Task An_error_of_TOPdesk_gives_a_fixed_code()
    {
        var fake = new FakeTopdesk();
        fake.Answer = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("<html></html>", Encoding.UTF8, "text/html") };
        var (client, env) = await ClientAsync(fake);
        using (env) Assert.Equal("http-401", (await client.ReadAsync(Query, null, default)).Code);
    }

    // ---------------- the selection ----------------

    private const string Laptop = "00000000-0000-4000-8000-0000000000a1";
    private const string Phone = "00000000-0000-4000-8000-0000000000a2";
    private static readonly TimeZoneInfo Zone = TimeZoneHelper.Find("Europe/Amsterdam");

    private static Service Svc(int id, string name, int sort, bool combined = false) => new() { Id = id, Name = name, Active = true, SortOrder = sort, ShowWhenCombined = combined };
    private static ServiceAssetType Type(int service, string template, string name, int sort = 0) =>
        new() { ServiceId = service, TemplateId = template, TemplateName = name, SortOrder = sort, PurchasedUntil = new DateOnly(2022, 12, 31) };
    private static string P(int n) => $"00000000-0000-4000-8000-0000000002{n:D2}";
    private static PopulationPerson Person(int n, string? username = null, string? email = null, string? org = "Organisatie A", string? dept = "AB") =>
        new(P(n), username ?? $"PROEF{n}", email ?? $"proef{n}@voorbeeld.nl", "Voornaam", $"Proef {n:D2}", org, dept);
    private static PopulationAsset Asset(string name, string template, int year, params int[] persons) =>
        new(name, template, new DateTime(year, 3, 1, 0, 0, 0, DateTimeKind.Utc), persons.Select(P).ToList(), 0, 0, false);
    private static ServiceAccessRule OrgRule(int service, string org) => new()
    {
        ServiceId = service, Kind = AccessRuleKind.Allow, SortOrder = 1,
        Conditions = [new ServiceAccessCondition { Attribute = AccessAttributes.Organization, Operator = AccessOperator.Is, Values = [org] }]
    };

    private static SelectionContext Context(IReadOnlySet<int> campaign, IReadOnlyList<ServiceAccessRule>? rules = null, IReadOnlyList<PersonalAccess>? personal = null,
        IReadOnlyList<KnownUser>? users = null, IReadOnlyDictionary<string, IReadOnlySet<int>>? running = null, IReadOnlyCollection<string>? allowedOrgs = null) =>
        new([Svc(1, "Laptop vervangen", 1), Svc(2, "Telefoon vervangen", 2), Svc(3, "Laptop en telefoon", 3), Svc(4, "Monitor ophalen", 4)],
            rules ?? [], [Type(1, Laptop, "Laptop"), Type(2, Phone, "Smartphone"), Type(3, Laptop, "Laptop", 0), Type(3, Phone, "Smartphone", 1)],
            personal ?? [], running ?? new Dictionary<string, IReadOnlySet<int>>(), users ?? [], allowedOrgs ?? [], "/",
            campaign, ["voorbeeld.nl"], Zone, true, new DateOnly(2026, 12, 1), true);

    private static CampaignCandidate Of(CampaignSelectionResult r, int n) => r.Candidates.Single(c => c.PersonId == P(n));

    [Fact]
    public void Everyone_gets_the_most_specific_service_as_on_the_tiles()
    {
        var r = CampaignSelection.Select(Context(new HashSet<int> { 1, 2, 3 }),
            [Person(1), Person(2), Person(3)],
            [Asset("W21001", Laptop, 2021, 1), Asset("W21002", Laptop, 2021, 2), Asset("G20003", Phone, 2020, 2), Asset("W26004", Laptop, 2026, 3)]);
        Assert.Equal((CampaignReason.Invited, 1), (Of(r, 1).Reason, Of(r, 1).ServiceId!.Value));
        Assert.Equal("W21001", Assert.Single(Of(r, 1).Assets).Name);
        Assert.Equal("Laptop", Of(r, 1).Assets[0].TemplateName);
        // Laptop and phone: the combined service wins, with both assets.
        Assert.Equal((CampaignReason.Invited, 3), (Of(r, 2).Reason, Of(r, 2).ServiceId!.Value));
        Assert.Equal(2, Of(r, 2).Assets.Count);
        // A new laptop: no tile of the campaign fits.
        Assert.Equal(CampaignReason.NoFittingAsset, Of(r, 3).Reason);
    }

    [Fact]
    public void A_more_specific_service_outside_the_campaign_keeps_the_person_out()
    {
        var r = CampaignSelection.Select(Context(new HashSet<int> { 1 }), [Person(2)], [Asset("W21002", Laptop, 2021, 2), Asset("G20003", Phone, 2020, 2)]);
        Assert.Equal(CampaignReason.MoreSpecific, Of(r, 2).Reason);
    }

    [Fact]
    public void The_user_name_must_be_usable_and_unique()
    {
        var users = new List<KnownUser> { new("u7a", "PROEF7", "a@voorbeeld.nl", "", "", false), new("u7b", "proef7", "b@voorbeeld.nl", "", "", false) };
        var r = CampaignSelection.Select(Context(new HashSet<int> { 1 }, users: users),
            [Person(4, username: ""), Person(5, username: "DUBBEL"), Person(6, username: "dubbel"), Person(7)],
            [Asset("W21004", Laptop, 2021, 4), Asset("W21005", Laptop, 2021, 5), Asset("W21006", Laptop, 2021, 6), Asset("W21007", Laptop, 2021, 7)]);
        Assert.Equal(CampaignReason.InvalidUsername, Of(r, 4).Reason);
        Assert.Equal(CampaignReason.NotUnique, Of(r, 5).Reason);
        Assert.Equal(CampaignReason.NotUnique, Of(r, 6).Reason);
        // Two users in the app with this user name.
        Assert.Equal(CampaignReason.NotUnique, Of(r, 7).Reason);
    }

    [Fact]
    public void A_known_user_counts_with_the_data_of_the_app()
    {
        var users = new List<KnownUser>
        {
            new("u8", "PROEF8", "proef8@voorbeeld.nl", "Organisatie A", "AB", Blocked: true),
            new("u9", "PROEF9", "proef9@voorbeeld.nl", "Organisatie A", "AB", false),
            new("u10", "PROEF10", "nieuw10@voorbeeld.nl", "Organisatie A", "AB", false)
        };
        var running = new Dictionary<string, IReadOnlySet<int>> { ["u9"] = new HashSet<int> { 1 } };
        var r = CampaignSelection.Select(Context(new HashSet<int> { 1 }, rules: [OrgRule(1, "Organisatie A")], users: users, running: running),
            [Person(8), Person(9), Person(10, org: "Organisatie B")],
            [Asset("W21008", Laptop, 2021, 8), Asset("W21009", Laptop, 2021, 9), Asset("W21010", Laptop, 2021, 10)]);
        Assert.Equal(CampaignReason.Blocked, Of(r, 8).Reason);
        Assert.Equal(CampaignReason.RunningAppointment, Of(r, 9).Reason);
        // TOPdesk says Organisatie B, the provider A: the app wins (invited), the address of the app, and a difference.
        Assert.Equal(CampaignReason.Invited, Of(r, 10).Reason);
        Assert.Equal("nieuw10@voorbeeld.nl", Of(r, 10).Email);
        Assert.True(Of(r, 10).KnownUser);
        var d = Assert.Single(r.Differences);
        Assert.Equal(("PROEF10", "Organisatie A", "Organisatie B"), (d.Username, d.AppOrganization, d.TopdeskOrganization));
    }

    [Fact]
    public void A_person_who_never_signed_in_counts_with_the_fields_of_TOPdesk()
    {
        var r = CampaignSelection.Select(Context(new HashSet<int> { 1 }, rules: [OrgRule(1, "Organisatie A")]),
            [Person(11, org: "Organisatie A"), Person(12, org: "Organisatie B"), Person(13, org: null)],
            [Asset("W21011", Laptop, 2021, 11), Asset("W21012", Laptop, 2021, 12), Asset("W21013", Laptop, 2021, 13)]);
        Assert.Equal(CampaignReason.Invited, Of(r, 11).Reason);
        Assert.Equal(CampaignReason.NoAccess, Of(r, 12).Reason);
        Assert.Equal(CampaignReason.AccessUndetermined, Of(r, 13).Reason);
        Assert.Empty(r.Differences);
    }

    [Fact]
    public void An_open_personal_exception_counts_by_the_address_from_TOPdesk()
    {
        var personal = new List<PersonalAccess>
        {
            new() { ServiceId = 1, Email = "proef14@voorbeeld.nl", Kind = PersonalAccessKind.Deny },
            new() { ServiceId = 1, Email = "PROEF15@voorbeeld.nl", Kind = PersonalAccessKind.Allow },
            new() { ServiceId = 1, Email = "proef16@voorbeeld.nl", Kind = PersonalAccessKind.Allow, EndDate = new DateOnly(2026, 11, 30) }
        };
        var r = CampaignSelection.Select(Context(new HashSet<int> { 1 }, rules: [OrgRule(1, "Organisatie A")], personal: personal),
            [Person(14), Person(15, org: "Organisatie B"), Person(16, org: "Organisatie B")],
            [Asset("W21014", Laptop, 2021, 14), Asset("W21015", Laptop, 2021, 15), Asset("W21016", Laptop, 2021, 16)]);
        Assert.Equal(CampaignReason.NoAccess, Of(r, 14).Reason);
        Assert.Equal(CampaignReason.Invited, Of(r, 15).Reason);
        // The exception ended yesterday.
        Assert.Equal(CampaignReason.NoAccess, Of(r, 16).Reason);
    }

    [Fact]
    public void The_allowed_organisations_and_the_address_are_checked()
    {
        var r = CampaignSelection.Select(Context(new HashSet<int> { 1 }, allowedOrgs: ["Organisatie A"]),
            [Person(17, org: "Organisatie B"), Person(18, email: "iemand@elders.example"), Person(19, email: "")],
            [Asset("W21017", Laptop, 2021, 17), Asset("W21018", Laptop, 2021, 18), Asset("W21019", Laptop, 2021, 19)]);
        Assert.Equal(CampaignReason.NoAccess, Of(r, 17).Reason);
        Assert.Equal(CampaignReason.AddressNotAllowed, Of(r, 18).Reason);
        Assert.Equal(CampaignReason.NoAddress, Of(r, 19).Reason);
    }

    [Fact]
    public void Assets_at_a_location_only_are_information_and_archived_ones_count_apart()
    {
        var assets = new List<PopulationAsset>
        {
            new("W21020", Laptop, null, [], 0, 1, false),          // only a location
            new("W21021", Laptop, null, [], 0, 0, false),          // linked to nothing
            new("W21022", Laptop, null, [], 1, 0, false),          // an archived person
            new("W21023", Laptop, null, [P(99)], 0, 0, false),     // a person TOPdesk did not give as active
            new("W21024", Laptop, new DateTime(2021, 3, 1, 0, 0, 0, DateTimeKind.Utc), [P(20)], 0, 0, true),
            new("M21025", "00000000-0000-4000-8000-0000000000a4", null, [P(20)], 0, 0, true)   // not a template of a service
        };
        var r = CampaignSelection.Select(Context(new HashSet<int> { 1 }), [Person(20)], assets);
        Assert.Equal(2, r.AssetsOnlyLocation);
        Assert.Equal(2, r.AssetsWithoutActivePerson);
        Assert.Equal(1, r.AssetsWithExcessLinks);
        Assert.Single(r.Candidates);
        Assert.Equal(CampaignReason.Invited, Of(r, 20).Reason);
        Assert.DoesNotContain(r.Candidates, c => c.Reason.ToString().Contains("Location"));
    }

    [Fact]
    public void Every_person_read_has_exactly_one_outcome_and_the_numbers_add_up()
    {
        // Every person read has exactly one outcome, also the persons without an
        // asset of the Soorten. Here every reason occurs, so a new path without an outcome fails.
        var users = new List<KnownUser>
        {
            new("u8", "PROEF8", "proef8@voorbeeld.nl", "Organisatie A", "AB", Blocked: true),
            new("u9", "PROEF9", "proef9@voorbeeld.nl", "Organisatie A", "AB", false)
        };
        var running = new Dictionary<string, IReadOnlySet<int>> { ["u9"] = new HashSet<int> { 1 } };
        var persons = new List<PopulationPerson>
        {
            Person(1), Person(2), Person(3), Person(4, username: ""), Person(5, username: "DUBBEL"), Person(6, username: "dubbel"),
            Person(8), Person(9), Person(12, org: "Organisatie B"), Person(13, org: null), Person(18, email: "iemand@elders.example"),
            Person(19, email: ""),
            Person(30), Person(31, username: ""), Person(32)   // no asset; no asset and no user name; only another template
        };
        var assets = new List<PopulationAsset>
        {
            Asset("W21001", Laptop, 2021, 1), Asset("W21002", Laptop, 2021, 2), Asset("G20002", Phone, 2020, 2), Asset("W26003", Laptop, 2026, 3),
            Asset("W21004", Laptop, 2021, 4), Asset("W21005", Laptop, 2021, 5), Asset("W21006", Laptop, 2021, 6), Asset("W21008", Laptop, 2021, 8),
            Asset("W21009", Laptop, 2021, 9), Asset("W21012", Laptop, 2021, 12), Asset("W21013", Laptop, 2021, 13), Asset("W21018", Laptop, 2021, 18),
            Asset("W21019", Laptop, 2021, 19), Asset("M21032", "00000000-0000-4000-8000-0000000000a4", 2021, 32)
        };
        var r = CampaignSelection.Select(Context(new HashSet<int> { 1 }, rules: [OrgRule(1, "Organisatie A")], users: users, running: running), persons, assets);

        Assert.Equal(persons.Count, r.PersonsRead);
        Assert.Equal(persons.Count, r.Candidates.Count);
        Assert.Equal(persons.Count, r.Candidates.Select(c => c.PersonId).Distinct().Count());
        Assert.Equal(persons.Count - 3, r.PersonsWithAssets);
        Assert.Equal(r.PersonsRead, r.Candidates.GroupBy(c => c.Reason).Sum(g => g.Count()));
        Assert.Equal(Enum.GetValues<CampaignReason>().ToHashSet(), r.Candidates.Select(c => c.Reason).ToHashSet());
        Assert.All(new[] { 30, 31, 32 }, n => Assert.Equal(CampaignReason.NoAssetOfTypes, Of(r, n).Reason));
        Assert.Equal(CampaignReason.MoreSpecific, Of(r, 2).Reason);
    }

    [Fact]
    public void A_person_who_is_not_invited_shows_the_oldest_asset_per_soort_with_its_year()
    {
        var assets = new List<PopulationAsset>
        {
            Asset("W26001", Laptop, 2026, 1), Asset("W25001", Laptop, 2025, 1),       // the oldest of the Soort counts
            new("W23002", Laptop, null, [P(2)], 0, 0, false),                         // no date: the year from the asset id
            Asset("W21003", Laptop, 2021, 3)
        };
        var r = CampaignSelection.Select(Context(new HashSet<int> { 1 }), [Person(1), Person(2), Person(3)], assets);
        Assert.Equal(CampaignReason.NoFittingAsset, Of(r, 1).Reason);
        Assert.Equal("Laptop W25001 (aangeschaft 2025)", CampaignTexts.Owned(Of(r, 1).Owned!));
        Assert.Equal(CampaignReason.NoFittingAsset, Of(r, 2).Reason);
        Assert.Equal("Laptop W23002 (jaar uit de Middel-ID: 2023)", CampaignTexts.Owned(Of(r, 2).Owned!));
        // Invited: the assets of the invitation, not this list.
        Assert.Equal(CampaignReason.Invited, Of(r, 3).Reason);
        Assert.Null(Of(r, 3).Owned);

        // Without the fall-back on the year (as the tiles): the asset has no date and does not count.
        var off = CampaignSelection.Select(Context(new HashSet<int> { 1 }) with { YearFallback = false }, [Person(2)], [assets[2]]);
        Assert.Equal(CampaignReason.NoFittingAsset, Of(off, 2).Reason);
        Assert.Equal("Laptop W23002 (geen aanschafdatum)", CampaignTexts.Owned(Of(off, 2).Owned!));
    }

    [Theory]
    [InlineData(100, 3, "Met 100 mails per verzenddag gaan de uitnodigingen uit op 3 verzenddagen; de laatste op")]
    [InlineData(100, 1, "Met 100 mails per verzenddag gaan de uitnodigingen uit op 1 verzenddag: ")]
    [InlineData(1, 3, "Met 1 mail per verzenddag gaan de uitnodigingen uit op 3 verzenddagen; de laatste op")]
    [InlineData(1, 1, "Met 1 mail per verzenddag gaan de uitnodigingen uit op 1 verzenddag: ")]
    public void The_forecast_uses_singular_and_plural(int perDay, int days, string start)
    {
        var text = CampaignTexts.ForecastText(5, perDay, days, new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 26));
        Assert.StartsWith(start, text);
        Assert.Contains("dinsdag 1 december 2026", text);
        Assert.StartsWith("Met 1 mail per verzenddag passen", CampaignTexts.ForecastText(5, 1, 0, null, new DateOnly(2027, 2, 26)));
        Assert.StartsWith("Let op: met 1 mail per verzenddag", CampaignTexts.ForecastText(5, 1, 9, new DateOnly(2027, 3, 1), new DateOnly(2027, 2, 26)));
    }

    // ---------------- the rules of a campaign ----------------

    private static CampaignInput Input(int every = 7, string from = "09:00", string until = "11:00", DateOnly? start = null, DateOnly? deadline = null, params int[] services) =>
        new("Laptops 2022", services.Length > 0 ? services : [1], start ?? new DateOnly(2026, 12, 1), deadline ?? new DateOnly(2027, 2, 26), 100, [2, 3, 4], from, until, every, 2);

    [Fact]
    public void A_good_campaign_has_no_errors()
    {
        Assert.Empty(CampaignRules.Validate(Input(), new DateOnly(2026, 11, 29), new HashSet<int> { 1 }, new HashSet<int>(), false));
    }

    [Theory]
    [InlineData("name")]
    [InlineData("service")]
    [InlineData("start")]
    [InlineData("deadline")]
    [InlineData("window")]
    [InlineData("every")]
    [InlineData("days")]
    public void A_wrong_value_gives_a_sentence(string what)
    {
        var today = new DateOnly(2026, 11, 29);
        var i = what switch
        {
            "name" => Input() with { Name = "  " },
            "service" => Input(services: 5),
            "start" => Input(start: new DateOnly(2026, 11, 1)),
            "deadline" => Input(deadline: new DateOnly(2026, 11, 30)),
            "window" => Input(from: "10:00", until: "10:15"),
            "every" => Input(every: 31),
            _ => Input() with { SendDays = [6, 7] }
        };
        var e = CampaignRules.Validate(i, today, new HashSet<int> { 1 }, new HashSet<int>(), false);
        Assert.Single(e);
        Assert.DoesNotContain("{", e[0]);
    }

    [Fact]
    public void A_stored_start_in_the_past_may_stay()
    {
        var i = Input(start: new DateOnly(2026, 11, 1));
        Assert.Empty(CampaignRules.Validate(i, new DateOnly(2026, 11, 29), new HashSet<int> { 1 }, new HashSet<int>(), startUnchanged: true));
    }

    [Fact]
    public void A_term_below_three_days_asks_for_a_confirmation()
    {
        Assert.True(CampaignRules.NeedsTermConfirmation(2));
        Assert.False(CampaignRules.NeedsTermConfirmation(3));
    }

    [Fact]
    public void The_send_days_are_read_and_written_as_iso_numbers()
    {
        Assert.Equal(new[] { 2, 3, 4 }, CampaignRules.ParseDays("4, 2,3,3,9,x"));
        Assert.Equal("1,5", CampaignRules.FormatDays([5, 1, 6]));
    }

    [Fact]
    public void The_forecast_counts_send_days_that_are_open_days()
    {
        // Tuesday 1 December 2026; Tue, Wed and Thu; 100 per day; Wednesday 2 December is closed.
        var closed = new HashSet<DateOnly> { new(2026, 12, 2) };
        var (days, last) = CampaignRules.Forecast(250, new DateOnly(2026, 12, 1), new DateOnly(2026, 11, 29), [2, 3, 4], 100, closed);
        Assert.Equal(3, days);
        Assert.Equal(new DateOnly(2026, 12, 8), last);   // 1 Dec (Tue), 3 Dec (Thu), 8 Dec (Tue)
        Assert.Equal((0, (DateOnly?)null), CampaignRules.Forecast(0, new DateOnly(2026, 12, 1), new DateOnly(2026, 11, 29), [2], 100, closed));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("department", true)]
    [InlineData("personExtraFieldB", true)]
    [InlineData("optionalFields1.text1", true)]
    [InlineData("a.b.c", false)]
    [InlineData("1abc", false)]
    [InlineData("de-partment", false)]
    [InlineData("department;archived==true", false)]
    public void A_person_field_is_letters_and_digits_with_at_most_one_dot(string field, bool ok) =>
        Assert.Equal(ok, TopdeskRules.IsPersonField(field));

    [Theory]   // Only an ended campaign is deleted this way (a concept has its own, simple delete)
    [InlineData(CampaignStatus.Concept, false)]
    [InlineData(CampaignStatus.Running, false)]
    [InlineData(CampaignStatus.Paused, false)]
    [InlineData(CampaignStatus.Ended, true)]
    public void Only_an_ended_campaign_may_be_deleted_with_its_participants(CampaignStatus status, bool allowed) =>
        Assert.Equal(allowed, CampaignRules.MayDeleteEnded(status));

    [Theory]
    [InlineData("Laptops 2022", true)]
    [InlineData("  Laptops 2022 ", true)]
    [InlineData("laptops 2022", false)]
    [InlineData("Laptops", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void The_typed_name_must_be_exactly_the_name(string? typed, bool ok) =>
        Assert.Equal(ok, CampaignRules.NameConfirmed(typed, "Laptops 2022"));

    [Fact]
    public void The_audit_line_of_deleting_an_ended_campaign_has_only_the_name_and_the_numbers()
    {
        var e = AuditEvents.CampaignDeleted("Laptops 2022", 120, 340);
        Assert.Equal("Laptops 2022; deelnemers: 120; mails: 340", new AuditEntry { Action = e.Key, Details = e.Details }.Text());
        var concept = AuditEvents.CampaignDeleted("Laptops 2022");
        Assert.Equal("Laptops 2022", new AuditEntry { Action = concept.Key, Details = concept.Details }.Text());
    }
}
