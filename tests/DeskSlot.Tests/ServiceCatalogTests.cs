using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

public class ServiceValidatorTests
{
    private static Service Valid() => new() { Name = "Kabel vervangen", Icon = "cable", SlotMinutes = 25, ChangeDeadlineHours = 24, ReminderDays = 1 };

    [Fact] public void Valid_service_has_no_errors() => Assert.Empty(ServiceValidator.Validate(Valid()));

    [Fact]
    public void Name_and_icon_are_required()
    {
        var s = Valid(); s.Name = " "; Assert.NotEmpty(ServiceValidator.Validate(s));
        s = Valid(); s.Icon = "bestaat-niet"; Assert.NotEmpty(ServiceValidator.Validate(s));
    }

    [Fact]
    public void Visibility_period_must_be_in_order()
    {
        var s = Valid(); s.VisibleFrom = new DateOnly(2026, 11, 1); s.VisibleUntil = new DateOnly(2026, 10, 1);
        Assert.NotEmpty(ServiceValidator.Validate(s));
    }

    [Fact]
    public void Slot_duration_is_limited()
    {
        var s = Valid(); s.SlotMinutes = 4; Assert.Equal(["De sloturatie moet tussen 5 en 240 minuten liggen."], ServiceValidator.Validate(s));
        s.SlotMinutes = 241; Assert.Equal(["De sloturatie moet tussen 5 en 240 minuten liggen."], ServiceValidator.Validate(s));
        // A half day (240 minutes) is allowed; 121 to 240 was refused before.
        foreach (var ok in new[] { 5, 121, 180, 240 }) { s.SlotMinutes = ok; Assert.Empty(ServiceValidator.Validate(s)); }
    }

    /// <summary>The field Sloturatie (min.) in admin.js has the same limits as the server (one constant in Core).</summary>
    [Fact]
    public void The_slot_field_in_admin_has_the_limits_of_the_server()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        var js = File.ReadAllText(Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot", "admin", "admin.js"));
        Assert.Contains($"<input id=\"s-slot\" type=\"number\" min=\"{ServiceTexts.MinSlotMinutes}\" max=\"{ServiceTexts.MaxSlotMinutes}\"", js);
    }

    [Fact] public void Icon_library_has_26_unique_icons() => Assert.Equal(26, IconLibrary.Keys.Distinct().Count());
}

public class ServiceCatalogTests
{
    [Fact]
    public async Task Create_edit_and_archive_a_service()
    {
        using var e = new TestEnv();
        var catalog = new ServiceCatalog(e.Factory, e.Time);

        var (created, err) = await catalog.SaveAsync(new Service { Name = "Muis vervangen", Icon = "mouse", SlotMinutes = 15, ChangeDeadlineHours = 24 }, "tester");
        Assert.Null(err);
        Assert.True(created!.Id > 0);
        Assert.Contains(await e.Booking.GetServicesAsync(), s => s.Id == created.Id);

        created.Active = false;
        await catalog.SaveAsync(created, "tester");
        Assert.DoesNotContain(await e.Booking.GetServicesAsync(), s => s.Id == created.Id);   // archived = hidden
        Assert.Contains((await catalog.ListAllAsync()).Select(r => r.Service.Id), id => id == created.Id);   // but not deleted
    }

    [Fact]
    public async Task Visibility_period_hides_a_tile_outside_its_dates()
    {
        using var e = new TestEnv();
        var catalog = new ServiceCatalog(e.Factory, e.Time);
        await catalog.SaveAsync(new Service { Name = "Later", Icon = "laptop", SlotMinutes = 25, ChangeDeadlineHours = 24, VisibleFrom = new DateOnly(2027, 1, 1) }, "t");
        Assert.DoesNotContain(await e.Booking.GetServicesAsync(), s => s.Name == "Later");
        await catalog.SaveAsync(new Service { Name = "Verlopen", Icon = "laptop", SlotMinutes = 25, ChangeDeadlineHours = 24, VisibleUntil = new DateOnly(2026, 9, 1) }, "t");
        Assert.DoesNotContain(await e.Booking.GetServicesAsync(), s => s.Name == "Verlopen");
    }

    [Fact]
    public async Task Reorder_changes_the_order_of_the_tiles()
    {
        using var e = new TestEnv();
        var catalog = new ServiceCatalog(e.Factory, e.Time);
        var (a, _) = await catalog.SaveAsync(new Service { Name = "A", Icon = "laptop", SlotMinutes = 25, ChangeDeadlineHours = 24 }, "t");
        var (b, _) = await catalog.SaveAsync(new Service { Name = "B", Icon = "laptop", SlotMinutes = 25, ChangeDeadlineHours = 24 }, "t");
        await catalog.ReorderAsync(new[] { b!.Id, a!.Id }, "t");
        var names = (await e.Booking.GetServicesAsync()).Select(s => s.Name).ToList();
        Assert.True(names.IndexOf("B") < names.IndexOf("A"));
    }

    [Fact]
    public async Task Unknown_service_cannot_be_edited()
    {
        using var e = new TestEnv();
        var (s, err) = await new ServiceCatalog(e.Factory, e.Time).SaveAsync(new Service { Id = 999, Name = "x", Icon = "laptop", SlotMinutes = 25 }, "t");
        Assert.Null(s);
        Assert.Equal("NotFound", err);
    }
}

public class ServiceNamingTests
{
    [Theory]
    [InlineData("Laptop vervangen", "2021", "  laptop   VERVANGEN ", "2021 ", true)]
    [InlineData("Laptop vervangen", "2021", "Laptop vervangen", "2022", false)]
    [InlineData("Laptop vervangen", "", "Laptop vervangen", "  ", true)]
    [InlineData("Scherm", "", "Schermen", "", false)]
    public void Same_identity_ignores_case_and_extra_spaces(string n1, string s1, string n2, string s2, bool same) =>
        Assert.Equal(same, ServiceNaming.SameIdentity(n1, s1, n2, s2));

    [Fact]
    public void Copy_name_gets_a_number_when_taken()
    {
        var taken = new HashSet<string> { "A (kopie)", "A (kopie 2)" };
        Assert.Equal("A (kopie 3)", ServiceNaming.CopyName("A", taken.Contains));
        Assert.Equal("B (kopie)", ServiceNaming.CopyName("B", taken.Contains));
    }

    [Fact]
    public void Copy_name_is_never_longer_than_the_maximum()
    {
        var name = ServiceNaming.CopyName(new string('x', 80), _ => false);
        Assert.Equal(ServiceNaming.MaxNameLength, name.Length);
        Assert.EndsWith(" (kopie)", name);
        Assert.Empty(ServiceValidator.Validate(new Service { Name = name, Icon = "laptop", SlotMinutes = 25, ChangeDeadlineHours = 24 }));
    }
}

public class ServiceCopyAndArchiveTests
{
    private static Service Full() => new()
    {
        Name = "Telefoon vervangen", Subtitle = "uitgifte 2021", Icon = "phone", Description = "Omschrijving", Instructions = "Neem je oplader mee", AppointmentText = "<p>Eigen tekst voor {naam}</p>",
        SlotMinutes = 30, ChangeDeadlineHours = 48, ReminderDays = 2, VisibleFrom = new DateOnly(2026, 10, 1), VisibleUntil = new DateOnly(2026, 12, 1),
        Active = true, ShowWithoutAccess = true, ShowWhenCombined = true
    };

    private static Reservation Booked(int serviceId) => new()
    {
        Id = Guid.NewGuid(), Sam = "ABCD", Name = "Test", ServiceId = serviceId,
        StartUtc = new DateTime(2026, 10, 12, 7, 0, 0, DateTimeKind.Utc), EndUtc = new DateTime(2026, 10, 12, 7, 30, 0, DateTimeKind.Utc),
        Status = ReservationStatus.Booked, TokenHash = Guid.NewGuid().ToString("N"), CreatedUtc = DateTime.UtcNow, ModifiedUtc = DateTime.UtcNow
    };

    private static List<AuditEntry> Audit(TestEnv e)
    {
        using var db = e.Factory.CreateDbContext();
        return db.AuditLog.OrderBy(a => a.Id).ToList().Select(a => a.Shown()).ToList();
    }

    // Every property of Service must be listed here, so a new field forces a decision about copying it.
    private static readonly string[] Copied = { "Subtitle", "Icon", "Description", "Instructions", "AppointmentText", "SlotMinutes", "ChangeDeadlineHours",
        "ReminderDays", "ShowWithoutAccess", "ShowWhenCombined" };
    private static readonly string[] NotCopied = { "Id", "Name", "VisibleFrom", "VisibleUntil", "Active", "SortOrder" };

    [Fact]
    public async Task Copy_takes_exactly_the_agreed_fields_and_saves_nothing()
    {
        using var e = new TestEnv();
        var catalog = new ServiceCatalog(e.Factory, e.Time);
        var (source, _) = await catalog.SaveAsync(Full(), "t");
        var countBefore = (await catalog.ListAllAsync()).Count;

        var copy = (await catalog.PrepareCopyAsync(source!.Id))!.Value.Service;

        Assert.NotNull(copy);
        var props = typeof(Service).GetProperties().Select(p => p.Name).ToHashSet();
        Assert.True(props.SetEquals(Copied.Concat(NotCopied)), "Nieuw veld in Service: beslis of het meegaat bij kopiëren.");
        foreach (var p in Copied)
            Assert.Equal(typeof(Service).GetProperty(p)!.GetValue(source), typeof(Service).GetProperty(p)!.GetValue(copy));
        Assert.Equal(0, copy!.Id);
        Assert.Equal("Telefoon vervangen (kopie)", copy.Name);
        Assert.Null(copy.VisibleFrom);
        Assert.Null(copy.VisibleUntil);
        Assert.False(copy.Active);
        Assert.Equal(countBefore, (await catalog.ListAllAsync()).Count);   // nothing saved yet
    }

    [Fact]
    public async Task A_saved_copy_has_no_reservations_and_is_not_visible()
    {
        using var e = new TestEnv();
        var catalog = new ServiceCatalog(e.Factory, e.Time);
        var (source, _) = await catalog.SaveAsync(Full(), "t");
        using (var db = e.Factory.CreateDbContext()) { db.Reservations.Add(Booked(source!.Id)); db.SaveChanges(); }

        var (copy, err) = await catalog.SaveAsync(((await catalog.PrepareCopyAsync(source.Id))!.Value.Service), "t", source.Id);

        Assert.Null(err);
        Assert.NotEqual(source.Id, copy!.Id);
        var rows = await catalog.ListAllAsync();
        Assert.Equal(1, rows.Single(r => r.Service.Id == source.Id).FutureReservations);
        Assert.Equal(0, rows.Single(r => r.Service.Id == copy.Id).FutureReservations);
        using (var db = e.Factory.CreateDbContext()) Assert.Equal(0, db.Reservations.Count(r => r.ServiceId == copy.Id));
        Assert.DoesNotContain(await e.Booking.GetServicesAsync(), s => s.Id == copy.Id);
    }

    [Fact]
    public async Task Copies_get_unique_names_also_from_an_inactive_service()
    {
        using var e = new TestEnv();
        var catalog = new ServiceCatalog(e.Factory, e.Time);
        var s = Full(); s.Active = false;
        var (source, _) = await catalog.SaveAsync(s, "t");

        var (first, err1) = await catalog.SaveAsync(((await catalog.PrepareCopyAsync(source!.Id))!.Value.Service), "t", source.Id);
        var (second, err2) = await catalog.SaveAsync(((await catalog.PrepareCopyAsync(source.Id))!.Value.Service), "t", source.Id);
        var (ofCopy, err3) = await catalog.SaveAsync(((await catalog.PrepareCopyAsync(first!.Id))!.Value.Service), "t", first.Id);

        Assert.Null(err1); Assert.Null(err2); Assert.Null(err3);
        Assert.Equal("Telefoon vervangen (kopie)", first.Name);
        Assert.Equal("Telefoon vervangen (kopie 2)", second!.Name);
        Assert.Equal("Telefoon vervangen (kopie) (kopie)", ofCopy!.Name);
    }

    [Fact]
    public async Task Copy_of_an_unknown_service_is_refused()
    {
        using var e = new TestEnv();
        var catalog = new ServiceCatalog(e.Factory, e.Time);
        Assert.Null(await catalog.PrepareCopyAsync(999));
        var (saved, err) = await catalog.SaveAsync(Full(), "t", copiedFromId: 999);
        Assert.Null(saved);
        Assert.Equal("CopySourceNotFound", err);
    }

    [Fact]
    public async Task Same_name_and_subtitle_as_another_service_is_refused()
    {
        using var e = new TestEnv();
        var catalog = new ServiceCatalog(e.Factory, e.Time);
        await catalog.SaveAsync(Full(), "t");

        var dup = Full(); dup.Name = "  telefoon   VERVANGEN"; dup.Subtitle = "Uitgifte 2021 ";
        var (saved, err) = await catalog.SaveAsync(dup, "t");
        Assert.Null(saved);
        Assert.Equal("DuplicateName", err);

        var other = Full(); other.Subtitle = "uitgifte 2022";
        var (ok, err2) = await catalog.SaveAsync(other, "t");
        Assert.Null(err2);
        ok!.Subtitle = "uitgifte 2021";   // renaming into a duplicate is refused too
        Assert.Equal("DuplicateName", (await catalog.SaveAsync(ok, "t")).Error);
    }

    [Fact]
    public async Task A_duplicate_of_a_service_that_is_not_active_gets_its_own_message_when_creating_copying_and_renaming()
    {
        // The message names the inactive service and the way out (rename, restore, new subtitle).
        using var e = new TestEnv();
        var catalog = new ServiceCatalog(e.Factory, e.Time);
        var (old, _) = await catalog.SaveAsync(Full(), "t");
        old!.Active = false;
        Assert.Null((await catalog.SaveAsync(old, "t")).Error);

        Assert.Equal("DuplicateNameInactive", (await catalog.SaveAsync(Full(), "t")).Error);                       // creating
        Assert.Equal("DuplicateNameInactive", (await catalog.SaveAsync(Full(), "t", copiedFromId: old.Id)).Error); // copying
        var other = Full(); other.Subtitle = "Uitgifte 2027";
        var (renamed, err) = await catalog.SaveAsync(other, "t");
        Assert.Null(err);
        renamed!.Subtitle = "Uitgifte 2021";
        Assert.Equal("DuplicateNameInactive", (await catalog.SaveAsync(renamed, "t")).Error);                      // renaming

        // Is there also an active service with the same name and subtitle, then the existing message stays.
        using (var db = e.Factory.CreateDbContext()) { db.Services.Add(Full()); db.SaveChanges(); }
        Assert.Equal("DuplicateName", (await catalog.SaveAsync(Full(), "t")).Error);
        Assert.Equal("Er bestaat al een niet-actieve dienst met deze naam en ondertitel. Hernoem die dienst of zet hem terug, of kies een andere ondertitel (bijvoorbeeld het jaar) voor een nieuwe ronde.",
            ServiceTexts.DuplicateNameInactive);
    }

    [Fact]
    public async Task A_service_is_not_a_duplicate_of_itself_and_existing_duplicates_stay_editable()
    {
        using var e = new TestEnv();
        var catalog = new ServiceCatalog(e.Factory, e.Time);
        var (a, _) = await catalog.SaveAsync(Full(), "t");
        a!.SlotMinutes = 20;
        Assert.Null((await catalog.SaveAsync(a, "t")).Error);   // unchanged name: no conflict with itself

        // A duplicate from before this rule (written directly to the database).
        int dupId;
        using (var db = e.Factory.CreateDbContext()) { var d = Full(); db.Services.Add(d); db.SaveChanges(); dupId = d.Id; }
        var dup = Full(); dup.Id = dupId; dup.Instructions = "Andere instructies";
        Assert.Null((await catalog.SaveAsync(dup, "t")).Error);
        dup.Active = false;
        Assert.Null((await catalog.SaveAsync(dup, "t")).Error);
    }

    [Fact]
    public async Task Archive_and_restore_write_their_own_audit_lines()
    {
        using var e = new TestEnv();
        var catalog = new ServiceCatalog(e.Factory, e.Time);
        var (s, _) = await catalog.SaveAsync(Full(), "beheerder1");
        using (var db = e.Factory.CreateDbContext()) { db.Reservations.Add(Booked(s!.Id)); db.SaveChanges(); }

        s.Active = false;
        await catalog.SaveAsync(s, "beheerder1");
        Assert.DoesNotContain(await e.Booking.GetServicesAsync(), x => x.Id == s.Id);
        var archived = Audit(e).Last();
        Assert.Equal(AuditTexts.ServiceArchivedText, archived.Action);
        Assert.Equal("beheerder1", archived.Who);
        Assert.Contains("Telefoon vervangen", archived.Details);
        Assert.Contains("1 toekomstige afspraak blijft staan", archived.Details);
        Assert.DoesNotContain(Audit(e), a => a.Action == AuditTexts.ServiceChangedText);   // only Active changed

        s.Active = true;
        await catalog.SaveAsync(s, "beheerder1");
        Assert.Contains(await e.Booking.GetServicesAsync(), x => x.Id == s.Id);
        Assert.Equal(AuditTexts.ServiceRestoredText, Audit(e).Last().Action);
        using (var db = e.Factory.CreateDbContext()) Assert.Equal(1, db.Reservations.Count(r => r.ServiceId == s.Id));   // reservations untouched
    }

    [Fact]
    public async Task Archiving_together_with_another_change_writes_both_lines()
    {
        using var e = new TestEnv();
        var catalog = new ServiceCatalog(e.Factory, e.Time);
        var (s, _) = await catalog.SaveAsync(Full(), "t");
        s!.Active = false; s.Instructions = "Nieuw";
        await catalog.SaveAsync(s, "t");
        // The changed instructions also give the line that names the changed text, without the text.
        var last = Audit(e).TakeLast(3).ToList();
        Assert.Equal(new[] { AuditTexts.ServiceChangedText, AuditTexts.ServiceTextsChangedText, AuditTexts.ServiceArchivedText }, last.Select(a => a.Action));
        Assert.Equal("Telefoon vervangen (uitgifte 2021): instructies", last[1].Details);
    }

    [Fact]
    public async Task Creating_a_copy_writes_an_audit_line_with_the_original()
    {
        using var e = new TestEnv();
        var catalog = new ServiceCatalog(e.Factory, e.Time);
        var (source, _) = await catalog.SaveAsync(Full(), "t");
        await catalog.SaveAsync(((await catalog.PrepareCopyAsync(source!.Id))!.Value.Service), "beheerder2", source.Id);
        var line = Audit(e).Last(a => a.Action != AuditTexts.ServiceAccessChangedText);   // Full() shows without access: also a rules line
        Assert.Equal(AuditTexts.ServiceCopiedText, line.Action);
        Assert.Equal("beheerder2", line.Who);
        Assert.Contains("Telefoon vervangen (kopie)", line.Details);
        Assert.Contains($"kopie van: Telefoon vervangen (id {source.Id})", line.Details);
        Assert.Equal(AuditTexts.ServiceCreatedText, Audit(e).First(a => a.Details.StartsWith("Telefoon vervangen (uitgifte")).Action);
    }
}

public class ServiceAccessTests
{
    private static System.Security.Claims.ClaimsPrincipal User(string role) =>
        new(new System.Security.Claims.ClaimsIdentity(new[] { new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, role) }, "AdminCookie"));

    [Fact] public void Desk_may_not_manage_services() => Assert.False(AdminAccess.IsAdmin(User(Roles.Desk)));
    [Fact] public void Admin_may_manage_services() => Assert.True(AdminAccess.IsAdmin(User(Roles.Admin)));

    [Fact]
    public void All_service_endpoints_are_in_the_admin_only_group()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        var lines = File.ReadAllLines(Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "Program.cs"));
        Assert.Contains(lines, l => l.Trim() == "var admin = app.MapGroup(\"/api/admin\").RequireAuthorization(AuthPolicies.Admin);");
        var serviceRoutes = lines.Where(l => l.Contains(".Map") && l.Contains("\"/services")).ToList();
        Assert.Contains(serviceRoutes, l => l.Contains("/copy"));
        // The public tile list (/api/services) is in the user group; everything else must be admin-only.
        Assert.All(serviceRoutes.Where(l => !l.TrimStart().StartsWith("api.MapGet(\"/services\"")), l => Assert.StartsWith("admin.Map", l.TrimStart()));
    }
}
