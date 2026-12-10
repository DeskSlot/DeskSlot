using System.Text.RegularExpressions;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>A service without a subtitle is shown without empty brackets ("Pas inleveren", not "Pas inleveren ()").</summary>
public class ServiceLabelTests
{
    [Theory]
    [InlineData("Laptop vervangen", "uitgifte 2021", "Laptop vervangen (uitgifte 2021)")]
    [InlineData("Pas inleveren", "", "Pas inleveren")]
    [InlineData("Pas inleveren", "   ", "Pas inleveren")]
    [InlineData("Pas inleveren", null, "Pas inleveren")]
    [InlineData(" Pas inleveren ", " 2026 ", "Pas inleveren (2026)")]
    public void The_subtitle_is_only_added_when_there_is_one(string name, string? subtitle, string expected) =>
        Assert.Equal(expected, ServiceNaming.Label(name, subtitle));

    [Fact]
    public async Task Audit_lines_of_a_service_without_subtitle_have_no_empty_brackets()
    {
        using var e = new TestEnv();
        var catalog = new ServiceCatalog(e.Factory, e.Time);
        var (s, error) = await catalog.SaveAsync(new Service { Name = "Pas inleveren", Subtitle = "  ", Icon = "laptop", Active = true }, "beheerder1");
        Assert.Null(error);
        s!.Active = false;
        await catalog.SaveAsync(s, "beheerder1");
        s.Active = true;
        await catalog.SaveAsync(s, "beheerder1");

        using var db = e.Factory.CreateDbContext();
        var lines = db.AuditLog.ToList().Select(a => a.Shown()).Where(a => a.Details.StartsWith("Pas inleveren")).ToList();
        Assert.Equal(3, lines.Count);   // created, archived, restored
        Assert.All(lines, a => Assert.DoesNotContain("(", a.Details));
        Assert.Contains(lines, a => a.Details == "Pas inleveren");
    }

    [Fact]
    public void The_appointment_text_of_a_service_without_subtitle_has_no_empty_brackets()
    {
        var r = new Reservation { Id = Guid.NewGuid(), Name = "Naam ABCD", Email = "abcd@voorbeeld.nl",
            StartUtc = new DateTime(2026, 10, 12, 7, 0, 0, DateTimeKind.Utc), EndUtc = new DateTime(2026, 10, 12, 7, 25, 0, DateTimeKind.Utc) };
        var data = CalendarAppointment.Build(r, new Service { Name = "Pas inleveren", Subtitle = " " }, "Europe/Amsterdam", new CalendarOptions(), "");
        Assert.Equal("Pas inleveren – Naam ABCD", data.Subject);
        Assert.StartsWith("Beste Naam ABCD, je hebt een afspraak voor Pas inleveren op ", MailText.Of(data.Body));
    }

    [Fact]
    public void The_booking_screen_adds_the_subtitle_only_through_svcLabel()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DeskSlot.slnx"))) root = Path.GetDirectoryName(root)!;
        var lines = File.ReadAllLines(Path.Combine(root, "src", "DeskSlot.Web", "wwwroot", "js", "app.js"));
        Assert.Single(lines, l => l.StartsWith("const svcLabel = "));
        // No other line puts a subtitle between brackets itself.
        Assert.DoesNotContain(lines, l => !l.StartsWith("const svcLabel = ") && Regex.IsMatch(l, @"\(\$\{[^}]*subtitle"));
        Assert.Equal(4, lines.Count(l => l.Contains("svcLabel(")));   // my appointments, above the calendar, summary, booked
    }
}
