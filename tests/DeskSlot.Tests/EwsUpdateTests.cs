using System.Net;
using System.Text.RegularExpressions;
using DeskSlot.Core;
using DeskSlot.Data.Ews;

namespace DeskSlot.Tests;

/// <summary>UpdateItem and DeleteItem as they go over the wire, and the answers (the samples are real, anonymised answers).</summary>
public class EwsUpdateTests
{
    private const string ItemId = "AAMkdm9vcmJlZWxkLWFmc3ByYWFrLWlk";

    // Monday 26 October 2026 09:00 in Amsterdam, the first workday after the change to winter time: 08:00 UTC.
    private static AppointmentData Data(CalendarAttendee? attendee) => new(Guid.Parse("11111111-2222-3333-4444-555555555555"),
        "Laptop vervangen – Collega1", new DateTime(2026, 10, 26, 8, 0, 0, DateTimeKind.Utc), new DateTime(2026, 10, 26, 8, 25, 0, DateTimeKind.Utc),
        "Europe/Amsterdam", "Servicebalie", "Reservering Servicedesk",
        "Beste Collega1, je hebt een afspraak voor Laptop vervangen op maandag 26 oktober 2026 om 09:00.\n\nNeem je laptop & lader mee.", attendee);

    private static readonly CalendarAttendee Colleague = new("Collega1", "collega1@voorbeeld.nl");

    [Fact]
    public void UpdateItem_moves_the_item_overwrites_and_tells_the_attendee()
    {
        var xml = EwsSoap.UpdateAppointment(ItemId, Data(Colleague));
        Assert.Contains("""<t:RequestServerVersion Version="Exchange2013_SP1" />""", xml);
        Assert.Contains("""<m:UpdateItem ConflictResolution="AlwaysOverwrite" SendMeetingInvitationsOrCancellations="SendToAllAndSaveCopy">""", xml);
        Assert.Contains($"""<t:ItemChange><t:ItemId Id="{ItemId}" /><t:Updates>""", xml);
        Assert.DoesNotContain("ChangeKey", xml);   // AlwaysOverwrite: the app owns the item
        Assert.Contains("""<t:SetItemField><t:FieldURI FieldURI="calendar:Start" /><t:CalendarItem><t:Start>2026-10-26T08:00:00Z</t:Start></t:CalendarItem></t:SetItemField>""", xml);
        Assert.Contains("""<t:SetItemField><t:FieldURI FieldURI="calendar:End" /><t:CalendarItem><t:End>2026-10-26T08:25:00Z</t:End></t:CalendarItem></t:SetItemField>""", xml);
        Assert.Contains("""<t:SetItemField><t:FieldURI FieldURI="calendar:StartTimeZone" /><t:CalendarItem><t:StartTimeZone Id="W. Europe Standard Time" /></t:CalendarItem></t:SetItemField>""", xml);
        Assert.Contains("""<t:SetItemField><t:FieldURI FieldURI="calendar:EndTimeZone" /><t:CalendarItem><t:EndTimeZone Id="W. Europe Standard Time" /></t:CalendarItem></t:SetItemField>""", xml);
        Assert.Contains("<t:SetItemField><t:FieldURI FieldURI=\"item:Body\" /><t:CalendarItem><t:Body BodyType=\"HTML\">Beste Collega1, je hebt een afspraak voor Laptop vervangen op maandag 26 oktober 2026 om 09:00.\r\n\r\nNeem je laptop &amp; lader mee.</t:Body></t:CalendarItem></t:SetItemField>", xml);
        // Hidden property, category, location, subject and attendees stay as they are.
        foreach (var untouched in new[] { "ExtendedProperty", "DeskSlotReservationId", "Categories", "Location", "Subject", "RequiredAttendees", "DeleteItemField", "AppendToItemField" })
            Assert.DoesNotContain(untouched, xml);
        Assert.DoesNotContain("Impersonat", xml);
    }

    [Fact]
    public void UpdateItem_without_an_attendee_sends_nothing()
    {
        Assert.Contains("""SendMeetingInvitationsOrCancellations="SendToNone">""", EwsSoap.UpdateAppointment(ItemId, Data(null)));
    }

    [Fact]
    public void DeleteItem_moves_to_deleted_items_and_sends_a_cancellation_only_with_an_attendee()
    {
        var xml = EwsSoap.DeleteAppointment(ItemId, notifyAttendee: true);
        Assert.Contains($"""<m:DeleteItem DeleteType="MoveToDeletedItems" SendMeetingCancellations="SendToAllAndSaveCopy"><m:ItemIds><t:ItemId Id="{ItemId}" /></m:ItemIds></m:DeleteItem>""", xml);
        Assert.DoesNotContain("HardDelete", xml);
        Assert.DoesNotContain("SoftDelete", xml);
        Assert.Contains("""SendMeetingCancellations="SendToNone">""", EwsSoap.DeleteAppointment(ItemId, notifyAttendee: false));
    }

    [Fact]
    public void The_real_samples_from_the_lab_are_read()
    {
        // Real answers (anonymised), so without the header line for made-up samples.
        foreach (var name in new[] { "UpdateItem-success.xml", "UpdateItem-item-not-found.xml", "DeleteItem-success.xml", "DeleteItem-item-not-found.xml", "FindItem-no-results.xml" })
            Assert.DoesNotContain("Verzonnen voorbeeld", EwsSamples.Sample(name));

        var updated = EwsSoap.Parse(EwsSamples.Sample("UpdateItem-success.xml"));
        Assert.True(updated.IsSuccess);
        Assert.Equal(ItemId, updated.ItemId);
        Assert.Equal("DwdmVyc2llLTI=", updated.ChangeKey);
        Assert.True(EwsSoap.Parse(EwsSamples.Sample("DeleteItem-success.xml")).IsSuccess);
        Assert.Equal("ErrorItemNotFound", EwsSoap.Parse(EwsSamples.Sample("UpdateItem-item-not-found.xml")).ResponseCode);
        Assert.Equal("ErrorItemNotFound", EwsSoap.Parse(EwsSamples.Sample("DeleteItem-item-not-found.xml")).ResponseCode);
        var none = EwsSoap.Parse(EwsSamples.Sample("FindItem-no-results.xml"));
        Assert.True(none.IsSuccess);
        Assert.Null(none.ItemId);
    }
}

public class EwsUpdateServiceTests
{
    private sealed class Env
    {
        public FakeEwsHandler Handler { get; } = new();
        public FakeProbes Probes { get; } = new();
        public FakeKerberos Kerberos { get; } = new();
        public StaticCalendarOptions Options { get; } = new(new CalendarOptions
        {
            Enabled = true, ServiceUrl = "https://mail.voorbeeld.nl/EWS/Exchange.asmx", Mailbox = "balie@voorbeeld.nl", AllowedDomains = new() { "voorbeeld.nl" }
        });
        public EwsCalendarService Service => new(new EwsClient(Handler, Probes, Kerberos, TimeProvider.System), Options);
        public void Answer(string sample) => Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK, EwsSamples.Sample(sample));
    }

    private static readonly CalendarItemRef Item = new("AAMkdm9vcmJlZWxkLWFmc3ByYWFrLWlk", "Dwdm9vcmJlZWxkLXZlcnNpZQ==");

    private static AppointmentData Data() => new(Guid.NewGuid(), "Onderwerp", new DateTime(2026, 10, 26, 8, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 10, 26, 8, 25, 0, DateTimeKind.Utc), "Europe/Amsterdam", "", "", "Tekst", new CalendarAttendee("Naam", "abcd@voorbeeld.nl"));

    [Fact]
    public async Task Moving_gives_the_new_change_key()
    {
        var env = new Env();
        env.Answer("UpdateItem-success.xml");
        var r = await env.Service.UpdateAsync(Item, Data(), default);
        Assert.Equal(CalendarOutcome.Ok, r.Outcome);
        Assert.Equal(new CalendarItemRef(Item.Id, "DwdmVyc2llLTI="), r.Item);
        Assert.Contains("<m:UpdateItem ", Assert.Single(env.Handler.Bodies));
        Assert.Equal("balie@voorbeeld.nl", env.Handler.Requests[0].Headers.GetValues("X-AnchorMailbox").Single());
    }

    [Fact]
    public async Task An_item_that_is_gone_is_not_found_for_moving_and_cancelling()
    {
        var env = new Env();
        env.Answer("UpdateItem-item-not-found.xml");
        Assert.Equal(CalendarOutcome.NotFound, (await env.Service.UpdateAsync(Item, Data(), default)).Outcome);
        env.Answer("DeleteItem-item-not-found.xml");
        Assert.Equal(CalendarOutcome.NotFound, (await env.Service.CancelAsync(Item, true, default)).Outcome);
    }

    [Fact]
    public async Task Cancelling_sends_DeleteItem_and_succeeds()
    {
        var env = new Env();
        env.Answer("DeleteItem-success.xml");
        Assert.Equal(CalendarOutcome.Ok, (await env.Service.CancelAsync(Item, false, default)).Outcome);
        Assert.Contains("""<m:DeleteItem DeleteType="MoveToDeletedItems" SendMeetingCancellations="SendToNone">""", Assert.Single(env.Handler.Bodies));
    }

    [Fact]
    public async Task Missing_send_as_is_a_lasting_error_also_when_moving_and_cancelling()
    {
        var env = new Env();
        env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK,
            EwsCreateSamples.SendAsDenied.Replace("CreateItemResponse", "UpdateItemResponse"));
        var moved = await env.Service.UpdateAsync(Item, Data(), default);
        Assert.Equal(CalendarOutcome.Permanent, moved.Outcome);
        Assert.Equal(ConnectionTestTexts.SendAsDenied, moved.ErrorText);
        env.Handler.Answer = _ => FakeEwsHandler.Xml(HttpStatusCode.OK,
            EwsCreateSamples.SendAsDenied.Replace("CreateItemResponse", "DeleteItemResponse"));
        Assert.Equal(CalendarOutcome.Permanent, (await env.Service.CancelAsync(Item, true, default)).Outcome);
    }

    [Fact]
    public async Task Moving_and_cancelling_follow_the_same_safety_rules_as_creating()
    {
        // Unknown name: no Kerberos check, no call.
        var env = new Env();
        env.Probes.Dns = new(false, string.Format(ConnectionTestTexts.DnsNotFound, "mail.voorbeeld.nl"), "niet gevonden");
        Assert.Equal(CalendarOutcome.ConnectionProblem, (await env.Service.UpdateAsync(Item, Data(), default)).Outcome);
        Assert.Equal(CalendarOutcome.ConnectionProblem, (await env.Service.CancelAsync(Item, true, default)).Outcome);
        Assert.Equal(0, env.Kerberos.Calls);
        Assert.Empty(env.Handler.Requests);

        // No Kerberos ticket with "Kerberos only": no call.
        env = new Env();
        env.Kerberos.Result = new KerberosResult(false, "TargetUnknown", "geen SPN");
        Assert.Equal(CalendarOutcome.ConnectionProblem, (await env.Service.UpdateAsync(Item, Data(), default)).Outcome);
        Assert.Equal(CalendarOutcome.ConnectionProblem, (await env.Service.CancelAsync(Item, true, default)).Outcome);
        Assert.Empty(env.Handler.Requests);

        // A redirect is reported, not followed.
        env = new Env();
        env.Handler.Answer = _ => { var m = new HttpResponseMessage(HttpStatusCode.Found); m.Headers.Location = new Uri("https://elders.voorbeeld.nl/"); return m; };
        Assert.Equal(CalendarOutcome.ConnectionProblem, (await env.Service.CancelAsync(Item, true, default)).Outcome);
        Assert.Single(env.Handler.Requests);
    }
}

/// <summary>Moving and cancelling added no package and no new way to reach the network (EWS only via EwsClient).</summary>
public class DependencyGuardTests
{
    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DeskSlot.slnx"))) root = Path.GetDirectoryName(root)!;
        return root;
    }

    [Fact]
    public void The_packages_are_the_known_ones()
    {
        var expected = new Dictionary<string, string[]>
        {
            // AngleSharp, AngleSharp.Css and IdentityModel come with HtmlSanitizer and OpenIdConnect; requested directly, so the version is not the minimum.
            // Microsoft.Bcl.Cryptography comes with IdentityModel at a version with a known vulnerability; requested directly at the patched version.
            ["src/DeskSlot.Core/DeskSlot.Core.csproj"] = ["HtmlSanitizer", "AngleSharp", "AngleSharp.Css"],
            ["src/DeskSlot.Data/DeskSlot.Data.csproj"] = ["Microsoft.EntityFrameworkCore.Sqlite", "PDFsharp-MigraDoc", "PDFsharp", "System.Security.Cryptography.Pkcs", "DocumentFormat.OpenXml"],
            ["src/DeskSlot.Web/DeskSlot.Web.csproj"] = ["Microsoft.AspNetCore.Authentication.OpenIdConnect", "Microsoft.IdentityModel.Protocols.OpenIdConnect", "Microsoft.Bcl.Cryptography", "Microsoft.EntityFrameworkCore.Design"],
            ["tests/DeskSlot.Tests/DeskSlot.Tests.csproj"] = ["Microsoft.NET.Test.Sdk", "xunit", "xunit.runner.visualstudio"],
            ["tests/DeskSlot.WebTests/DeskSlot.WebTests.csproj"] = ["Microsoft.AspNetCore.Mvc.Testing", "Microsoft.NET.Test.Sdk", "xunit", "xunit.runner.visualstudio"],
            ["tests/DeskSlot.UiTests/DeskSlot.UiTests.csproj"] = ["Microsoft.NET.Test.Sdk", "xunit", "xunit.runner.visualstudio", "Microsoft.Playwright"],
        };
        foreach (var (project, packages) in expected)
        {
            var text = File.ReadAllText(Path.Combine(Root(), project));
            var found = Regex.Matches(text, "<PackageReference\\s+Include=\"([^\"]+)\"").Select(m => m.Groups[1].Value).Order().ToArray();
            Assert.Equal(packages.Order().ToArray(), found);
        }
    }

    /// <summary>
    /// PDFsharp and MigraDoc stay exactly at 6.2.4, the last version under MIT: 6.5.0 and later are AGPL or commercial.
    /// A higher version, also through a package update or a new lock file, makes
    /// this test fail: raise it only with a new licence decision (THIRD-PARTY.md).
    /// </summary>
    [Fact]
    public void Pdfsharp_stays_at_the_last_mit_version()
    {
        var project = File.ReadAllText(Path.Combine(Root(), "src/DeskSlot.Data/DeskSlot.Data.csproj"));
        Assert.Contains("<PackageReference Include=\"PDFsharp-MigraDoc\" Version=\"[6.2.4]\" />", project);
        Assert.Contains("<PackageReference Include=\"PDFsharp\" Version=\"[6.2.4]\" />", project);
        foreach (var lockFile in new[] { "src/DeskSlot.Data/packages.lock.json", "src/DeskSlot.Web/packages.lock.json" })
        {
            var text = File.ReadAllText(Path.Combine(Root(), lockFile));
            foreach (var id in new[] { "PDFsharp", "PDFsharp-MigraDoc" })
            {
                var resolved = Regex.Matches(text, $"\"{Regex.Escape(id)}\": \\{{[^}}]*?\"resolved\": \"(?<v>[^\"]+)\"").Select(m => m.Groups["v"].Value).Distinct().ToList();
                Assert.Equal(new[] { "6.2.4" }, resolved);
            }
        }
        Assert.Contains("| PDFsharp-MigraDoc | 6.2.4 (exact) | MIT |", File.ReadAllText(Path.Combine(Root(), "THIRD-PARTY.md")));
    }

    [Fact]
    public void Only_the_ews_client_and_the_connection_test_reach_the_network()
    {
        var allowed = new[] { "src/DeskSlot.Data/Ews/EwsClient.cs", "src/DeskSlot.Data/Ews/ConnectionTest.cs", "src/DeskSlot.Data/Sso/OidcConnectionTest.cs", "src/DeskSlot.Data/Topdesk/TopdeskClient.cs", "src/DeskSlot.Data/Net/FastConnect.cs" };
        var network = new Regex(@"\b(HttpClient|SocketsHttpHandler|HttpClientHandler|TcpClient|UdpClient|WebRequest|WebClient|SmtpClient|Socket|Dns)\b\s*[.(]|new\s+(HttpClient|SocketsHttpHandler|HttpClientHandler|TcpClient|UdpClient|Socket|SmtpClient|WebClient)\b");
        var src = Path.Combine(Root(), "src");
        var hits = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => network.IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(Root(), f).Replace('\\', '/'))
            .Where(f => !allowed.Contains(f))
            .ToList();
        Assert.Empty(hits);
    }
}
