using System.Globalization;

namespace DeskSlot.Core;

// The invitation campaign: a campaign as a concept and the preview (who would be
// invited, and why the others are not); starting, the participants and the sending
// (CampaignSending.cs).

/// <summary>Concept: settings only. Running: mails go out. Paused: by an admin or without Send As. Ended: no more mails.</summary>
public enum CampaignStatus { Concept = 0, Running = 1, Paused = 2, Ended = 3 }

/// <summary>One campaign (table Campaigns): only settings, no personal data.</summary>
public class Campaign
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public CampaignStatus Status { get; set; } = CampaignStatus.Concept;
    public DateOnly StartDate { get; set; }
    /// <summary>The last day of the campaign ({uiterlijk}): no invitations and no reminders after it (7).</summary>
    public DateOnly Deadline { get; set; }
    /// <summary>At most this many mails per send day, invitations and reminders together.</summary>
    public int PerSendDay { get; set; } = CampaignRules.DefaultPerSendDay;
    /// <summary>The days of the week to send on, as ISO numbers (1 = Monday … 5 = Friday), comma separated: "2,3,4".</summary>
    public string SendDays { get; set; } = CampaignRules.DefaultSendDays;
    /// <summary>The window of the day, "HH:mm" (always 24 hours).</summary>
    public string SendFrom { get; set; } = CampaignRules.DefaultSendFrom;
    public string SendUntil { get; set; } = CampaignRules.DefaultSendUntil;
    public int ReminderEveryDays { get; set; } = CampaignRules.DefaultReminderEveryDays;
    public int MaxReminders { get; set; } = CampaignRules.DefaultMaxReminders;
    public DateTime CreatedUtc { get; set; }
    public DateTime ModifiedUtc { get; set; }
    public List<CampaignService> Services { get; set; } = new();

    // ---- sending ----
    public DateTime? StartedUtc { get; set; }
    public DateTime? PausedUtc { get; set; }
    /// <summary>Why it is paused: a code of <see cref="CampaignPauseReasons"/> (an admin, or Send As missing).</summary>
    public string? PauseReason { get; set; }
    public DateTime? EndedUtc { get; set; }
    /// <summary>The day of the last audit line with the numbers of a send day (one line per campaign per day).</summary>
    public DateOnly? ReportedDate { get; set; }
    /// <summary>Before the subject of both mails (like the reminders; empty by default).</summary>
    public string SubjectPrefix { get; set; } = ReminderRules.DefaultPrefix;
    /// <summary>Plain text with placeholders; empty: the subject of the app.</summary>
    public string InvitationSubject { get; set; } = "";
    /// <summary>Cleaned HTML; empty: the text of the app.</summary>
    public string InvitationText { get; set; } = "";
    public string ReminderSubject { get; set; } = "";
    public string ReminderText { get; set; } = "";
}

/// <summary>A service of a campaign (table CampaignServices); a campaign has one or more, each with Soorten.</summary>
public class CampaignService
{
    public int CampaignId { get; set; }
    public int ServiceId { get; set; }
}

/// <summary>What the admin enters for a campaign (the API).</summary>
public sealed record CampaignInput(string Name, IReadOnlyList<int> ServiceIds, DateOnly? StartDate, DateOnly? Deadline, int PerSendDay,
    IReadOnlyList<int> SendDays, string SendFrom, string SendUntil, int ReminderEveryDays, int MaxReminders);

public static class CampaignRules
{
    public const int MaxNameLength = 80;
    public const int MaxServices = 20;
    public const int DefaultPerSendDay = 100;
    public const int MinPerSendDay = 1;
    public const int MaxPerSendDay = 2000;
    public const string DefaultSendDays = "2,3,4";
    public const string DefaultSendFrom = "09:00";
    public const string DefaultSendUntil = "11:00";
    public const int MinWindowMinutes = 30;
    public const int DefaultReminderEveryDays = 7;
    public const int MinReminderEveryDays = 1;
    public const int MaxReminderEveryDays = 30;
    public const int DefaultMaxReminders = 2;
    public const int MaxMaxReminders = 10;
    /// <summary>Below this a warning with a confirmation (8).</summary>
    public const int WarnBelowDays = 3;
    /// <summary>How far ahead the forecast looks for send days (two years is far beyond any campaign).</summary>
    public const int ForecastMaxDays = 730;

    /// <summary>The send days from the stored text; anything that is not 1 to 5 is left out.</summary>
    public static List<int> ParseDays(string? text) =>
        (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var d) ? d : 0)
            .Where(d => d is >= 1 and <= 5).Distinct().Order().ToList();

    public static string FormatDays(IEnumerable<int> days) =>
        string.Join(",", days.Where(d => d is >= 1 and <= 5).Distinct().Order().Select(d => d.ToString(CultureInfo.InvariantCulture)));

    /// <summary>A time "HH:mm" from 00:00 to 23:59, or null.</summary>
    public static TimeOnly? ParseTime(string? text) =>
        TimeOnly.TryParseExact(text ?? "", "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

    /// <summary>The name of the campaign: trimmed, without control characters.</summary>
    public static string CleanName(string? name) => new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();

    /// <param name="usable">The ids of the services that may be in a campaign: active and with Soorten.</param>
    /// <param name="inOther">The ids of the services in another campaign that runs or is paused (a service is in at most one).</param>
    public static List<string> Validate(CampaignInput c, DateOnly today, IReadOnlySet<int> usable, IReadOnlySet<int> inOther, bool startUnchanged)
    {
        var e = new List<string>();
        var name = CleanName(c.Name);
        if (name.Length == 0) e.Add(CampaignTexts.NameMissing);
        if (name.Length > MaxNameLength) e.Add(F(CampaignTexts.NameTooLong, MaxNameLength));
        var ids = c.ServiceIds.Distinct().ToList();
        if (ids.Count == 0) e.Add(CampaignTexts.ServicesMissing);
        if (ids.Count > MaxServices) e.Add(F(CampaignTexts.TooManyServices, MaxServices));
        if (ids.Any(id => !usable.Contains(id))) e.Add(CampaignTexts.ServiceNotUsable);
        if (ids.Any(inOther.Contains)) e.Add(CampaignTexts.ServiceInOther);
        if (c.StartDate is not { } start) e.Add(CampaignTexts.StartMissing);
        else if (start < today && !startUnchanged) e.Add(CampaignTexts.StartInPast);
        if (c.Deadline is not { } deadline) e.Add(CampaignTexts.DeadlineMissing);
        else if (c.StartDate is { } s && deadline < s) e.Add(CampaignTexts.DeadlineBeforeStart);
        if (c.PerSendDay is < MinPerSendDay or > MaxPerSendDay) e.Add(F(CampaignTexts.PerSendDayRange, MinPerSendDay, MaxPerSendDay));
        if (!c.SendDays.Any(d => d is >= 1 and <= 5)) e.Add(CampaignTexts.SendDaysMissing);
        var from = ParseTime(c.SendFrom);
        var until = ParseTime(c.SendUntil);
        if (from is null || until is null) e.Add(CampaignTexts.WindowInvalid);
        else if ((until.Value - from.Value).TotalMinutes < MinWindowMinutes || until <= from) e.Add(F(CampaignTexts.WindowTooShort, MinWindowMinutes));
        if (c.ReminderEveryDays is < MinReminderEveryDays or > MaxReminderEveryDays) e.Add(F(CampaignTexts.ReminderEveryRange, MinReminderEveryDays, MaxReminderEveryDays));
        if (c.MaxReminders is < 0 or > MaxMaxReminders) e.Add(F(CampaignTexts.MaxRemindersRange, MaxMaxReminders));
        return e;
    }

    /// <summary>A term below 3 days asks for a confirmation (people then get a mail almost every day).</summary>
    public static bool NeedsTermConfirmation(int reminderEveryDays) => reminderEveryDays < WarnBelowDays;

    /// <summary>
    /// An ended campaign may be deleted with its participants and
    /// mails, earlier than the retention; never one that runs or is paused. A concept has its own, simple delete.
    /// </summary>
    public static bool MayDeleteEnded(CampaignStatus status) => status == CampaignStatus.Ended;

    /// <summary>The typed confirmation: exactly the name (case-sensitive, spaces at the ends ignored), as for a service.</summary>
    public static bool NameConfirmed(string? typed, string name) => string.Equals((typed ?? "").Trim(), name.Trim(), StringComparison.Ordinal);

    /// <summary>
    /// The forecast of the invitations alone (without reminders): the send days from the start (or today), on the chosen
    /// days of the week that are open days of the desk (the same rule as booking), N per day. Null days: none needed.
    /// </summary>
    public static (int Days, DateOnly? Last) Forecast(int invitations, DateOnly start, DateOnly today, IReadOnlyCollection<int> sendDays, int perDay, IReadOnlySet<DateOnly> closedDates)
    {
        if (invitations <= 0 || perDay <= 0 || sendDays.Count == 0) return (0, null);
        var needed = (invitations + perDay - 1) / perDay;
        var day = start > today ? start : today;
        var count = 0;
        for (var i = 0; i < ForecastMaxDays; i++, day = day.AddDays(1))
        {
            var iso = day.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)day.DayOfWeek;
            if (!sendDays.Contains(iso) || !SlotGenerator.IsOpenDay(day, closedDates)) continue;
            if (++count == needed) return (needed, day);
        }
        return (needed, null);
    }

    private static string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);
}

// ---------------- the population from TOPdesk ----------------

/// <summary>A person from TOPdesk (not archived), with the two fields the admin chose for organisation and department.</summary>
public sealed record PopulationPerson(string Id, string Username, string Email, string FirstName, string Name, string? Organization, string? Department);

/// <summary>
/// An asset of a template of the services, with the persons it is assigned to (only persons; not locations).
/// <paramref name="PersonIds"/>: the persons that are not archived; <paramref name="ArchivedPersons"/>: how many were;
/// <paramref name="Locations"/>: the links to a location (such an asset belongs to nobody and does not count).
/// <paramref name="ExcessLinks"/>: numberOfExcessLinks &gt; 0 (probably not all links were given; counted apart, a safety net).
/// </summary>
public sealed record PopulationAsset(string Name, string TemplateId, DateTime? PurchasedUtc, IReadOnlyList<string> PersonIds, int ArchivedPersons, int Locations, bool ExcessLinks);

/// <param name="TemplateIds">The templates of all open services with Soorten (the most specific tile needs all of them).</param>
/// <param name="OrganizationField">The person field for the organisation (tab Filter), empty: not asked.</param>
public sealed record PopulationQuery(IReadOnlyCollection<string> TemplateIds, string DateField, string OrganizationField, string DepartmentField);

/// <param name="Code">When not Ok: a fixed code (such as "timeout", "http-401", "paging"), never a text of TOPdesk.</param>
public sealed record PopulationRead(bool Ok, string? Code, IReadOnlyList<PopulationPerson> Persons, IReadOnlyList<PopulationAsset> Assets)
{
    public static PopulationRead Failed(string code) => new(false, code, Array.Empty<PopulationPerson>(), Array.Empty<PopulationAsset>());
}

/// <summary>
/// All persons and all assets of some templates at once, without TOPdesk types. The real implementation
/// reads the TOPdesk REST API in pages (TopdeskClient); Development and the tests have a made-up one.
/// </summary>
public interface IAssetPopulation
{
    /// <param name="progress">The number of pages read so far (for the progress line on the screen).</param>
    Task<PopulationRead> ReadAsync(PopulationQuery query, IProgress<int>? progress, CancellationToken ct);

    /// <summary>
    /// The check just before a mail (3): only the persons with this user name (at most two, enough to
    /// see "more than one") and their assets of the templates, in the same shape, so the selection gives the same
    /// answer for one person. This default reads everything (the made-up TOPdesk, tests); TopdeskClient asks two calls.
    /// </summary>
    async Task<PopulationRead> ReadPersonAsync(string username, PopulationQuery query, CancellationToken ct)
    {
        var all = await ReadAsync(query, null, ct);
        if (!all.Ok) return all;
        var persons = all.Persons.Where(p => string.Equals(p.Username, username, StringComparison.OrdinalIgnoreCase)).ToList();
        var ids = persons.Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new PopulationRead(true, null, persons, all.Assets.Where(a => a.PersonIds.Any(ids.Contains)).ToList());
    }
}

// ---------------- the selection ----------------

/// <summary>
/// Why a person read from TOPdesk is (not) invited; a fixed code, the text in <see cref="CampaignTexts"/>. Every person
/// read has exactly one: NoAssetOfTypes for a person without an asset of the Soorten.
/// </summary>
public enum CampaignReason
{
    Invited, MoreSpecific, NoFittingAsset, RunningAppointment, NoAccess, AccessUndetermined, Blocked,
    NoAddress, AddressNotAllowed, InvalidUsername, NotUnique, NoAssetOfTypes
}

/// <summary>
/// The oldest asset of a Soort of a person who is not invited, to show why. Date and FromYear
/// as for the tiles (<see cref="AssetMatch.DateOf"/>); no date: the asset does not count for the tiles.
/// </summary>
public sealed record ShownAsset(string TemplateName, string Name, DateOnly? Date, bool FromYear);

/// <summary>A user of the app as the selection needs it (from Users).</summary>
public sealed record KnownUser(string Id, string? Username, string Email, string Organization, string Department, bool Blocked);

/// <summary>Everything the selection needs, read once.</summary>
/// <param name="OpenServices">The services that are open now, in the order of the tiles.</param>
/// <param name="RunningByUser">Per internal user id the services with a running appointment (Booked, not ended).</param>
/// <param name="FieldsSet">Whether the organisation or department field is chosen on the tab Filter.</param>
public sealed record SelectionContext(
    IReadOnlyList<Service> OpenServices, IReadOnlyList<ServiceAccessRule> Rules, IReadOnlyList<ServiceAssetType> Types,
    IReadOnlyList<PersonalAccess> Personal, IReadOnlyDictionary<string, IReadOnlySet<int>> RunningByUser,
    IReadOnlyList<KnownUser> Users, IReadOnlyCollection<string> AllowedOrganizations, string Separator,
    IReadOnlySet<int> CampaignServices, IReadOnlyCollection<string> AllowedDomains, TimeZoneInfo Zone, bool YearFallback, DateOnly Today, bool FieldsSet);

/// <summary>One person in the preview. ServiceId: the service of the invitation (only for Invited).</summary>
/// Owned: for a reason of <see cref="CampaignSelection.ShowsOwnAssets"/> the oldest asset per Soort, otherwise null.
public sealed record CampaignCandidate(string PersonId, string Name, string Username, string Email, CampaignReason Reason,
    int? ServiceId, IReadOnlyList<MatchedAsset> Assets, bool KnownUser, IReadOnlyList<ShownAsset>? Owned = null);

/// <summary>A known user for whom TOPdesk gives another organisation or department than the provider at the last sign-in.</summary>
public sealed record AttributeDifference(string Name, string Username, string AppOrganization, string TopdeskOrganization, string AppDepartment, string TopdeskDepartment);

/// <param name="AssetsOnlyLocation">Assets without any person (at a location, or linked to nothing): information, no reason.</param>
/// <param name="AssetsWithoutActivePerson">Assets whose persons are all archived or not known as an active person.</param>
/// <param name="PersonsWithAssets">The persons read with at least one asset of the Soorten.</param>
public sealed record CampaignSelectionResult(int PersonsRead, int PersonsWithAssets, int AssetsRead, IReadOnlyList<CampaignCandidate> Candidates,
    int AssetsOnlyLocation, int AssetsWithoutActivePerson, int AssetsWithExcessLinks, IReadOnlyList<AttributeDifference> Differences);

/// <summary>
/// The selection of a campaign: for every person with an asset of the Soorten the same decision as the
/// tiles (<see cref="TileDecision"/>), with the attributes of the app for a known user and those of TOPdesk for a person
/// who never signed in. Without a database: the context is read once.
/// </summary>
public static class CampaignSelection
{
    public static CampaignSelectionResult Select(SelectionContext c, IReadOnlyList<PopulationPerson> persons, IReadOnlyList<PopulationAsset> assets)
    {
        var personsById = persons.GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var templateIds = c.Types.Select(t => t.TemplateId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var assetsByPerson = new Dictionary<string, List<AssetItem>>(StringComparer.OrdinalIgnoreCase);
        int onlyLocation = 0, withoutPerson = 0, excess = 0;
        foreach (var a in assets)
        {
            if (!templateIds.Contains(a.TemplateId)) continue;
            if (a.ExcessLinks) excess++;
            // An asset only at a location is common and is not a reason (it belongs to nobody).
            if (a.PersonIds.Count == 0 && a.ArchivedPersons == 0) { onlyLocation++; continue; }
            var active = a.PersonIds.Where(personsById.ContainsKey).ToList();
            if (active.Count == 0) { withoutPerson++; continue; }
            foreach (var id in active)
            {
                if (!assetsByPerson.TryGetValue(id, out var list)) assetsByPerson[id] = list = new();
                list.Add(new AssetItem(a.Name, a.TemplateId, a.PurchasedUtc));
            }
        }

        var usernameCount = persons.Where(p => p.Username.Length > 0)
            .GroupBy(p => p.Username, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var usersByName = c.Users.Where(u => !string.IsNullOrEmpty(u.Username))
            .GroupBy(u => u.Username!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var tilesOrder = c.OpenServices.Select((s, i) => (s.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var typesOf = c.Types.GroupBy(t => t.ServiceId).ToDictionary(g => g.Key, g => g.OrderBy(t => t.SortOrder).ToList());

        var templates = c.Types.GroupBy(t => t.TemplateId, StringComparer.OrdinalIgnoreCase).Select(g => (Id: g.Key, Name: g.First().TemplateName)).ToList();
        var candidates = new List<CampaignCandidate>();
        var differences = new List<AttributeDifference>();
        foreach (var (personId, own) in assetsByPerson)
        {
            var p = personsById[personId];
            CampaignCandidate Out(CampaignReason r, int? service = null, IReadOnlyList<MatchedAsset>? matched = null, bool known = false) =>
                new(p.Id, p.Name, p.Username, p.Email, r, service, matched ?? Array.Empty<MatchedAsset>(), known,
                    ShowsOwnAssets(r) ? OwnedOf(templates, own, c.Zone, c.YearFallback) : null);

            if (!TopdeskRules.IsLookupName(p.Username)) { candidates.Add(Out(CampaignReason.InvalidUsername)); continue; }
            var sameName = usersByName.TryGetValue(p.Username, out var u) ? u : new List<KnownUser>();
            if (usernameCount[p.Username] > 1 || sameName.Count > 1) { candidates.Add(Out(CampaignReason.NotUnique)); continue; }
            var user = sameName.FirstOrDefault();
            if (user is { Blocked: true }) { candidates.Add(Out(CampaignReason.Blocked, known: true)); continue; }

            if (user is not null && c.FieldsSet && Differs(user, p))
                differences.Add(new(p.Name, p.Username, user.Organization, p.Organization ?? "", user.Department, p.Department ?? ""));

            var organization = user is not null ? user.Organization : p.Organization ?? "";
            var department = user is not null ? user.Department : p.Department ?? "";
            var email = (user is not null && user.Email.Length > 0 ? user.Email : p.Email).Trim();
            var values = new Dictionary<string, AttributeValue>
            {
                [AccessAttributes.Organization] = AttributeValue.Of(organization),
                [AccessAttributes.Department] = AttributeValue.Of(department)
            };
            var active = c.OpenServices.ToDictionary(s => s.Id, s => ActiveException(c.Personal, s.Id, user?.Id, email, c.Today));
            var access = TileDecision.Access(c.OpenServices, c.Rules, active, values, c.Separator);
            // The list of allowed organisations keeps a user out of the whole app.
            var outsideOrganisations = c.AllowedOrganizations.Count > 0 && !AccessRules.IsOrganizationAllowed(c.AllowedOrganizations, organization);
            var running = user is not null && c.RunningByUser.TryGetValue(user.Id, out var r) ? r : new HashSet<int>();
            var shown = c.OpenServices.Where(s => TileDecision.IsShown(s, access[s.Id])).Select(s => (s, access[s.Id])).ToList();
            var (kept, _) = TileDecision.Filter(shown, c.Types, own, running, c.Zone, c.YearFallback);

            // The service of the invitation: a kept tile of the campaign that fits by its assets; the most Soorten wins
            // (a combined service also kept with "Ook tonen als een gecombineerde dienst past"), then the order of the tiles.
            var invite = kept.Where(k => c.CampaignServices.Contains(k.Service.Id) && k.Assets.Count > 0)
                .OrderByDescending(k => typesOf.TryGetValue(k.Service.Id, out var t) ? t.Count : 0).ThenBy(k => tilesOrder[k.Service.Id]).FirstOrDefault();
            var known = user is not null;
            if (invite is null)
            {
                candidates.Add(Out(WhyNot(c, own, access, running, typesOf), known: known));
                continue;
            }
            if (outsideOrganisations || !invite.Access.Allowed)
            {
                candidates.Add(Out(!outsideOrganisations && invite.Access.Reason == AccessReason.Undecided ? CampaignReason.AccessUndetermined : CampaignReason.NoAccess, known: known));
                continue;
            }
            if (running.Contains(invite.Service.Id)) { candidates.Add(Out(CampaignReason.RunningAppointment, known: known)); continue; }
            if (!AddressRules.IsLookupAddress(email)) { candidates.Add(Out(CampaignReason.NoAddress, known: known)); continue; }
            if (!CalendarOptionsRules.IsAllowedRecipient(email, c.AllowedDomains)) { candidates.Add(Out(CampaignReason.AddressNotAllowed, known: known)); continue; }
            candidates.Add(new(p.Id, p.Name, p.Username, email, CampaignReason.Invited, invite.Service.Id, invite.Assets, known));
        }
        // Every person read has exactly one outcome: also the persons without an asset of the Soorten.
        foreach (var p in personsById.Values)
            if (!assetsByPerson.ContainsKey(p.Id))
                candidates.Add(new(p.Id, p.Name, p.Username, p.Email, CampaignReason.NoAssetOfTypes, null, Array.Empty<MatchedAsset>(), false));
        var ordered = candidates.OrderBy(x => x.Reason).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        return new(personsById.Count, assetsByPerson.Count, assets.Count, ordered, onlyLocation, withoutPerson, excess,
            differences.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList());
    }

    /// <summary>The reasons for which the preview shows the oldest asset per Soort, so a manager sees why.</summary>
    public static bool ShowsOwnAssets(CampaignReason r) => r is CampaignReason.NoFittingAsset or CampaignReason.MoreSpecific
        or CampaignReason.RunningAppointment or CampaignReason.NoAccess or CampaignReason.AccessUndetermined;

    /// <summary>Per Soort the person has, the oldest asset by the rule of the tiles (<see cref="AssetMatch.Oldest"/>).</summary>
    private static IReadOnlyList<ShownAsset> OwnedOf(IReadOnlyList<(string Id, string Name)> templates, IReadOnlyList<AssetItem> own, TimeZoneInfo zone, bool yearFallback)
    {
        var list = new List<ShownAsset>();
        foreach (var (id, name) in templates)
        {
            var of = own.Where(a => string.Equals(a.TemplateId, id, StringComparison.OrdinalIgnoreCase)).ToList();
            if (of.Count == 0) continue;
            list.Add(AssetMatch.Oldest(of, id, zone, yearFallback) is { } o
                ? new ShownAsset(name, o.Name, o.Date, o.FromYear)
                : new ShownAsset(name, of.Select(a => a.Name).Order(StringComparer.Ordinal).First(), null, false));
        }
        return list;
    }

    /// <summary>Why no tile of the campaign was kept: an appointment, no access, a more specific tile, or no asset in its dates.</summary>
    private static CampaignReason WhyNot(SelectionContext c, IReadOnlyList<AssetItem> own, Dictionary<int, AccessDecision> access,
        IReadOnlySet<int> running, Dictionary<int, List<ServiceAssetType>> typesOf)
    {
        var fitting = c.CampaignServices.Where(id => access.ContainsKey(id) && typesOf.TryGetValue(id, out var t)
            && AssetMatch.Match(t, own, c.Zone, c.YearFallback) is not null).ToList();
        if (fitting.Count == 0) return CampaignReason.NoFittingAsset;
        // A running appointment for that service, or for another service with Soorten (a running separate appointment
        // keeps the combined tile away).
        if (fitting.Any(running.Contains) || running.Any(typesOf.ContainsKey)) return CampaignReason.RunningAppointment;
        if (fitting.All(id => !access[id].Allowed))
            return fitting.All(id => access[id].Reason == AccessReason.Undecided) ? CampaignReason.AccessUndetermined : CampaignReason.NoAccess;
        return CampaignReason.MoreSpecific;
    }

    /// <summary>
    /// The active personal exception of a person for a service: of the user in the app, or, for a person who never
    /// signed in, an open exception (not yet linked) with the e-mail address from TOPdesk (the linking at sign-in).
    /// </summary>
    public static PersonalAccess? ActiveException(IReadOnlyList<PersonalAccess> list, int serviceId, string? userId, string email, DateOnly today) =>
        userId is not null
            ? PersonalAccessRules.ActiveFor(list, serviceId, userId, today)
            : email.Length == 0 ? null
            : list.FirstOrDefault(p => p.ServiceId == serviceId && p.UserId is null && string.Equals((p.Email ?? "").Trim(), email, StringComparison.OrdinalIgnoreCase)
                && PersonalAccessRules.IsActive(p, today));

    private static bool Differs(KnownUser u, PopulationPerson p) =>
        !Same(u.Organization, p.Organization) || !Same(u.Department, p.Department);

    private static bool Same(string? a, string? b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>Texts of the campaign, in one place.</summary>
public static class CampaignTexts
{
    public const string NameMissing = "Vul een naam voor de campagne in.";
    public const string NameTooLong = "De naam mag hooguit {0} tekens hebben.";
    public const string ServicesMissing = "Kies minstens één dienst.";
    public const string TooManyServices = "Een campagne kan hooguit {0} diensten hebben.";
    public const string ServiceNotUsable = "Alleen een actieve dienst met Soorten (tabblad Middelen van de dienst) kan in een campagne.";
    public const string ServiceInOther = "Een dienst kan maar in één lopende campagne tegelijk.";
    public const string StartMissing = "Vul de startdatum in.";
    public const string StartInPast = "De startdatum mag niet in het verleden liggen.";
    public const string DeadlineMissing = "Vul de uiterste datum in.";
    public const string DeadlineBeforeStart = "De uiterste datum mag niet vóór de startdatum liggen.";
    public const string PerSendDayRange = "Maximaal aantal mails per verzenddag moet tussen {0} en {1} liggen.";
    public const string SendDaysMissing = "Kies minstens één verzenddag.";
    public const string WindowInvalid = "Vul het begin en het einde van het verzendvenster in.";
    public const string WindowTooShort = "Het verzendvenster moet minstens {0} minuten duren en eindigen na het begin.";
    public const string ReminderEveryRange = "Dagen tussen herinneringen moet tussen {0} en {1} liggen.";
    public const string MaxRemindersRange = "Maximaal aantal herinneringen moet tussen 0 en {0} liggen.";
    public const string TermWarningTitle = "Herinneringen kort na elkaar";
    public const string TermWarning = "Met minder dan 3 dagen tussen herinneringen krijgen mensen bijna elke dag een mail; ze kunnen die als ongewenst gaan markeren.";
    public const string NotFound = "Deze campagne bestaat niet (meer).";
    public const string OnlyConcept = "Alleen een campagne die nog een concept is, kan worden verwijderd.";
    public const string Saved = "De campagne is opgeslagen.";
    public const string Deleted = "De campagne is verwijderd.";
    // An ended campaign deleted, with a typed name. Labels with a number, so singular and plural never matter.
    public const string OnlyEnded = "Alleen een beëindigde campagne kan zo worden verwijderd.";
    public const string StillSending = "Er wordt nog iets verstuurd voor deze campagne; probeer het over een paar minuten opnieuw.";
    public const string WrongName = "De getypte naam klopt niet. Typ de naam van de campagne precies zoals hij er staat.";
    public const string DeletedEnded = "De campagne {0} is verwijderd. Deelnemers verwijderd: {1}. Mails verwijderd: {2}.";
    // The preview
    public const string PreviewBusy = "Er wordt al een voorbeeld gemaakt. Probeer het over een minuut opnieuw.";
    public const string PreviewNeedsTest = "Maak eerst een geslaagde verbindingstest met TOPdesk (pagina TOPdesk, tabblad Verbinding).";
    public const string PreviewNotConfigured = "De koppeling met TOPdesk is niet ingesteld (pagina TOPdesk, tabblad Verbinding).";
    public const string PreviewFailed = "Het lezen uit TOPdesk lukte niet ({0}). Probeer het later opnieuw.";
    public const string PreviewGone = "Er is geen voorbeeld (meer). Maak een nieuw voorbeeld.";
    // The forecast; singular and plural as whole sentences (Plural.Pick), {0} = mails per send day, {1} = send days, {2} = the last.
    public const string Forecast = "Met {0} mails per verzenddag gaan de uitnodigingen uit op {1} verzenddagen; de laatste op {2}. Herinneringen tellen hier niet mee.";
    public const string ForecastOneDay = "Met {0} mails per verzenddag gaan de uitnodigingen uit op 1 verzenddag: {2}. Herinneringen tellen hier niet mee.";
    public const string ForecastOneMail = "Met 1 mail per verzenddag gaan de uitnodigingen uit op {1} verzenddagen; de laatste op {2}. Herinneringen tellen hier niet mee.";
    public const string ForecastOneMailOneDay = "Met 1 mail per verzenddag gaan de uitnodigingen uit op 1 verzenddag: {2}. Herinneringen tellen hier niet mee.";
    public const string ForecastAfterDeadline = "Let op: met {0} mails per verzenddag gaat de laatste uitnodiging pas uit op {1}, na de uiterste datum ({2}).";
    public const string ForecastAfterDeadlineOneMail = "Let op: met 1 mail per verzenddag gaat de laatste uitnodiging pas uit op {1}, na de uiterste datum ({2}).";
    public const string ForecastNone = "Er is niemand om uit te nodigen.";
    public const string ForecastTooFar = "Met {0} mails per verzenddag passen de uitnodigingen niet binnen twee jaar.";
    public const string ForecastTooFarOneMail = "Met 1 mail per verzenddag passen de uitnodigingen niet binnen twee jaar.";

    /// <summary>The forecast line of the preview. last null: not within two years.</summary>
    public static string ForecastText(int invited, int perDay, int days, DateOnly? last, DateOnly deadline)
    {
        if (invited == 0) return ForecastNone;
        if (last is not { } l) return string.Format(ReportTexts.Culture, Plural.Pick(perDay, ForecastTooFarOneMail, ForecastTooFar), perDay);
        if (l > deadline)
            return string.Format(ReportTexts.Culture, Plural.Pick(perDay, ForecastAfterDeadlineOneMail, ForecastAfterDeadline), perDay, ReportTexts.LongDate(l), ReportTexts.LongDate(deadline));
        var text = perDay == 1 ? Plural.Pick(days, ForecastOneMailOneDay, ForecastOneMail) : Plural.Pick(days, ForecastOneDay, Forecast);
        return string.Format(ReportTexts.Culture, text, perDay, days, ReportTexts.LongDate(l));
    }

    // An asset of a person who is not invited; {0} = "Laptop W21001", {1} = the year.
    public const string OwnedPurchased = "{0} (aangeschaft {1})";
    public const string OwnedFromYear = "{0} (jaar uit de Middel-ID: {1})";
    public const string OwnedNoDate = "{0} (geen aanschafdatum)";

    /// <summary>"Laptop W19001 (aangeschaft 2019), Smartphone G20005 (jaar uit de Middel-ID: 2020)".</summary>
    public static string Owned(IReadOnlyList<ShownAsset> assets) => string.Join(BookedAssetTexts.Separator, assets.Select(a =>
    {
        var item = BookedAssets.Item(new BookedAsset(a.TemplateName, a.Name));
        return a.Date is not { } d ? string.Format(ReportTexts.Culture, OwnedNoDate, item)
            : string.Format(ReportTexts.Culture, a.FromYear ? OwnedFromYear : OwnedPurchased, item, d.Year.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }));

    /// <summary>The reason as the preview shows it.</summary>
    public static string Reason(CampaignReason r) => r switch
    {
        CampaignReason.Invited => "Uitgenodigd",
        CampaignReason.MoreSpecific => "Een andere dienst past beter (die zit niet in deze campagne)",
        CampaignReason.NoFittingAsset => "Geen middel tussen de datums van de Soorten",
        CampaignReason.RunningAppointment => "Heeft al een afspraak",
        CampaignReason.NoAccess => "Geen toegang tot de dienst",
        CampaignReason.AccessUndetermined => "Toegang niet vast te stellen (organisatie of afdeling ontbreekt)",
        CampaignReason.Blocked => "Geblokkeerd in de app",
        CampaignReason.NoAddress => "Geen bruikbaar e-mailadres",
        CampaignReason.AddressNotAllowed => "E-mailadres buiten de toegestane ontvangstdomeinen",
        CampaignReason.InvalidUsername => "Geen bruikbare gebruikersnaam in TOPdesk",
        CampaignReason.NotUnique => "Gebruikersnaam niet eenduidig (twee personen of gebruikers)",
        CampaignReason.NoAssetOfTypes => "Geen middel van de Soorten",
        _ => r.ToString()
    };

    public const string AssetsOnlyLocation = "{0} middelen hangen alleen aan een locatie (of aan niets) en tellen niet mee.";
    public const string AssetOnlyLocation = "1 middel hangt alleen aan een locatie (of aan niets) en telt niet mee.";
    public const string AssetsWithoutActivePerson = "Middel zonder actieve persoon (de persoon is gearchiveerd of onbekend)";
    public const string AssetsWithExcessLinks = "Middelen waarvan TOPdesk niet alle koppelingen gaf";
}
