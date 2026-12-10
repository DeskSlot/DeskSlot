using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DeskSlot.Core;

namespace DeskSlot.Screenshots;

/// <summary>
/// A made-up TOPdesk for the pictures and videos of the site: the HTTP handler of TopdeskClient in this tool, so the
/// real code of the app reads the assets (tiles, "Neem mee", the preview of a campaign) and nothing goes over the
/// network. Only made-up values: the example users of <see cref="ShowcaseData"/>, asset ids such as W22014, and the
/// templates Laptop and Smartphone. The made-up TOPdesk of the app (DevTopdesk) only knows the test user of
/// /api/dev/login; the user of this tool comes as an SSO user (ShowcaseUserProvider), so it needs this one.
/// </summary>
public sealed class ShowcaseTopdesk : HttpMessageHandler
{
    public const string Address = "https://topdesk.example.nl";
    public const string LoginName = "deskslot-api";
    /// <summary>Only for the temporary database of this tool.</summary>
    public const string Password = "Voorbeeld-applicatiewachtwoord";
    public const string LaptopTemplate = "00000000-0000-4000-8000-0000000002a1";
    public const string PhoneTemplate = "00000000-0000-4000-8000-0000000002a2";

    public sealed record Asset(string Name, string Template, DateOnly Purchased);

    private static Asset L(string name, int y, int m, int d) => new(name, LaptopTemplate, new DateOnly(y, m, d));
    private static Asset P(string name, int y, int m, int d) => new(name, PhoneTemplate, new DateOnly(y, m, d));

    /// <summary>The assets per example user (by user name). Every user is a person in this TOPdesk.</summary>
    public static readonly IReadOnlyDictionary<string, Asset[]> Assets = new Dictionary<string, Asset[]>
    {
        ["jvoorbeeld"] = [L("W22014", 2022, 3, 14), P("G23015", 2023, 5, 10)],
        ["pdevries"] = [L("W21011", 2021, 2, 8), P("G21012", 2021, 6, 21)],
        ["abakker"] = [L("W25021", 2025, 9, 1), P("G23022", 2023, 4, 3)],
        ["sjansen"] = [L("W22031", 2022, 1, 17), P("G25032", 2025, 2, 11)],
        ["ksmit"] = [L("W22041", 2022, 6, 2), P("G24042", 2024, 3, 18)],
        ["felamrani"] = [L("W24051", 2024, 1, 22), P("G23052", 2023, 9, 4)],
        ["ldeboer"] = [L("W25061", 2025, 3, 3), P("G23062", 2023, 2, 27)],
        ["tvisser"] = [L("W22071", 2022, 10, 10), P("G24072", 2024, 6, 6)],
        ["emulder"] = [L("W26081", 2026, 11, 2), P("G24082", 2024, 1, 15)],
        ["dpeters"] = [L("W22091", 2022, 4, 25), P("G25092", 2025, 5, 5)],
        ["nhendriks"] = [L("W25101", 2025, 8, 18), P("G23102", 2023, 11, 13)],
        ["bdekker"] = [L("W20111", 2020, 11, 30), P("G21112", 2021, 10, 4)],
        ["mvermeulen"] = [L("W26121", 2026, 10, 12), P("G25122", 2025, 7, 7)],
        ["svandijk"] = [L("W25131", 2025, 2, 3), P("G23132", 2023, 8, 21)]
    };

    public static string PersonId(int i) => $"00000000-0000-4000-8000-0000000003{i:D2}";

    private static readonly TimeZoneInfo Zone = TimeZoneHelper.Find(ShowcaseData.TimeZone);

    /// <summary>A date as TOPdesk sends it: the local midnight as UTC, without Z ("2022-03-13T23:00:00.000").</summary>
    private static string Utc(DateOnly d) =>
        TimeZoneInfo.ConvertTimeToUtc(d.ToDateTime(TimeOnly.MinValue), Zone).ToString("yyyy-MM-dd'T'HH:mm:ss.fff");

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var uri = request.RequestUri!;
        if (!string.Equals(uri.Host, new Uri(Address).Host, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"De nagebootste TOPdesk kreeg een verzoek voor een andere host: {uri.Host}.");
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        JsonNode? body = uri.AbsolutePath switch
        {
            "/tas/api/version" => new JsonObject { ["version"] = "3.3.0" },
            "/tas/api/assetmgmt/templates" => new JsonObject
            {
                ["dataSet"] = new JsonArray(
                    new JsonObject { ["id"] = LaptopTemplate, ["text"] = "Laptop" },
                    new JsonObject { ["id"] = PhoneTemplate, ["text"] = "Smartphone" })
            },
            "/tas/api/persons" => Persons(query["query"] ?? ""),
            "/tas/api/assetmgmt/assets" => AssetsAnswer(query),
            _ => null
        };
        var response = body is null
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        return Task.FromResult(response);
    }

    private static IEnumerable<(int Index, ShowcaseData.Person Person)> People() => ShowcaseData.Users.Select((u, i) => (i + 1, u));

    private static JsonObject PersonJson(int i, ShowcaseData.Person u) => new()
    {
        ["id"] = PersonId(i), ["email"] = u.Email, ["networkLoginName"] = u.Username,
        ["firstName"] = u.Name.Split(' ')[0], ["dynamicName"] = u.Name,
        ["department"] = new JsonObject { ["name"] = u.Organization },
        ["personExtraFieldB"] = new JsonObject { ["name"] = u.Department }
    };

    private static JsonObject Persons(string q)
    {
        var one = q.Split(';').FirstOrDefault(p => p.StartsWith("networkLoginName==", StringComparison.Ordinal))?["networkLoginName==".Length..];
        var list = People().Where(p => one is null || string.Equals(p.Person.Username, one, StringComparison.OrdinalIgnoreCase));
        return new JsonObject { ["item"] = new JsonArray(list.Select(p => (JsonNode)PersonJson(p.Index, p.Person)).ToArray()) };
    }

    private static JsonObject AssetsAnswer(System.Collections.Specialized.NameValueCollection query)
    {
        var all = People().SelectMany(p => Assets.TryGetValue(p.Person.Username, out var a) ? a.Select(x => (p.Index, x)) : []).ToList();
        // One person (the tiles, the check before a mail): linkedTo=person/<id>.
        if (query["linkedTo"] is { } linked)
        {
            var mine = all.Where(a => "person/" + PersonId(a.Index) == linked);
            return new JsonObject { ["dataSet"] = new JsonArray(mine.Select(a => (JsonNode)AssetJson(a.x)).ToArray()) };
        }
        // All assets of the templates (a campaign), with the assignments; one page.
        if (query["$filter"] is { } filter)
        {
            var start = int.TryParse(query["pageStart"], out var s) ? s : 0;
            List<(int Index, Asset x)> page = start > 0 ? [] : all.Where(a => filter.Contains(a.x.Template, StringComparison.OrdinalIgnoreCase)).ToList();
            return new JsonObject
            {
                ["dataSet"] = new JsonArray(page.Select(a =>
                {
                    var o = AssetJson(a.x);
                    o["@assignments"] = new JsonObject
                    {
                        ["locations"] = new JsonArray(),
                        ["persons"] = new JsonArray(new JsonObject { ["person"] = new JsonObject { ["id"] = PersonId(a.Index), ["archived"] = false } }),
                        ["numberOfExcessLinks"] = 0
                    };
                    return (JsonNode)o;
                }).ToArray())
            };
        }
        // The probe of the connection test: one asset, only the name.
        return new JsonObject { ["dataSet"] = new JsonArray(new JsonObject { ["name"] = all[0].x.Name }) };
    }

    private static JsonObject AssetJson(Asset a) => new()
    {
        ["name"] = a.Name, ["type_id"] = a.Template, ["purchase-date"] = Utc(a.Purchased)
    };
}
