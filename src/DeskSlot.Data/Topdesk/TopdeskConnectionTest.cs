using System.Globalization;
using DeskSlot.Core;
using DeskSlot.Data.Ews;

namespace DeskSlot.Data.Topdesk;

/// <summary>
/// "Verbinding testen" on the page TOPdesk: steps a to h with the saved settings, stopping at the first
/// failure. b to d are the network steps of the calendar test (DNS, port 443, certificate); e to h are four reading
/// calls to the API. Nothing is changed in TOPdesk, and no data of a person is shown (step f searches a name that
/// does not exist, step h reads one asset without showing it).
/// </summary>
public sealed class TopdeskConnectionTest
{
    private readonly IConnectionProbes _probes;
    private readonly IAddressProbes _addresses;
    private readonly TopdeskClient _client;
    private readonly TopdeskSettings _settings;

    public TopdeskConnectionTest(IConnectionProbes probes, IAddressProbes addresses, TopdeskClient client, TopdeskSettings settings)
    {
        _probes = probes;
        _addresses = addresses;
        _client = client;
        _settings = settings;
    }

    public sealed record Result(ConnectionTestResult Outcome, string Address);

    public async Task<Result> RunAsync(CancellationToken ct)
    {
        var steps = new List<TestStep>();
        var state = await _settings.GetAsync();
        var o = state.Options;

        Result Stop(string step, string text, string code)
        {
            steps.Add(new TestStep(step, StepStatus.Failed, text));
            foreach (var name in TopdeskTexts.Steps.SkipWhile(n => n != step).Skip(1)) steps.Add(new TestStep(name, StepStatus.NotRun, TopdeskTexts.NotRun));
            return new(new ConnectionTestResult(false, steps, TopdeskTexts.Nothing, AuditEvents.TopdeskTestFailed(step, code)), o.Address);
        }

        // a
        if (o.Address.Length == 0) return Stop(TopdeskTexts.StepAddress, TopdeskTexts.AddressMissing, "no-address");
        if (TopdeskRules.AddressError(o.Address) is { } addressError) return Stop(TopdeskTexts.StepAddress, addressError, "invalid-address");
        if (o.LoginName.Length == 0) return Stop(TopdeskTexts.StepAddress, TopdeskTexts.LoginMissing, "no-login");
        if (state.Password == TopdeskPasswordStatus.Unreadable) return Stop(TopdeskTexts.StepAddress, TopdeskTexts.PasswordUnreadable, "password-unreadable");
        var c = await _settings.GetConnectionAsync();
        if (c is null) return Stop(TopdeskTexts.StepAddress, TopdeskTexts.PasswordMissing, "no-password");
        steps.Add(new TestStep(TopdeskTexts.StepAddress, StepStatus.Ok, F(TopdeskTexts.AddressOk, o.Address, o.LoginName)));

        // b: the addresses per family
        var host = new Uri(o.Address).Host;
        var found = await _addresses.ResolveAllAsync(host, ct);
        if (!found.Ok) return Stop(TopdeskTexts.StepDns, found.Text, found.Code);
        steps.Add(new TestStep(TopdeskTexts.StepDns, StepStatus.Ok, F(TopdeskTexts.DnsOk, host, List(found.V4), List(found.V6))));

        // c: port 443 per family (the first address of each, at the same time); one family is enough
        var v4 = found.V4.Count > 0 ? _addresses.ConnectToAsync(found.V4[0], ct) : null;
        var v6 = found.V6.Count > 0 ? _addresses.ConnectToAsync(found.V6[0], ct) : null;
        var p4 = v4 is null ? null : await v4;
        var p6 = v6 is null ? null : await v6;
        var portText = string.Join(" ", new[] { Family("IPv4", p4), Family("IPv6", p6) }.Where(t => t.Length > 0));
        if (p4 is not { Ok: true } && p6 is not { Ok: true })
            return Stop(TopdeskTexts.StepPort, portText + " " + TopdeskTexts.PortNone, (p4 ?? p6)!.Code);
        if (p4 is { Ok: true } && p6 is { Ok: false }) portText += " " + TopdeskTexts.PortNoV6;
        if (p6 is { Ok: true } && p4 is { Ok: false }) portText += " " + TopdeskTexts.PortNoV4;
        steps.Add(new TestStep(TopdeskTexts.StepPort, StepStatus.Ok, portText));

        // d: the connection with IPv4 and IPv6 in turns, as the client does
        var tls = await _probes.TlsAsync(host, ct);
        if (!tls.Ok) return Stop(TopdeskTexts.StepCertificate, IsChainProblem(tls.Code) ? tls.Text + TopdeskTexts.ChainHint : tls.Text, tls.Code);
        steps.Add(new TestStep(TopdeskTexts.StepCertificate, StepStatus.Ok, tls.Text));

        // e: signing in (any call needs it); the version shows it is the API
        var version = await _client.SendAsync(c, TopdeskClient.VersionPath, TopdeskClient.JsonType, test: true, ct);
        if (Failure(version, TopdeskTexts.LoginForbidden) is { } e) return Stop(TopdeskTexts.StepLogin, e, version.Code);
        var v = TopdeskClient.ReadVersion(version.Json);
        steps.Add(new TestStep(TopdeskTexts.StepLogin, StepStatus.Ok, v is null ? TopdeskTexts.LoginOkNoVersion : F(TopdeskTexts.LoginOk, v)));

        // f: a name that does not exist; a found person is fine too (only the right counts)
        var persons = await _client.SendAsync(c, TopdeskClient.PersonsPath(TopdeskRules.TestUsername), TopdeskClient.PersonsV2Type, test: true, ct);
        if (Failure(persons, TopdeskTexts.PersonsForbidden) is { } f) return Stop(TopdeskTexts.StepPersons, f, persons.Code);
        steps.Add(new TestStep(TopdeskTexts.StepPersons, StepStatus.Ok, TopdeskClient.ReadPersonIds(persons.Json).Count == 0 ? TopdeskTexts.PersonsOk : TopdeskTexts.PersonsFound));

        // g
        var templates = await _client.SendAsync(c, TopdeskClient.TemplatesPath, TopdeskClient.JsonType, test: true, ct);
        if (Failure(templates, TopdeskTexts.TemplatesForbidden) is { } g) return Stop(TopdeskTexts.StepTemplates, g, templates.Code);
        var count = TopdeskClient.ReadTemplates(templates.Json).Count;
        steps.Add(count == 0
            ? new TestStep(TopdeskTexts.StepTemplates, StepStatus.Warning, TopdeskTexts.TemplatesNone)
            : new TestStep(TopdeskTexts.StepTemplates, StepStatus.Ok, count == 1 ? TopdeskTexts.TemplatesOne : F(TopdeskTexts.TemplatesOk, count)));

        // h
        var assets = await _client.SendAsync(c, TopdeskClient.AssetsProbePath, TopdeskClient.AssetsV2Type, test: true, ct);
        if (Failure(assets, TopdeskTexts.AssetsForbidden) is { } h) return Stop(TopdeskTexts.StepAssets, h, assets.Code);
        steps.Add(new TestStep(TopdeskTexts.StepAssets, StepStatus.Ok, TopdeskTexts.AssetsOk));

        _client.Gate.Succeeded();
        // TOPdesk answers again: a fault on the tab Verbinding ends now (1900), not only at the next light check.
        _client.Health?.Record(true);
        return new(new ConnectionTestResult(true, steps, TopdeskTexts.Nothing, AuditEvents.TopdeskTestOk(o.Address)), o.Address);
    }

    /// <summary>Null when the call gave a usable answer; otherwise the sentence for the step (forbidden: the missing right of that step).</summary>
    private static string? Failure(TopdeskCall call, string forbidden) => call.Status switch
    {
        TopdeskCallStatus.Ok or TopdeskCallStatus.NoContent => null,
        TopdeskCallStatus.Unauthorized => TopdeskTexts.LoginRefused,
        TopdeskCallStatus.Forbidden => forbidden,
        TopdeskCallStatus.NotFound => TopdeskTexts.NotFound,
        TopdeskCallStatus.NotAcceptable => TopdeskTexts.NotAcceptable,
        TopdeskCallStatus.TooMany => TopdeskTexts.TooMany,
        TopdeskCallStatus.Redirect => TopdeskTexts.Redirect,
        TopdeskCallStatus.Timeout => F(TopdeskTexts.Timeout, (int)TopdeskClient.TestTimeout.TotalSeconds),
        TopdeskCallStatus.Certificate => TopdeskTexts.Certificate,
        TopdeskCallStatus.TooLarge => TopdeskTexts.TooLarge,
        TopdeskCallStatus.InvalidJson => TopdeskTexts.InvalidJson,
        TopdeskCallStatus.NameNotResolved or TopdeskCallStatus.Network => TopdeskTexts.Network,
        TopdeskCallStatus.Waiting or TopdeskCallStatus.Ceiling => TopdeskTexts.Busy,
        _ => F(TopdeskTexts.HttpError, call.HttpStatus)
    };

    /// <summary>The certificate step failed on the chain (not a missing certificate, a wrong name or a time-out).</summary>
    private static bool IsChainProblem(string code) => code is not ("geen certificaat" or "naam past niet" or "TLS" or "time-out" or "");

    private static string List(IReadOnlyList<System.Net.IPAddress> a) => a.Count == 0 ? TopdeskTexts.DnsNone : string.Join(", ", a);

    private static string Family(string family, PortProbe? p) => p switch
    {
        null => "",
        { Ok: true } => F(TopdeskTexts.PortFamilyOk, family, (int)Math.Round(p.Elapsed.TotalMilliseconds)),
        { Code: "time-out" } => F(TopdeskTexts.PortFamilyTimeout, family, (int)Math.Ceiling(p.Elapsed.TotalSeconds)),
        _ => F(TopdeskTexts.PortFamilyFailed, family, p.Code, (int)Math.Round(p.Elapsed.TotalMilliseconds))
    };

    private static string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);
}
