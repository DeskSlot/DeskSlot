using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Security.Authentication;
using System.Text;
using Microsoft.Extensions.Logging;
using DeskSlot.Core;

namespace DeskSlot.Data.Ews;

public sealed record KerberosResult(bool Ok, string Code, string Text);

/// <summary>Can this process get a Kerberos ticket for HTTP/host? ("Kerberos only" checks this before every call.)</summary>
public interface IKerberosCheck
{
    /// <param name="fresh">Ignore the remembered result (the connection test always checks anew).</param>
    KerberosResult Check(string host, bool fresh);
}

/// <summary>
/// Asks Windows (SSPI) explicitly for a Kerberos ticket, with the package "Kerberos" and not "Negotiate", so a failure
/// cannot quietly become NTLM. The credentials are those of the process (app pool identity, or runas /netonly on the
/// development PC). A success is remembered for 10 minutes, a failure for 1 minute.
/// </summary>
public sealed class KerberosCheck : IKerberosCheck
{
    private static readonly TimeSpan RememberOk = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan RememberFailure = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<string, (KerberosResult Result, DateTimeOffset Until)> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider _time;
    private readonly Func<string, KerberosResult> _acquire;

    /// <param name="acquire">Only for tests: replaces the real request to Windows.</param>
    public KerberosCheck(TimeProvider time, Func<string, KerberosResult>? acquire = null)
    {
        _time = time;
        _acquire = acquire ?? Acquire;
    }

    public KerberosResult Check(string host, bool fresh)
    {
        var now = _time.GetUtcNow();
        if (!fresh && _cache.TryGetValue(host, out var hit) && hit.Until > now) return hit.Result;
        var result = _acquire(host);
        _cache[host] = (result, now + (result.Ok ? RememberOk : RememberFailure));
        return result;
    }

    private static KerberosResult Acquire(string host)
    {
        try
        {
            using var auth = new NegotiateAuthentication(new NegotiateAuthenticationClientOptions
            {
                Package = "Kerberos",
                TargetName = "HTTP/" + host,
                Credential = CredentialCache.DefaultNetworkCredentials
            });
            var blob = auth.GetOutgoingBlob(ReadOnlySpan<byte>.Empty, out var status);
            if (status is NegotiateAuthenticationStatusCode.Completed or NegotiateAuthenticationStatusCode.ContinueNeeded && blob is { Length: > 0 })
                return new KerberosResult(true, status.ToString(), F(ConnectionTestTexts.KerberosOk, host));
            return new KerberosResult(false, status.ToString(), status switch
            {
                NegotiateAuthenticationStatusCode.TargetUnknown => F(ConnectionTestTexts.KerberosNoSpn, host),
                NegotiateAuthenticationStatusCode.UnknownCredentials or NegotiateAuthenticationStatusCode.InvalidCredentials
                    or NegotiateAuthenticationStatusCode.CredentialsExpired => F(ConnectionTestTexts.KerberosNoCredentials, host, status),
                NegotiateAuthenticationStatusCode.Unsupported => ConnectionTestTexts.KerberosUnsupported,
                _ => F(ConnectionTestTexts.KerberosFailed, host, status)
            });
        }
        catch (PlatformNotSupportedException)
        {
            return new KerberosResult(false, "PlatformNotSupported", ConnectionTestTexts.KerberosUnsupported);
        }
    }

    private static string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);
}

/// <summary>
/// Credentials for EWS: only for the scheme Negotiate, and then the process's own (no password anywhere). For Basic,
/// Digest or a bare NTLM challenge there are no credentials, so .NET never answers those.
/// </summary>
public sealed class NegotiateOnlyCredentials : ICredentials
{
    public NetworkCredential? GetCredential(Uri uri, string authType) =>
        string.Equals(authType, "Negotiate", StringComparison.OrdinalIgnoreCase) ? CredentialCache.DefaultNetworkCredentials : null;
}

public static class EwsHttp
{
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The HTTP handler for EWS: no automatic redirects (an answer elsewhere is reported, not followed), no proxy (the
    /// server is internal; a system proxy could lead outside), no cookies, only Negotiate, normal certificate checking
    /// (never switched off).
    /// </summary>
    public static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        PreAuthenticate = false,
        Credentials = new NegotiateOnlyCredentials(),
        ConnectTimeout = ConnectTimeout,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    };
}

/// <summary>
/// The one shared counter for calls to Exchange: at most <see cref="MaxConcurrent"/> at the same time for
/// the whole app (the outbox of the appointments, the address lookups, the reminders and the test mail together), and
/// after ErrorServerBusy nothing goes to Exchange until the back-off of the answer (BackOffMilliseconds) has passed.
/// </summary>
public sealed class EwsGate
{
    public const int MaxConcurrent = 2;
    /// <summary>When ErrorServerBusy has no BackOffMilliseconds.</summary>
    public static readonly TimeSpan DefaultBackOff = TimeSpan.FromSeconds(30);
    /// <summary>A back-off longer than this is capped (an odd value must not stop the link for hours).</summary>
    public static readonly TimeSpan MaxBackOff = TimeSpan.FromMinutes(5);
    private readonly SemaphoreSlim _slots = new(MaxConcurrent, MaxConcurrent);
    private readonly TimeProvider _time;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly object _lock = new();
    private DateTime _busyUntilUtc = DateTime.MinValue;
    private int _inUse, _maxInUse;

    /// <param name="delay">Only for tests: replaces waiting.</param>
    public EwsGate(TimeProvider time, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _time = time;
        _delay = delay ?? ((t, ct) => Task.Delay(t, time, ct));
    }

    /// <summary>For tests: the most calls that were ever running at the same time.</summary>
    public int MaxSeenConcurrent { get { lock (_lock) return _maxInUse; } }
    public DateTime BusyUntilUtc { get { lock (_lock) return _busyUntilUtc; } }

    /// <summary>Waits for a free slot and for the end of a back-off; dispose the result to free the slot.</summary>
    public async Task<IDisposable> EnterAsync(CancellationToken ct)
    {
        await _slots.WaitAsync(ct);
        try
        {
            while (true)
            {
                TimeSpan wait;
                lock (_lock) wait = _busyUntilUtc - _time.GetUtcNow().UtcDateTime;
                if (wait <= TimeSpan.Zero) break;
                await _delay(wait, ct);
            }
            lock (_lock) { _inUse++; _maxInUse = Math.Max(_maxInUse, _inUse); }
            return new Slot(this);
        }
        catch
        {
            _slots.Release();
            throw;
        }
    }

    /// <summary>Exchange answered ErrorServerBusy: no call until the back-off has passed (the longest one counts).</summary>
    public void ServerBusy(int? backOffMilliseconds)
    {
        var backOff = backOffMilliseconds is > 0 and var ms ? TimeSpan.FromMilliseconds(ms) : DefaultBackOff;
        if (backOff > MaxBackOff) backOff = MaxBackOff;
        var until = _time.GetUtcNow().UtcDateTime + backOff;
        lock (_lock) if (until > _busyUntilUtc) _busyUntilUtc = until;
    }

    private void Leave()
    {
        lock (_lock) _inUse--;
        _slots.Release();
    }

    private sealed class Slot(EwsGate gate) : IDisposable
    {
        private int _done;
        public void Dispose() { if (Interlocked.Exchange(ref _done, 1) == 0) gate.Leave(); }
    }
}

public enum EwsCallStatus { Ok, InvalidSettings, NameNotResolved, KerberosBlocked, Unauthorized, Forbidden, Redirect, NotFound, SoapFault, HttpError, Timeout, Certificate, ConnectFailed, NetworkError, TooLarge, InvalidXml }

public sealed record EwsCallResult(EwsCallStatus Status, int HttpStatus = 0, EwsParsed? Parsed = null, string? Detail = null, KerberosResult? Kerberos = null);

/// <summary>
/// The one way the app talks to EWS. It first looks up the host in DNS, like the connection test (an unknown name would
/// otherwise show up as a Kerberos failure). With "Kerberos only" on, it then checks that a Kerberos ticket for the host
/// can be had; without one it makes no call at all. Every SOAP request and answer goes to the trace (Development only),
/// without any headers.
/// </summary>
public sealed class EwsClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly IConnectionProbes _probes;
    private readonly IKerberosCheck _kerberos;
    private readonly SoapTrace? _trace;
    private readonly TimeProvider _time;
    private readonly ILogger? _log;

    /// <summary>Codes that are a normal outcome, not a problem: logged as information, not as a warning.</summary>
    private static readonly HashSet<string> NormalCodes = new(StringComparer.Ordinal)
        { "ErrorItemNotFound", "ErrorNameResolutionNoResults", "ErrorNameResolutionMultipleResults" };

    /// <param name="gate">The shared counter and back-off; without it a gate of its own.</param>
    /// <param name="log">The raw text of a failure (Windows, the network or Exchange) goes here only, never to the database, the audit log or the screen.</param>
    public EwsClient(HttpMessageHandler handler, IConnectionProbes probes, IKerberosCheck kerberos, TimeProvider time, SoapTrace? trace = null, EwsGate? gate = null, ILogger<EwsClient>? log = null)
    {
        _log = log;
        Gate = gate ?? new EwsGate(time);
        _http = new HttpClient(handler) { Timeout = EwsHttp.RequestTimeout, MaxResponseContentBufferSize = EwsSoap.MaxResponseBytes };
        _probes = probes;
        _kerberos = kerberos;
        _time = time;
        _trace = trace;
    }

    public SoapTrace? Trace => _trace;
    public EwsGate Gate { get; }

    public async Task<EwsCallResult> SendAsync(CalendarOptions o, string soap, CancellationToken ct)
    {
        var result = await CallAsync(o, soap, ct);
        LogFailure(result);
        return result;
    }

    /// <summary>The raw detail of a failed call, for the log only.</summary>
    private void LogFailure(EwsCallResult r)
    {
        if (_log is null) return;
        if (r.Detail is { Length: > 0 } detail && r.Status is not (EwsCallStatus.NameNotResolved or EwsCallStatus.InvalidSettings))
            _log.LogWarning("EWS-aanroep mislukt ({Status}): {Detail}", r.Status, detail);
        else if (r.Parsed is { Valid: true, IsSuccess: false } p && (p.MessageText ?? p.FaultText) is { Length: > 0 } text)
        {
            if (p.ResponseCode is { } code && NormalCodes.Contains(code)) _log.LogInformation("EWS antwoordde {Code}: {Text}", code, text);
            else _log.LogWarning("EWS antwoordde {Code}: {Text}", p.ResponseCode ?? "SOAP-fout", text);
        }
    }

    private async Task<EwsCallResult> CallAsync(CalendarOptions o, string soap, CancellationToken ct)
    {
        if (CalendarOptionsRules.CheckUrl(o.ServiceUrl) is { } urlError) return new EwsCallResult(EwsCallStatus.InvalidSettings, Detail: urlError);
        var url = new Uri(o.ServiceUrl);
        if (await _probes.ResolveAsync(url.Host, ct) is { Ok: false } dns)
            return new EwsCallResult(EwsCallStatus.NameNotResolved, Detail: dns.Text);
        if (o.KerberosOnly && _kerberos.Check(url.Host, fresh: false) is { Ok: false } k)
            return new EwsCallResult(EwsCallStatus.KerberosBlocked, Kerberos: k);

        using var slot = await Gate.EnterAsync(ct);
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(soap, Encoding.UTF8, "text/xml") };
        if (o.Mailbox.Length > 0) request.Headers.TryAddWithoutValidation("X-AnchorMailbox", o.Mailbox);
        try
        {
            using var response = await _http.SendAsync(request, ct);
            var status = (int)response.StatusCode;
            var body = await response.Content.ReadAsStringAsync(ct);
            _trace?.Write(_time.GetUtcNow().UtcDateTime, url, soap, status, body);
            if (status is >= 300 and < 400)
                return new EwsCallResult(EwsCallStatus.Redirect, status, Detail: response.Headers.Location?.ToString());
            if (status == 401) return new EwsCallResult(EwsCallStatus.Unauthorized, status);
            if (status == 403) return new EwsCallResult(EwsCallStatus.Forbidden, status);
            if (status == 404) return new EwsCallResult(EwsCallStatus.NotFound, status);
            var parsed = body.Length > 0 ? EwsSoap.Parse(body) : new EwsParsed(false, Problem: "empty");
            // Busy: everything waits for the back-off; the caller handles the answer as before (Transient).
            if (parsed.Valid && parsed.ResponseCode == "ErrorServerBusy") Gate.ServerBusy(parsed.BackOffMilliseconds);
            if (parsed.Valid && parsed.IsFault) return new EwsCallResult(EwsCallStatus.SoapFault, status, parsed);
            if (status != 200) return new EwsCallResult(EwsCallStatus.HttpError, status, parsed.Valid ? parsed : null);
            if (!parsed.Valid) return new EwsCallResult(EwsCallStatus.InvalidXml, status, Detail: parsed.Problem);
            return new EwsCallResult(EwsCallStatus.Ok, status, parsed);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new EwsCallResult(EwsCallStatus.Timeout);
        }
        catch (HttpRequestException e) when (e.InnerException is AuthenticationException)
        {
            return new EwsCallResult(EwsCallStatus.Certificate, Detail: e.InnerException.Message);
        }
        catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded || e.Message.Contains("buffer", StringComparison.OrdinalIgnoreCase))
        {
            return new EwsCallResult(EwsCallStatus.TooLarge, Detail: e.Message);
        }
        catch (HttpRequestException e) when (e.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError
            or HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError)
        {
            // Nothing reached Exchange: a connection problem, not an unknown outcome.
            return new EwsCallResult(EwsCallStatus.ConnectFailed, Detail: e.Message);
        }
        catch (HttpRequestException e)
        {
            return new EwsCallResult(EwsCallStatus.NetworkError, Detail: e.Message);
        }
    }

    public void Dispose() => _http.Dispose();
}

/// <summary>
/// Development only: writes each SOAP request and answer (bodies only, never headers, so never Authorization) to a
/// daily file in a folder outside the repository. For catching real examples in a test environment, to be anonymised by hand.
/// </summary>
public sealed class SoapTrace
{
    private readonly object _lock = new();

    public SoapTrace(string folder) => Folder = folder;

    public string Folder { get; }

    public static string DefaultFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskSlot", "soap-trace");

    public void Write(DateTime utc, Uri url, string request, int status, string response)
    {
        var entry = new StringBuilder()
            .Append("=== ").Append(utc.ToString("O", CultureInfo.InvariantCulture)).Append(" POST ").Append(url.GetLeftPart(UriPartial.Path)).AppendLine()
            .AppendLine("--- verzoek").AppendLine(request)
            .Append("--- antwoord ").Append(status.ToString(CultureInfo.InvariantCulture)).AppendLine()
            .AppendLine(response).AppendLine()
            .ToString();
        try
        {
            lock (_lock)
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(Path.Combine(Folder, $"soap-{utc:yyyyMMdd}.log"), entry, new UTF8Encoding(false));
            }
        }
        catch (IOException) { /* a trace must never break the call */ }
        catch (UnauthorizedAccessException) { }
    }
}
