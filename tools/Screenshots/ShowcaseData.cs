using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Screenshots;

/// <summary>
/// The example data of the screenshots: only made-up names, the organisations "Organisatie A", "B" and
/// "C", addresses in voorbeeld.nl and host names in example.nl. ShowcaseDataTests in DeskSlot.Tests
/// reads this file and fails on anything else. Everything is fixed (no random values that show), so every run gives the
/// same pictures.
/// </summary>
public static class ShowcaseData
{
    /// <summary>Monday 18 January 2027, 09:40 in Amsterdam: the moment of all pictures.</summary>
    public static readonly DateTimeOffset Now = new(2027, 1, 18, 8, 40, 0, TimeSpan.Zero);
    public const string TimeZone = "Europe/Amsterdam";
    public const string OrganizationName = "Voorbeeldorganisatie";
    public const string AdminUser = "beheerder", DeskUser = "balie";
    /// <summary>Only for the temporary database of this tool, which is deleted afterwards.</summary>
    public const string Password = "Voorbeeld-wachtwoord-2027";
    public const string AppUrl = "https://deskslot.example.nl/";
    public const string EwsUrl = "https://mail.example.nl/EWS/Exchange.asmx";
    public const string Mailbox = "servicedesk@voorbeeld.nl";
    public const string Domain = "voorbeeld.nl";
    public const string Provider = "https://sso.example.nl/adfs";
    /// <summary>The block Versie in the pictures: fixed, not the commit of this build or the runtime of this pc.</summary>
    public const string Version = "0.2.0", Commit = "0000000", Runtime = ".NET 10.0";
    public const string AlertRecipient = "it-beheer@voorbeeld.nl";
    public const string Announcement = "Vrijdag 29 januari is de balie gesloten. Kies een andere dag.";

    public sealed record Person(string Id, string Name, string Username, string Organization, string Department, string Role = Roles.User)
    {
        public string Email => $"{Username}@{Domain}";
    }

    private static string Id(int i) => new Guid(0x5c0e0000 + i, 0x2027, 0x0118, new byte[8]).ToString();

    public static readonly IReadOnlyList<Person> Users = new[]
    {
        new Person(Id(1), "Jan Voorbeeld", "jvoorbeeld", "Organisatie A", "Bedrijfsvoering/ICT"),
        new Person(Id(2), "Petra de Vries", "pdevries", "Organisatie A", "Bedrijfsvoering/ICT", Roles.Desk),
        new Person(Id(3), "Ahmed Bakker", "abakker", "Organisatie B", "Publiekszaken"),
        new Person(Id(4), "Sanne Jansen", "sjansen", "Organisatie A", "Bedrijfsvoering/Financiën"),
        new Person(Id(5), "Kees Smit", "ksmit", "Organisatie C", "Ruimte"),
        new Person(Id(6), "Fatima El Amrani", "felamrani", "Organisatie A", "Publiekszaken"),
        new Person(Id(7), "Lisa de Boer", "ldeboer", "Organisatie B", "Sociaal domein"),
        new Person(Id(8), "Tom Visser", "tvisser", "Organisatie A", "Ruimte"),
        new Person(Id(9), "Eva Mulder", "emulder", "Organisatie C", "Bedrijfsvoering/Personeelszaken"),
        new Person(Id(10), "Daan Peters", "dpeters", "Organisatie A", "Sociaal domein"),
        new Person(Id(11), "Noor Hendriks", "nhendriks", "Organisatie B", "Publiekszaken"),
        new Person(Id(12), "Bram Dekker", "bdekker", "Organisatie A", "Bedrijfsvoering/ICT", Roles.Admin),
        new Person(Id(13), "Mila Vermeulen", "mvermeulen", "Organisatie A", "Bedrijfsvoering/Financiën"),
        new Person(Id(14), "Sem van Dijk", "svandijk", "Organisatie C", "Ruimte")
    };

    public static Person Jan => Users[0];

    private sealed record Svc(string Name, string Subtitle, string Icon, string Instructions, bool Active = true, int Reminder = 1);

    private static readonly Svc[] Services =
    {
        new("Laptop vervangen", "Uitgifte 2022", "laptop", "Neem je laptop, de lader en je inlogcode mee. Zet je bestanden vooraf op de netwerkschijf."),
        new("Telefoon vervangen", "Uitgifte 2023", "phone", "Neem je telefoon, de lader en je pincode mee."),
        new("Laptop en telefoon vervangen", "Uitgifte 2021", "laptop&phone", "Neem je laptop, je telefoon, de laders en je inlogcode mee."),
        new("Nieuwe medewerker", "", "newstarter", "Neem je identiteitsbewijs mee. Je krijgt je laptop, telefoon en toegangspas."),
        new("Account, wachtwoord of MFA", "", "account", "Neem je telefoon mee, voor de app voor de tweede factor."),
        new("Reparatie", "Wegbrengen", "repair&return", "Neem het apparaat en de lader mee. Je hoort wanneer je het kunt ophalen."),
        new("Reparatie", "Ophalen", "repair&pickup", "Neem je identiteitsbewijs mee."),
        new("Laptop vervangen", "Uitgifte 2021 en eerder", "laptop", "Neem je laptop, de lader en je inlogcode mee.", Active: false)
    };

    /// <summary>
    /// The audit log of the app takes the time of the system, not the fixed clock: the lines of this run would carry
    /// the real date, outside the filter of the page (the last 30 days before the fixed moment), and a different time in
    /// every run. In the temporary database they get fixed times instead: in their order, three minutes apart, ending
    /// at the fixed moment.
    /// </summary>
    public static async Task ShiftAuditLogAsync(IServiceProvider sp)
    {
        var factory = sp.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        var lines = await db.AuditLog.OrderBy(l => l.Id).ToListAsync();
        for (var i = 0; i < lines.Count; i++) lines[i].WhenUtc = Now.UtcDateTime.AddMinutes(-3 * (lines.Count - 1 - i));
        await db.SaveChangesAsync();
    }

    /// <summary>The start of slot i of a day: 08:30, 09:00, ... with the break from 12:00 to 13:00 left out.</summary>
    private static (int Hour, int Minute) SlotTime(int i)
    {
        var minutes = 8 * 60 + 30 + 30 * i;
        if (minutes >= 12 * 60) minutes += 60;
        return (minutes / 60, minutes % 60);
    }

    /// <summary>Fills the empty database (after the migrations and the example services of the app).</summary>
    public static async Task SeedAsync(IServiceProvider sp)
    {
        var zone = TimeZoneHelper.Find(TimeZone);
        DateTime Utc(DateOnly day, int hour, int minute) => TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(hour, minute)), zone);
        var now = Now.UtcDateTime;
        var today = new DateOnly(2027, 1, 18);

        // Settings first, with the functions of the app (validation and audit lines as from the screens).
        var rules = sp.GetRequiredService<SchedulingSettings>();
        var o = JsonSerializer.Deserialize<SchedulingOptions>(JsonSerializer.Serialize(rules.Current))!;
        o.TimeZoneId = TimeZone; o.OpeningStart = "08:30"; o.OpeningEnd = "16:30"; o.Capacity = 5; o.MinDaysAhead = 1; o.MaxWeeksAhead = 9;
        o.HoldMinutes = 10; o.Breaks = new() { new BreakRange { From = "12:00", To = "13:00" } }; o.ClosedDates = new() { "2027-01-29" };
        await rules.SaveAsync(o, new[] { new CapacityOverride { Date = new DateOnly(2027, 1, 22), Places = 3, Reason = "Twee plekken voor een opleiding" } }, AdminUser);
        rules.Reload();

        var portal = sp.GetRequiredService<PortalSettings>();
        var p = (await portal.GetAsync()).Copy();
        p.OrganizationName = OrganizationName;
        p.AppUrl = AppUrl;   // The web address lives in the general settings
        await portal.SaveAsync(p, TimeZone, AdminUser, null, false, false);

        var calendar = sp.GetRequiredService<CalendarSettings>();
        var c = (await calendar.GetAsync()).Copy();
        c.ServiceUrl = EwsUrl; c.Mailbox = Mailbox; c.AllowedDomains = new() { Domain }; c.Location = "Servicebalie, begane grond";
        await calendar.SaveAsync(c, AdminUser, false);
        // The link is on, so the user page says an invitation follows. A changed URL switches the link
        // off in the same save, so it is switched on in a second save. Nothing goes out: ShowcaseApp leaves out
        // CalendarSyncWorker and the other workers, and the appointments are marked as processed (MarkCalendarDoneAsync).
        c = (await calendar.GetAsync()).Copy();
        c.Enabled = true;
        await calendar.SaveAsync(c, AdminUser, confirmEnable: true);

        var factory = sp.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();

        // The example services of the app go; these come instead (with the new icons and a combination).
        db.Services.RemoveRange(db.Services);
        await db.SaveChangesAsync();
        var services = Services.Select((s, i) => new Service
        {
            SortOrder = i + 1, Name = s.Name, Subtitle = s.Subtitle, Icon = s.Icon, Instructions = RichText.FromPlainText(s.Instructions),
            SlotMinutes = 25, ChangeDeadlineHours = 24, ReminderDays = s.Reminder, Active = s.Active
        }).ToList();
        db.Services.AddRange(services);
        await db.SaveChangesAsync();
        // The Soorten of the TOPdesk filter: the replacements fit only who has such an asset of those years;
        // the other services have no Soorten and are always shown.
        void Soort(int service, int order, string template, string name, DateOnly? from, DateOnly until) =>
            db.ServiceAssetTypes.Add(new ServiceAssetType { ServiceId = services[service].Id, SortOrder = order, TemplateId = template, TemplateName = name, PurchasedFrom = from, PurchasedUntil = until });
        Soort(0, 0, ShowcaseTopdesk.LaptopTemplate, "Laptop", new DateOnly(2022, 1, 1), new DateOnly(2022, 12, 31));
        Soort(1, 0, ShowcaseTopdesk.PhoneTemplate, "Smartphone", new DateOnly(2023, 1, 1), new DateOnly(2023, 12, 31));
        Soort(2, 0, ShowcaseTopdesk.LaptopTemplate, "Laptop", null, new DateOnly(2021, 12, 31));
        Soort(2, 1, ShowcaseTopdesk.PhoneTemplate, "Smartphone", null, new DateOnly(2021, 12, 31));
        Soort(7, 0, ShowcaseTopdesk.LaptopTemplate, "Laptop", null, new DateOnly(2021, 12, 31));
        // Nieuwe medewerker: only for Organisatie A and B (the rule editor on the tab Toegang).
        db.ServiceAccessRules.Add(new ServiceAccessRule
        {
            ServiceId = services[3].Id, Kind = AccessRuleKind.Allow, SortOrder = 0,
            Conditions = { new ServiceAccessCondition { SortOrder = 0, Attribute = AccessAttributes.Organization, Operator = AccessOperator.IsOneOf, Values = new() { "Organisatie A", "Organisatie B" } } }
        });

        db.Users.AddRange(Users.Select((u, i) => new AppUser
        {
            Id = u.Id, DisplayName = u.Name, Email = u.Email, Organization = u.Organization, Department = u.Department, Username = u.Username,
            Role = u.Role, FirstLoginUtc = now.AddDays(-120 + i * 3), LastLoginUtc = now.AddDays(-(i % 9)).AddMinutes(-35 * i)
        }));
        db.UserIdentities.AddRange(Users.Select((u, i) => new UserIdentity { UserId = u.Id, Provider = Provider, Value = $"voorbeeld-sleutel-{i + 1:00}", CreatedUtc = now.AddDays(-120 + i * 3) }));

        foreach (var (name, display, role) in new[] { (AdminUser, "Beheerder", Roles.Admin), (DeskUser, "Balie", Roles.Desk) })
            db.LocalUsers.Add(new LocalUser
            {
                Username = name, DisplayName = display, Email = $"{name}@{Domain}", Role = role, PasswordHash = PasswordHasher.Hash(Password),
                SecurityStamp = Guid.NewGuid().ToString("N"), Active = true, MustChangePassword = false
            });

        var n = 0;
        var booked = new HashSet<(string, int)>();
        Reservation? Add(Person u, int service, DateOnly day, int hour, int minute, ReservationStatus status, CancelledBy by = CancelledBy.User)
        {
            var start = Utc(day, hour, minute);
            if (status == ReservationStatus.Booked && !booked.Add((u.Id, service))) return null;   // one active per service
            n++;
            var created = (start < now ? start : now).AddDays(-6 - n % 5);
            var r = new Reservation
            {
                Id = new Guid(0x7e5e0000 + n, 0x2027, 0x0118, new byte[8]), Sam = u.Id, Name = u.Name, Email = u.Email, Organization = u.Organization,
                ServiceId = services[service].Id, StartUtc = start, EndUtc = start.AddMinutes(25), Status = status,
                TokenHash = $"{n:x64}", CreatedUtc = created,
                // A cancellation in the future was made before the fixed moment.
                ModifiedUtc = status == ReservationStatus.Booked ? created : start < now ? start.AddMinutes(30) : now.AddHours(-2 - n % 5),
                // Who cancelled: the column Geannuleerd door on Overzicht en export.
                CancelledBy = status == ReservationStatus.Cancelled ? by : CancelledBy.None
            };
            db.Reservations.Add(r);
            return r;
        }

        // The weeks before: mostly attended, some not attended, cancelled or not registered (reports, export).
        var k = 0;
        for (var day = new DateOnly(2026, 12, 7); day < today; day = day.AddDays(1))
        {
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || (day >= new DateOnly(2026, 12, 24) && day <= new DateOnly(2027, 1, 1))) continue;
            for (var j = 0; j < 7; j++, k++)
            {
                var status = k % 9 == 4 ? ReservationStatus.NoShow : k % 13 == 6 ? ReservationStatus.Cancelled : k == 40 ? ReservationStatus.Unregistered : ReservationStatus.Attended;
                var slot = j * 2 + (k % 2);
                var (h, mi) = SlotTime(slot);
                Add(Users[1 + k % 13], new[] { 0, 1, 2, 7 }[k % 4], day, h, mi, status, k % 3 == 1 ? CancelledBy.Moved : CancelledBy.User);
            }
        }

        // Today: the morning has started (09:40).
        Add(Users[1], 0, today, 8, 30, ReservationStatus.Attended);
        Add(Users[2], 1, today, 8, 30, ReservationStatus.Attended);
        Add(Users[3], 2, today, 9, 0, ReservationStatus.Attended);
        Add(Users[4], 0, today, 9, 0, ReservationStatus.Booked);
        Add(Users[5], 1, today, 9, 30, ReservationStatus.Booked);
        Add(Users[6], 4, today, 9, 30, ReservationStatus.Booked);
        Add(Users[7], 0, today, 10, 0, ReservationStatus.Booked);
        Add(Users[8], 3, today, 10, 0, ReservationStatus.Booked);
        Add(Users[9], 2, today, 10, 30, ReservationStatus.Booked);
        Add(Users[10], 1, today, 11, 0, ReservationStatus.Booked);
        Add(Users[11], 5, today, 11, 30, ReservationStatus.Booked);
        Add(Users[12], 0, today, 13, 0, ReservationStatus.Booked);
        Add(Users[13], 6, today, 13, 30, ReservationStatus.Booked);
        Add(Users[3], 4, today, 14, 0, ReservationStatus.Cancelled);

        // The coming days: one cancellation of each kind, before the other appointments of those days.
        var deskCancelled = Add(Users[2], 1, today.AddDays(1), 10, 30, ReservationStatus.Cancelled, CancelledBy.Desk)!;
        db.DeskCancellations.Add(new DeskCancellation
        {
            ReservationId = deskCancelled.Id, Reason = "De balie is deze ochtend gesloten voor een opleiding.", RequestedUtc = now.AddHours(-3),
            State = ReminderState.Sent, NextAttemptUtc = now.AddHours(-3), SentUtc = now.AddHours(-3), UpdatedUtc = now.AddHours(-3)
        });
        Add(Users[8], 4, today.AddDays(2), 9, 0, ReservationStatus.Cancelled, CancelledBy.Moved);
        Add(Users[8], 4, today.AddDays(3), 11, 0, ReservationStatus.Booked);
        Add(Users[12], 6, today.AddDays(2), 14, 0, ReservationStatus.Cancelled, CancelledBy.User);

        // Jan has an appointment for his phone next week (Je afspraken); he books his laptop in the pictures.
        Add(Jan, 1, new DateOnly(2027, 1, 26), 10, 0, ReservationStatus.Booked);
        // The coming days: a few per day, never two active ones for the same user and service.
        var m = 0;
        for (var day = today.AddDays(1); day <= new DateOnly(2027, 2, 12); day = day.AddDays(1))
        {
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || day == new DateOnly(2027, 1, 29)) continue;
            for (var j = 0; j < 4; j++, m++)
            {
                var (h, mi) = SlotTime(j * 3 + m % 2);
                Add(Users[1 + m % 13], m % 7, day, h, mi, ReservationStatus.Booked);
            }
        }
        await db.SaveChangesAsync();
        await MarkCalendarDoneAsync(sp);
        await TopdeskAsync(sp);
        await CampaignsAsync(sp, services.Select(s => s.Id).ToList());
        await AlertsAsync(sp);
    }

    /// <summary>
    /// TOPdesk with the functions of the app (audit lines as from the screens): the address of the made-up TOPdesk
    /// (ShowcaseTopdesk, in this process), a successful connection test without network, and the filter on with the
    /// link "Mijn apparaat staat er niet bij" and the fields of organisation and department.
    /// </summary>
    private static async Task TopdeskAsync(IServiceProvider sp)
    {
        var topdesk = sp.GetRequiredService<DeskSlot.Data.Topdesk.TopdeskSettings>();
        var saved = await topdesk.SaveAsync(new TopdeskOptions { Address = ShowcaseTopdesk.Address, LoginName = ShowcaseTopdesk.LoginName }, ShowcaseTopdesk.Password, AdminUser);
        if (!saved.Ok) throw new InvalidOperationException("TOPdesk: " + string.Join(" ", saved.Errors));
        var address = (await topdesk.GetAsync()).Options.Address;
        await topdesk.RecordTestAsync(address, true, AuditEvents.TopdeskTestOk(address), AdminUser);
        var filter = await topdesk.SaveFilterAsync(new TopdeskFilterOptions
        {
            Enabled = true, ShowAllLink = true, OrganizationField = "department", DepartmentField = "personExtraFieldB"
        }, AdminUser);
        if (!filter.Ok) throw new InvalidOperationException("TOPdesk-filter: " + string.Join(" ", filter.Errors));
    }

    /// <summary>
    /// A campaign that runs since 15 December 2026 for the laptops of 2022 and the phones of 2023, with
    /// participants in every state. Made with the store of the app as a concept; it then gets its start, status,
    /// participants and mails directly in the temporary database (no worker runs here, and nothing is sent).
    /// </summary>
    private static async Task CampaignsAsync(IServiceProvider sp, IReadOnlyList<int> services)
    {
        var store = sp.GetRequiredService<DeskSlot.Data.Campaigns.CampaignStore>();
        int Make(DeskSlot.Data.Campaigns.CampaignSaveResult r) => r.Campaign?.Id ?? throw new InvalidOperationException("Campagne: " + string.Join(" ", r.Errors));
        var running = Make(await store.SaveAsync(null, new CampaignInput("Vervanging laptops 2022 en telefoons 2023", new[] { services[0], services[1] },
            new DateOnly(2027, 1, 19), new DateOnly(2027, 2, 26), 100, new[] { 2, 3, 4 }, "09:00", "11:00", 7, 2), AdminUser));

        var zone = TimeZoneHelper.Find(TimeZone);
        DateTime At(int y, int m, int d, int h, int mi) => TimeZoneInfo.ConvertTimeToUtc(new DateTime(y, m, d, h, mi, 0), zone);
        var started = At(2026, 12, 15, 9, 0);
        var factory = sp.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        var c = await db.Campaigns.FirstAsync(x => x.Id == running);
        c.StartDate = new DateOnly(2026, 12, 15); c.Status = CampaignStatus.Running; c.StartedUtc = started; c.ModifiedUtc = started;
        var reservations = await db.Reservations.Where(r => r.Status == ReservationStatus.Booked && r.StartUtc >= Now.UtcDateTime.Date)
            .Select(r => new { r.Id, r.Sam, r.ServiceId }).ToListAsync();

        // user, service (0 laptop, 1 phone), state, invitation, number of reminders, reason
        var rows = new (int User, int Service, CampaignPersonState State, DateTime? Invited, int Reminders, string? Reason)[]
        {
            (0, 0, CampaignPersonState.Invited, At(2027, 1, 12, 9, 14), 0, null),
            (2, 1, CampaignPersonState.Invited, At(2026, 12, 16, 9, 22), 2, null),
            (3, 0, CampaignPersonState.Invited, At(2027, 1, 13, 9, 41), 0, null),
            (4, 0, CampaignPersonState.Booked, At(2026, 12, 15, 9, 3), 1, null),
            (5, 1, CampaignPersonState.Booked, At(2026, 12, 15, 9, 31), 0, null),
            (6, 1, CampaignPersonState.Invited, At(2027, 1, 5, 10, 2), 1, null),
            (7, 0, CampaignPersonState.Booked, At(2026, 12, 16, 9, 48), 2, null),
            (8, 0, CampaignPersonState.Dropped, null, 0, nameof(CampaignReason.NoFittingAsset)),
            (9, 0, CampaignPersonState.Invited, At(2026, 12, 15, 10, 12), 2, null),
            (10, 1, CampaignPersonState.Booked, At(2026, 12, 17, 9, 5), 0, null),
            (12, 0, CampaignPersonState.Failed, null, 0, CampaignSendTexts.MailFailed),
            (13, 1, CampaignPersonState.Waiting, null, 0, null)
        };
        foreach (var (ui, si, state, invited, reminders, reason) in rows)
        {
            var u = Users[ui];
            var asset = ShowcaseTopdesk.Assets[u.Username][si];
            // Dropped and failed: the asset of the invitation (Mila and Eva have a newer one in TOPdesk by now).
            var shown = state is CampaignPersonState.Dropped or CampaignPersonState.Failed ? asset with { Name = asset.Name[..1] + "22" + asset.Name[3..] } : asset;
            var mails = invited is { } first ? Enumerable.Range(0, reminders + 1).Select(i => first.AddDays(7 * i)).ToList() : new List<DateTime>();
            var person = new CampaignPerson
            {
                CampaignId = running, TopdeskId = ShowcaseTopdesk.PersonId(ui + 1), Username = u.Username, UsernameKey = u.Username.ToLowerInvariant(),
                DisplayName = u.Name, Email = u.Email, ServiceId = services[si],
                Assets = BookedAssets.Serialize(new[] { new BookedAsset(si == 0 ? "Laptop" : "Smartphone", shown.Name) }),
                State = state, AddedUtc = started, LastMailUtc = mails.Count > 0 ? mails[^1] : null, RemindersSent = reminders, UserId = u.Id,
                ReservationId = state == CampaignPersonState.Booked ? reservations.First(r => r.Sam == u.Id && r.ServiceId == services[si]).Id : null,
                Reason = reason, UpdatedUtc = mails.Count > 0 ? mails[^1] : started
            };
            db.CampaignPeople.Add(person);
            await db.SaveChangesAsync();
            for (var i = 0; i < mails.Count; i++)
                db.CampaignMails.Add(new CampaignMail
                {
                    PersonId = person.Id, CampaignId = running, Kind = i == 0 ? CampaignMailKind.Invitation : CampaignMailKind.Reminder, Number = i,
                    State = ReminderState.Sent, CreatedUtc = mails[i], NextAttemptUtc = mails[i], SentUtc = mails[i], UpdatedUtc = mails[i]
                });
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Meldingen per e-mail: on, with one example address.</summary>
    private static async Task AlertsAsync(IServiceProvider sp)
    {
        var alerts = sp.GetRequiredService<DeskSlot.Data.Alerts.AlertSettings>();
        var (errors, _) = await alerts.SaveAsync(new AlertOptions { Enabled = true, Recipients = new() { AlertRecipient } }, AdminUser);
        if (errors.Count > 0) throw new InvalidOperationException("Meldingen: " + string.Join(" ", errors));
    }

    /// <summary>
    /// Every appointment as processed in the queue of the calendar link, at the fixed moment: no mark "nog niet in de
    /// agenda" on Afspraken and in the PDF, nothing waiting or failed on Agenda en e-mail. Called after
    /// the seed and after a booking in a picture or video, because a booking always adds a waiting row and no worker
    /// runs here. Only in the temporary database of this tool; no item id of a real calendar.
    /// </summary>
    public static async Task MarkCalendarDoneAsync(IServiceProvider sp)
    {
        var factory = sp.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        var now = Now.UtcDateTime;
        var rows = await db.CalendarSync.ToDictionaryAsync(s => s.ReservationId);
        foreach (var r in await db.Reservations.Select(r => new { r.Id, r.Email }).ToListAsync())
        {
            if (!rows.TryGetValue(r.Id, out var s)) db.CalendarSync.Add(s = new CalendarSync { ReservationId = r.Id });
            s.State = CalendarSyncState.Synced;
            s.SyncedVersion = s.DesiredVersion;
            s.ExternalId ??= $"voorbeeld-{r.Id:N}";
            s.AttendeeEmail ??= r.Email;
            s.Attempts = 0; s.FirstFailureUtc = null; s.LockedUntilUtc = null;
            s.LastErrorCode = null; s.LastErrorText = null; s.Warning = null;
            s.NextAttemptUtc = now; s.UpdatedUtc = now;
        }
        await db.SaveChangesAsync();
    }
}
