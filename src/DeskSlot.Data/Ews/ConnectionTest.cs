using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;
using DeskSlot.Core;
using DeskSlot.Data.Net;

namespace DeskSlot.Data.Ews;

public sealed record ProbeResult(bool Ok, string Text, string Code = "");

/// <summary>The network steps b to d of the connection test; separate so the order and stopping can be tested without a network.</summary>
public interface IConnectionProbes
{
    Task<ProbeResult> ResolveAsync(string host, CancellationToken ct);
    Task<ProbeResult> ConnectAsync(string host, CancellationToken ct);
    Task<ProbeResult> TlsAsync(string host, CancellationToken ct);
}

/// <summary>The addresses of a host per family; when not found: Ok false with the text and code of the DNS step.</summary>
public sealed record HostAddresses(bool Ok, IReadOnlyList<IPAddress> V4, IReadOnlyList<IPAddress> V6, string Text = "", string Code = "");

/// <summary>One TCP connection to port 443 of one address, with the time it took (or the time-out).</summary>
public sealed record PortProbe(bool Ok, TimeSpan Elapsed, string Code = "");

/// <summary>
/// The network steps per family (the TOPdesk test): the IPv4 and IPv6 addresses of a host, and whether
/// port 443 of one address answers. Separate so the test can be done without a network.
/// </summary>
public interface IAddressProbes
{
    Task<HostAddresses> ResolveAllAsync(string host, CancellationToken ct);
    Task<PortProbe> ConnectToAsync(IPAddress address, CancellationToken ct);
}

public enum StepStatus { Ok, Failed, Warning, NotRun }

public sealed record TestStep(string Name, StepStatus Status, string Text);

/// <summary>Audit: the audit line of the test.</summary>
public sealed record ConnectionTestResult(bool Ok, IReadOnlyList<TestStep> Steps, string SendAsNote, AuditEvent Audit);

/// <summary>
/// The button "Verbinding testen": steps a to h with the saved settings, stopping at the first
/// failure. Step e asks for a Kerberos ticket; with "Kerberos only" on and no ticket, f to h are not run (no call
/// at all). f and g are one GetFolder call on the calendar of the desk mailbox. h looks up the address of
/// the desk mailbox in the address list; it can only warn, never fail the test. Nothing is created or sent.
/// </summary>
public sealed class CalendarConnectionTest
{
    private readonly IConnectionProbes _probes;
    private readonly IKerberosCheck _kerberos;
    private readonly EwsClient _ews;

    public CalendarConnectionTest(IConnectionProbes probes, IKerberosCheck kerberos, EwsClient ews)
    {
        _probes = probes;
        _kerberos = kerberos;
        _ews = ews;
    }

    public async Task<ConnectionTestResult> RunAsync(CalendarOptions o, CancellationToken ct)
    {
        var steps = new List<TestStep>();
        var ntlm = false;

        ConnectionTestResult Stop(string failedStep, string text, string code)
        {
            steps.Add(new TestStep(failedStep, StepStatus.Failed, text));
            foreach (var name in AllSteps.SkipWhile(n => n != failedStep).Skip(1))
                steps.Add(new TestStep(name, StepStatus.NotRun, ConnectionTestTexts.NotRun));
            return new ConnectionTestResult(false, steps, ConnectionTestTexts.SendAsNote, AuditEvents.CalendarTestFailed(failedStep, code, ntlm));
        }

        // a
        if (o.ServiceUrl.Length == 0) return Stop(ConnectionTestTexts.StepUrl, ConnectionTestTexts.UrlMissing, "geen URL");
        if (CalendarOptionsRules.CheckUrl(o.ServiceUrl) is { } urlError) return Stop(ConnectionTestTexts.StepUrl, urlError, "ongeldige URL");
        var host = new Uri(o.ServiceUrl).Host;
        steps.Add(new TestStep(ConnectionTestTexts.StepUrl, StepStatus.Ok, F(ConnectionTestTexts.UrlOk, o.ServiceUrl)));

        // b, c, d
        foreach (var (name, probe) in new (string, Func<Task<ProbeResult>>)[]
        {
            (ConnectionTestTexts.StepDns, () => _probes.ResolveAsync(host, ct)),
            (ConnectionTestTexts.StepPort, () => _probes.ConnectAsync(host, ct)),
            (ConnectionTestTexts.StepCertificate, () => _probes.TlsAsync(host, ct))
        })
        {
            var r = await probe();
            if (!r.Ok) return Stop(name, r.Text, r.Code);
            steps.Add(new TestStep(name, StepStatus.Ok, r.Text));
        }

        // e
        var k = _kerberos.Check(host, fresh: true);
        if (k.Ok) steps.Add(new TestStep(ConnectionTestTexts.StepKerberos, StepStatus.Ok, k.Text));
        else if (o.KerberosOnly)
        {
            steps.Add(new TestStep(ConnectionTestTexts.StepKerberos, StepStatus.Failed, k.Text));
            steps.Add(new TestStep(ConnectionTestTexts.StepLogin, StepStatus.NotRun, ConnectionTestTexts.KerberosRequired));
            steps.Add(new TestStep(ConnectionTestTexts.StepMailbox, StepStatus.NotRun, ConnectionTestTexts.KerberosRequired));
            steps.Add(new TestStep(ConnectionTestTexts.StepDirectory, StepStatus.NotRun, ConnectionTestTexts.KerberosRequired));
            return new ConnectionTestResult(false, steps, ConnectionTestTexts.SendAsNote, AuditEvents.CalendarTestFailed(ConnectionTestTexts.StepKerberos, k.Code, false));
        }
        else
        {
            ntlm = true;
            steps.Add(new TestStep(ConnectionTestTexts.StepKerberos, StepStatus.Warning, k.Text + ConnectionTestTexts.KerberosNtlmAllowed));
        }

        // f and g: one GetFolder on the calendar of the desk mailbox
        if (!CalendarOptionsRules.IsMailbox(o.Mailbox))
        {
            steps.Add(new TestStep(ConnectionTestTexts.StepLogin, StepStatus.NotRun, ConnectionTestTexts.MailboxMissing));
            steps.Add(new TestStep(ConnectionTestTexts.StepMailbox, StepStatus.Failed, ConnectionTestTexts.MailboxMissing));
            steps.Add(new TestStep(ConnectionTestTexts.StepDirectory, StepStatus.NotRun, ConnectionTestTexts.NotRun));
            return new ConnectionTestResult(false, steps, ConnectionTestTexts.SendAsNote,
                AuditEvents.CalendarTestFailed(ConnectionTestTexts.StepMailbox, AuditTexts.NoMailboxCode, ntlm));
        }
        var call = await _ews.SendAsync(o, EwsSoap.GetCalendarFolder(o.Mailbox), ct);
        var loginError = call.Status switch
        {
            EwsCallStatus.Unauthorized => ConnectionTestTexts.LoginRefused,
            EwsCallStatus.Forbidden => ConnectionTestTexts.LoginForbidden,
            EwsCallStatus.Redirect => ConnectionTestTexts.LoginRedirect,
            EwsCallStatus.NotFound => ConnectionTestTexts.LoginNotFound,
            EwsCallStatus.HttpError => F(ConnectionTestTexts.LoginHttpError, call.HttpStatus),
            EwsCallStatus.Timeout => F(ConnectionTestTexts.LoginTimeout, (int)EwsHttp.RequestTimeout.TotalSeconds),
            EwsCallStatus.Certificate => ConnectionTestTexts.LoginCertificate,
            EwsCallStatus.NetworkError or EwsCallStatus.ConnectFailed => ConnectionTestTexts.LoginNetwork,
            EwsCallStatus.TooLarge => ConnectionTestTexts.LoginTooLarge,
            EwsCallStatus.InvalidXml => ConnectionTestTexts.LoginInvalidXml,
            EwsCallStatus.NameNotResolved => call.Detail,
            EwsCallStatus.KerberosBlocked => F(ConnectionTestTexts.LoginBlocked, call.Kerberos?.Code ?? ""),
            EwsCallStatus.InvalidSettings => call.Detail,
            _ => null
        };
        if (loginError != null) return Stop(ConnectionTestTexts.StepLogin, loginError, call.HttpStatus > 0 ? $"HTTP {call.HttpStatus}" : call.Status.ToString());
        steps.Add(new TestStep(ConnectionTestTexts.StepLogin, StepStatus.Ok, ConnectionTestTexts.LoginOk));

        var p = call.Parsed!;
        if (p.IsSuccess)
        {
            steps.Add(new TestStep(ConnectionTestTexts.StepMailbox, StepStatus.Ok, F(ConnectionTestTexts.MailboxOk, o.Mailbox)));
            // h: the address of the desk mailbox is a known address to look up. A failure is a warning only.
            var lookup = await EwsAddressDirectory.LookupAsync(_ews, o, o.Mailbox, ct);
            var h = lookup.Outcome switch
            {
                AddressLookupOutcome.Found => new TestStep(ConnectionTestTexts.StepDirectory, StepStatus.Ok, F(ConnectionTestTexts.DirectoryOk, lookup.Address!)),
                AddressLookupOutcome.NotFound => new TestStep(ConnectionTestTexts.StepDirectory, StepStatus.Warning, F(ConnectionTestTexts.DirectoryNotFound, o.Mailbox)),
                AddressLookupOutcome.Ambiguous => new TestStep(ConnectionTestTexts.StepDirectory, StepStatus.Warning, F(ConnectionTestTexts.DirectoryAmbiguous, o.Mailbox)),
                _ => new TestStep(ConnectionTestTexts.StepDirectory, StepStatus.Warning,
                    F(ConnectionTestTexts.DirectoryFailed, lookup.ErrorText ?? lookup.ErrorCode ?? "?"))
            };
            steps.Add(h);
            return new ConnectionTestResult(true, steps, ConnectionTestTexts.SendAsNote, AuditEvents.CalendarTestOk(ntlm, h.Status != StepStatus.Ok));
        }
        var code = p.ResponseCode ?? "?";
        var text = p.IsFault && p.ResponseCode is null ? ConnectionTestTexts.Fault : EwsErrors.ToResult(p, o.Mailbox).ErrorText!;
        return Stop(ConnectionTestTexts.StepMailbox, text, EwsErrors.IsNoMailboxAccess(p) ? "NoMailboxAccess" : code);
    }

    private static readonly string[] AllSteps =
    [
        ConnectionTestTexts.StepUrl, ConnectionTestTexts.StepDns, ConnectionTestTexts.StepPort, ConnectionTestTexts.StepCertificate,
        ConnectionTestTexts.StepKerberos, ConnectionTestTexts.StepLogin, ConnectionTestTexts.StepMailbox, ConnectionTestTexts.StepDirectory
    ];

    private static string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);
}

/// <summary>The real network steps, with short time-outs. No proxy is used (the server is internal).</summary>
public sealed class NetworkProbes : IConnectionProbes, IAddressProbes
{
    private readonly ILogger? _log;

    /// <param name="log">The raw text of Windows goes to the log only, never on the screen.</param>
    public NetworkProbes(ILogger<NetworkProbes>? log = null) => _log = log;

    public static readonly TimeSpan DnsTimeout = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan TlsTimeout = TimeSpan.FromSeconds(10);

    public async Task<HostAddresses> ResolveAllAsync(string host, CancellationToken ct)
    {
        using var cts = Linked(ct, DnsTimeout);
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, cts.Token);
            var v4 = addresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).ToList();
            var v6 = addresses.Where(a => a.AddressFamily == AddressFamily.InterNetworkV6).ToList();
            if (v4.Count + v6.Count == 0) return new HostAddresses(false, v4, v6, F(ConnectionTestTexts.DnsNotFound, host), "niet gevonden");
            return new HostAddresses(true, v4, v6);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new HostAddresses(false, [], [], F(ConnectionTestTexts.DnsTimeout, (int)DnsTimeout.TotalSeconds), "time-out");
        }
        catch (SocketException e) when (e.SocketErrorCode is SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain)
        {
            return new HostAddresses(false, [], [], F(ConnectionTestTexts.DnsNotFound, host), "niet gevonden");
        }
        catch (SocketException e)
        {
            return new HostAddresses(false, [], [], F(ConnectionTestTexts.DnsFailed, e.SocketErrorCode), e.SocketErrorCode.ToString());
        }
    }

    public async Task<PortProbe> ConnectToAsync(IPAddress address, CancellationToken ct)
    {
        using var cts = Linked(ct, ConnectTimeout);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var socket = await FastConnect.ConnectSocketAsync(address, 443, cts.Token);
            return new PortProbe(true, watch.Elapsed);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new PortProbe(false, ConnectTimeout, "time-out");
        }
        catch (SocketException e)
        {
            return new PortProbe(false, watch.Elapsed, e.SocketErrorCode.ToString());
        }
    }

    public async Task<ProbeResult> ResolveAsync(string host, CancellationToken ct)
    {
        using var cts = Linked(ct, DnsTimeout);
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, cts.Token);
            if (addresses.Length == 0) return new ProbeResult(false, F(ConnectionTestTexts.DnsNotFound, host), "niet gevonden");
            return new ProbeResult(true, F(ConnectionTestTexts.DnsOk, host, string.Join(", ", addresses.Select(a => a.ToString()))));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ProbeResult(false, F(ConnectionTestTexts.DnsTimeout, (int)DnsTimeout.TotalSeconds), "time-out");
        }
        catch (SocketException e) when (e.SocketErrorCode is SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain)
        {
            return new ProbeResult(false, F(ConnectionTestTexts.DnsNotFound, host), "niet gevonden");
        }
        catch (SocketException e)
        {
            return new ProbeResult(false, F(ConnectionTestTexts.DnsFailed, e.SocketErrorCode), e.SocketErrorCode.ToString());
        }
    }

    public async Task<ProbeResult> ConnectAsync(string host, CancellationToken ct)
    {
        using var cts = Linked(ct, ConnectTimeout);
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(host, 443, cts.Token);
            return new ProbeResult(true, F(ConnectionTestTexts.PortOk, host));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ProbeResult(false, F(ConnectionTestTexts.PortTimeout, host, (int)ConnectTimeout.TotalSeconds), "time-out");
        }
        catch (SocketException e)
        {
            return new ProbeResult(false, F(ConnectionTestTexts.PortFailed, host, e.SocketErrorCode), e.SocketErrorCode.ToString());
        }
    }

    public async Task<ProbeResult> TlsAsync(string host, CancellationToken ct)
    {
        using var cts = Linked(ct, TlsTimeout);
        X509Certificate2? seen = null;
        var errors = SslPolicyErrors.None;
        X509ChainStatusFlags chainFlags = 0;
        try
        {
            // IPv4 and IPv6 in turns (FastConnect): the connect of .NET tries the addresses one after another, which took
            // about 105 seconds with five IPv6 addresses and no working IPv6 route.
            using var socket = await FastConnect.ConnectHostAsync(host, 443, cts.Token);
            await using var ssl = new SslStream(new NetworkStream(socket, ownsSocket: false), false);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = host,
                // Only to remember why; the decision stays the normal one (no errors allowed).
                RemoteCertificateValidationCallback = (_, cert, chain, e) =>
                {
                    if (cert != null) seen = new X509Certificate2(cert);
                    errors = e;
                    foreach (var s in chain?.ChainStatus ?? []) chainFlags |= s.Status;
                    return e == SslPolicyErrors.None;
                }
            }, cts.Token);
            var c = seen!;
            return new ProbeResult(true, F(ConnectionTestTexts.CertificateOk, host, c.Issuer, c.NotAfter.ToString("d MMMM yyyy", CalendarTexts.Culture)));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ProbeResult(false, F(ConnectionTestTexts.CertificateFailed, host, "time-out"), "time-out");
        }
        catch (Exception e) when (e is System.Security.Authentication.AuthenticationException or IOException or SocketException)
        {
            if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable))
                return new ProbeResult(false, ConnectionTestTexts.CertificateMissing, "geen certificaat");
            if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
                return new ProbeResult(false, F(ConnectionTestTexts.CertificateNameMismatch, host, seen?.Subject ?? "?"), "naam past niet");
            if (errors.HasFlag(SslPolicyErrors.RemoteCertificateChainErrors))
                return new ProbeResult(false, F(ConnectionTestTexts.CertificateUntrusted, host, chainFlags, seen?.Issuer ?? "?"), chainFlags.ToString());
            _log?.LogWarning("TLS-verbinding met {Host} mislukt: {Detail}", host, e.Message);
            return new ProbeResult(false, F(ConnectionTestTexts.CertificateFailed, host), "TLS");
        }
        finally { seen?.Dispose(); }
    }

    private static CancellationTokenSource Linked(CancellationToken ct, TimeSpan timeout)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        return cts;
    }

    private static string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);
}
