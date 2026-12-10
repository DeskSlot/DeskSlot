using Microsoft.Extensions.Logging;
using System.Net;
using System.Security.Authentication;
using System.Text.Json;
using DeskSlot.Core;
using DeskSlot.Data.Ews;

namespace DeskSlot.Data.Sso;

/// <summary>
/// "Verbinding testen" on the SSO tab: fetches only the public discovery document of the provider
/// and checks it, step by step with a Dutch outcome. Nobody is signed in. The only network code for SSO besides the
/// OpenID Connect handler itself (DependencyGuardTests).
/// </summary>
public sealed class OidcConnectionTest
{
    /// <summary>A discovery document is a few KB; anything far larger is not one.</summary>
    public const int MaxBytes = 512 * 1024;
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly HttpMessageHandler _handler;

    private readonly ILogger? _log;

    public OidcConnectionTest(HttpMessageHandler handler, ILogger? log = null)
    {
        _handler = handler;
        _log = log;
    }

    /// <summary>The handler for the test: no redirects, no proxy, no cookies, normal certificate checking (never off).</summary>
    public static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(10)
    };

    /// <param name="postLogoutUri">The fixed address to come back to after signing out (shown in step h).</param>
    /// <param name="providerSignOut">The setting "Ook afmelden bij de aanbieder" of the form.</param>
    public async Task<ConnectionTestResult> RunAsync(string authorityInput, bool usePkce, CancellationToken ct = default, string postLogoutUri = "", bool providerSignOut = true)
    {
        var steps = new List<TestStep>();
        var names = new[] { SsoPortalTexts.StepAddress, SsoPortalTexts.StepReach, SsoPortalTexts.StepCertificate, SsoPortalTexts.StepDiscovery, SsoPortalTexts.StepIssuer, SsoPortalTexts.StepCodeFlow,
            SsoPortalTexts.StepEndSession, SsoPortalTexts.StepPostLogout };
        ConnectionTestResult Done()
        {
            foreach (var name in names.Skip(steps.Count)) steps.Add(new TestStep(name, StepStatus.NotRun, SsoPortalTexts.NotRun));
            // Not run because an earlier step failed means not ok; step h is also "not run" when signing out stays in the app.
            var ok = !steps.Any(s => s.Status == StepStatus.Failed);
            var failed = steps.FirstOrDefault(s => s.Status == StepStatus.Failed);
            return new ConnectionTestResult(ok, steps, SsoPortalTexts.TestNothingSignedIn,
                ok ? AuditEvents.SsoTestOk(SsoPortalRules.NormalizeAuthority(authorityInput)) : AuditEvents.SsoTestFailed(failed?.Name[..1] ?? "", failed?.Text ?? ""));
        }

        var authority = SsoPortalRules.NormalizeAuthority(authorityInput);
        if (SsoPortalRules.AuthorityError(authority) is { } addressError) { steps.Add(new(names[0], StepStatus.Failed, addressError)); return Done(); }
        steps.Add(new(names[0], StepStatus.Ok, SsoPortalTexts.Ok));

        string body;
        try
        {
            using var client = new HttpClient(_handler, disposeHandler: false) { Timeout = Timeout };
            using var response = await client.GetAsync(authority + "/.well-known/openid-configuration", HttpCompletionOption.ResponseHeadersRead, ct);
            steps.Add(new(names[1], StepStatus.Ok, SsoPortalTexts.Ok));
            steps.Add(new(names[2], StepStatus.Ok, SsoPortalTexts.Ok));
            if (response.StatusCode != HttpStatusCode.OK) { steps.Add(new(names[3], StepStatus.Failed, SsoPortalTexts.HttpStatus((int)response.StatusCode))); return Done(); }
            if (response.Content.Headers.ContentLength > MaxBytes) { steps.Add(new(names[3], StepStatus.Failed, SsoPortalTexts.TooLarge)); return Done(); }
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[MaxBytes + 1];
            var read = 0;
            int n;
            while (read <= MaxBytes && (n = await stream.ReadAsync(buffer.AsMemory(read, buffer.Length - read), ct)) > 0) read += n;
            if (read > MaxBytes) { steps.Add(new(names[3], StepStatus.Failed, SsoPortalTexts.TooLarge)); return Done(); }
            body = System.Text.Encoding.UTF8.GetString(buffer, 0, read);
        }
        catch (HttpRequestException e) when (e.InnerException is AuthenticationException || e.HttpRequestError == HttpRequestError.SecureConnectionError)
        {
            steps.Add(new(names[1], StepStatus.Ok, SsoPortalTexts.Ok));
            steps.Add(new(names[2], StepStatus.Failed, SsoPortalTexts.CertificateNotTrusted));
            return Done();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            var host = Uri.TryCreate(authority, UriKind.Absolute, out var u) ? u.Host : authority;
            var reason = e switch
            {
                TaskCanceledException => SsoPortalTexts.ReasonTimeout,
                HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => SsoPortalTexts.ReasonDns(host),
                HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError } => SsoPortalTexts.ReasonConnect(host),
                _ => SsoPortalTexts.ReasonOther
            };
            if (reason == SsoPortalTexts.ReasonOther) _log?.LogWarning(SsoPortalTexts.LogNotReachable, e.Message);
            steps.Add(new(names[1], StepStatus.Failed, SsoPortalTexts.NotReachable(reason)));
            return Done();
        }

        JsonElement doc;
        try { doc = JsonDocument.Parse(body).RootElement.Clone(); }
        catch (JsonException) { steps.Add(new(names[3], StepStatus.Failed, SsoPortalTexts.NotJson)); return Done(); }
        if (doc.ValueKind != JsonValueKind.Object) { steps.Add(new(names[3], StepStatus.Failed, SsoPortalTexts.NotJson)); return Done(); }
        string? Text(string name) => doc.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        IEnumerable<string> List(string name) => doc.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!) : Array.Empty<string>();
        var missing = new[] { "issuer", "authorization_endpoint", "token_endpoint", "jwks_uri" }.Where(k => string.IsNullOrEmpty(Text(k))).ToList();
        if (missing.Count > 0) { steps.Add(new(names[3], StepStatus.Failed, SsoPortalTexts.MissingEndpoints(string.Join(", ", missing)))); return Done(); }
        steps.Add(new(names[3], StepStatus.Ok, SsoPortalTexts.Ok));

        var issuer = Text("issuer")!;
        if (!SsoPortalRules.IssuerMatches(authority, issuer)) { steps.Add(new(names[4], StepStatus.Failed, SsoPortalTexts.IssuerMismatch(issuer))); return Done(); }
        steps.Add(new(names[4], StepStatus.Ok, SsoPortalTexts.Ok));

        // response_types_supported is required by the standard; without it, code is assumed missing.
        if (!List("response_types_supported").Any(t => t.Split(' ').Contains("code"))) { steps.Add(new(names[5], StepStatus.Failed, SsoPortalTexts.NoCodeFlow)); return Done(); }
        var pkce = List("code_challenge_methods_supported").Contains("S256");
        steps.Add(new(names[5], usePkce && !pkce ? StepStatus.Warning : StepStatus.Ok, usePkce && !pkce ? SsoPortalTexts.NoPkce : SsoPortalTexts.Ok));

        // Signing out at the provider: optional in the standard, so a missing endpoint is a warning.
        var endSession = OidcSignOut.IsEndpoint(Text("end_session_endpoint"));
        steps.Add(new(names[6], endSession ? StepStatus.Ok : StepStatus.Warning,
            !endSession ? SsoPortalTexts.NoEndSession : providerSignOut ? SsoPortalTexts.EndSessionOk : SsoPortalTexts.EndSessionOff));
        steps.Add(endSession && providerSignOut
            ? new(names[7], StepStatus.Ok, SsoPortalTexts.PostLogoutKnown(postLogoutUri))
            : new(names[7], StepStatus.NotRun, SsoPortalTexts.PostLogoutNotNeeded));
        return Done();
    }
}
