using System.Globalization;
using System.Text.RegularExpressions;
using DeskSlot.Core;
using DeskSlot.Data.Topdesk;

namespace DeskSlot.Web;

/// <summary>
/// Where the assets of a user come from for the filter on the tiles: the real TOPdesk through
/// <see cref="TopdeskLookups"/> (memory of 10 minutes, at most 5 seconds waiting), or, only in Development and only
/// while no real TOPdesk is configured, a made-up TOPdesk (<see cref="DevTopdesk"/>) with fixed templates and the
/// assets of the test user from /api/dev/login (the cookie dev_assets).
/// </summary>
public sealed class TopdeskAssets : IPopulationSource
{
    private readonly TopdeskLookups _lookups;
    private readonly TopdeskSettings _settings;
    private readonly IAssetDirectory _directory;
    private readonly ISchedulingOptionsProvider _options;
    private readonly TopdeskClient _client;
    private readonly bool _development;

    public TopdeskAssets(TopdeskLookups lookups, TopdeskSettings settings, IAssetDirectory directory, ISchedulingOptionsProvider options, IWebHostEnvironment env, TopdeskClient client)
    {
        _client = client;
        _lookups = lookups;
        _settings = settings;
        _directory = directory;
        _options = options;
        _development = env.IsDevelopment();
    }

    /// <summary>The made-up TOPdesk: Development, and no real TOPdesk (address, login name and a readable password).</summary>
    public async Task<bool> IsMadeUpAsync() => _development && await _settings.GetConnectionAsync() is null;

    /// <summary>The assets of the signed-in user. A test user only gets assets from the made-up TOPdesk.</summary>
    public async Task<AssetLookup> ForUserAsync(HttpContext c, UserInfo me)
    {
        if (await IsMadeUpAsync()) return me.Source == UserInfo.DevSource ? DevTopdesk.FromCookie(c, LocalTime.Zone(_options)) : AssetLookup.Unknown;
        var username = me.Source == UserInfo.SsoSource ? me.Username : me.Sam;
        return await _lookups.GetAsync(me.Sam, username, c.RequestAborted);
    }

    /// <summary>"Test een gebruiker": a new lookup (never from the memory); in the made-up TOPdesk the assets of the own test cookie.</summary>
    public async Task<AssetLookup> TestAsync(HttpContext c, string username) =>
        await IsMadeUpAsync() ? DevTopdesk.FromCookie(c, LocalTime.Zone(_options)) : await _lookups.FreshAsync(username, c.RequestAborted);

    /// <summary>The templates for the tab Middelen; null: TOPdesk gave no usable answer.</summary>
    public async Task<IReadOnlyList<AssetTemplate>?> TemplatesAsync(CancellationToken ct) =>
        await IsMadeUpAsync() ? DevTopdesk.Templates : await _directory.TemplatesAsync(ct);

    /// <summary>The population of a campaign: the real TOPdesk, or in Development the made-up one.</summary>
    public async Task<IAssetPopulation> PopulationAsync() => await IsMadeUpAsync() ? DevTopdesk.Population : _client;

    /// <summary>The same source for the check before a mail of a campaign (CampaignSender).</summary>
    Task<IAssetPopulation> IPopulationSource.GetAsync() => PopulationAsync();

    /// <summary>"Test een gebruiker": the two fields in TOPdesk for this user name; the made-up TOPdesk has none.</summary>
    public async Task<(string? Organization, string? Department)?> PersonFieldsAsync(HttpContext c, string username, string organizationField, string departmentField) =>
        await IsMadeUpAsync() ? null : await _client.PersonFieldsAsync(username, organizationField, departmentField, c.RequestAborted);

    /// <summary>At an SSO sign-in: start the lookup in the background, only when the filter is on.</summary>
    public async Task StartAtSignInAsync(string userId, string? username)
    {
        if (!(await _settings.GetFilterAsync()).Enabled || await IsMadeUpAsync()) return;
        _lookups.Start(userId, username);
    }
}

/// <summary>
/// DEVELOPMENT ONLY: a made-up TOPdesk. Fixed templates, and the assets of the test user from the cookie
/// dev_assets (/api/dev/login?...&amp;assets=Laptop:2021-03-01,Smartphone:2022-05-01). Without the cookie the person is
/// unknown (all tiles). Asset ids are made up from the template and the year: W21001, G22002, M20003.
/// </summary>
public static partial class DevTopdesk
{
    public const string Cookie = "dev_assets";
    public const int MaxAssets = 10;

    private static readonly (string Name, string Prefix)[] Kinds = [("Laptop", "W"), ("Smartphone", "G"), ("Tablet", "W"), ("Monitor", "M")];

    /// <summary>Fixed, made-up template ids (no TOPdesk of an organisation).</summary>
    public static readonly IReadOnlyList<AssetTemplate> Templates = Kinds.Select((k, i) => new AssetTemplate($"00000000-0000-4000-8000-0000000000a{i + 1}", k.Name)).ToList();

    /// <summary>A usable value for the cookie: "Name:yyyy-MM-dd" separated by commas, the names of <see cref="Templates"/>, at most <see cref="MaxAssets"/>.</summary>
    public static bool IsAssetsValue(string? value) =>
        value is not null && (value.Length == 0 || (Value().IsMatch(value) && value.Split(',').Length <= MaxAssets && Parse(value).Count == value.Split(',').Length));

    public static AssetLookup FromCookie(HttpContext c, TimeZoneInfo zone)
    {
        var value = c.Request.Cookies[Cookie];
        if (value is null || !IsAssetsValue(value)) return AssetLookup.Unknown;
        var items = Parse(value).Select((x, i) =>
        {
            var template = Templates.First(t => t.Name == x.Name);
            var prefix = Kinds.First(k => k.Name == x.Name).Prefix;
            var utc = TimeZoneInfo.ConvertTimeToUtc(x.Date.ToDateTime(TimeOnly.MinValue), zone);
            return new AssetItem($"{prefix}{x.Date.Year % 100:D2}{i + 1:D3}", template.Id, utc);
        }).ToList();
        return new AssetLookup(AssetLookupOutcome.Found, items);
    }

    private static List<(string Name, DateOnly Date)> Parse(string value)
    {
        var list = new List<(string, DateOnly)>();
        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = part.Split(':');
            if (p.Length == 2 && Templates.Any(t => t.Name == p[0])
                && DateOnly.TryParseExact(p[1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) list.Add((p[0], d));
        }
        return list;
    }

    /// <summary>
    /// The made-up population for a campaign: six made-up persons, all with the domain voorbeeld.nl, with
    /// an old laptop, laptop and phone, an old phone, a new laptop, no user name, and one whose laptop hangs on an
    /// archived person; plus a laptop at a location only. The organisation in the field "department", the department in
    /// "personExtraFieldB"; without those fields chosen the values are not given.
    /// </summary>
    public static readonly IAssetPopulation Population = new MadeUpPopulation();

    private sealed class MadeUpPopulation : IAssetPopulation
    {
        private static string Id(int n) => $"00000000-0000-4000-8000-0000000001{n:D2}";

        public Task<PopulationRead> ReadAsync(PopulationQuery q, IProgress<int>? progress, CancellationToken ct)
        {
            string? Org(string v) => q.OrganizationField == "department" ? v : null;
            string? Dept(string v) => q.DepartmentField == "personExtraFieldB" ? v : null;
            var persons = new List<PopulationPerson>
            {
                new(Id(1), "PROEF1", "proef1@voorbeeld.nl", "Anna", "Proef, Anna", Org("Organisatie A"), Dept("AB/CD")),
                new(Id(2), "PROEF2", "proef2@voorbeeld.nl", "Bram", "Proef, Bram", Org("Organisatie A"), Dept("AB/CD")),
                new(Id(3), "PROEF3", "proef3@voorbeeld.nl", "Cor", "Proef, Cor", Org("Organisatie B"), Dept("EF")),
                new(Id(4), "PROEF4", "proef4@voorbeeld.nl", "Dirk", "Proef, Dirk", Org("Organisatie A"), Dept("AB/CD")),
                new(Id(5), "", "proef5@voorbeeld.nl", "Eva", "Proef, Eva", Org("Organisatie A"), Dept("AB/CD"))
            };
            string T(string name) => Templates.First(t => t.Name == name).Id;
            DateTime U(int y, int m, int d) => new(y, m, d, 0, 0, 0, DateTimeKind.Utc);
            var assets = new List<PopulationAsset>
            {
                new("W21001", T("Laptop"), U(2021, 3, 1), [Id(1)], 0, 0, false),
                new("W21002", T("Laptop"), U(2021, 4, 1), [Id(2)], 0, 0, false),
                new("G20003", T("Smartphone"), U(2020, 5, 1), [Id(2)], 0, 0, false),
                new("G19004", T("Smartphone"), U(2019, 6, 1), [Id(3)], 0, 0, false),
                new("W26005", T("Laptop"), U(2026, 1, 15), [Id(4)], 0, 0, false),
                new("W20006", T("Laptop"), U(2020, 2, 1), [Id(5)], 0, 0, false),
                new("W20007", T("Laptop"), U(2020, 2, 1), [], 1, 0, false),
                new("W20008", T("Laptop"), U(2020, 2, 1), [], 0, 1, false)
            }.Where(a => q.TemplateIds.Contains(a.TemplateId, StringComparer.OrdinalIgnoreCase)).ToList();
            progress?.Report(2);
            return Task.FromResult(new PopulationRead(true, null, persons, assets));
        }
    }

    [GeneratedRegex(@"^[A-Za-z]{1,20}:[0-9]{4}-[0-9]{2}-[0-9]{2}(,[A-Za-z]{1,20}:[0-9]{4}-[0-9]{2}-[0-9]{2})*$")]
    private static partial Regex Value();
}
