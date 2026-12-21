using System.Net;
using System.Security.Authentication;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using DeskSlot.Core;
using DeskSlot.Data;
using DeskSlot.Data.Ews;
using DeskSlot.Data.Sso;

namespace DeskSlot.Tests;

/// <summary>SSO settings in the admin portal: rules, storage of the secret and the connection test.</summary>
public class SsoPortalTests
{
    private const string Authority = "https://idp.voorbeeld.nl/adfs";
    private const string Secret = "verzonnen-geheim-voor-de-test-123";

    private static SsoPortalOptions Valid(bool enabled = true) => new()
    {
        Enabled = enabled, Authority = Authority, ClientId = "deskslot-voorbeeld", ClaimKey = "objectguid", ClaimOrganisation = "company"
    };

    // ---------------- rules ----------------

    [Theory]
    [InlineData("https://idp.voorbeeld.nl/adfs", null)]
    [InlineData("https://login.voorbeeld.nl/tenant/v2.0", null)]
    [InlineData("", SsoPortalTexts.AuthorityMissing)]
    [InlineData("http://idp.voorbeeld.nl/adfs", SsoPortalTexts.AuthorityHttps)]
    [InlineData("idp.voorbeeld.nl", SsoPortalTexts.AuthorityInvalid)]
    [InlineData("https://idp.voorbeeld.nl/adfs?x=1", SsoPortalTexts.AuthorityInvalid)]
    [InlineData("https://gebruiker@idp.voorbeeld.nl/adfs", SsoPortalTexts.AuthorityInvalid)]
    public void The_address_of_the_provider_must_be_https_without_extras(string authority, string? error) =>
        Assert.Equal(error, SsoPortalRules.AuthorityError(authority));

    [Fact]
    public void A_valid_form_has_no_errors_and_switched_off_it_may_be_half_filled()
    {
        Assert.Empty(SsoPortalRules.Validate(Valid()));
        Assert.Empty(SsoPortalRules.Validate(new SsoPortalOptions()));
        Assert.Contains(SsoPortalTexts.ClientIdMissing, SsoPortalRules.Validate(new SsoPortalOptions { Enabled = true, Authority = Authority }));
    }

    [Fact]
    public void Wrong_values_give_dutch_errors()
    {
        var o = Valid();
        o.ClaimKey = " "; o.SessionHours = 0; o.IdleMinutes = 1; o.SignInMode = "Snel"; o.Scopes = "openid <script>";
        var errors = SsoPortalRules.Validate(o);
        Assert.Contains(SsoPortalTexts.ClaimMissing("sleutel"), errors);
        Assert.Contains(SsoPortalTexts.HoursRange(SsoPortalTexts.SessionLabel), errors);
        Assert.Contains(SsoPortalTexts.IdleRange, errors);
        Assert.Contains(SsoPortalTexts.ModeInvalid, errors);
        Assert.Contains(SsoPortalTexts.ScopesInvalid, errors);
    }

    [Fact]
    public void Another_key_claim_or_provider_changes_the_identity_other_settings_do_not()
    {
        var before = Valid();
        Assert.False(SsoPortalRules.ChangesIdentity(before, Valid()));
        Assert.False(SsoPortalRules.ChangesIdentity(before, new SsoPortalOptions { Enabled = true, Authority = Authority + "/", ClientId = "anders", ClaimKey = "objectguid", ClaimEmail = "mail" }));
        Assert.True(SsoPortalRules.ChangesIdentity(before, new SsoPortalOptions { Authority = Authority, ClaimKey = "sub" }));
        Assert.True(SsoPortalRules.ChangesIdentity(before, new SsoPortalOptions { Authority = "https://login.voorbeeld.nl/tenant/v2.0", ClaimKey = "objectguid" }));
    }

    [Fact]
    public void The_portal_values_become_the_settings_of_the_sign_in()
    {
        var o = Valid();
        o.ClaimDepartment = "department"; o.SignInMode = SsoPortalRules.AutomaticMode; o.IdleMinutes = 20; o.RequireEmail = false; o.UsePkce = false;
        var s = o.ToSettings(Secret);
        Assert.True(s.IsComplete);
        Assert.Equal((Authority, "objectguid", "department", SignInMode.Automatic, 20, false, false),
            (s.Authority, s.Claims.Key, s.Claims.Department, s.SignInMode, s.IdleMinutes, s.RequireEmail, s.UsePkce));
        Assert.Equal(new[] { "Oidc:ClientSecret" }, o.ToSettings(null).Missing);
        Assert.Equal(o.ClaimKey, SsoPortalOptions.FromSettings(s).ClaimKey);
        Assert.DoesNotContain(o.AuditValues(), v => (v.Value.ToString() ?? "").Contains(Secret));
    }

    [Theory]
    [InlineData("https://idp.voorbeeld.nl/adfs", "https://idp.voorbeeld.nl/adfs", true)]
    [InlineData("https://idp.voorbeeld.nl/adfs/", "https://IDP.voorbeeld.nl/adfs", true)]
    [InlineData("https://idp.voorbeeld.nl/adfs", "https://idp.voorbeeld.nl/adfs/services/trust", false)]
    [InlineData("https://idp.voorbeeld.nl/adfs", null, false)]
    public void The_issuer_must_be_the_configured_address(string authority, string? issuer, bool expected) =>
        Assert.Equal(expected, SsoPortalRules.IssuerMatches(authority, issuer));

    // ---------------- storage of the secret ----------------

    private static SsoSettings Store(TestEnv e, IDataProtectionProvider? keys = null) =>
        new(e.Factory, new SecretProtector(keys ?? new EphemeralDataProtectionProvider(), NullLogger<SecretProtector>.Instance), e.Time);

    private static async Task Tested(SsoSettings s) => await s.RecordTestAsync(Authority, true, AuditEvents.SsoTestOk(Authority), "beheer");

    [Fact]
    public async Task The_secret_is_stored_encrypted_kept_when_empty_and_never_in_the_audit_log()
    {
        using var e = new TestEnv();
        var store = Store(e);
        await Tested(store);
        Assert.True((await store.SaveAsync(Valid(), Secret, "beheer", false, new SsoPortalOptions(), null)).Ok);
        var state = (await store.GetAsync())!;
        Assert.Equal((SsoSecretStatus.Set, Secret), (state.Secret, state.SecretValue));
        Assert.True((await store.SaveAsync(Valid(), "", "beheer", false, new SsoPortalOptions(), null)).Ok);
        Assert.Equal(Secret, (await store.GetAsync())!.SecretValue);
        using var db = e.Factory.CreateDbContext();
        Assert.DoesNotContain(db.Settings.AsNoTracking().ToList(), r => r.Value.Contains(Secret));
        var audit = db.AuditLog.AsNoTracking().ToList();
        Assert.DoesNotContain(audit, a => (a.Action + a.Details).Contains(Secret));
        Assert.Single(audit, a => a.Action == AuditKeys.SsoSecretChanged);
        Assert.Contains(audit, a => a.Action == AuditKeys.SsoSettingsChanged && a.Text().Contains("eerste keer opgeslagen"));
    }

    [Fact]
    public async Task Switching_on_needs_a_secret_and_a_test_with_the_same_address()
    {
        using var e = new TestEnv();
        var store = Store(e);
        Assert.Contains(SsoPortalTexts.SecretMissing, (await store.SaveAsync(Valid(), null, "beheer", false, new SsoPortalOptions(), null)).Errors);
        Assert.Contains(SsoPortalTexts.NeedsTest, (await store.SaveAsync(Valid(), Secret, "beheer", false, new SsoPortalOptions(), null)).Errors);
        await store.RecordTestAsync(Authority, false, AuditEvents.SsoTestFailed("b", "niet bereikbaar"), "beheer");
        Assert.Contains(SsoPortalTexts.NeedsTest, (await store.SaveAsync(Valid(), Secret, "beheer", false, new SsoPortalOptions(), null)).Errors);
        await Tested(store);
        Assert.True((await store.SaveAsync(Valid(), Secret, "beheer", false, new SsoPortalOptions(), null)).Ok);
    }

    [Fact]
    public async Task The_first_save_takes_the_secret_from_the_configuration_when_no_new_one_is_given()
    {
        using var e = new TestEnv();
        var store = Store(e);
        await Tested(store);
        Assert.True((await store.SaveAsync(Valid(), null, "beheer", false, Valid(), Secret)).Ok);
        Assert.Equal(Secret, (await store.GetAsync())!.SecretValue);
    }

    [Fact]
    public async Task Clearing_the_secret_audits_without_value_and_switches_sso_off()
    {
        using var e = new TestEnv();
        var store = Store(e);
        Assert.Null(await store.ClearSecretAsync("beheer"));   // nothing to clear
        await Tested(store);
        Assert.True((await store.SaveAsync(Valid(), Secret, "beheer", false, new SsoPortalOptions(), null)).Ok);
        Assert.True(await store.ClearSecretAsync("beheer"));   // SSO was on: now off
        var state = (await store.GetAsync())!;
        Assert.Equal(SsoSecretStatus.NotSet, state.Secret);
        Assert.False(state.Options.Enabled);
        // Without a secret it cannot be switched on again.
        Assert.Contains(SsoPortalTexts.SecretMissing, (await store.SaveAsync(Valid(), null, "beheer", false, new SsoPortalOptions(), null)).Errors);
        using var db = e.Factory.CreateDbContext();
        var cleared = Assert.Single(db.AuditLog.AsNoTracking().Where(a => a.Action == AuditKeys.SsoSecretCleared));
        Assert.Equal("", cleared.Details);
        Assert.Contains(db.AuditLog.AsNoTracking().ToList(), a => a.Text() == AuditTexts.SsoTurnedOffNoSecret);
        Assert.DoesNotContain(db.AuditLog.AsNoTracking().ToList(), a => (a.Action + a.Details).Contains(Secret));
        // Switched off already: clearing a new secret does not switch anything.
        await store.SaveAsync(Valid(enabled: false), Secret, "beheer", false, new SsoPortalOptions(), null);
        Assert.False(await store.ClearSecretAsync("beheer"));
    }

    [Fact]
    public async Task A_blank_secret_from_the_configuration_counts_as_none()
    {
        using var e = new TestEnv();
        var store = Store(e);
        await Tested(store);
        Assert.Contains(SsoPortalTexts.SecretMissing, (await store.SaveAsync(Valid(), null, "beheer", false, Valid(), "  ")).Errors);
        Assert.True((await store.SaveAsync(Valid(enabled: false), null, "beheer", false, Valid(), "  ")).Ok);
        Assert.Equal(SsoSecretStatus.NotSet, (await store.GetAsync())!.Secret);
    }

    [Fact]
    public async Task A_secret_encrypted_with_lost_keys_is_unreadable()
    {
        using var e = new TestEnv();
        var store = Store(e);
        await Tested(store);
        Assert.True((await store.SaveAsync(Valid(), Secret, "beheer", false, new SsoPortalOptions(), null)).Ok);
        // Other keys, as after losing the keys folder.
        var state = (await Store(e, new EphemeralDataProtectionProvider()).GetAsync())!;
        Assert.Equal(SsoSecretStatus.Unreadable, state.Secret);
        Assert.Null(state.SecretValue);
        Assert.Contains(SsoPortalTexts.SecretUnreadable, (await Store(e, new EphemeralDataProtectionProvider()).SaveAsync(Valid(), null, "beheer", false, new SsoPortalOptions(), null)).Errors);
    }

    [Fact]
    public async Task Another_key_claim_with_linked_users_waits_for_confirmation()
    {
        using var e = new TestEnv();
        var store = Store(e);
        await Tested(store);
        Assert.True((await store.SaveAsync(Valid(), Secret, "beheer", false, new SsoPortalOptions(), null)).Ok);
        // Without users: no question.
        var changed = Valid(); changed.ClaimKey = "sub";
        Assert.True((await store.SaveAsync(changed, null, "beheer", false, new SsoPortalOptions(), null)).Ok);
        await new SsoUsers(e.Factory, e.Time).SignInAsync(Authority, new SsoProfile("waarde", "Collega", "c@voorbeeld.nl", "Organisatie A", "AB/CD", null));
        var back = Valid();
        var ask = await store.SaveAsync(back, null, "beheer", false, new SsoPortalOptions(), null);
        Assert.True(ask.NeedsIdentityConfirmation);
        Assert.Equal(1, ask.LinkedUsers);
        Assert.Equal("sub", (await store.GetAsync())!.Options.ClaimKey);
        Assert.True((await store.SaveAsync(back, null, "beheer", true, new SsoPortalOptions(), null)).Ok);
        using var db = e.Factory.CreateDbContext();
        Assert.Contains(db.AuditLog.AsNoTracking().ToList(), a => a.Action == AuditKeys.SsoIdentityChanged && a.Text() == "1 gekoppelde gebruikers; bevestigd");
    }

    // ---------------- another address of the provider ----------------

    private const string OtherAuthority = "https://andere-aanbieder.voorbeeld.nl/adfs";

    /// <summary>
    /// SSO on with the secret. With <paramref name="otherTested"/> the last successful test is of the other address
    /// (only one test is kept), so only the new rule can switch SSO off at the other address.
    /// </summary>
    private static async Task<SsoSettings> OnWithSecretAsync(TestEnv e, bool otherTested = false)
    {
        var store = Store(e);
        await Tested(store);
        Assert.True((await store.SaveAsync(Valid(), Secret, "beheer", false, new SsoPortalOptions(), null)).Ok);
        if (otherTested) await store.RecordTestAsync(OtherAuthority, true, AuditEvents.SsoTestOk(OtherAuthority), "beheer");
        return store;
    }

    private static SsoPortalOptions With(Action<SsoPortalOptions> change) { var o = Valid(); change(o); return o; }

    [Fact]
    public async Task Another_address_wipes_the_stored_secret_and_switches_sso_off()
    {
        using var e = new TestEnv();
        var store = await OnWithSecretAsync(e, otherTested: true);
        var r = await store.SaveAsync(With(o => o.Authority = OtherAuthority), null, "beheer", false, new SsoPortalOptions(), null);
        Assert.True(r.Ok);
        Assert.True(r.SecretWiped);
        Assert.True(r.TurnedOff);
        var state = (await store.GetAsync())!;
        Assert.Equal(SsoSecretStatus.NotSet, state.Secret);
        Assert.False(state.Options.Enabled);
        Assert.Equal(OtherAuthority, state.Options.Authority);
        using var db = e.Factory.CreateDbContext();
        Assert.Null(db.Settings.AsNoTracking().FirstOrDefault(s => s.Key == SsoSettings.SecretKey));
        var line = db.AuditLog.AsNoTracking().ToList().Last(a => a.Action == AuditKeys.SsoSettingsChanged).Text();
        Assert.Contains(AuditTexts.SsoSecretWipedAddress, line);
        Assert.Contains(AuditTexts.SsoTurnedOffAddress, line);
        Assert.DoesNotContain(Secret, line);
    }

    [Fact]
    public async Task Another_address_with_a_new_secret_keeps_the_new_secret_and_is_on_only_after_a_test_of_the_new_address()
    {
        using var e = new TestEnv();
        var store = await OnWithSecretAsync(e);
        const string newSecret = "verzonnen-nieuw-geheim-voor-de-test-456";
        // Without a test of the new address: refused, nothing changes (the old secret and address stay).
        Assert.Contains(SsoPortalTexts.NeedsTest, (await store.SaveAsync(With(o => o.Authority = OtherAuthority), newSecret, "beheer", false, new SsoPortalOptions(), null)).Errors);
        Assert.Equal((Authority, Secret), ((await store.GetAsync())!.Options.Authority, (await store.GetAsync())!.SecretValue));
        // Saved off: the new secret is kept.
        var r = await store.SaveAsync(With(o => { o.Authority = OtherAuthority; o.Enabled = false; }), newSecret, "beheer", false, new SsoPortalOptions(), null);
        Assert.True(r.Ok);
        Assert.False(r.SecretWiped);
        var state = (await store.GetAsync())!;
        Assert.Equal((SsoSecretStatus.Set, newSecret), (state.Secret, state.SecretValue));
        Assert.False(state.Options.Enabled);
        // After a successful test of the new address it can be switched on.
        await store.RecordTestAsync(OtherAuthority, true, AuditEvents.SsoTestOk(OtherAuthority), "beheer");
        Assert.True((await store.SaveAsync(With(o => o.Authority = OtherAuthority), null, "beheer", false, new SsoPortalOptions(), null)).Ok);
        Assert.True((await store.GetAsync())!.Options.Enabled);
    }

    [Theory]
    [InlineData("https://IDP.voorbeeld.nl/ADFS")]
    [InlineData("https://idp.voorbeeld.nl/adfs/")]
    public async Task Only_case_or_a_final_slash_is_not_another_address(string authority)
    {
        using var e = new TestEnv();
        var store = await OnWithSecretAsync(e);
        Assert.True((await store.SaveAsync(With(o => o.Authority = authority), null, "beheer", false, new SsoPortalOptions(), null)).Ok);
        var state = (await store.GetAsync())!;
        Assert.Equal((SsoSecretStatus.Set, Secret), (state.Secret, state.SecretValue));
        Assert.True(state.Options.Enabled);
    }

    [Fact]
    public async Task Another_client_id_or_claim_keeps_the_secret()
    {
        using var e = new TestEnv();
        var store = await OnWithSecretAsync(e);
        Assert.True((await store.SaveAsync(With(o => { o.ClientId = "ander-client-id"; o.ClaimEmail = "mail"; }), null, "beheer", false, new SsoPortalOptions(), null)).Ok);
        var state = (await store.GetAsync())!;
        Assert.Equal((SsoSecretStatus.Set, Secret), (state.Secret, state.SecretValue));
        Assert.True(state.Options.Enabled);
    }

    [Fact]
    public async Task The_first_save_after_the_initial_values_from_the_configuration_wipes_nothing()
    {
        using var e = new TestEnv();
        var store = Store(e);
        var initial = With(o => o.Authority = OtherAuthority);
        Assert.True((await store.SaveAsync(Valid(enabled: false), null, "beheer", false, initial, Secret)).Ok);
        Assert.Equal((SsoSecretStatus.Set, Secret), ((await store.GetAsync())!.Secret, (await store.GetAsync())!.SecretValue));
    }

    // ---------------- connection test ----------------

    private sealed class Answer(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Urls { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Urls.Add(r.RequestUri!.AbsoluteUri);
            return Task.FromResult(answer(r));
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static string Discovery(string issuer = Authority, string types = "\"code\"", string pkce = "\"S256\"", bool jwks = true, string? endSession = Authority + "/oauth2/logout") =>
        $$"""{"issuer":"{{issuer}}","authorization_endpoint":"{{Authority}}/oauth2/authorize","token_endpoint":"{{Authority}}/oauth2/token",{{(jwks ? $"\"jwks_uri\":\"{Authority}/discovery/keys\"," : "")}}{{(endSession is null ? "" : $"\"end_session_endpoint\":\"{endSession}\",")}}"response_types_supported":[{{types}}],"code_challenge_methods_supported":[{{pkce}}]}""";

    private static async Task<ConnectionTestResult> Run(Func<HttpRequestMessage, HttpResponseMessage> answer, string authority = Authority, bool pkce = true) =>
        await new OidcConnectionTest(new Answer(answer)).RunAsync(authority, pkce);

    private static StepStatus Step(ConnectionTestResult r, string name) => r.Steps.Single(s => s.Name == name).Status;

    // Another network error shows a fixed sentence; the raw text (hosts, addresses) only in the log.
    [Fact]
    public async Task Another_network_error_shows_a_fixed_sentence_and_logs_the_raw_text()
    {
        var log = new ListLogger();
        var r = await new OidcConnectionTest(new Answer(_ => throw new HttpRequestException("ruwe fout naar 192.0.2.10:443")), log).RunAsync(Authority, true);
        Assert.False(r.Ok);
        var text = r.Steps.Single(s => s.Status == StepStatus.Failed).Text;
        Assert.Equal(SsoPortalTexts.NotReachable(SsoPortalTexts.ReasonOther), text);
        Assert.DoesNotContain("192.0.2.10", text);
        Assert.Contains(log.Lines, l => l.Contains("192.0.2.10"));
    }

    private sealed class ListLogger : Microsoft.Extensions.Logging.ILogger
    {
        public List<string> Lines { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel level) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel level, Microsoft.Extensions.Logging.EventId id, TState state, Exception? e, Func<TState, Exception?, string> f) => Lines.Add(f(state, e));
    }

    [Fact]
    public async Task A_good_provider_passes_every_step_and_only_the_discovery_document_is_fetched()
    {
        var handler = new Answer(_ => Json(Discovery()));
        var r = await new OidcConnectionTest(handler).RunAsync(Authority + "/", usePkce: true, postLogoutUri: "https://deskslot.voorbeeld.nl/");
        Assert.True(r.Ok);
        Assert.All(r.Steps, s => Assert.Equal(StepStatus.Ok, s.Status));
        Assert.Equal(8, r.Steps.Count);
        Assert.Equal(SsoPortalTexts.EndSessionOk, r.Steps.Single(s => s.Name == SsoPortalTexts.StepEndSession).Text);
        Assert.Equal(SsoPortalTexts.PostLogoutKnown("https://deskslot.voorbeeld.nl/"), r.Steps.Single(s => s.Name == SsoPortalTexts.StepPostLogout).Text);
        Assert.Equal(new[] { Authority + "/.well-known/openid-configuration" }, handler.Urls);
    }

    [Fact]
    public async Task Each_problem_stops_at_its_own_step_with_a_dutch_text()
    {
        Assert.Equal(StepStatus.Failed, Step(await Run(_ => Json(Discovery()), "http://idp.voorbeeld.nl"), SsoPortalTexts.StepAddress));
        var unreachable = await Run(_ => throw new HttpRequestException("Geen route naar de host."));
        Assert.Equal(StepStatus.Failed, Step(unreachable, SsoPortalTexts.StepReach));
        Assert.All(unreachable.Steps.Skip(2), s => Assert.Equal(StepStatus.NotRun, s.Status));
        Assert.Equal(StepStatus.Failed, Step(await Run(_ => throw new HttpRequestException("tls", new AuthenticationException("certificaat"))), SsoPortalTexts.StepCertificate));
        Assert.Equal(StepStatus.Failed, Step(await Run(_ => Json("{}", HttpStatusCode.NotFound)), SsoPortalTexts.StepDiscovery));
        Assert.Equal(StepStatus.Failed, Step(await Run(_ => Json("<html>")), SsoPortalTexts.StepDiscovery));
        Assert.Equal(StepStatus.Failed, Step(await Run(_ => Json(Discovery(jwks: false))), SsoPortalTexts.StepDiscovery));
        var wrongIssuer = await Run(_ => Json(Discovery(issuer: "https://andere.voorbeeld.nl/adfs")));
        Assert.Equal(StepStatus.Failed, Step(wrongIssuer, SsoPortalTexts.StepIssuer));
        Assert.Contains("https://andere.voorbeeld.nl/adfs", wrongIssuer.Steps.Single(s => s.Name == SsoPortalTexts.StepIssuer).Text);
        Assert.Equal(StepStatus.Failed, Step(await Run(_ => Json(Discovery(types: "\"id_token\""))), SsoPortalTexts.StepCodeFlow));
        var noPkce = await Run(_ => Json(Discovery(pkce: "\"plain\"")));
        Assert.True(noPkce.Ok);   // a warning, not a failure
        Assert.Equal(StepStatus.Warning, Step(noPkce, SsoPortalTexts.StepCodeFlow));
        Assert.Contains("Veel aanbieders, waaronder ADFS, ondersteunen het toch", noPkce.Steps.Single(s => s.Name == SsoPortalTexts.StepCodeFlow).Text);
        Assert.Equal(StepStatus.Ok, Step(await Run(_ => Json(Discovery(pkce: "\"plain\"")), pkce: false), SsoPortalTexts.StepCodeFlow));
    }

    [Fact]
    public async Task Without_end_session_endpoint_the_test_warns_but_passes()
    {
        foreach (var endSession in new[] { null, "http://idp.voorbeeld.nl/adfs/oauth2/logout", "/adfs/oauth2/logout" })
        {
            var r = await Run(_ => Json(Discovery(endSession: endSession)));
            Assert.True(r.Ok);
            Assert.Equal(StepStatus.Warning, Step(r, SsoPortalTexts.StepEndSession));
            Assert.Equal(SsoPortalTexts.NoEndSession, r.Steps.Single(s => s.Name == SsoPortalTexts.StepEndSession).Text);
            Assert.Equal(StepStatus.NotRun, Step(r, SsoPortalTexts.StepPostLogout));
        }
    }

    [Fact]
    public async Task With_the_setting_off_the_test_says_so_and_needs_no_address()
    {
        var r = await new OidcConnectionTest(new Answer(_ => Json(Discovery()))).RunAsync(Authority, true, default, "https://deskslot.voorbeeld.nl/", providerSignOut: false);
        Assert.Equal(StepStatus.Ok, Step(r, SsoPortalTexts.StepEndSession));
        Assert.Equal(SsoPortalTexts.EndSessionOff, r.Steps.Single(s => s.Name == SsoPortalTexts.StepEndSession).Text);
        Assert.Equal(StepStatus.NotRun, Step(r, SsoPortalTexts.StepPostLogout));
        Assert.Equal(SsoPortalTexts.PostLogoutNotNeeded, r.Steps.Single(s => s.Name == SsoPortalTexts.StepPostLogout).Text);
    }

    // ---------------- signing out at the provider ----------------

    [Fact]
    public void Signing_out_at_the_provider_is_on_by_default_also_for_settings_saved_before()
    {
        Assert.True(new SsoPortalOptions().ProviderSignOut);
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<SsoPortalOptions>("{\"Enabled\":true}")!.ProviderSignOut);
        Assert.True(OidcSettings.From(_ => null).ProviderSignOut);
        Assert.False(OidcSettings.From(k => k == "ProviderSignOut" ? "false" : null).ProviderSignOut);
        var o = Valid();
        o.ProviderSignOut = false;
        Assert.False(o.ToSettings(Secret).ProviderSignOut);
        Assert.False(SsoPortalOptions.FromSettings(o.ToSettings(Secret)).ProviderSignOut);
        Assert.Contains((AuditSsoFields.ProviderSignOut, (object)false), o.AuditValues());
    }

    [Fact]
    public async Task Changing_the_setting_writes_an_audit_line_with_old_and_new()
    {
        using var e = new TestEnv();
        var store = Store(e);
        Assert.True((await store.SaveAsync(Valid(enabled: false), null, "beheer", false, new SsoPortalOptions(), null)).Ok);
        var off = Valid(enabled: false);
        off.ProviderSignOut = false;
        var r = await store.SaveAsync(off, null, "beheer", false, new SsoPortalOptions(), null);
        Assert.True(r.Ok);
        Assert.Equal("afmelden bij de aanbieder: aan → uit", r.Changes);
        Assert.False((await store.GetAsync())!.Options.ProviderSignOut);
        using var db = e.Factory.CreateDbContext();
        Assert.Contains(db.AuditLog.AsNoTracking().ToList(), a => a.Action == AuditKeys.SsoSettingsChanged && a.Text() == "afmelden bij de aanbieder: aan → uit");
    }

    [Fact]
    public async Task The_last_test_remembers_whether_the_provider_supports_signing_out()
    {
        using var e = new TestEnv();
        var store = Store(e);
        Assert.Null(await store.TestedEndSessionAsync());
        await store.RecordTestAsync(Authority, true, AuditEvents.SsoTestOk(Authority), "beheer");
        Assert.Null(await store.TestedEndSessionAsync());   // a test from before this check: unknown
        await store.RecordTestAsync(Authority, true, AuditEvents.SsoTestOk(Authority), "beheer", endSession: false);
        Assert.False(await store.TestedEndSessionAsync());
        await store.RecordTestAsync(Authority, true, AuditEvents.SsoTestOk(Authority), "beheer", endSession: true);
        Assert.True(await store.TestedEndSessionAsync());
        Assert.Equal(Authority, await store.TestedAuthorityAsync());
    }

    [Fact]
    public void The_end_session_address_has_only_the_hint_the_client_id_and_the_fixed_return_address()
    {
        var url = OidcSignOut.EndSessionUrl(Authority + "/oauth2/logout", "deskslot-voorbeeld", "https://deskslot.voorbeeld.nl/", "aaa.bbb.ccc");
        Assert.Equal(Authority + "/oauth2/logout?id_token_hint=aaa.bbb.ccc&client_id=deskslot-voorbeeld&post_logout_redirect_uri=https%3A%2F%2Fdeskslot.voorbeeld.nl%2F", url);
        // An endpoint that already has a query keeps it.
        Assert.StartsWith("https://idp.voorbeeld.nl/logout?p=1&client_id=", OidcSignOut.EndSessionUrl("https://idp.voorbeeld.nl/logout?p=1", "c", "https://a.voorbeeld.nl/", null));
        // Without a token, or one above the limit: no hint.
        Assert.DoesNotContain("id_token_hint", OidcSignOut.EndSessionUrl(Authority + "/oauth2/logout", "c", "https://a.voorbeeld.nl/", null));
        Assert.DoesNotContain("id_token_hint", OidcSignOut.EndSessionUrl(Authority + "/oauth2/logout", "c", "https://a.voorbeeld.nl/", new string('a', OidcSignOut.MaxIdTokenLength + 1)));
        Assert.Contains("id_token_hint", OidcSignOut.EndSessionUrl(Authority + "/oauth2/logout", "c", "https://a.voorbeeld.nl/", new string('a', OidcSignOut.MaxIdTokenLength)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/adfs/oauth2/logout")]
    [InlineData("http://idp.voorbeeld.nl/adfs/oauth2/logout")]
    [InlineData("https://idp.voorbeeld.nl/adfs/oauth2/logout#x")]
    [InlineData("javascript:alert(1)")]
    public void Only_an_absolute_https_endpoint_is_used(string? endpoint)
    {
        Assert.False(OidcSignOut.IsEndpoint(endpoint));
        Assert.Null(OidcSignOut.EndSessionUrl(endpoint, "c", "https://a.voorbeeld.nl/", "t"));
    }

    [Fact]
    public async Task A_huge_answer_is_not_read()
    {
        var r = await Run(_ => Json("{\"x\":\"" + new string('a', OidcConnectionTest.MaxBytes) + "\"}"));
        Assert.Equal(StepStatus.Failed, Step(r, SsoPortalTexts.StepDiscovery));
        Assert.Equal(SsoPortalTexts.TooLarge, r.Steps.Single(s => s.Name == SsoPortalTexts.StepDiscovery).Text);
    }
}
