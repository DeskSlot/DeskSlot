using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>
/// No data of a real organisation in the files that become public: every file in Git except the private files and
/// binary files is checked with generic patterns only. A SID must be the example S-1-5-21-1111111111-…; an IPv4
/// address must be 127.0.0.1, 0.0.0.0 or in a documentation range (192.0.2.0/24, 198.51.100.0/24, 203.0.113.0/24); an
/// e-mail address must use a reserved example domain; a host name must not end in .local or .lan. A few test values
/// need such an address on purpose; they are listed per file and value with the reason. No real name, host name or
/// domain is ever listed here.
/// </summary>
public class OrganisationDataTests
{
    /// <summary>Reserved for examples (RFC 2606 and RFC 6761): example.com/.net/.org, the TLDs .example, .test and .invalid, and the Dutch example domains of the project.</summary>
    private static readonly string[] ExampleDomains =
        ["voorbeeld.nl", "example.nl", "example.com", "example.net", "example.org", "example", "test", "invalid"];

    /// <summary>
    /// Test values that need an address outside the rules, per file: the exact value and the reason. A value is only
    /// allowed in its own file.
    /// </summary>
    public static readonly Dictionary<string, (string[] Values, string Reason)> Exceptions = new()
    {
        ["tests/DeskSlot.Tests/SecurityTests.cs"] =
            (["10.1.0.0", "10.1.2.3", "10.2.0.0", "192.168.0.0"], "tests of IP ranges with private addresses (RFC 1918), as an organisation would enter them"),
        ["tests/DeskSlot.Tests/AppUrlSettingsTests.cs"] = (["10.1.2.3"], "an IP address must be refused as web address"),
        ["tests/DeskSlot.WebTests/AppointmentApiTests.cs"] = (["10.1.2.3"], "an IP address must be refused as web address"),
        ["tests/DeskSlot.Tests/AppointmentHtmlTests.cs"] = (["192.168.1.10"], "an IP address must be refused as link"),
        ["tests/DeskSlot.Tests/CalendarAddressTests.cs"] = (["abcd@ander-domein.nl"], "an address outside the allowed receiving domains"),
        ["tests/DeskSlot.Tests/BookingServiceTests.cs"] = (["a@b.nl"], "a short made-up address as test value"),
        ["tests/DeskSlot.Tests/EwsAddressTests.cs"] = (["jan@-voorbeeld.nl"], "an invalid domain that must be refused"),
        ["src/DeskSlot.Core/IpRange.cs"] = (["010.0.0.1"], "the octal notation that is refused, in a comment"),
        ["tests/DeskSlot.Tests/DeployScriptTests.cs"] = (["appsettings.local"], "a file name that the test of the scripts skips, not a host name"),
        ["docs/TECHNISCHE-NASLAG.md"] = (["2.5.29.17"], "the OID of the subject alternative name of a certificate, not an address"),
    };

    private static readonly Regex Ipv4 = new(@"(?<![\d.])(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})(?![\d.])");
    private static readonly Regex Sid = new(@"S-1-5-21-[\d-]+");
    private static readonly Regex Mail = new(@"[A-Za-z0-9._%+-]+@([A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,})");

    /// <summary>
    /// A host name on .local or .lan, in lower case, as a whole word between spaces, quotes, slashes or the start and
    /// end of a value; a name in code (TimeZoneInfo.Local, st.signin.local, a key like settings.local-login) is no host name.
    /// </summary>
    private static readonly Regex Host = new(@"(?<=^|[\s""'`/@\\=:>\[])[a-z0-9-]+(?:\.[a-z0-9-]+)*\.(?:local|lan)(?=$|[\s""'`/:,;<\]])");

    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }

    /// <summary>All files in Git, relative with forward slashes.</summary>
    public static List<string> GitFiles(string root)
    {
        var start = new ProcessStartInfo("git", "ls-files -z") { WorkingDirectory = root, RedirectStandardOutput = true, UseShellExecute = false };
        using var p = Process.Start(start)!;
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
        return output.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    /// <summary>This test itself: it holds made-up examples of every kind, to show that the patterns find them.</summary>
    private const string Self = "tests/DeskSlot.Tests/OrganisationDataTests.cs";

    /// <summary>The files that stay in the private repository: the one shared list.</summary>
    public static bool IsPrivate(string file) => PrivateFiles.IsPrivate(file);

    /// <summary>All organisation data in one line, without the exceptions.</summary>
    public static IEnumerable<string> Hits(string line)
    {
        foreach (Match m in Ipv4.Matches(line))
        {
            var p = m.Groups.Values.Skip(1).Select(g => int.Parse(g.Value)).ToArray();
            if (p.Any(x => x > 255) || p[0] == 0 || m.Value == "127.0.0.1") continue;
            if ((p[0], p[1], p[2]) is (192, 0, 2) or (198, 51, 100) or (203, 0, 113)) continue;
            yield return $"IP-adres: {m.Value}";
        }
        foreach (Match m in Sid.Matches(line))
            if (!m.Value.StartsWith("S-1-5-21-1111111111", StringComparison.Ordinal)) yield return $"SID: {m.Value}";
        foreach (Match m in Mail.Matches(line))
        {
            var domain = m.Groups[1].Value.ToLowerInvariant();
            if (!ExampleDomains.Any(d => domain == d || domain.EndsWith("." + d, StringComparison.Ordinal))) yield return $"e-mailadres: {m.Value}";
        }
        foreach (Match m in Host.Matches(line)) yield return $"hostnaam: {m.Value}";
    }

    [Fact]
    public void The_public_files_hold_no_organisation_data()
    {
        var root = RepoRoot();
        var found = new List<string>();
        foreach (var file in GitFiles(root).Where(f => !IsPrivate(f) && f != Self))
        {
            var path = Path.Combine(root, file);
            if (!File.Exists(path)) continue;
            var bytes = File.ReadAllBytes(path);
            if (bytes.AsSpan(0, Math.Min(bytes.Length, 8000)).IndexOf((byte)0) >= 0) continue;
            string text;
            try { text = new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException) { continue; }
            var allowed = Exceptions.GetValueOrDefault(file).Values ?? [];
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
                found.AddRange(Hits(lines[i]).Where(h => !allowed.Any(a => h.EndsWith(": " + a, StringComparison.Ordinal)))
                    .Select(h => $"{file}:{i + 1}: {h}"));
        }
        Assert.True(found.Count == 0,
            $"{found.Count} gegevens die op een echte organisatie kunnen wijzen (gebruik een voorbeeldwaarde):\n" + string.Join("\n", found));
    }

    [Fact]
    public void Every_exception_still_exists()
    {
        var root = RepoRoot();
        foreach (var (file, (values, _)) in Exceptions)
        {
            var path = Path.Combine(root, file);
            if (PrivateFiles.IsPrivate(file) && !File.Exists(path)) continue;   // a private file is absent in the export
            Assert.True(File.Exists(path), file);
            var text = File.ReadAllText(path);
            Assert.All(values, v => Assert.True(text.Contains(v), $"{file}: {v}"));
        }
    }

    [Fact]
    public void The_private_files_are_skipped()
    {
        Assert.All(PrivateFiles.Files, f => Assert.True(IsPrivate(f), f));
        Assert.All(PrivateFiles.Folders, d => Assert.True(IsPrivate(d + "x.md"), d));
        Assert.False(IsPrivate("README.md"));
        Assert.False(IsPrivate("docs/FO-DeskSlot.md"));
    }

    [Theory]
    [InlineData("server 10.20.30.40")]
    [InlineData("range 172.16.5.0/24")]
    [InlineData("gateway 192.168.10.1")]
    [InlineData("public 8.8.8.8")]
    [InlineData("S-1-5-21-123456789-987654321-111111111-1001")]
    [InlineData("mail jan@bedrijf.nl")]
    [InlineData("\"dc01.corp.local\"")]
    [InlineData("https://fileserver.lan/share")]
    public void Each_kind_is_found(string line) => Assert.NotEmpty(Hits(line));

    [Theory]
    [InlineData("listen on 127.0.0.1 and 0.0.0.0")]
    [InlineData("example 192.0.2.10, 198.51.100.7 and 203.0.113.200")]
    [InlineData("version 0.1.0.0")]
    [InlineData("S-1-5-21-1111111111-2222222222-3333333333-1001")]
    [InlineData("jan@voorbeeld.nl, piet@sub.example.nl, x@example.com, y@elders.example, z@example.org")]
    [InlineData("TimeZoneInfo.Local.Id")]
    [InlineData("if (st.signin && (st.signin.sso || st.signin.local))")]
    [InlineData("public const string LocalLogin = \"settings.local-login\";")]
    [InlineData("appsettings.Local.json")]
    public void Ordinary_text_is_not_organisation_data(string line) => Assert.Empty(Hits(line));
}
