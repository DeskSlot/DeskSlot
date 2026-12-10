using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using DeskSlot.Core;

namespace DeskSlot.Data.Topdesk;

/// <summary>
/// The population of a campaign: all persons (not archived) and all assets of some templates, read in
/// pages so every answer stays within <see cref="TopdeskClient.MaxBytes"/> (1 MB; 2000 persons
/// are about 624 KB and 500 assets with @assignments about 337 KB). Too large anyway: the same page again with half the size.
/// Persons: follow "next" (a cursor, so nobody is skipped or counted twice when persons come in while reading), only
/// its path and query and only to the host of the settings. Assets: pageStart. Both are protected against a page that
/// equals the previous one (TOPdesk ignores an unknown parameter without an error) and against too many pages.
/// </summary>
public sealed partial class TopdeskClient
{
    public const int PersonsPageSize = 2000;
    public const int AssetsPageSize = 500;
    public const int MinPageSize = 50;
    /// <summary>Far more than an organisation of about 2000 persons needs (about 4 pages of persons and 18 of assets); a loop never runs on.</summary>
    public const int MaxPages = 500;

    /// <summary>The persons, not archived, with only the fields the campaign needs (a dotted field is asked by its first part).</summary>
    public static string PopulationPersonsPath(string organizationField, string departmentField, int pageSize)
    {
        var fields = new List<string> { "id", "email", "networkLoginName", "firstName", "dynamicName" };
        foreach (var f in new[] { organizationField, departmentField })
            if (f.Length > 0 && !fields.Contains(f.Split('.')[0])) fields.Add(f.Split('.')[0]);
        return ApiPath + "/persons?query=" + Uri.EscapeDataString("archived==false") + "&pageSize=" + pageSize.ToString(CultureInfo.InvariantCulture)
            + "&fields=" + Uri.EscapeDataString(string.Join(",", fields));
    }

    /// <summary>The assets of these templates, not archived, with the name, the date field and the assignments.</summary>
    public static string PopulationAssetsPath(IEnumerable<string> templateIds, string dateField, int pageSize, int pageStart)
    {
        var fields = "name" + (dateField.Length > 0 ? "," + dateField : "") + ",@assignments";
        var filter = "templateId in [" + string.Join(",", templateIds.Select(t => $"'{t}'")) + "]";
        return ApiPath + "/assetmgmt/assets?archived=false&fields=" + Uri.EscapeDataString(fields)
            + "&pageSize=" + pageSize.ToString(CultureInfo.InvariantCulture) + "&pageStart=" + pageStart.ToString(CultureInfo.InvariantCulture)
            + "&$filter=" + Uri.EscapeDataString(filter);
    }

    /// <summary>
    /// The path and query of "next", only when it points to the persons of the TOPdesk of the settings (https, the same
    /// host, the default port); otherwise null: the app never goes to another host.
    /// </summary>
    public static string? NextPath(string? next, string address)
    {
        if (string.IsNullOrEmpty(next) || !Uri.TryCreate(next, UriKind.Absolute, out var u) || !Uri.TryCreate(address, UriKind.Absolute, out var a)) return null;
        if (u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort || u.UserInfo.Length > 0 || !string.Equals(u.IdnHost, a.IdnHost, StringComparison.OrdinalIgnoreCase)) return null;
        return u.AbsolutePath == ApiPath + "/persons" ? u.PathAndQuery : null;
    }

    /// <summary>A page of persons in version 2: the persons ("item") and "next". Null when the answer is not usable.</summary>
    public static (List<PopulationPerson> Persons, string? Next)? ReadPersonsPage(JsonElement? json, string organizationField, string departmentField)
    {
        if (json is not { ValueKind: JsonValueKind.Object } root || !root.TryGetProperty("item", out var items) || items.ValueKind != JsonValueKind.Array) return null;
        var list = new List<PopulationPerson>();
        foreach (var p in items.EnumerateArray())
        {
            if (p.ValueKind != JsonValueKind.Object || Str(p, "id") is not { } id || !TopdeskRules.IsObjectId(id)) continue;
            list.Add(new(id, (Str(p, "networkLoginName") ?? "").Trim(), (Str(p, "email") ?? "").Trim(), (Str(p, "firstName") ?? "").Trim(),
                (Str(p, "dynamicName") ?? "").Trim(), ReadField(p, organizationField), ReadField(p, departmentField)));
        }
        return (list, Str(root, "next"));
    }

    /// <summary>
    /// The value of a person field ("department" or one level deep "optionalFields1.text1"): a text, or the "name" of a
    /// list value ({ id, name }, such as department and personExtraFieldB). Empty or absent: null.
    /// </summary>
    public static string? ReadField(JsonElement person, string field)
    {
        if (field.Length == 0) return null;
        var v = person;
        foreach (var part in field.Split('.'))
            if (v.ValueKind != JsonValueKind.Object || !v.TryGetProperty(part, out v)) return null;
        var s = v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Object => Str(v, "name"),
            _ => null
        };
        return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }

    /// <summary>
    /// A page of assets with "@assignments" ({ locations, persons, numberOfExcessLinks }): per asset the persons that
    /// are not archived, how many were archived, the number of locations and whether TOPdesk left links out. Null when
    /// the answer is not usable.
    /// </summary>
    public static List<PopulationAsset>? ReadPopulationAssets(JsonElement? json, string dateField)
    {
        if (json is not { ValueKind: JsonValueKind.Object } root || !root.TryGetProperty("dataSet", out var data) || data.ValueKind != JsonValueKind.Array) return null;
        var list = new List<PopulationAsset>();
        foreach (var a in data.EnumerateArray())
        {
            if (a.ValueKind != JsonValueKind.Object || Str(a, "name") is not { Length: > 0 } name || Str(a, "type_id") is not { } templateId) continue;
            var persons = new List<string>();
            int archived = 0, locations = 0;
            var excess = false;
            if (a.TryGetProperty("@assignments", out var asg) && asg.ValueKind == JsonValueKind.Object)
            {
                if (asg.TryGetProperty("persons", out var ps) && ps.ValueKind == JsonValueKind.Array)
                    foreach (var link in ps.EnumerateArray())
                    {
                        if (link.ValueKind != JsonValueKind.Object || !link.TryGetProperty("person", out var person) || person.ValueKind != JsonValueKind.Object) continue;
                        if (Str(person, "id") is not { } pid || !TopdeskRules.IsObjectId(pid)) continue;
                        if (person.TryGetProperty("archived", out var arch) && arch.ValueKind == JsonValueKind.True) archived++;
                        else persons.Add(pid);
                    }
                if (asg.TryGetProperty("locations", out var ls) && ls.ValueKind == JsonValueKind.Array) locations = ls.GetArrayLength();
                excess = asg.TryGetProperty("numberOfExcessLinks", out var ex) && ex.ValueKind == JsonValueKind.Number && ex.TryGetInt32(out var n) && n > 0;
            }
            list.Add(new(name, templateId, dateField.Length > 0 && a.TryGetProperty(dateField, out var dv) ? ReadUtc(dv) : null, persons, archived, locations, excess));
        }
        return list;
    }

    [GeneratedRegex(@"pageSize=\d+")]
    private static partial Regex PageSizeParameter();

    private static string WithPageSize(string path, int size) => PageSizeParameter().Replace(path, "pageSize=" + size.ToString(CultureInfo.InvariantCulture), 1);

    public async Task<PopulationRead> ReadAsync(PopulationQuery query, IProgress<int>? progress, CancellationToken ct)
    {
        var c = await _settings.GetConnectionAsync();
        if (c is null) return PopulationRead.Failed("not-configured");
        var templates = query.TemplateIds.Where(TopdeskRules.IsObjectId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var dateField = TopdeskRules.IsFieldName(query.DateField) ? query.DateField : "";
        var org = TopdeskRules.IsPersonField(query.OrganizationField) ? query.OrganizationField : "";
        var dept = TopdeskRules.IsPersonField(query.DepartmentField) ? query.DepartmentField : "";
        var pages = 0;

        // The persons: follow "next".
        var persons = new Dictionary<string, PopulationPerson>(StringComparer.OrdinalIgnoreCase);
        string? path = PopulationPersonsPath(org, dept, PersonsPageSize);
        var size = PersonsPageSize;
        string? previousFirst = null;
        while (path is not null)
        {
            if (++pages > MaxPages) return Paging("persons");
            var call = await SendAsync(c, path, PersonsV2Type, TopdeskCallKind.Bulk, ct);
            if (call.Status == TopdeskCallStatus.TooLarge && size > MinPageSize) { size = Math.Max(MinPageSize, size / 2); path = WithPageSize(path, size); continue; }
            if (call.Status == TopdeskCallStatus.NoContent) break;
            if (!call.Answered) return PopulationRead.Failed(call.Code);
            if (ReadPersonsPage(call.Json, org, dept) is not { } page) return PopulationRead.Failed("invalid-answer");
            if (page.Persons.Count > 0 && page.Persons[0].Id == previousFirst) return Paging("persons");
            previousFirst = page.Persons.Count > 0 ? page.Persons[0].Id : previousFirst;
            foreach (var p in page.Persons) persons.TryAdd(p.Id, p);
            progress?.Report(pages);
            if (page.Persons.Count == 0 || string.IsNullOrEmpty(page.Next)) break;
            path = NextPath(page.Next, c.Address);
            if (path is null)
            {
                _log?.LogWarning("TOPdesk gaf voor de volgende pagina met personen een adres op een andere host of een ander pad; het lezen is gestopt.");
                return PopulationRead.Failed("next-address");
            }
        }

        // The assets: pageStart, until a page is not full.
        var assets = new List<PopulationAsset>();
        if (templates.Count > 0)
        {
            size = AssetsPageSize;
            var start = 0;
            string? previous = null;
            while (true)
            {
                if (++pages > MaxPages) return Paging("assets");
                var call = await SendAsync(c, PopulationAssetsPath(templates, dateField, size, start), AssetsV2Type, TopdeskCallKind.Bulk, ct);
                if (call.Status == TopdeskCallStatus.TooLarge && size > MinPageSize) { size = Math.Max(MinPageSize, size / 2); continue; }
                if (call.Status == TopdeskCallStatus.NoContent) break;
                if (!call.Answered) return PopulationRead.Failed(call.Code);
                if (ReadPopulationAssets(call.Json, dateField) is not { } page) return PopulationRead.Failed("invalid-answer");
                if (page.Count == 0) break;
                var first = page[0].TemplateId + "/" + page[0].Name;
                if (first == previous) return Paging("assets");
                previous = first;
                assets.AddRange(page);
                progress?.Report(pages);
                if (page.Count < size) break;
                start += page.Count;
            }
        }
        return new(true, null, persons.Values.ToList(), assets);
    }

    private PopulationRead Paging(string what)
    {
        _log?.LogWarning("Het lezen van {What} uit TOPdesk is gestopt: dezelfde pagina kwam terug of er waren meer dan {Max} pagina's.", what, MaxPages);
        return PopulationRead.Failed("paging");
    }

    /// <summary>
    /// The check just before a mail of a campaign (3): the person with this user name (the fields of the
    /// population) and that person's assets of the templates, in two calls. No person: an empty answer (the selection
    /// then has nobody). Two persons: both, without assets (the selection says "not unique").
    /// </summary>
    public async Task<PopulationRead> ReadPersonAsync(string username, PopulationQuery query, CancellationToken ct)
    {
        var c = await _settings.GetConnectionAsync();
        if (c is null) return PopulationRead.Failed("not-configured");
        if (!TopdeskRules.IsLookupName(username)) return new PopulationRead(true, null, Array.Empty<PopulationPerson>(), Array.Empty<PopulationAsset>());
        var org = TopdeskRules.IsPersonField(query.OrganizationField) ? query.OrganizationField : "";
        var dept = TopdeskRules.IsPersonField(query.DepartmentField) ? query.DepartmentField : "";
        var fields = new List<string> { "id", "email", "networkLoginName", "firstName", "dynamicName" };
        foreach (var f in new[] { org, dept })
            if (f.Length > 0 && !fields.Contains(f.Split('.')[0])) fields.Add(f.Split('.')[0]);
        var call = await SendAsync(c, PersonsPath(username) + "&fields=" + Uri.EscapeDataString(string.Join(",", fields)), PersonsV2Type, TopdeskCallKind.User, ct);
        if (call.Status == TopdeskCallStatus.NoContent) return new PopulationRead(true, null, Array.Empty<PopulationPerson>(), Array.Empty<PopulationAsset>());
        if (!call.Answered) return PopulationRead.Failed(call.Code);
        if (ReadPersonsPage(call.Json, org, dept) is not { } page) return PopulationRead.Failed("invalid-answer");
        if (page.Persons.Count != 1) return new PopulationRead(true, null, page.Persons, Array.Empty<PopulationAsset>());
        var person = page.Persons[0];
        var templates = query.TemplateIds.Where(TopdeskRules.IsObjectId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (templates.Count == 0) return new PopulationRead(true, null, page.Persons, Array.Empty<PopulationAsset>());
        var dateField = TopdeskRules.IsFieldName(query.DateField) ? query.DateField : "";
        var assets = await SendAsync(c, AssetsPath(person.Id, templates, dateField), AssetsV2Type, TopdeskCallKind.User, ct);
        if (assets.Status == TopdeskCallStatus.NoContent) return new PopulationRead(true, null, page.Persons, Array.Empty<PopulationAsset>());
        if (!assets.Answered) return PopulationRead.Failed(assets.Code);
        if (ReadAssets(assets.Json, dateField) is not { } list) return PopulationRead.Failed("invalid-answer");
        if (list.Count >= MaxAssets) return PopulationRead.Failed("too-many-assets");
        return new PopulationRead(true, null, page.Persons, list.Where(a => templates.Contains(a.TemplateId, StringComparer.OrdinalIgnoreCase))
            .Select(a => new PopulationAsset(a.Name, a.TemplateId, a.PurchasedUtc, [person.Id], 0, 0, false)).ToList());
    }

    /// <summary>
    /// For "Test een gebruiker": what TOPdesk has for one person in the two chosen fields. Null when there
    /// is no setting, no field, no usable user name, not exactly one person, or no answer.
    /// </summary>
    public async Task<(string? Organization, string? Department)?> PersonFieldsAsync(string username, string organizationField, string departmentField, CancellationToken ct)
    {
        var c = await _settings.GetConnectionAsync();
        if (c is null || !TopdeskRules.IsLookupName(username)) return null;
        var org = TopdeskRules.IsPersonField(organizationField) ? organizationField : "";
        var dept = TopdeskRules.IsPersonField(departmentField) ? departmentField : "";
        if (org.Length == 0 && dept.Length == 0) return null;
        var fields = new[] { "id", org.Split('.')[0], dept.Split('.')[0] }.Where(f => f.Length > 0).Distinct();
        var call = await SendAsync(c, PersonsPath(username) + "&fields=" + Uri.EscapeDataString(string.Join(",", fields)), PersonsV2Type, TopdeskCallKind.User, ct);
        if (!call.Answered || ReadPersonsPage(call.Json, org, dept) is not { Persons.Count: 1 } page) return null;
        return (page.Persons[0].Organization, page.Persons[0].Department);
    }
}
