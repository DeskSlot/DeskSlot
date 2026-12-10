using System.Xml.Linq;
using DeskSlot.Core;
using DeskSlot.Data.Ews;

namespace DeskSlot.Tests;

/// <summary>The text of the appointment goes to Exchange as HTML, escaped as XML text in the SOAP message.</summary>
public class EwsHtmlBodyTests
{
    private static readonly XNamespace T = "http://schemas.microsoft.com/exchange/services/2006/types";

    private static AppointmentData Data(string name, string instructions) => CalendarAppointment.Build(
        new Reservation
        {
            Id = Guid.Parse("11111111-2222-3333-4444-555555555555"), Name = name, Email = "collega1@voorbeeld.nl",
            StartUtc = new DateTime(2026, 10, 26, 8, 0, 0, DateTimeKind.Utc), EndUtc = new DateTime(2026, 10, 26, 8, 25, 0, DateTimeKind.Utc)
        },
        new Service { Name = "Laptop vervangen", Instructions = instructions },
        "Europe/Amsterdam", new CalendarOptions(), "https://deskslot.example.nl/", MailFrame.Default);

    [Theory]
    [InlineData("Collega1", "<p>Neem je laptop &amp; lader mee.</p>")]
    [InlineData("A <b>vet</b> ]]> Z", "<p>]]&gt; &lt;/t:Body&gt;</p>")]
    [InlineData("<![CDATA[x]]>", "<script>alert(1)</script><p>Tekst</p>")]
    public void The_html_is_in_the_message_as_text_and_breaks_nothing(string name, string instructions)
    {
        var data = Data(name, instructions);
        foreach (var xml in new[] { EwsSoap.CreateAppointment(data, "balie@voorbeeld.nl"), EwsSoap.UpdateAppointment("AAMk", data) })
        {
            var doc = XDocument.Parse(xml);   // still well-formed XML
            var body = doc.Descendants(T + "Body").Single();
            Assert.Equal("HTML", (string)body.Attribute("BodyType")!);
            Assert.Equal(data.Body.Replace("\r\n", "\n"), body.Value.Replace("\r\n", "\n"));   // exactly the HTML of the app
            Assert.False(body.HasElements);
            Assert.DoesNotContain("<![CDATA[", xml.Replace("&lt;![CDATA[", ""));
        }
        Assert.DoesNotContain("<script", data.Body);
        Assert.Equal("Beste " + name + ", je hebt een afspraak voor Laptop vervangen op maandag 26 oktober 2026 om 09:00.", MailText.Of(data.Body).Split("\n\n")[0]);
    }

    [Fact]
    public void Finding_an_item_does_not_depend_on_the_text()
    {
        var a = EwsSoap.FindByReservation(Guid.Parse("11111111-2222-3333-4444-555555555555"), "balie@voorbeeld.nl");
        Assert.DoesNotContain("t:Body", a);
        Assert.DoesNotContain("BodyType", a);
        Assert.Contains(EwsSoap.ReservationProperty, a);
    }
}
