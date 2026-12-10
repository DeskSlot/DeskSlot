using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Topdesk;

namespace DeskSlot.Web;

/// <summary>
/// Page "TOPdesk", tab Verbinding: the address, the login name and the application
/// password of the API account (write only, never returned), and the connection test. Tab Filter: the
/// filter on the tiles and "Test een gebruiker"; and the templates for the tab Middelen of a service. Only for admins
/// (the /api/admin group).
/// </summary>
public static class TopdeskApi
{
    /// <summary>The form. Password: empty means "keep it". Never sent back.</summary>
    public sealed record TopdeskRequest(string? Address, string? LoginName, string? Password);
    /// <summary>OrganizationField and DepartmentField: null keeps the stored value (an older screen).</summary>
    public sealed record FilterRequest(bool Enabled, bool ShowAllLink, string? DateField, bool YearFallback, string? OrganizationField = null, string? DepartmentField = null);
    /// <summary>The user name in the body, never in the address.</summary>
    public sealed record UserTestRequest(string? Username);

    public static void Map(RouteGroupBuilder admin)
    {
        // A second parameter on purpose: a handler with only HttpContext counts as a RequestDelegate, and its result is lost.
        admin.MapGet("/topdesk", async (HttpContext c, CancellationToken ct) => Results.Ok(await StateAsync(c)));

        admin.MapPut("/topdesk", async (TopdeskRequest req, ClaimsPrincipal user, TopdeskSettings settings, HttpContext c) =>
        {
            var r = await settings.SaveAsync(new TopdeskOptions { Address = req.Address ?? "", LoginName = req.LoginName ?? "" }, req.Password, AuditWho.Of(user));
            if (!r.Ok) return Results.BadRequest(new { errors = r.Errors });
            return Results.Ok(new { changes = r.Changes, passwordWiped = r.PasswordWiped, message = r.PasswordWiped ? TopdeskTexts.PasswordWipedAddress : null, filterOff = r.FilterOff,
                topdesk = await StateAsync(c) });
        });

        admin.MapPost("/topdesk/password/clear", async (ClaimsPrincipal user, TopdeskSettings settings, HttpContext c) =>
        {
            if (!await settings.ClearPasswordAsync(AuditWho.Of(user))) return Results.BadRequest(new { errors = new[] { TopdeskTexts.NoPasswordToClear } });
            return Results.Ok(new { topdesk = await StateAsync(c) });
        });

        // The tab Filter. Switching the filter on needs a successful test with the current address.
        admin.MapPut("/topdesk/filter", async (FilterRequest req, ClaimsPrincipal user, TopdeskSettings settings, TopdeskAssets assets, HttpContext c) =>
        {
            var stored = await settings.GetFilterAsync();
            var r = await settings.SaveFilterAsync(new TopdeskFilterOptions
            {
                Enabled = req.Enabled, ShowAllLink = req.ShowAllLink, DateField = req.DateField ?? "", YearFallback = req.YearFallback,
                OrganizationField = req.OrganizationField ?? stored.OrganizationField, DepartmentField = req.DepartmentField ?? stored.DepartmentField
            }, AuditWho.Of(user), requireTest: !await assets.IsMadeUpAsync());
            if (!r.Ok) return Results.BadRequest(new { errors = r.Errors });
            return Results.Ok(new { changes = r.Changes, topdesk = await StateAsync(c) });
        });

        // The templates (Soorten) for the tab Middelen of a service; ok false: TOPdesk gave no usable answer (the screen keeps the stored names).
        admin.MapGet("/topdesk/templates", async (TopdeskAssets assets, CancellationToken ct) =>
        {
            var list = await assets.TemplatesAsync(ct);
            return Results.Ok(new { ok = list is not null, templates = (list ?? Array.Empty<AssetTemplate>()).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).Select(t => new { id = t.Id, name = t.Name }) });
        }).Limit(RateLimits.TopdeskTemplates);

        // "Test een gebruiker": the assets TOPdesk gives for this user name and the tiles that person would see. An audit
        // line with who tested and the user name, never the assets or the outcome.
        admin.MapPost("/topdesk/usertest", async (UserTestRequest req, ClaimsPrincipal user, HttpContext c, TopdeskAssets assets, BookingService b,
            IDbContextFactory<AppDbContext> factory, TopdeskSettings settings, ISchedulingOptionsProvider options) =>
        {
            var name = (req.Username ?? "").Trim();
            if (!TopdeskRules.IsLookupName(name)) return Results.BadRequest(new { errors = new[] { TopdeskTexts.UserTestName } });
            await using (var db = await factory.CreateDbContextAsync())
            {
                Audit.Add(db, AuditWho.Of(user), AuditEvents.TopdeskUserTested(name));
                await db.SaveChangesAsync();
            }
            var lookup = await assets.TestAsync(c, name);
            // The person in the app (for the access rules and exceptions): only one user with this user name.
            AppUser? known;
            await using (var db = await factory.CreateDbContextAsync())
            {
                var lower = name.ToLowerInvariant();
                var found = await db.Users.AsNoTracking().Where(u => u.Username != null && u.Username.ToLower() == lower).Take(2).ToListAsync();
                known = found.Count == 1 ? found[0] : null;
            }
            var subject = known is null ? new AccessSubject("", null, null) : new AccessSubject(known.Id, known.Organization, known.Department);
            var filter = await settings.GetFilterAsync();
            var list = await b.GetFilteredTilesAsync(subject, lookup, evenWhenOff: true);
            var templates = (await assets.TemplatesAsync(c.RequestAborted) ?? Array.Empty<AssetTemplate>()).ToDictionary(t => t.Id, t => t.Name, StringComparer.OrdinalIgnoreCase);
            var zone = LocalTime.Zone(options);
            // What TOPdesk has in the two fields for the campaign, next to what the app knows from the provider.
            var fields = filter.OrganizationField.Length > 0 || filter.DepartmentField.Length > 0
                ? await assets.PersonFieldsAsync(c, name, filter.OrganizationField, filter.DepartmentField) : null;
            return Results.Ok(new
            {
                outcome = lookup.Outcome.ToString(),
                reason = lookup.Reason,
                knownInApp = known is not null,
                filterEnabled = filter.Enabled,
                fieldsSet = filter.OrganizationField.Length > 0 || filter.DepartmentField.Length > 0,
                topdeskFields = fields is { } f ? new { organization = f.Organization ?? "", department = f.Department ?? "" } : null,
                appFields = known is null ? null : new { organization = known.Organization, department = known.Department },
                assets = lookup.Assets.Select(a => new
                {
                    id = a.Name,
                    template = templates.GetValueOrDefault(a.TemplateId) ?? "",
                    purchased = a.PurchasedUtc is { } p ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(p, DateTimeKind.Utc), zone)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null,
                    year = a.PurchasedUtc is null ? AssetMatch.YearFromName(a.Name) : null
                }),
                applied = list.Applied,
                tiles = list.Tiles.Select(t => new { name = ServiceNaming.Label(t.Service.Name, t.Service.Subtitle), assets = t.Assets.Select(a => a.Name), noAccess = !t.Access.Allowed })
            });
        }).Limit(RateLimits.TopdeskUserTest);

        admin.MapPost("/topdesk/test", async (ClaimsPrincipal user, TopdeskConnectionTest test, TopdeskSettings settings, CancellationToken ct) =>
        {
            var r = await test.RunAsync(ct);
            await settings.RecordTestAsync(r.Address, r.Outcome.Ok, r.Outcome.Audit, AuditWho.Of(user));
            return Results.Ok(new
            {
                ok = r.Outcome.Ok,
                note = r.Outcome.SendAsNote,
                steps = r.Outcome.Steps.Select(s => new { name = s.Name, status = s.Status.ToString(), text = s.Text })
            });
        }).Limit(RateLimits.TopdeskTest);
    }

    /// <summary>
    /// The state for the screen: the options, never the password (only whether one is set), the last successful test,
    /// the filter options, whether TOPdesk works (a fault since when, the next attempt), and whether the claim
    /// Gebruikersnaam on the page SSO is empty (without it nobody can be found in TOPdesk).
    /// </summary>
    private static async Task<object> StateAsync(HttpContext c)
    {
        var sp = c.RequestServices;
        var settings = sp.GetRequiredService<TopdeskSettings>();
        var gate = sp.GetRequiredService<TopdeskGate>();
        var time = sp.GetRequiredService<TimeProvider>();
        var zone = LocalTime.Zone(sp.GetRequiredService<ISchedulingOptionsProvider>());
        var health = sp.GetRequiredService<TopdeskHealth>().State();
        var filter = await settings.GetFilterAsync();
        var sso = sp.GetRequiredService<SsoRuntime>();
        var s = await settings.GetAsync();
        var tested = await settings.TestedAsync();
        var testedHere = tested is not null && string.Equals(tested.Address, s.Options.Address, StringComparison.OrdinalIgnoreCase);
        var waitUntil = gate.WaitUntilUtc;
        return new
        {
            address = s.Options.Address,
            loginName = s.Options.LoginName,
            password = s.Password switch { TopdeskPasswordStatus.Set => "set", TopdeskPasswordStatus.Unreadable => "unreadable", _ => "notSet" },
            configured = s.Options.Address.Length > 0 && s.Options.LoginName.Length > 0 && s.Password == TopdeskPasswordStatus.Set,
            tested = testedHere ? LocalTime.Format(tested!.Utc, zone) : null,
            waitUntil = waitUntil > time.GetUtcNow().UtcDateTime ? LocalTime.Format(waitUntil, zone) : null,
            filter = new { enabled = filter.Enabled, showAllLink = filter.ShowAllLink, dateField = filter.DateField, yearFallback = filter.YearFallback,
                organizationField = filter.OrganizationField, departmentField = filter.DepartmentField },
            health = health.Down ? new { down = true, since = LocalTime.Format(health.SinceUtc!.Value, zone), next = LocalTime.Format(health.NextAttemptUtc!.Value, zone), code = health.Code } : null,
            usernameClaimMissing = string.IsNullOrWhiteSpace(sso.Settings.Claims.Username),
            madeUp = await sp.GetRequiredService<TopdeskAssets>().IsMadeUpAsync()
        };
    }
}
