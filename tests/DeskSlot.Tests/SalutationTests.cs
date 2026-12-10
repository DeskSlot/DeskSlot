using AngleSharp.Html.Parser;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>
/// The first name and the placeholder {aanhef}: the fallback in one place, the claim, the
/// storage at sign-in, and the four mails that use it (not the day report).
/// </summary>
public class SalutationTests
{
    private static readonly MailColors Colors = new("#f4f7fb", "#ffffff", "#1b2430", "#556070", "#0b4a8f", "#ffffff", "#cfd9e6", "#e6eef9", "'Segoe UI', Arial, sans-serif");

    [Theory]
    // 1. A first name wins, whatever the display name is.
    [InlineData("Jan", "Vries, Jan de", "Beste Jan,")]
    [InlineData("  Jan  ", "", "Beste Jan,")]
    [InlineData("Anne  Marie", "Jansen, A.M.", "Beste Anne Marie,")]
    // 2. No first name, a comma: the part after the first comma, trimmed; the prefix stays on purpose.
    [InlineData(null, "Vries, Jan de", "Beste Jan de,")]
    [InlineData("", "  Vries ,   Jan   de  ", "Beste Jan de,")]
    [InlineData("   ", "Vries, Jan, de", "Beste Jan, de,")]
    // A comma at the end: the name before it, as without a comma.
    [InlineData(null, "Vries,", "Beste Vries,")]
    // 3. No comma: the whole display name.
    [InlineData(null, "Jan de Vries", "Beste Jan de Vries,")]
    [InlineData(null, "Servicedesk\tBalie", "Beste Servicedesk Balie,")]
    // 4. Nothing at all.
    [InlineData(null, null, "Goedendag,")]
    [InlineData("", "   ", "Goedendag,")]
    [InlineData(null, ",", "Goedendag,")]
    [InlineData(null, " , ", "Goedendag,")]
    public void The_salutation_falls_back_from_first_name_to_display_name(string? given, string? display, string expected) =>
        Assert.Equal(expected, Salutation.For(given, display));

    [Fact]
    public void The_sentences_are_in_one_place()
    {
        Assert.Equal("Beste {0},", AppointmentTexts.SalutationWithName);
        Assert.Equal("Goedendag,", AppointmentTexts.SalutationWithoutName);
        Assert.Contains("aanhef", AppointmentHtml.Placeholders);
    }

    [Fact]
    public void A_name_with_html_is_encoded_and_never_filled_in_again()
    {
        var v = new AppointmentValues("Vries, <b>Jan</b> {link}", "Laptop", "maandag", "10:00", "", "https://deskslot.example.nl/");
        var html = AppointmentHtml.Content("<p>{aanhef} tot dan.</p>", v, Colors);
        Assert.Contains("Beste &lt;b&gt;Jan&lt;/b&gt; {link}, tot dan.", html);
        Assert.DoesNotContain("<b>", html);
        Assert.DoesNotContain("<a", html);

        var given = AppointmentHtml.Content("<p>{aanhef}</p>", v with { GivenName = "<script>x</script>" }, Colors);
        Assert.Equal("Beste <script>x</script>,", new HtmlParser().ParseDocument(given).QuerySelector("p")!.TextContent);
        Assert.DoesNotContain("<script>", given);
    }

    [Fact]
    public void Naam_stays_the_whole_display_name_next_to_aanhef()
    {
        var v = new AppointmentValues("Vries, Jan de", "Laptop", "maandag", "10:00", "", "", GivenName: "Jan");
        Assert.Equal("Beste Jan, (Vries, Jan de)", MailText.Of(AppointmentHtml.Content("<p>{aanhef} ({naam})</p>", v, Colors)));
    }

    [Fact]
    public void The_four_default_texts_start_with_aanhef_and_the_day_report_does_not_use_it()
    {
        foreach (var t in new[] { AppointmentTexts.DefaultTemplate, ReminderTexts.DefaultTemplate, InvitationTexts.DefaultTemplate, CancellationTexts.DefaultTemplate })
        {
            Assert.StartsWith("<p>{aanhef}", t);
            Assert.DoesNotContain("Beste {naam}", t);
        }
        Assert.DoesNotContain("{aanhef}", DayReportMailTexts.DefaultTemplate);
        // In the day report (to the desk) {aanhef} stays as typed, like {reden} elsewhere.
        var (_, html) = DayReportMail.Build(new DateOnly(2026, 11, 9), 3, null,
            new DayReportMailOptions { Text = "<p>{aanhef} {aantal}</p>" }, "https://deskslot.example.nl/");
        Assert.Contains("{aanhef} 3 afspraken", MailText.Of(html));
    }

    private static readonly Service Svc = new() { Name = "Laptop vervangen", Subtitle = "", Instructions = "" };
    private static readonly DateTime Start = new(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);
    private const string Url = "https://deskslot.example.nl/";

    [Fact]
    public void The_mails_use_the_first_name_and_otherwise_the_display_name()
    {
        var (_, rem) = ReminderMail.Build("Vries, Jan de", Svc, Start, "Europe/Amsterdam", Url, new ReminderOptions(), givenName: "Jan");
        Assert.Contains("Beste Jan, dit is een herinnering", rem);
        var (_, rem2) = ReminderMail.Build("Vries, Jan de", Svc, Start, "Europe/Amsterdam", Url, new ReminderOptions());
        Assert.Contains("Beste Jan de, dit is een herinnering", rem2);

        var (_, inv) = InvitationMail.Build("Vries, Jan de", Svc, Start, "Europe/Amsterdam", Url, new InvitationOptions(), "", givenName: "Jan");
        Assert.Contains(">Beste Jan,</p>", inv);
        var (_, can) = CancellationMail.Build("Vries, Jan de", Svc, Start, "Europe/Amsterdam", "Storing", Url, new CancellationOptions(), "");
        Assert.Contains(">Beste Jan de,</p>", can);

        var r = new Reservation { Id = Guid.NewGuid(), Name = "Vries, Jan de", StartUtc = Start, EndUtc = Start.AddMinutes(25) };
        var appt = CalendarAppointment.Build(r, Svc, "Europe/Amsterdam", new CalendarOptions(), Url, givenName: "Jan");
        Assert.StartsWith("Beste Jan, je hebt een afspraak voor Laptop vervangen", MailText.Of(appt.Body));
        // The subject and the attendee keep the whole name.
        Assert.Contains("Vries, Jan de", appt.Subject);
    }

    [Fact]
    public void An_own_saved_text_with_naam_is_never_changed()
    {
        var own = new ReminderOptions { Text = "<p>Beste {naam}, tot morgen.</p>" };
        var (_, html) = ReminderMail.Build("Vries, Jan de", Svc, Start, "Europe/Amsterdam", Url, own, givenName: "Jan");
        Assert.Contains("Beste Vries, Jan de, tot morgen.", html);
    }

    // ---------------- the claim ----------------

    [Fact]
    public void The_claim_is_optional_and_read_only_when_set()
    {
        var claims = new[] { ("sub", "abc"), ("name", "Vries, Jan de"), ("given_name", "  Jan ") };
        var none = OidcClaimMap.From(_ => null);
        Assert.Equal("", none.GivenName);
        Assert.Equal("", none.Profile(claims)!.GivenName);
        var role = Assert.Single(none.Resolve(claims), x => x.Role == OidcRole.GivenName);
        Assert.Null(role.ClaimType);

        var set = OidcClaimMap.From(k => k == "GivenName" ? " given_name " : null);
        Assert.Equal("given_name", set.GivenName);
        Assert.Equal("Jan", set.Profile(claims)!.GivenName);
        Assert.Equal("", set.Profile(new[] { ("sub", "abc"), ("given_name", "  ") })!.GivenName);
        Assert.Equal(new[] { "  Jan " }, Assert.Single(set.Resolve(claims), x => x.Role == OidcRole.GivenName).Values);
    }

    [Fact]
    public void The_portal_keeps_the_claim_checks_it_and_names_it_in_the_audit_line()
    {
        var o = new SsoPortalOptions { ClaimGivenName = "given_name" };
        Assert.Equal("given_name", o.ToSettings(null).Claims.GivenName);
        Assert.Equal("given_name", SsoPortalOptions.FromSettings(o.ToSettings(null)).ClaimGivenName);
        Assert.Contains(o.AuditValues(), v => v.Field == AuditSsoFields.ClaimGivenName && (string)v.Value == "given_name");
        Assert.Contains(SsoPortalTexts.ClaimInvalid("voornaam"), SsoPortalRules.Validate(new SsoPortalOptions { ClaimGivenName = "a\nb" }));
        Assert.Empty(SsoPortalRules.Validate(new SsoPortalOptions { ClaimGivenName = "" }));
    }

    [Fact]
    public async Task The_first_name_is_stored_with_the_user_and_updated_at_every_sign_in()
    {
        using var e = new TestEnv();
        var users = new SsoUsers(e.Factory, e.Time);
        SsoProfile P(string given) => new("AAECAwQFBgcICQoLDA0ODw==", "Vries, Jan de", "jan@voorbeeld.nl", "Voorbeeldorganisatie", "", "jvri", given);
        var id = (await users.SignInAsync("https://idp.voorbeeld.nl/adfs", P("Jan"))).User!.Id;
        Assert.Equal("Jan", await PeopleStore.GivenNameAsync(e.Factory, id));
        await users.SignInAsync("https://idp.voorbeeld.nl/adfs", P(""));
        Assert.Equal("", await PeopleStore.GivenNameAsync(e.Factory, id));
        // A test user (no row in Users): null, so {aanhef} falls back on the name of the appointment.
        Assert.Null(await PeopleStore.GivenNameAsync(e.Factory, "USER1"));
        // Never copied anywhere else: the reservation has no column for it.
        Assert.DoesNotContain(typeof(Reservation).GetProperties(), p => p.Name.Contains("Given", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_appointment_in_the_agenda_uses_the_first_name_of_the_user()
    {
        using var o = new OutboxEnv();
        using (var db = o.E.Factory.CreateDbContext())
        {
            db.Users.Add(new AppUser { Id = "ABCD", DisplayName = "Naam ABCD", GivenName = "Jan" });
            db.SaveChanges();
        }
        await o.Book();
        await o.Run();
        Assert.StartsWith("Beste Jan, je hebt een afspraak voor ", MailText.Of(o.Fake.Items["item-1"].Body));

        // Without a row in Users (a test user): the name of the appointment.
        await o.Book("EFGH", 3);
        await o.Run();
        Assert.StartsWith("Beste Naam EFGH, je hebt een afspraak voor ", MailText.Of(o.Fake.Items["item-2"].Body));
    }
}
