using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using DeskSlot.Core;
using DeskSlot.Data.Net;

namespace DeskSlot.Data.Topdesk;

public enum TopdeskCallStatus
{
    Ok, NoContent, Unauthorized, Forbidden, NotFound, NotAcceptable, TooMany, HttpError, Redirect,
    Timeout, Certificate, NameNotResolved, Network, TooLarge, InvalidJson, NotConfigured, Waiting, Ceiling
}

/// <summary>
/// Who makes a call: a lookup for a user, the connection test of an admin, the light check every 5 minutes, or a page
/// of the population of a campaign (like a user call, with the time-out of the test).
/// </summary>
public enum TopdeskCallKind { User, Test, Probe, Bulk }

/// <param name="Json">For Ok: the parsed answer (a clone, safe after the call).</param>
public sealed record TopdeskCall(TopdeskCallStatus Status, int HttpStatus = 0, JsonElement? Json = null, TimeSpan? RetryAfter = null)
{
    public bool Answered => Status is TopdeskCallStatus.Ok or TopdeskCallStatus.NoContent;
    /// <summary>A fixed code for logs, audit lines and the reason of NoAnswer; never a text of TOPdesk.</summary>
    public string Code => HttpStatus > 0 && Status is not (TopdeskCallStatus.Ok or TopdeskCallStatus.NoContent) ? $"http-{HttpStatus}" : Status switch
    {
        TopdeskCallStatus.Timeout => "timeout", TopdeskCallStatus.Certificate => "certificate", TopdeskCallStatus.NameNotResolved => "dns",
        TopdeskCallStatus.Network => "network", TopdeskCallStatus.TooLarge => "too-large", TopdeskCallStatus.InvalidJson => "invalid-json",
        TopdeskCallStatus.NotConfigured => "not-configured", TopdeskCallStatus.Waiting => "waiting", TopdeskCallStatus.Ceiling => "ceiling",
        _ => Status.ToString().ToLowerInvariant()
    };
}

/// <summary>
/// The only network code for TOPdesk (DependencyGuardTests): the TOPdesk REST API with Basic
/// authentication (login name and application password). https only, no redirects, no proxy, no cookies, normal
/// certificate checking (never off), a maximum size of an answer, and JSON read with a maximum depth. Every call goes
/// through <see cref="TopdeskGate"/>. The Authorization header, the password, the query (with the user name) and the
/// raw texts of TOPdesk never reach a log line, an audit line or the screen; logs name only the path and a fixed code.
/// </summary>
public sealed partial class TopdeskClient : IAssetDirectory, IAssetPopulation
{
    public const string ApiPath = "/tas/api";
    public const string JsonType = "application/json";
    /// <summary>The asset list in the format of Asset Management v2 (dataSet and templates).</summary>
    public const string AssetsV2Type = "application/x.topdesk-am-assets-v2+json";
    /// <summary>The persons in version 2 (the persons under "item", with pageSize).</summary>
    public const string PersonsV2Type = "application/x.topdesk-collection-person-v2+json";
    public const int MaxBytes = 1024 * 1024;
    public const int MaxDepth = 32;
    /// <summary>The most assets of one person that are read; more counts as no usable answer (never a guess).</summary>
    public const int MaxAssets = 100;
    /// <summary>A call for a user (about 5 seconds), and a call of the connection test.</summary>
    public static readonly TimeSpan LookupTimeout = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(15);

    private readonly HttpMessageHandler _handler;
    private readonly TopdeskSettings _settings;
    private readonly TopdeskGate _gate;
    private readonly ILogger? _log;
    private readonly TopdeskHealth? _health;

    /// <param name="health">Whether TOPdesk answers (event 1008); optional for the tests.</param>
    public TopdeskClient(HttpMessageHandler handler, TopdeskSettings settings, TopdeskGate gate, ILogger<TopdeskClient>? log = null, TopdeskHealth? health = null)
    {
        _handler = handler;
        _settings = settings;
        _gate = gate;
        _log = log;
        _health = health;
    }

    public TopdeskGate Gate => _gate;
    public TopdeskHealth? Health => _health;

    /// <summary>
    /// The handler: no redirects, no proxy, no cookies, normal certificate checking (never off; the handler does TLS
    /// over the connection of the callback, with the host name of the address). The connection goes to the host of the
    /// address in the settings with IPv4 and IPv6 in turns (<see cref="FastConnect"/>), as curl does: with the
    /// sequential connect of .NET, a machine with an IPv6 address but no IPv6 route waited about 105 seconds.
    /// <paramref name="connect"/>: only for the tests (another way to connect to the host).
    /// </summary>
    public static SocketsHttpHandler CreateHandler(Func<string, int, CancellationToken, Task<System.Net.Sockets.Socket>>? connect = null) => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        ConnectCallback = async (context, ct) =>
            new System.Net.Sockets.NetworkStream(await (connect ?? FastConnect.ConnectHostAsync)(context.DnsEndPoint.Host, context.DnsEndPoint.Port, ct), ownsSocket: true)
    };

    // ---------- the calls ----------

    public static string VersionPath => ApiPath + "/version";
    public static string TemplatesPath => ApiPath + "/assetmgmt/templates";

    /// <summary>The search for one person on the TOPdesk field networkLoginName, not archived; at most two, enough to see "more than one".</summary>
    public static string PersonsPath(string username) =>
        ApiPath + "/persons?query=" + Uri.EscapeDataString($"networkLoginName=={username};archived==false") + "&pageSize=2";

    /// <summary>The assets linked to the person, only of these templates and only these fields (no phone numbers or SIM cards).</summary>
    public static string AssetsPath(string personId, IEnumerable<string> templateIds, string dateField)
    {
        var fields = "name" + (dateField.Length > 0 ? "," + dateField : "");
        var filter = "templateId in [" + string.Join(",", templateIds.Select(t => $"'{t}'")) + "]";
        return ApiPath + "/assetmgmt/assets?linkedTo=" + Uri.EscapeDataString("person/" + personId) + "&archived=false&fields=" + Uri.EscapeDataString(fields)
            + "&pageSize=" + MaxAssets.ToString(CultureInfo.InvariantCulture) + "&$filter=" + Uri.EscapeDataString(filter);
    }

    /// <summary>One asset, only for step h of the test: whether the account may read assets (the name is not shown).</summary>
    public static string AssetsProbePath => ApiPath + "/assetmgmt/assets?archived=false&fields=name&pageSize=1";

    /// <summary>One call. <paramref name="test"/>: from the connection test (no waiting time or ceiling; its outcome does not start a waiting time).</summary>
    public Task<TopdeskCall> SendAsync(TopdeskConnection c, string pathAndQuery, string accept, bool test, CancellationToken ct) =>
        SendAsync(c, pathAndQuery, accept, test ? TopdeskCallKind.Test : TopdeskCallKind.User, ct);

    /// <summary>
    /// One call. A test goes past the waiting time and the ceiling, and its outcome changes nothing but ending a waiting
    /// time. The light check also goes past the waiting time (it is how a fault ends), and counts like a user call for
    /// the waiting time and for <see cref="TopdeskHealth"/>.
    /// </summary>
    public async Task<TopdeskCall> SendAsync(TopdeskConnection c, string pathAndQuery, string accept, TopdeskCallKind kind, CancellationToken ct)
    {
        IDisposable? slot;
        var test = kind == TopdeskCallKind.Test;
        var wait = test || kind == TopdeskCallKind.Bulk ? TestTimeout : LookupTimeout;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(wait);
        try
        {
            if (kind is TopdeskCallKind.Test or TopdeskCallKind.Probe) slot = await _gate.EnterForTestAsync(cts.Token);
            else
            {
                var (s, refusal) = await _gate.TryEnterAsync(cts.Token);
                if (refusal != TopdeskGateRefusal.None) return new(refusal == TopdeskGateRefusal.Ceiling ? TopdeskCallStatus.Ceiling : TopdeskCallStatus.Waiting);
                slot = s;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(TopdeskCallStatus.Timeout); }

        using (slot)
        {
            var call = await CallAsync(c, pathAndQuery, accept, cts, ct);
            // A too large answer is an answer too (TOPdesk works): no waiting time, no fault (a smaller page follows).
            var ok = call.Answered || call.Status is TopdeskCallStatus.NotFound or TopdeskCallStatus.TooLarge;
            if (ok) _gate.Succeeded();
            else if (!test) _gate.Failed(call.RetryAfter);
            if (!test && !ct.IsCancellationRequested) _health?.Record(ok, ok ? null : call.Code);
            return call;
        }
    }

    private async Task<TopdeskCall> CallAsync(TopdeskConnection c, string pathAndQuery, string accept, CancellationTokenSource cts, CancellationToken outer)
    {
        var path = pathAndQuery.Split('?')[0];
        try
        {
            using var client = new HttpClient(_handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
            using var request = new HttpRequestMessage(HttpMethod.Get, c.Address + pathAndQuery);
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(c.LoginName + ":" + c.Password)));
            request.Headers.Accept.ParseAdd(accept);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            var status = (int)response.StatusCode;
            if (status is >= 300 and < 400)
            {
                _log?.LogWarning("TOPdesk verwijst {Path} door naar {Location}; doorverwijzingen worden niet gevolgd.", path, response.Headers.Location?.GetLeftPart(UriPartial.Path));
                return new(TopdeskCallStatus.Redirect, status);
            }
            if (response.StatusCode == HttpStatusCode.NoContent) return new(TopdeskCallStatus.NoContent, status);
            if (status is not (200 or 206))
            {
                var kind = response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => TopdeskCallStatus.Unauthorized,
                    HttpStatusCode.Forbidden => TopdeskCallStatus.Forbidden,
                    HttpStatusCode.NotFound => TopdeskCallStatus.NotFound,
                    HttpStatusCode.NotAcceptable => TopdeskCallStatus.NotAcceptable,
                    HttpStatusCode.TooManyRequests => TopdeskCallStatus.TooMany,
                    _ => TopdeskCallStatus.HttpError
                };
                _log?.LogWarning("TOPdesk antwoordde {Status} op {Path}.", status, path);
                return new(kind, status, RetryAfter: RetryAfterOf(response));
            }
            if (response.Content.Headers.ContentLength > MaxBytes) return TooLarge(path);
            await using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
            var buffer = new byte[MaxBytes + 1];
            var read = 0;
            int n;
            while (read <= MaxBytes && (n = await stream.ReadAsync(buffer.AsMemory(read, buffer.Length - read), cts.Token)) > 0) read += n;
            if (read > MaxBytes) return TooLarge(path);
            // Only a 200 or 206 is read as JSON; an error (such as the 401, which TOPdesk sends as text/html) only by its status.
            if (read == 0) return new(TopdeskCallStatus.NoContent, status);
            try
            {
                using var doc = JsonDocument.Parse(buffer.AsMemory(0, read), new JsonDocumentOptions { MaxDepth = MaxDepth });
                return new(TopdeskCallStatus.Ok, status, doc.RootElement.Clone());
            }
            catch (JsonException e)
            {
                _log?.LogWarning("Het antwoord van TOPdesk op {Path} is geen bruikbare JSON: {Detail}", path, e.Message);
                return new(TopdeskCallStatus.InvalidJson, 0);
            }
        }
        catch (OperationCanceledException) when (!outer.IsCancellationRequested)
        {
            return new(TopdeskCallStatus.Timeout);
        }
        catch (HttpRequestException e) when (e.InnerException is AuthenticationException || e.HttpRequestError == HttpRequestError.SecureConnectionError)
        {
            _log?.LogWarning("Beveiligde verbinding met TOPdesk mislukt ({Path}): {Detail}", path, e.InnerException?.Message ?? e.Message);
            return new(TopdeskCallStatus.Certificate);
        }
        catch (HttpRequestException e)
        {
            _log?.LogWarning("Verbinding met TOPdesk mislukt ({Path}, {Error}): {Detail}", path, e.HttpRequestError, e.Message);
            return new(e.HttpRequestError == HttpRequestError.NameResolutionError ? TopdeskCallStatus.NameNotResolved : TopdeskCallStatus.Network);
        }
        catch (IOException e)
        {
            _log?.LogWarning("Verbinding met TOPdesk afgebroken ({Path}): {Detail}", path, e.Message);
            return new(TopdeskCallStatus.Network);
        }
    }

    private TopdeskCall TooLarge(string path)
    {
        _log?.LogWarning("Het antwoord van TOPdesk op {Path} was groter dan {Max} bytes en is niet gelezen.", path, MaxBytes);
        return new(TopdeskCallStatus.TooLarge);
    }

    /// <summary>Retry-After as seconds or as a date; null when absent or not usable.</summary>
    private static TimeSpan? RetryAfterOf(HttpResponseMessage response)
    {
        var r = response.Headers.RetryAfter;
        if (r?.Delta is { } d) return d;
        if (r?.Date is { } date) { var wait = date - DateTimeOffset.UtcNow; return wait > TimeSpan.Zero ? wait : null; }
        return null;
    }

    // ---------- reading the answers ----------

    /// <summary>The version from /version ({"version":"3.3.0"}); null when it is not a short plain value.</summary>
    public static string? ReadVersion(JsonElement? json) =>
        json is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String
        && v.GetString() is { Length: > 0 and <= 40 } s && s.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_') ? s : null;

    /// <summary>
    /// The ids of the persons in an answer: version 2 has them under "item", version 1 is a list. Only the id is read
    /// (nothing else of the person). An id that is not a GUID is left out.
    /// </summary>
    public static List<string> ReadPersonIds(JsonElement? json)
    {
        var list = new List<string>();
        if (json is not { } root) return list;
        var items = root.ValueKind == JsonValueKind.Array ? root
            : root.ValueKind == JsonValueKind.Object && root.TryGetProperty("item", out var i) && i.ValueKind == JsonValueKind.Array ? i : default;
        if (items.ValueKind != JsonValueKind.Array) return list;
        foreach (var p in items.EnumerateArray())
            if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String) list.Add(id.GetString()!);
            else list.Add("");
        return list;
    }

    /// <summary>The templates: a list, or an object with "dataSet"; per template "id" and the name in "text" (else "name").</summary>
    public static List<AssetTemplate> ReadTemplates(JsonElement? json)
    {
        var list = new List<AssetTemplate>();
        if (json is not { } root) return list;
        var items = root.ValueKind == JsonValueKind.Array ? root
            : root.ValueKind == JsonValueKind.Object && root.TryGetProperty("dataSet", out var d) && d.ValueKind == JsonValueKind.Array ? d : default;
        if (items.ValueKind != JsonValueKind.Array) return list;
        foreach (var t in items.EnumerateArray())
        {
            if (t.ValueKind != JsonValueKind.Object) continue;
            var id = Str(t, "id");
            var name = Str(t, "text") ?? Str(t, "name");
            if (TopdeskRules.IsObjectId(id) && !string.IsNullOrWhiteSpace(name)) list.Add(new(id!, name!.Trim()));
        }
        return list;
    }

    /// <summary>
    /// The assets of a v2 list ("dataSet"): per asset the name (the asset id), the template and the date field. The
    /// template is "type_id" ("@type" has only "name" and "icon", and "templates" was empty);
    /// without it the name in "@type" looked up in "templates" of the same answer. The date comes as a moment in UTC
    /// without a Z ("2026-09-01T22:00:00.000"); it is read as UTC, the local date is decided by the filter. Null when
    /// the answer is not a usable list. Other fields (@etag, unid, @status, columns, settings …) are ignored.
    /// </summary>
    public static List<AssetItem>? ReadAssets(JsonElement? json, string dateField)
    {
        if (json is not { ValueKind: JsonValueKind.Object } root || !root.TryGetProperty("dataSet", out var data) || data.ValueKind != JsonValueKind.Array) return null;
        var templatesByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("templates", out var ts) && ts.ValueKind == JsonValueKind.Array)
            foreach (var t in ts.EnumerateArray())
                if (t.ValueKind == JsonValueKind.Object && Str(t, "id") is { } tid && (Str(t, "text") ?? Str(t, "name")) is { } tn) templatesByName.TryAdd(tn, tid);
        var list = new List<AssetItem>();
        foreach (var a in data.EnumerateArray())
        {
            if (a.ValueKind != JsonValueKind.Object || Str(a, "name") is not { Length: > 0 } name) continue;
            var templateId = Str(a, "type_id");
            if (templateId is null && a.TryGetProperty("@type", out var type) && type.ValueKind == JsonValueKind.Object
                && Str(type, "name") is { } tn && templatesByName.TryGetValue(tn, out var byName)) templateId = byName;
            if (templateId is null) continue;
            list.Add(new(name, templateId, dateField.Length > 0 && a.TryGetProperty(dateField, out var dv) ? ReadUtc(dv) : null));
        }
        return list;
    }

    /// <summary>A date of TOPdesk as UTC: "2020-01-20T23:00:00.000" (without Z), also with Z or an offset; empty or unreadable: null.</summary>
    public static DateTime? ReadUtc(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 0 } s) return null;
        return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)
            ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null;
    }

    private static string? Str(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>The light check: GET /version, only to see whether TOPdesk answers. False without settings.</summary>
    public async Task<bool?> ProbeAsync(CancellationToken ct)
    {
        var c = await _settings.GetConnectionAsync();
        if (c is null) return null;
        return (await SendAsync(c, VersionPath, JsonType, TopdeskCallKind.Probe, ct)).Answered;
    }

    // ---------- IAssetDirectory ----------

    public async Task<AssetLookup> FindAsync(AssetQuery query, CancellationToken ct)
    {
        var c = await _settings.GetConnectionAsync();
        if (c is null) return AssetLookup.NotConfigured;
        if (!TopdeskRules.IsLookupName(query.Username)) return AssetLookup.Unknown;
        var templates = query.TemplateIds.Where(TopdeskRules.IsObjectId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (templates.Count == 0) return new(AssetLookupOutcome.Found, Array.Empty<AssetItem>());
        var dateField = TopdeskRules.IsFieldName(query.DateField) ? query.DateField : "";

        var persons = await SendAsync(c, PersonsPath(query.Username), PersonsV2Type, test: false, ct);
        if (!persons.Answered) return AssetLookup.NoAnswer(persons.Code, persons.RetryAfter);
        var ids = ReadPersonIds(persons.Json);
        if (ids.Count == 0) return AssetLookup.Unknown;
        if (ids.Count > 1)
        {
            // Never the name: the admin can look it up with the test of one user.
            _log?.LogWarning("TOPdesk gaf meer dan één persoon voor een gebruikersnaam; die gebruiker ziet alle tegels.");
            return AssetLookup.Unknown;
        }
        if (!TopdeskRules.IsObjectId(ids[0])) return AssetLookup.NoAnswer("invalid-id");

        var assets = await SendAsync(c, AssetsPath(ids[0], templates, dateField), AssetsV2Type, test: false, ct);
        if (assets.Status == TopdeskCallStatus.NoContent) return new(AssetLookupOutcome.Found, Array.Empty<AssetItem>());
        if (!assets.Answered) return AssetLookup.NoAnswer(assets.Code, assets.RetryAfter);
        var list = ReadAssets(assets.Json, dateField);
        if (list is null) return AssetLookup.NoAnswer("invalid-answer");
        if (list.Count >= MaxAssets) return AssetLookup.NoAnswer("too-many-assets");
        return new(AssetLookupOutcome.Found, list.Where(a => templates.Contains(a.TemplateId, StringComparer.OrdinalIgnoreCase)).ToList());
    }

    public async Task<IReadOnlyList<AssetTemplate>?> TemplatesAsync(CancellationToken ct)
    {
        var c = await _settings.GetConnectionAsync();
        if (c is null) return null;
        var call = await SendAsync(c, TemplatesPath, JsonType, test: true, ct);
        if (call.Status == TopdeskCallStatus.NoContent) return Array.Empty<AssetTemplate>();
        return call.Answered ? ReadTemplates(call.Json) : null;
    }
}
