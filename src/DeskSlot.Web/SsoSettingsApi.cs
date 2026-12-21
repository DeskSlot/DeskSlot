using System.Security.Claims;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Ews;
using DeskSlot.Data.Sso;

namespace DeskSlot.Web;

/// <summary>
/// Tab "SSO": the settings of the sign-in with OpenID Connect, the client secret (write
/// only, never returned), and the connection test. Only for admins (the /api/admin group).
/// </summary>
public static class SsoSettingsApi
{
    /// <summary>The form. ClientSecret: empty means "keep it". Never sent back.</summary>
    public sealed record SsoRequest(SsoPortalOptions? Options, string? ClientSecret, bool ConfirmIdentityChange);
    public sealed record TestRequest(string? Authority, bool UsePkce = true, bool ProviderSignOut = true);

    public static void Map(RouteGroupBuilder admin)
    {
        admin.MapGet("/sso", async (HttpContext c, SsoRuntime sso, SsoSettings settings) => Results.Ok(await StateAsync(c, sso, settings)));

        admin.MapPut("/sso", async (SsoRequest req, HttpContext c, ClaimsPrincipal user, SsoRuntime sso, SsoSettings settings) =>
        {
            if (req.Options is null) return Results.BadRequest(new { errors = new[] { "Geen instellingen ontvangen." } });
            var r = await settings.SaveAsync(req.Options, req.ClientSecret, Who(user), req.ConfirmIdentityChange,
                SsoPortalOptions.FromSettings(sso.Configuration), sso.Configuration.ClientSecret);
            if (r.NeedsIdentityConfirmation)
                return Results.Json(new { error = "ConfirmIdentityChange", linkedUsers = r.LinkedUsers, message = SsoPortalTexts.IdentityChange(r.LinkedUsers) }, statusCode: 409);
            if (!r.Ok) return Results.BadRequest(new { errors = r.Errors });
            await sso.ReloadAsync();   // works at once, without a restart
            return Results.Ok(new { changes = r.Changes, secretWiped = r.SecretWiped, turnedOff = r.TurnedOff,
                message = r.SecretWiped ? SsoPortalTexts.SecretWipedAddress : null, sso = await StateAsync(c, sso, settings) });
        });

        // "Geheim wissen": the stored secret goes; SSO goes off when it was on (without a secret it cannot be on).
        admin.MapPost("/sso/secret/clear", async (HttpContext c, ClaimsPrincipal user, SsoRuntime sso, SsoSettings settings) =>
        {
            var turnedOff = await settings.ClearSecretAsync(Who(user));
            if (turnedOff is null) return Results.BadRequest(new { errors = new[] { SsoPortalTexts.NoSecretToClear } });
            await sso.ReloadAsync();
            return Results.Ok(new { turnedOff, sso = await StateAsync(c, sso, settings) });
        });

        admin.MapPost("/sso/test", async (TestRequest req, HttpContext c, ClaimsPrincipal user, OidcConnectionTest test, SsoSettings settings) =>
        {
            var result = await test.RunAsync(req.Authority ?? "", req.UsePkce, default, SsoSignOut.PostLogoutUri(c.Request), req.ProviderSignOut);
            // Step g: Ok = the provider gives an end_session_endpoint, Warning = it does not; NotRun = not reached.
            var step = result.Steps.FirstOrDefault(s => s.Name == SsoPortalTexts.StepEndSession);
            bool? endSession = step is null || step.Status == StepStatus.NotRun ? null : step.Status == StepStatus.Ok;
            await settings.RecordTestAsync(req.Authority ?? "", result.Ok, result.Audit, Who(user), endSession);
            return Results.Ok(new
            {
                ok = result.Ok,
                note = result.SendAsNote,
                steps = result.Steps.Select(s => new { name = s.Name, status = s.Status.ToString(), text = s.Text })
            });
        }).Limit(RateLimits.SsoTest);
    }

    /// <summary>The state for the screen: the options, but never the secret (only whether one is set).</summary>
    private static async Task<object> StateAsync(HttpContext c, SsoRuntime sso, SsoSettings settings)
    {
        var stored = await settings.GetAsync();
        var options = stored?.Options ?? SsoPortalOptions.FromSettings(sso.Configuration);
        var secret = stored is null
            ? (sso.Configuration.ClientSecret.Length > 0 ? "configuration" : "notSet")
            : stored.Secret switch { SsoSecretStatus.Set => "set", SsoSecretStatus.Unreadable => "unreadable", _ => "notSet" };
        return new
        {
            options,
            secret,
            state = sso.Current.State.ToString(),
            problem = sso.Current.Problem,
            fromConfiguration = stored is null,
            linkedUsers = await settings.LinkedUsersAsync(),
            testedAuthority = await settings.TestedAuthorityAsync(),
            callbackUrl = Sso.BaseUrl(c.Request) + Sso.CallbackPath,
            postLogoutUrl = SsoSignOut.PostLogoutUri(c.Request),
            // From the last successful connection test: true, false (no end_session_endpoint) or null (test again).
            endSession = await settings.TestedEndSessionAsync(),
            limits = new { maxHours = OidcSettings.MaxSessionHours, minIdle = OidcSettings.MinIdleMinutes, maxIdle = OidcSettings.MaxIdleMinutes }
        };
    }

    private static string Who(ClaimsPrincipal user) => AuditWho.Of(user);
}
