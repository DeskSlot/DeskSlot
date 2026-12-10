using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using DeskSlot.Core;

namespace DeskSlot.Web;

/// <summary>
/// Signing out of a user who signed in with SSO: first always the session of the app, then, when the
/// provider advertises an end_session_endpoint and "Ook afmelden bij de aanbieder" is on, the browser goes to the
/// provider with the id_token of this session (when kept), the client-ID and the fixed address to come back to.
/// A provider that cannot be reached or gives no endpoint never stops signing out of the app.
/// </summary>
public sealed class SsoSignOut
{
    private readonly SsoRuntime _sso;
    private readonly IOptionsMonitor<OpenIdConnectOptions> _options;
    private readonly ILogger _log;
    private readonly TimeProvider _time;
    private readonly OncePerKey _logOnce = new(TimeSpan.FromHours(1), 4);

    public SsoSignOut(SsoRuntime sso, IOptionsMonitor<OpenIdConnectOptions> options, ILoggerFactory logs, TimeProvider time)
    {
        _sso = sso;
        _options = options;
        _log = logs.CreateLogger("DeskSlot.Sso");
        _time = time;
    }

    /// <summary>How long signing out waits for the discovery document (a test can make it shorter).</summary>
    public TimeSpan Timeout { get; init; } = OidcSignOut.Timeout;

    public sealed record Result(SignOutOutcome Outcome, string? Redirect);

    /// <summary>The fixed address after signing out: the start page, on the same base as the redirect URI.</summary>
    public static string PostLogoutUri(HttpRequest r) => $"{Sso.BaseUrl(r)}/";

    public async Task<Result> SignOutAsync(HttpContext c)
    {
        // Only a valid SSO session (checked by UserSession) goes to the provider; an expired or invalid one, a test
        // user or nothing at all only clears the cookies of the app.
        var user = UserSession.Current(c);
        var idToken = UserSession.CurrentIdToken(c);
        var result = new Result(SignOutOutcome.App, null);
        if (user is not null && _sso.Settings.ProviderSignOut)
        {
            var endpoint = await EndSessionEndpointAsync(c.RequestAborted);
            result = endpoint switch
            {
                { Ok: false } => new(SignOutOutcome.Unavailable, null),
                { Endpoint: null } => new(SignOutOutcome.Unsupported, null),
                { Endpoint: var e } => OidcSignOut.EndSessionUrl(e, _sso.Settings.ClientId, PostLogoutUri(c.Request), idToken) is { } url
                    ? new(SignOutOutcome.Provider, url) : new(SignOutOutcome.Unsupported, null)
            };
        }
        await UserSession.SignOutAsync(c, result.Outcome);
        return result;
    }

    /// <summary>
    /// The end_session_endpoint of the provider, from the discovery document the OpenID Connect handler already keeps.
    /// Ok false: not obtained in time (or any other error); Endpoint null: the provider gives none.
    /// </summary>
    public async Task<(bool Ok, string? Endpoint)> EndSessionEndpointAsync(CancellationToken ct = default)
    {
        try
        {
            var o = _options.Get(Sso.Scheme);
            var config = o.Configuration ?? (o.ConfigurationManager is { } m ? await m.GetConfigurationAsync(ct).WaitAsync(Timeout, ct) : null);
            if (config is null) return (false, null);
            return (true, OidcSignOut.IsEndpoint(config.EndSessionEndpoint) ? config.EndSessionEndpoint : null);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            if (_logOnce.ShouldLog("unavailable", _time.GetUtcNow().UtcDateTime)) _log.LogWarning("{Message}", OidcTexts.LogProviderUnavailable);
            return (false, null);
        }
    }

    /// <summary>
    /// At sign-in: the id_token to keep in the session cookie, or null. Only when signing out at the provider is on and
    /// possible, and never above the limit (then one log line, without the token; the sign-in itself goes on).
    /// </summary>
    public async Task<string?> TokenToKeepAsync(string? idToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(idToken) || !_sso.Settings.ProviderSignOut) return null;
        if ((await EndSessionEndpointAsync(ct)).Endpoint is null) return null;
        if (OidcSignOut.MayKeep(idToken)) return idToken;
        if (_logOnce.ShouldLog("large", _time.GetUtcNow().UtcDateTime)) _log.LogWarning("{Message}", OidcTexts.LogIdTokenTooLarge);
        return null;
    }
}
