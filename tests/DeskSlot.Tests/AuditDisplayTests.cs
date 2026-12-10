using System.Globalization;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>
/// Test (c): the tab Auditlog shows for every kind of audit line exactly the same Who, Action and Details
/// as before the neutral keys. The expected texts were taken from the code before the change (first commit of the
/// branch auditlog-sleutels) and never change; only the way a line is made (<see cref="Cases"/>) follows the code.
/// </summary>
public class AuditDisplayTests
{
    private const string Admin = "beheerder";
    private const string SsoAdmin = "sso:jan.jansen (id 3f2b6c1e-0a4d-4c55-9f1e-6b7c8d9e0f12)";
    private const string UserId = "0f9a2b6c-1d2e-4f3a-8b9c-0d1e2f3a4b5c";
    private static readonly string Service = ServiceNaming.Label("Laptop vervangen", "2022");
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly DateTime When = new(2026, 11, 9, 9, 0, 0, DateTimeKind.Utc);

    /// <summary>A line with a key, as the code stores it.</summary>
    private static AuditEntry N(string who, AuditEvent e) => Audit.Entry(AuditWho.Keys.Contains(who) ? who : AuditWho.Name(who), e, When);

    private static string F(string format, params object?[] args) => string.Format(Inv, format, args);

    /// <summary>One way to make each kind of line, as the code makes it.</summary>
    public static readonly IReadOnlyDictionary<string, Func<AuditEntry>> Cases = new Dictionary<string, Func<AuditEntry>>
    {
        // ---- local login
        ["login.succeeded"] = () => N(Admin, AuditEvents.LoginSucceeded()),
        ["login.failed.attempt"] = () => N(Admin, AuditEvents.LoginFailed(3, 5)),
        ["login.failed.unknown"] = () => N("onbekende.naam", AuditEvents.LoginFailedUnknownUser()),
        ["login.refused.outside"] = () => N(Admin, AuditEvents.LoginRefused("IpNotAllowed", "192.0.2.10")),
        ["login.refused.off"] = () => N(Admin, AuditEvents.LoginRefused("LocalLoginDisabled", null)),
        ["login.locked"] = () => N(Admin, AuditEvents.LoginLocked(15.0)),
        ["login.rate-limited.address"] = () => N(AuditWho.System, AuditEvents.LoginRateLimited(AuditLoginCodes.PerAddress, "192.0.2.10", 60)),
        ["login.rate-limited.total"] = () => N(AuditWho.System, AuditEvents.LoginRateLimited(AuditLoginCodes.Total, "192.0.2.10", 100)),
        ["login.rate-limited.account"] = () => N(AuditWho.System, AuditEvents.LoginRateLimited(AuditLoginCodes.PerAccount, "192.0.2.10", 20)),
        ["login.rate-limited.account-address"] = () => N(AuditWho.System, AuditEvents.LoginRateLimited(AuditLoginCodes.PerAccountAndAddress, null, 10)),
        ["login.audit-limit"] = () => N(AuditWho.System, AuditEvents.LoginAuditLimit(20)),
        ["login.audit-summary.one"] = () => N(AuditWho.System, AuditEvents.LoginAuditSummary(1)),
        ["login.audit-summary.many"] = () => N(AuditWho.System, AuditEvents.LoginAuditSummary(7)),
        ["session.ended.too-old"] = () => N(Admin, AuditEvents.SessionTooOld(8)),
        ["session.ended.no-login-time"] = () => N(Admin, AuditEvents.SessionEnded(AuditLoginCodes.NoLoginTime)),
        ["session.ended.no-stamp"] = () => N(Admin, AuditEvents.SessionEnded(AuditLoginCodes.NoStamp)),
        ["session.ended.account-changed"] = () => N(Admin, AuditEvents.SessionEnded(AuditLoginCodes.AccountChanged)),
        ["session.ended.outside"] = () => N(Admin, AuditEvents.SessionRefused("IpNotAllowed", "192.0.2.10")),
        ["session.ended.local-off"] = () => N(Admin, AuditEvents.SessionRefused("LocalLoginDisabled", "192.0.2.10")),
        ["password.changed"] = () => N(Admin, AuditEvents.PasswordChanged()),
        ["account.role-changed"] = () => N(AuditWho.CommandLine, AuditEvents.AccountRoleChanged(Admin, Roles.Desk, Roles.Admin)),
        ["account.created-or-reset"] = () => N(AuditWho.CommandLine, AuditEvents.AccountCreatedOrReset(Admin)),

        // ---- SSO and users
        ["sso.user-created"] = () => N(AuditWho.Sso, AuditEvents.SsoUserCreated(UserId)),
        ["sso.privileged-sign-in.active"] = () => N(AppUserRules.AdminName("jan.jansen", UserId), AuditEvents.SsoPrivilegedSignIn(UserId, Roles.Admin, true)),
        ["sso.privileged-sign-in.outside"] = () => N(AppUserRules.AdminName("jan.jansen", UserId), AuditEvents.SsoPrivilegedSignIn(UserId, Roles.Desk, false)),
        ["sso.refused.no-key"] = () => N(AuditWho.Sso, AuditEvents.SsoRefusedNoKey("objectguid")),
        ["sso.refused.no-email"] = () => N(AuditWho.Sso, AuditEvents.SsoRefusedNoEmail("email")),
        ["sso.refused.organization"] = () => N(AuditWho.Sso, AuditEvents.SsoRefusedOrganization("Voorbeeld Gemeente")),
        ["sso.refused.no-organization"] = () => N(AuditWho.Sso, AuditEvents.SsoRefusedOrganization("")),
        ["sso.refused.blocked"] = () => N(AuditWho.Sso, AuditEvents.SsoRefusedBlocked(UserId)),
        ["sso.failed"] = () => N(AuditWho.Sso, AuditEvents.SsoFailed()),
        ["sso.audit-limit.reached"] = () => N(AuditWho.Sso, AuditEvents.SsoAuditLimit(20)),
        ["sso.audit-limit.summary-one"] = () => N(AuditWho.Sso, AuditEvents.SsoAuditSummary(1)),
        ["sso.audit-limit.summary-many"] = () => N(AuditWho.Sso, AuditEvents.SsoAuditSummary(5)),
        ["user.role-changed"] = () => N(SsoAdmin, AuditEvents.UserRoleChanged(UserId, Roles.User, Roles.Desk)),
        ["user.blocked"] = () => N(Admin, AuditEvents.UserBlocked(UserId, true)),
        ["user.unblocked"] = () => N(Admin, AuditEvents.UserBlocked(UserId, false)),
        ["access.organizations-changed"] = () => N(Admin, AuditEvents.AccessOrganizationsChanged(new string[0], new[] { "Voorbeeld Gemeente", "Voorbeeld Waterschap" })),
        ["access.separator-changed"] = () => N(Admin, AuditEvents.AccessSeparatorChanged("/", "\\")),
        ["sso.settings-changed"] = () => N(Admin, AuditEvents.SsoSettingsChanged(new AuditChanges().Note(AuditSsoFields.FirstSave)
            .Change(AuditSsoFields.Enabled, false, true).Change(AuditSsoFields.ClientId, "", "deskslot")
            .Change(AuditSsoFields.SessionHours, 8, 4).Change(AuditSsoFields.SignInMode, "Keuzescherm", "Automatisch"))),
        ["sso.settings-changed.turned-off"] = () => N(Admin, AuditEvents.SsoSettingsChanged(new AuditChanges().Note(AuditSsoFields.TurnedOffNoSecret))),
        ["sso.secret-changed"] = () => N(Admin, AuditEvents.SsoSecretChanged()),
        ["sso.secret-cleared"] = () => N(Admin, AuditEvents.SsoSecretCleared()),
        ["sso.secret-unreadable"] = () => N(AuditWho.System, AuditEvents.SsoSecretUnreadable()),
        ["sso.identity-changed"] = () => N(Admin, AuditEvents.SsoIdentityChanged(12)),
        ["sso.tested.ok"] = () => N(Admin, AuditEvents.SsoTestOk("https://adfs.voorbeeld.nl/adfs")),
        ["sso.tested.failed"] = () => N(Admin, AuditEvents.SsoTestFailed("d", "Het discovery-document kon niet worden gelezen.")),

        // ---- settings and rules
        ["settings.initial"] = () => N(AuditWho.System, AuditEvents.SettingsInitial(AuditSources.Defaults, true, new[] { "0.0.0.0" }, "Reserveringssysteem")),
        ["settings.changed"] = () => N(Admin, AuditEvents.SettingsChanged(new AuditChanges().Change(AuditSettingsFields.LocalLogin, true, false)
            .Change(AuditSettingsFields.Ranges, new[] { "0.0.0.0" }, new[] { "192.0.2.0/24" })
            .Change(AuditSettingsFields.Organization, "Reserveringssysteem", "Voorbeeld Servicedesk").Change(AuditSettingsFields.TimeZone, "Europe/Amsterdam", "UTC"))),
        ["settings.changed.excludes-self"] = () => N(Admin, AuditEvents.SettingsChanged(new AuditChanges().Change(AuditSettingsFields.Ranges, new[] { "0.0.0.0" }, new[] { "198.51.100.0/24" })
            .Value(AuditSettingsFields.ExcludesSelf, "192.0.2.10"))),
        ["ip.reset"] = () => N(AuditWho.CommandLine, AuditEvents.IpReset(new AuditChanges().Change(AuditSettingsFields.Ranges, new[] { "192.0.2.0/24" }, new[] { "0.0.0.0" })
            .Set(AuditSettingsFields.LocalLogin, false, true))),
        ["ip.reset.login-on"] = () => N(AuditWho.CommandLine, AuditEvents.IpReset(new AuditChanges().Change(AuditSettingsFields.Ranges, new string[0], new[] { "0.0.0.0" })
            .Set(AuditSettingsFields.LocalLogin, true, true))),
        ["settings.app-url-moved"] = () => N(AuditWho.System, AuditEvents.SettingsAppUrlMoved(AuditSources.Calendar, "https://deskslot.example.nl/")),
        ["settings.changed.app-url"] = () => N(Admin, AuditEvents.SettingsChanged(new AuditChanges().Change(AuditSettingsFields.AppUrl, "", "https://deskslot.example.nl/"))),
        ["ip.set"] = () => N(AuditWho.CommandLine, AuditEvents.IpSet(new AuditChanges().Change(AuditSettingsFields.Ranges, new[] { "0.0.0.0" }, new[] { "192.0.2.0/24", "2001:db8::/32" }))),
        ["rules.initial"] = () => N(AuditWho.System, AuditEvents.RulesInitial(AuditSources.Defaults, "Europe/Amsterdam", 5)),
        ["rules.changed"] = () => N(Admin, AuditEvents.RulesChanged(new AuditChanges().Change(AuditSettingsFields.Capacity, 5, 6).Change(AuditSettingsFields.Opening, "08:30", "09:00")
            .Change(AuditSettingsFields.Breaks, new[] { "12:00-12:30" }, new string[0]).Change(AuditSettingsFields.Closed, new string[0], new[] { "2026-12-24", "2026-12-31" })
            .Change(AuditSettingsFields.Overrides, 2, 3))),
        ["rules.changed.overrides"] = () => N(Admin, AuditEvents.RulesChanged(new AuditChanges().Note(AuditSettingsFields.OverridesChanged, 3))),
        ["rules.changed.override-one"] = () => N(Admin, AuditEvents.RulesChanged(new AuditChanges().Change(AuditSettingsFields.LeadTime, 0, 30).Note(AuditSettingsFields.OverridesChanged, 1))),

        // ---- services and access
        ["service.created"] = () => N(Admin, AuditEvents.ServiceCreated(Service, true, new DateOnly(2026, 11, 1), null)),
        ["service.changed"] = () => N(Admin, AuditEvents.ServiceChanged(Service, false, null, new DateOnly(2027, 3, 31))),
        ["service.copied"] = () => N(Admin, AuditEvents.ServiceCopied("Laptop vervangen (kopie) (2022)", false, null, null, "Laptop vervangen", 4)),
        ["service.texts-changed"] = () => N(Admin, AuditEvents.ServiceTextsChanged(Service, new[] { AuditServiceTexts.Instructions, AuditServiceTexts.AppointmentText })),
        ["service.archived.one"] = () => N(Admin, AuditEvents.ServiceArchived(Service, 1)),
        ["service.archived.many"] = () => N(Admin, AuditEvents.ServiceArchived(Service, 4)),
        ["service.restored"] = () => N(Admin, AuditEvents.ServiceRestored(Service)),
        ["service.deleted"] = () => N(Admin, AuditEvents.ServiceDeleted(Service, new ServiceDeleteCounts(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12))),
        ["service.order-changed"] = () => N(Admin, AuditEvents.ServiceOrderChanged(new[] { 3, 1, 2 })),
        ["service.access-changed"] = () => N(Admin, AuditEvents.ServiceAccessChanged(Service, new List<ServiceAccessRule>(), false, SampleRules(), true)),
        ["service.asset-types-changed"] = () => N(Admin, AuditEvents.ServiceAssetTypesChanged(Service, new List<ServiceAssetType>(), false,
            new List<ServiceAssetType>
            {
                new() { SortOrder = 1, TemplateId = "00000000-0000-4000-8000-0000000000a1", TemplateName = "Laptop", PurchasedUntil = new DateOnly(2021, 12, 31) },
                new() { SortOrder = 2, TemplateId = "00000000-0000-4000-8000-0000000000a2", TemplateName = "Smartphone", PurchasedFrom = new DateOnly(2019, 1, 1), PurchasedUntil = new DateOnly(2021, 12, 31) }
            }, true)),
        ["access.undecided"] = () => N(AuditWho.System, AuditEvents.AccessUndecided(Service, false, new[] { "organization", "department" })),
        ["access.undecided.unavailable"] = () => N(AuditWho.System, AuditEvents.AccessUndecided(Service, true, new[] { "department" })),
        ["exception.added"] = () => N(Admin, AuditEvents.ExceptionAdded(Service, PersonalAccessKind.Allow, "jan.jansen", new DateOnly(2026, 12, 31))),
        ["exception.changed"] = () => N(Admin, AuditEvents.ExceptionChanged(Service, "jan@voorbeeld.nl", PersonalAccessKind.Allow, null, PersonalAccessKind.Deny, new DateOnly(2026, 12, 31))),
        ["exception.changed.remark"] = () => N(Admin, AuditEvents.ExceptionRemarkChanged(Service, "jan.jansen", PersonalAccessKind.Deny, null)),
        ["exception.deleted"] = () => N(Admin, AuditEvents.ExceptionDeleted(Service, PersonalAccessKind.Deny, "jan.jansen", null)),
        ["exception.expired"] = () => N(AuditWho.System, AuditEvents.ExceptionExpired(Service, PersonalAccessKind.Allow, "jan.jansen", new DateOnly(2026, 11, 8))),
        ["exception.linked"] = () => N(AuditWho.System, AuditEvents.ExceptionLinked(Service, PersonalAccessKind.Allow, "jan@voorbeeld.nl", null)),

        // ---- bookings, attendance, calendar
        ["booking.unregistered.one"] = () => N(AuditWho.System, AuditEvents.BookingUnregistered(new[] { Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e") })),
        ["booking.unregistered.many"] = () => N(AuditWho.System, AuditEvents.BookingUnregistered(new[] { Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e"), Guid.Parse("8a2f3e4d-5c6b-4a79-9889-7a6b5c4d3e2f") })),
        ["attendance.set"] = () => N(Admin, AuditEvents.AttendanceSet(Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e"), ReservationStatus.Booked, ReservationStatus.NoShow)),
        ["attendance.all.one"] = () => N(Admin, AuditEvents.AttendanceAll(new[] { Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e") })),
        ["attendance.all.many"] = () => N(Admin, AuditEvents.AttendanceAll(new[] { Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e"), Guid.Parse("8a2f3e4d-5c6b-4a79-9889-7a6b5c4d3e2f") })),
        ["calendar.settings-changed"] = () => N(Admin, AuditEvents.CalendarSettingsChanged(new AuditChanges().Change(AuditMailFields.CalendarEnabled, false, true)
            .Change(AuditMailFields.CalendarUrl, "", "https://mail.voorbeeld.nl/EWS/Exchange.asmx").Change(AuditMailFields.CalendarKerberos, true, false)
            .Change(AuditMailFields.CalendarDomains, new[] { "voorbeeld.nl" }, new[] { "voorbeeld.nl", "example.nl" })
            .Change(AuditMailFields.CalendarLocation, "Servicedesk", "Balie").Change(AuditMailFields.CalendarAppUrl, "", "https://deskslot.voorbeeld.nl/")
            .Note(AuditMailFields.CalendarAppointmentText).Note(AuditMailFields.CalendarPending, 3))),
        ["calendar.settings-changed.switched-off"] = () => N(Admin, AuditEvents.CalendarSettingsChanged(new AuditChanges()
            .Change(AuditMailFields.CalendarMailbox, "balie@voorbeeld.nl", "servicedesk@voorbeeld.nl").Change(AuditMailFields.CalendarKind, "Ews", "Ews2")
            .Change(AuditMailFields.CalendarCategory, "", "DeskSlot").Change(AuditMailFields.CalendarDevDomain, "", "voorbeeld.nl")
            .Note(AuditMailFields.CalendarSwitchedOff).Note(AuditMailFields.CalendarPending, 1))),
        ["calendar.tested.ok"] = () => N(Admin, AuditEvents.CalendarTestOk(false, false)),
        ["calendar.mail-per-minute-changed"] = () => N(Admin, AuditEvents.MailPerMinuteChanged(30, 29)),
        ["calendar.tested.ok-notes"] = () => N(Admin, AuditEvents.CalendarTestOk(true, true)),
        ["calendar.tested.failed"] = () => N(Admin, AuditEvents.CalendarTestFailed(ConnectionTestTexts.StepKerberos, "KerberosNoTicket", false)),
        ["calendar.tested.no-mailbox"] = () => N(Admin, AuditEvents.CalendarTestFailed(ConnectionTestTexts.StepMailbox, AuditTexts.NoMailboxCode, true)),
        // New keys, no old Dutch form; the expected text is what the screen shows from now on.
        ["topdesk.settings-changed"] = () => N(Admin, AuditEvents.TopdeskSettingsChanged(new AuditChanges()
            .Set(AuditTopdeskFields.Address, "https://topdesk.voorbeeld.nl", "https://andere.voorbeeld.nl").Set(AuditTopdeskFields.LoginName, "", "api-deskslot").Note(AuditTopdeskFields.PasswordWiped).Note(AuditTopdeskFields.FilterOff))),
        ["topdesk.password-changed"] = () => N(Admin, AuditEvents.TopdeskPasswordChanged()),
        ["topdesk.password-cleared"] = () => N(Admin, AuditEvents.TopdeskPasswordCleared()),
        ["topdesk.tested.ok"] = () => N(Admin, AuditEvents.TopdeskTestOk("https://topdesk.voorbeeld.nl")),
        ["topdesk.tested.failed"] = () => N(Admin, AuditEvents.TopdeskTestFailed(TopdeskTexts.StepLogin, "http-401")),
        ["topdesk.tested.no-password"] = () => N(Admin, AuditEvents.TopdeskTestFailed(TopdeskTexts.StepAddress, "no-password")),
        ["topdesk.tested.forbidden-g"] = () => N(Admin, AuditEvents.TopdeskTestFailed(TopdeskTexts.StepTemplates, "http-403")),
        ["topdesk.tested.timeout"] = () => N(Admin, AuditEvents.TopdeskTestFailed(TopdeskTexts.StepTemplates, "timeout")),
        ["topdesk.tested.chain"] = () => N(Admin, AuditEvents.TopdeskTestFailed(TopdeskTexts.StepCertificate, "PartialChain")),
        ["topdesk.tested.http-500"] = () => N(Admin, AuditEvents.TopdeskTestFailed(TopdeskTexts.StepPersons, "http-500")),
        ["topdesk.tested.unknown-code"] = () => N(Admin, AuditEvents.TopdeskTestFailed(TopdeskTexts.StepLogin, "nieuwe-code")),
        ["topdesk.filter-changed"] = () => N(Admin, AuditEvents.TopdeskFilterChanged(new AuditChanges()
            .Set(AuditTopdeskFields.FilterEnabled, false, true).Set(AuditTopdeskFields.DateField, "purchase-date", "aanschafdatum").Set(AuditTopdeskFields.YearFallback, true, false))),
        ["topdesk.user-tested"] = () => N(Admin, AuditEvents.TopdeskUserTested("jan.voorbeeld")),
        ["topdesk.filter-changed.fields"] = () => N(Admin, AuditEvents.TopdeskFilterChanged(new AuditChanges()
            .Set(AuditTopdeskFields.OrganizationField, "", "department").Set(AuditTopdeskFields.DepartmentField, "", "personExtraFieldB"))),
        // ---- the invitation campaign
        ["campaign.created"] = () => N(Admin, AuditEvents.CampaignCreated("Laptops 2022")),
        ["campaign.changed"] = () => N(Admin, AuditEvents.CampaignChanged("Laptops 2022", new AuditChanges()
            .Set(AuditCampaignFields.PerSendDay, 100, 150).Set(AuditCampaignFields.Deadline, "2027-02-26", "2027-03-05"))),
        ["campaign.deleted"] = () => N(Admin, AuditEvents.CampaignDeleted("Laptops 2022")),
        ["campaign.previewed"] = () => N(Admin, AuditEvents.CampaignPreviewed("Laptops 2022", 6659, 412, 37)),
        // sending a campaign
        ["campaign.started"] = () => N(Admin, AuditEvents.CampaignStarted("Laptops 2022", 6659, 410)),
        ["campaign.started.one-participant"] = () => N(Admin, AuditEvents.CampaignStarted("Laptops 2022", 6659, 1)),
        ["campaign.started.one-each"] = () => N(Admin, AuditEvents.CampaignStarted("Laptops 2022", 1, 1)),
        ["campaign.started.one-person"] = () => N(Admin, AuditEvents.CampaignStarted("Laptops 2022", 1, 0)),
        ["campaign.paused"] = () => N(Admin, AuditEvents.CampaignPaused("Laptops 2022")),
        ["campaign.paused-send-as"] = () => N(AuditWho.System, AuditEvents.CampaignPausedSendAs("Laptops 2022")),
        ["campaign.resumed"] = () => N(Admin, AuditEvents.CampaignResumed("Laptops 2022")),
        ["campaign.ended"] = () => N(Admin, AuditEvents.CampaignEnded("Laptops 2022", false)),
        ["campaign.ended.by-self"] = () => N(AuditWho.System, AuditEvents.CampaignEnded("Laptops 2022", true)),
        ["campaign.day-sent"] = () => N(AuditWho.System, AuditEvents.CampaignDaySent("Laptops 2022", new DateOnly(2026, 12, 1), 95, 5, 1, 2)),
        ["campaign.test-sent"] = () => N(Admin, AuditEvents.CampaignTestSent("Laptops 2022", CampaignMailKind.Reminder)),
        ["campaign.test-failed"] = () => N(Admin, AuditEvents.CampaignTestFailed("Laptops 2022", CampaignMailKind.Invitation, "ErrorServerBusy", "Exchange is druk")),
        ["campaign.new-searched"] = () => N(Admin, AuditEvents.CampaignNewSearched("Laptops 2022", 6659, 12, 3)),
        ["campaign.people-added"] = () => N(Admin, AuditEvents.CampaignPeopleAdded("Laptops 2022", 6659, 11, 3)),
        ["campaign.people-exported"] = () => N(Admin, AuditEvents.CampaignPeopleExported("Laptops 2022", "NoResponse", true, 42, "xlsx")),
        ["campaign.people-exported.one"] = () => N(Admin, AuditEvents.CampaignPeopleExported("Laptops 2022", null, false, 1, "csv")),
        ["campaign.changed.texts"] = () => N(Admin, AuditEvents.CampaignChanged("Laptops 2022", new AuditChanges()
            .Set(AuditCampaignFields.Prefix, "[DeskSlot] ", "").Change(AuditCampaignFields.InvitationText, "", ""))),
        ["calendar.retried"] = () => N(Admin, AuditEvents.CalendarRetried(Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e"), "ErrorServerBusy")),

        // ---- mails
        ["reminder.run"] = () => N(AuditWho.System, AuditEvents.ReminderRun(12, 1, 2)),
        ["reminder.retried"] = () => N(Admin, AuditEvents.ReminderRetried("ErrorServerBusy")),
        ["reminder.test-sent"] = () => N(Admin, AuditEvents.ReminderTestSent(Service)),
        ["reminder.test-failed"] = () => N(Admin, AuditEvents.ReminderTestFailed(Service, "ErrorSendAsDenied", ReminderTexts.SendAsDenied)),
        ["reminder.settings-changed"] = () => N(Admin, AuditEvents.ReminderSettingsChanged(new AuditChanges().Change(AuditMailFields.ReminderEnabled, false, true)
            .Change(AuditMailFields.ReminderTime, "09:00", "08:30").Change(AuditMailFields.ReminderPerMinute, 30, 20)
            .Change(AuditMailFields.ReminderPrefix, "[DeskSlot] ", "").Note(AuditMailFields.ReminderText))),
        ["invitation.text-changed"] = () => N(Admin, AuditEvents.InvitationTextChanged()),
        ["invitation.requested"] = () => N(Admin, AuditEvents.InvitationRequested(Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e"))),
        ["invitation.retried"] = () => N(Admin, AuditEvents.InvitationRetried(Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e"))),
        ["invitation.sent"] = () => N(AuditWho.System, AuditEvents.InvitationSent(Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e"))),
        ["invitation.failed"] = () => N(AuditWho.System, AuditEvents.InvitationFailed(Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e"), "ErrorSendAsDenied")),
        ["invitation.skipped"] = () => N(AuditWho.System, AuditEvents.InvitationSkipped(Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e"), InvitationTexts.SkippedNoAddress)),
        ["auditlog.exported"] = () => N(Admin, AuditEvents.AuditLogExported(new DateOnly(2026, 10, 14), new DateOnly(2026, 11, 12), ["lokale login"], true, false, 12, "csv")),
        ["auditlog.exported.all"] = () => N(Admin, AuditEvents.AuditLogExported(null, null, null, false, true, 1, "xlsx")),
        // ---- cancelling by the desk (new kinds, the texts are the requirement of this branch)
        ["desk-cancel.cancelled.one"] = () => N(Admin, AuditEvents.DeskCancelled(new[] { Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e") }, AuditCancelMail.Pending)),
        ["desk-cancel.cancelled.many"] = () => N(Admin, AuditEvents.DeskCancelled(new[] { Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e"), Guid.Parse("1a2b3c4d-5e6f-4a7b-8c9d-0e1f2a3b4c5d") }, AuditCancelMail.Off)),
        ["desk-cancel.cancelled.not-configured"] = () => N(Admin, AuditEvents.DeskCancelled(new[] { Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e") }, AuditCancelMail.NotConfigured)),
        ["desk-cancel.mail-sent"] = () => N(AuditWho.System, AuditEvents.DeskCancelMailSent(Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e"))),
        ["desk-cancel.mail-failed"] = () => N(AuditWho.System, AuditEvents.DeskCancelMailFailed(Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e"), "ErrorSendAsDenied")),
        ["desk-cancel.mail-skipped"] = () => N(AuditWho.System, AuditEvents.DeskCancelMailSkipped(Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e"), CancellationTexts.SkippedDomain)),
        ["desk-cancel.mail-retried"] = () => N(Admin, AuditEvents.DeskCancelMailRetried(Guid.Parse("7f1e2d3c-4b5a-4968-8778-695a4b3c2d1e"))),
        ["desk-cancel.settings-changed"] = () => N(Admin, AuditEvents.DeskCancelSettingsChanged(new AuditChanges().Change(AuditCancelFields.Enabled, true, false).Note(AuditCancelFields.Text))),
        ["dayreport.settings-changed"] = () => N(Admin, AuditEvents.DayReportSettingsChanged(new AuditChanges().Change(AuditMailFields.DayReportEnabled, false, true)
            .Change(AuditMailFields.DayReportRecipients, 1, 2).Change(AuditMailFields.DayReportTime, "16:00", "15:30")
            .Change(AuditMailFields.DayReportFor, DayReportTarget.NextWorkday, DayReportTarget.Today)
            .Note(AuditMailFields.DayReportSubject).Note(AuditMailFields.DayReportText))),
        ["dayreport.settings-changed.recipients"] = () => N(Admin, AuditEvents.DayReportSettingsChanged(new AuditChanges().Note(AuditMailFields.DayReportRecipientsChanged, 2))),
        ["dayreport.sent.one"] = () => N(AuditWho.System, AuditEvents.DayReportSent(new DateOnly(2026, 11, 10), 1)),
        ["dayreport.sent.many"] = () => N(AuditWho.System, AuditEvents.DayReportSent(new DateOnly(2026, 11, 10), 3)),
        ["dayreport.failed"] = () => N(AuditWho.System, AuditEvents.DayReportFailed(new DateOnly(2026, 11, 10), 3, "ErrorSendAsDenied", ReminderTexts.SendAsDenied)),
        ["dayreport.skipped"] = () => N(AuditWho.System, AuditEvents.DayReportSkipped(new DateOnly(2026, 11, 10), 1, DayReportMailTexts.SkippedClosed)),
        ["dayreport.now-sent"] = () => N(Admin, AuditEvents.DayReportNowSent(new DateOnly(2026, 11, 10))),
        ["dayreport.now-failed"] = () => N(Admin, AuditEvents.DayReportNowFailed(new DateOnly(2026, 11, 10), "Timeout", MailFailure.Explain("Timeout"))),
        ["dayreport.draft-left"] = () => N(AuditWho.System, AuditEvents.DayReportDraftLeft(new DateOnly(2026, 11, 10), "Timeout")),
        ["dayreport.drafts-cleaned.one"] = () => N(AuditWho.System, AuditEvents.DayReportDraftsCleaned(1)),
        ["dayreport.drafts-cleaned.many"] = () => N(AuditWho.System, AuditEvents.DayReportDraftsCleaned(3)),
        // The alerts by e-mail; never an address.
        ["alert.settings-changed"] = () => N(Admin, AuditEvents.AlertSettingsChanged(new AuditChanges().Change(AuditAlertFields.Enabled, false, true)
            .Change(AuditAlertFields.Recipients, 0, 2).Change(AuditAlertFields.Kind(1008), true, false))),
        ["alert.settings-changed.recipients"] = () => N(Admin, AuditEvents.AlertSettingsChanged(new AuditChanges().Note(AuditAlertFields.RecipientsChanged, 2))),
        ["alert.sent"] = () => N(AuditWho.System, AuditEvents.AlertSent(1008, AlertPhase.Started, 2)),
        ["alert.sent.recovered"] = () => N(AuditWho.System, AuditEvents.AlertSent(1008, AlertPhase.Recovered, 1)),
        ["alert.failed"] = () => N(AuditWho.System, AuditEvents.AlertFailed(1008, AlertPhase.Repeated, 2, "Timeout", MailFailure.Explain("Timeout"))),
        ["alert.test-sent"] = () => N(Admin, AuditEvents.AlertTestSent(1)),
        ["alert.test-failed"] = () => N(Admin, AuditEvents.AlertTestFailed(2, "ErrorSendAsDenied", MailFailure.Explain("ErrorSendAsDenied"))),

        // ---- reports, export, maintenance and the rest
        ["report.day.one"] = () => N(Admin, AuditEvents.ReportDay(new DateOnly(2026, 11, 10), null, 1)),
        ["report.day.many"] = () => N(Admin, AuditEvents.ReportDay(new DateOnly(2026, 11, 10), new[] { Service, "Telefoon vervangen" }, 14)),
        ["report.period.one"] = () => N(Admin, AuditEvents.ReportPeriod(AuditReports.Week, new DateOnly(2026, 11, 9), new DateOnly(2026, 11, 13), 1)),
        ["report.period.many"] = () => N(Admin, AuditEvents.ReportPeriod(AuditReports.NoShow, new DateOnly(2026, 10, 10), new DateOnly(2026, 11, 9), 8)),
        ["report.period.progress"] = () => N(Admin, AuditEvents.ReportPeriod(AuditReports.Progress, new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 31), 4)),
        ["report.period.conflicts"] = () => N(Admin, AuditEvents.ReportPeriod(AuditReports.Conflicts, new DateOnly(2026, 11, 9), new DateOnly(2026, 11, 9), 0)),
        ["bookings.exported"] = () => N(Admin, AuditEvents.BookingsExported(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), new[] { Service },
            new[] { ReservationStatus.Booked, ReservationStatus.NoShow }, true, 25, "xlsx")),
        ["bookings.exported.one"] = () => N(Admin, AuditEvents.BookingsExported(null, null, null, null, false, 1, "csv")),
        ["backup.made"] = () => N(AuditWho.System, AuditEvents.BackupMade("app-daily-20261109-013000.db", 0, false, 0)),
        ["backup.made.cleanup"] = () => N(Admin, AuditEvents.BackupMade("app-daily-20261109-013000.db", 0, true, 0)),
        ["backup.made.many"] = () => N(Admin, AuditEvents.BackupMade("app-daily-20261109-013000.db", 2, false, 0)),
        ["backup.made.one"] = () => N(Admin, AuditEvents.BackupMade("app-daily-20261109-013000.db", 1, false, 0)),
        ["backup.failed"] = () => N(AuditWho.System, AuditEvents.BackupFailed(string.Format(BackupTexts.NoDatabase, "C:\\DeskSlot\\app\\data\\app.db"), 4)),
        ["backup.settings-changed"] = () => N(Admin, AuditEvents.BackupSettingsChanged(new AuditChanges().Change(AuditMaintenanceFields.BackupEnabled, false, true)
            .Change(AuditMaintenanceFields.BackupTime, "01:30", "02:15").Change(AuditMaintenanceFields.BackupDaily, 14, 21).Change(AuditMaintenanceFields.BackupCopies, 30, 60))),
        ["retention.done"] = () => N(AuditWho.System, AuditEvents.RetentionRun(true, new RetentionCounts { Reservations = 10, MarkedUnregistered = 2, Holds = 3, CalendarRows = 4, CalendarPending = 1, People = 5, Users = 6, AuditLines = 7, CampaignPeople = 8 },
            new RetentionOptions { Months = 12, AuditMonths = 24 })),
        ["retention.failed"] = () => N(Admin, AuditEvents.RetentionRun(false, new RetentionCounts(), new RetentionOptions { Months = 12, AuditMonths = 12 })),
        ["retention.settings-changed"] = () => N(Admin, AuditEvents.RetentionSettingsChanged(new AuditChanges().Change(AuditMaintenanceFields.RetentionEnabled, false, true)
            .Change(AuditMaintenanceFields.RetentionTime, "02:30", "03:00").Change(AuditMaintenanceFields.RetentionMonths, 12, 24).Change(AuditMaintenanceFields.RetentionAuditMonths, 12, 6)
            .Change(AuditMaintenanceFields.RetentionCampaignMonths, 3, 6))),
        ["announcement.changed"] = () => N(Admin, AuditEvents.AnnouncementChanged(AnnouncementRules.Changes(
            new AnnouncementOptions(),
            new AnnouncementOptions { Enabled = true, Level = AnnouncementRules.Outage, Text = "De balie is gesloten.\nMorgen weer open.", From = new DateOnly(2026, 11, 10), Until = new DateOnly(2026, 11, 12) }))),
        ["announcement.changed.off"] = () => N(Admin, AuditEvents.AnnouncementChanged(AnnouncementRules.Changes(
            new AnnouncementOptions { Enabled = true, Level = AnnouncementRules.Warning, Text = "Let op", Until = new DateOnly(2026, 11, 12) },
            new AnnouncementOptions { Enabled = false, Level = AnnouncementRules.Info, Text = "Let op" }))),
        ["logo.added"] = () => N(Admin, AuditEvents.LogoSaved(false, LogoType.Png, 12, 400, 120)),
        ["logo.replaced"] = () => N(Admin, AuditEvents.LogoSaved(true, LogoType.Jpeg, 1, 16, 16)),
        ["logo.removed"] = () => N(Admin, AuditEvents.LogoRemoved()),
        ["startpage.saved"] = () => N(Admin, AuditEvents.StartPageSaved(4, "Welkom bij de vervanging")),
        ["startpage.restored"] = () => N(Admin, AuditEvents.StartPageRestored(2, 5, "Welkom")),
        ["startpage.default"] = () => N(Admin, AuditEvents.StartPageStandard(6, "Afspraak maken")),
        ["who.unknown"] = () => N(AuditWho.Unknown, AuditEvents.ReportDay(new DateOnly(2026, 11, 10), null, 1)),
    };

    private static List<ServiceAccessRule> SampleRules() => new()
    {
        new ServiceAccessRule { Kind = AccessRuleKind.Allow, SortOrder = 1, Conditions = new List<ServiceAccessCondition>
        {
            new() { SortOrder = 1, Attribute = AccessAttributes.Organization, Operator = AccessOperator.Is, Values = new List<string> { "Voorbeeld Gemeente" } },
        } },
        new ServiceAccessRule { Kind = AccessRuleKind.Exclude, SortOrder = 2, Conditions = new List<ServiceAccessCondition>
        {
            new() { SortOrder = 1, Attribute = AccessAttributes.Department, Operator = AccessOperator.StartsWith, Values = new List<string> { "OD/TH" } },
        } },
    };

    public static TheoryData<string> Kinds => new(Cases.Keys);

    [Theory]
    [MemberData(nameof(Kinds))]
    public void The_tab_shows_the_same_text_as_before(string kind)
    {
        Assert.True(AuditDisplayExpected.Texts.TryGetValue(kind, out var expected), $"geen verwachte tekst voor {kind}");
        var shown = AuditView.Show(Cases[kind]());
        Assert.Equal(expected, (shown.Who, shown.Action, shown.Details));
    }

    [Fact]
    public void Every_expected_text_has_a_case() => Assert.Equal(AuditDisplayExpected.Texts.Keys.Order(), Cases.Keys.Order());
}
