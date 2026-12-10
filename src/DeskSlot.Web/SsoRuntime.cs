using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Web;

/// <summary>The SSO settings in use, the state, whether they come from the configuration, and a problem to show in admin.</summary>
public sealed record SsoSnapshot(OidcSettings Settings, OidcState State, bool FromConfiguration, string Problem = "");

/// <summary>
/// The sign-in with SSO as it is now. The admin portal leads; while it is empty, the Oidc
/// settings from the configuration are the initial values (the client secret from the configuration only in
/// Development; a secret never lives in a file). A change in admin works at once, without a restart: the options are built again and the
/// OpenID Connect scheme is added or removed. Settings that cannot be used switch SSO off with a clear message; the
/// local login and the rest of the app are never affected.
/// </summary>
public sealed class SsoRuntime
{
    private readonly IServiceProvider _services;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _unreadableLogged;

    /// <param name="fromConfiguration">The Oidc settings from the configuration, already without the secret outside Development.</param>
    public SsoRuntime(OidcSettings fromConfiguration, IServiceProvider services)
    {
        Configuration = fromConfiguration;
        _services = services;
        Current = new SsoSnapshot(fromConfiguration, OidcState.Off, true);
    }

    /// <summary>The initial values from the configuration (used while the portal is empty).</summary>
    public OidcSettings Configuration { get; }
    public SsoSnapshot Current { get; private set; }
    public bool IsOn => Current.State == OidcState.On;
    public OidcSettings Settings => Current.Settings;

    /// <summary>Reads the settings again and applies them (at the start and after every save in admin).</summary>
    public async Task ReloadAsync()
    {
        await _gate.WaitAsync();
        try
        {
            var store = _services.GetRequiredService<SsoSettings>();
            var stored = await store.GetAsync();
            SsoSnapshot next;
            if (stored is null) next = new SsoSnapshot(Configuration, OidcRules.Decide(Configuration), true);
            else
            {
                var settings = stored.Options.ToSettings(stored.SecretValue);
                var problems = SsoPortalRules.Validate(stored.Options);
                var state = !stored.Options.Enabled ? OidcState.Off
                    : stored.Secret == SsoSecretStatus.Unreadable ? OidcState.SecretUnreadable
                    : !settings.IsComplete ? OidcState.Incomplete
                    : problems.Count > 0 ? OidcState.Invalid
                    : OidcState.On;
                next = new SsoSnapshot(settings, state, false, state switch
                {
                    OidcState.SecretUnreadable => SsoPortalTexts.SecretUnreadable,
                    OidcState.Incomplete => SsoPortalTexts.SecretMissing,
                    OidcState.Invalid => string.Join(" ", problems),
                    _ => ""
                });
                if (state == OidcState.SecretUnreadable && !_unreadableLogged)
                {
                    _unreadableLogged = true;
                    await store.LogSecretUnreadableAsync();
                }
                if (state != OidcState.SecretUnreadable) _unreadableLogged = false;
            }
            Current = next;
            Apply();
            Log(stored is not null);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Options built again from Current; the scheme only exists while SSO is on.</summary>
    private void Apply()
    {
        _services.GetRequiredService<IOptionsMonitorCache<OpenIdConnectOptions>>().TryRemove(Sso.Scheme);
        _services.GetRequiredService<IOptionsMonitorCache<CookieAuthenticationOptions>>().TryRemove(UserSession.Scheme);
        var schemes = _services.GetRequiredService<IAuthenticationSchemeProvider>();
        if (Current.State != OidcState.On) { schemes.RemoveScheme(Sso.Scheme); return; }
        if (schemes.GetSchemeAsync(Sso.Scheme).GetAwaiter().GetResult() is null)
            schemes.AddScheme(new AuthenticationScheme(Sso.Scheme, Sso.Scheme, typeof(OpenIdConnectHandler)));
        try
        {
            // Build the options now, so a setting the handler refuses is seen here and not at the next sign-in.
            _services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get(Sso.Scheme);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or OptionsValidationException or UriFormatException)
        {
            schemes.RemoveScheme(Sso.Scheme);
            Current = Current with { State = OidcState.Invalid, Problem = e.Message };
        }
    }

    private void Log(bool portal)
    {
        var log = _services.GetRequiredService<ILoggerFactory>().CreateLogger("DeskSlot.Sso");
        if (portal && Configuration.Authority.Length > 0) log.LogInformation("{Message}", OidcTexts.LogConfigurationIgnored);
        log.LogInformation("{Message}", Current.State switch
        {
            OidcState.On => Current.FromConfiguration ? OidcTexts.LogOnFromConfiguration : OidcTexts.LogOn,
            OidcState.Incomplete when Current.FromConfiguration => OidcTexts.LogIncomplete(Current.Settings.Missing),
            OidcState.SecretUnreadable => OidcTexts.LogSecretUnreadable,
            OidcState.Invalid => OidcTexts.LogInvalid(Current.Problem),
            _ => OidcTexts.LogOff
        });
    }
}

/// <summary>
/// Last request per SSO session: a role with rights ends after Oidc:IdleMinutes without a
/// request, like a local admin session after 30 minutes. In memory: after a restart of the app (a recycle) a session
/// starts again from its sign-in, so one that began less than the idle limit ago keeps its rights, and an older one
/// gets them back only with a new sign-in (the safe side). The role itself is read from the database
/// at every request. The ordinary session of a user is not affected.
/// </summary>
public sealed class SsoActivity
{
    private const int PruneAbove = 20_000;
    private readonly ConcurrentDictionary<string, Entry> _seen = new();

    private sealed class Entry
    {
        public DateTime Last;
        public bool Expired;
    }

    /// <summary>
    /// Records a request of this session. True while the session has never been idle longer than <paramref name="idle"/>
    /// since signing in; once idle too long, it stays false until a new sign-in (a new session id).
    /// </summary>
    public bool Touch(string sessionId, DateTime loginUtc, DateTime nowUtc, TimeSpan idle)
    {
        if (_seen.Count > PruneAbove) Prune(nowUtc);
        var entry = _seen.GetOrAdd(sessionId, _ => new Entry { Last = loginUtc });
        lock (entry)
        {
            if (entry.Expired) return false;
            if (nowUtc - entry.Last > idle) { entry.Expired = true; return false; }
            entry.Last = nowUtc;
            return true;
        }
    }

    private void Prune(DateTime nowUtc)
    {
        foreach (var (key, entry) in _seen)
            if (nowUtc - entry.Last > TimeSpan.FromHours(OidcSettings.MaxSessionHours + 1)) _seen.TryRemove(key, out _);
    }
}
