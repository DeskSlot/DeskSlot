using DeskSlot.Core;

namespace DeskSlot.Tests;

public class CspReportParserTests
{
    private const string OldFormat = """
        {"csp-report":{"document-uri":"https://deskslot.example.nl/admin/?tab=1","referrer":"https://intranet.example.nl/geheim",
        "violated-directive":"style-src-attr","effective-directive":"style-src-attr","original-policy":"default-src 'self'",
        "blocked-uri":"inline","source-file":"https://deskslot.example.nl/admin/admin.js","line-number":12,"script-sample":"color: red; wachtwoord"}}
        """;

    private const string NewFormat = """
        [{"type":"csp-violation","age":10,"url":"https://deskslot.example.nl/r/AbCdEf0123456789","user_agent":"Mozilla/5.0 Edg/140",
          "body":{"documentURL":"https://deskslot.example.nl/r/AbCdEf0123456789","referrer":"","blockedURL":"https://cdn.example.com/x.js?user=abcd",
          "effectiveDirective":"script-src-elem","originalPolicy":"default-src 'self'","sample":"","disposition":"report","statusCode":200}},
         {"type":"deprecation","body":{"id":"x"}}]
        """;

    [Fact]
    public void The_old_format_keeps_only_directive_blocked_and_page()
    {
        var v = Assert.Single(CspReportParser.Parse(OldFormat, CspReportParser.CspReportType)!);
        Assert.Equal(new CspViolation("style-src-attr", "inline", "/admin/"), v);
    }

    [Fact]
    public void The_new_format_keeps_scheme_and_host_and_hides_the_token()
    {
        var v = Assert.Single(CspReportParser.Parse(NewFormat, CspReportParser.ReportsJsonType)!);
        Assert.Equal(new CspViolation("script-src-elem", "https://cdn.example.com", "/r/…"), v);
    }

    [Theory]
    [InlineData("not json", CspReportParser.CspReportType)]
    [InlineData("[1,2]", CspReportParser.CspReportType)]
    [InlineData("{\"other\":{}}", CspReportParser.CspReportType)]
    [InlineData("not json", CspReportParser.ReportsJsonType)]
    [InlineData("{\"csp-report\":{}}", CspReportParser.ReportsJsonType)]
    public void Invalid_bodies_give_null(string body, string mediaType) =>
        Assert.Null(CspReportParser.Parse(body, mediaType));

    [Fact]
    public void At_most_20_reports_per_request_are_read()
    {
        var one = """{"type":"csp-violation","body":{"effectiveDirective":"img-src","blockedURL":"data","documentURL":"https://x.example.nl/"}}""";
        var body = "[" + string.Join(",", Enumerable.Repeat(one, 50)) + "]";
        Assert.Equal(CspReportParser.MaxReportsPerRequest, CspReportParser.Parse(body, CspReportParser.ReportsJsonType)!.Count);
    }

    [Theory]
    [InlineData("inline", "inline")]
    [InlineData("EVAL", "eval")]
    [InlineData("https://cdn.example.com/a/b.js?x=1#y", "https://cdn.example.com")]
    [InlineData("http://intern.example.nl:8080/pad", "http://intern.example.nl:8080")]
    [InlineData("data", "data:")]
    [InlineData("data:image/png;base64,AAAA", "data:")]
    [InlineData("wasm-eval", "anders")]
    [InlineData("javascript:alert(1)", "anders")]
    [InlineData(null, "anders")]
    public void Blocked_is_reduced_to_a_keyword_or_scheme_and_host(string? input, string expected) =>
        Assert.Equal(expected, CspReportParser.Blocked(input));

    [Theory]
    [InlineData("https://x.example.nl/", "/")]
    [InlineData("https://x.example.nl/index.html", "/")]
    [InlineData("https://x.example.nl/admin", "/admin/")]
    [InlineData("https://x.example.nl/admin/index.html?a=b", "/admin/")]
    [InlineData("https://x.example.nl/r/geheim-token", "/r/…")]
    [InlineData("https://x.example.nl/iets/anders", "(andere pagina)")]
    [InlineData("geen adres", "(andere pagina)")]
    public void The_page_is_a_fixed_name(string input, string expected) => Assert.Equal(expected, CspReportParser.Page(input));

    [Theory]
    [InlineData("style-src-attr", "style-src-attr")]
    [InlineData("script-src 'self'", "script-src")]
    [InlineData("style-src\r\nINJECTED log line", "style-srcinjected")]
    [InlineData("<script>", "anders")]
    [InlineData("a-very-long-directive-name-that-is-not-real-at-all", "anders")]
    public void The_directive_is_a_clean_short_name(string input, string expected) => Assert.Equal(expected, CspReportParser.Directive(input));

    [Fact]
    public void Clean_removes_control_characters_and_shortens()
    {
        Assert.Equal("ab", CspReportParser.Clean("a\r\n\u0007\u2028b", 10));
        Assert.Equal("abc", CspReportParser.Clean("abcdef", 3));
    }
}

public class CspReportLogTests
{
    private static readonly DateTime T0 = new(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);
    private static readonly CspViolation A = new("style-src-attr", "inline", "/admin/");

    [Fact]
    public void A_combination_is_logged_at_most_once_per_hour_with_the_count()
    {
        var log = new CspReportLog();
        Assert.Equal(1, log.Record(A, T0)!.Count);
        Assert.Null(log.Record(A, T0.AddMinutes(10)));
        Assert.Null(log.Record(A, T0.AddMinutes(59)));
        var next = log.Record(A, T0.AddHours(1));
        Assert.Equal(A, next!.Violation);
        Assert.Equal(3, next.Count);
    }

    [Fact]
    public void At_most_100_different_reports_are_kept()
    {
        var log = new CspReportLog();
        for (var i = 0; i < 100; i++) Assert.NotNull(log.Record(new("img-src", $"https://h{i}.example.com", "/"), T0));
        var overflow = log.Record(new("img-src", "https://extra.example.com", "/"), T0);
        Assert.Null(overflow!.Violation);
        Assert.Equal(1, overflow.Count);
        Assert.Null(log.Record(new("img-src", "https://extra2.example.com", "/"), T0.AddMinutes(5)));
        Assert.Equal(CspReportLog.MaxDistinct, log.Count);
    }

    [Fact]
    public void A_combination_not_seen_for_an_hour_makes_room()
    {
        var log = new CspReportLog();
        for (var i = 0; i < 100; i++) log.Record(new("img-src", $"https://h{i}.example.com", "/"), T0);
        var later = log.Record(new("img-src", "https://new.example.com", "/"), T0.AddHours(1));
        Assert.Equal("https://new.example.com", later!.Violation!.Blocked);
        Assert.Equal(CspReportLog.MaxDistinct, log.Count);
    }

    [Fact]
    public async Task Simultaneous_reports_never_exceed_the_maximum()
    {
        var log = new CspReportLog();
        await Task.WhenAll(Enumerable.Range(0, 1000).Select(i => Task.Run(() => log.Record(new("img-src", $"https://h{i}.example.com", "/"), T0))));
        Assert.Equal(CspReportLog.MaxDistinct, log.Count);
    }
}

public class LimitHitLogTests
{
    private static readonly DateTime T0 = new(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void One_summary_per_minute_with_the_number_since_the_previous_one()
    {
        var hits = new LimitHitLog(TimeSpan.FromMinutes(1));
        Assert.Equal(1, hits.Hit(T0));
        Assert.Null(hits.Hit(T0.AddSeconds(10)));
        Assert.Null(hits.Hit(T0.AddSeconds(50)));
        Assert.Equal(3, hits.Hit(T0.AddMinutes(1)));
    }
}

public class OncePerKeyTests
{
    private static readonly DateTime T0 = new(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Once_per_interval_per_key()
    {
        var once = new OncePerKey(TimeSpan.FromMinutes(15), 10);
        Assert.True(once.ShouldLog("a", T0));
        Assert.False(once.ShouldLog("a", T0.AddMinutes(14)));
        Assert.True(once.ShouldLog("b", T0.AddMinutes(1)));
        Assert.True(once.ShouldLog("a", T0.AddMinutes(15)));
    }

    [Fact]
    public void When_full_old_keys_make_room_and_otherwise_new_keys_are_not_logged()
    {
        var once = new OncePerKey(TimeSpan.FromMinutes(15), 2);
        Assert.True(once.ShouldLog("a", T0));
        Assert.True(once.ShouldLog("b", T0.AddMinutes(5)));
        Assert.False(once.ShouldLog("c", T0.AddMinutes(10)));   // full, nothing old enough
        Assert.True(once.ShouldLog("c", T0.AddMinutes(15)));    // "a" makes room
        Assert.False(once.ShouldLog("b", T0.AddMinutes(16)));   // still known, within 15 minutes
    }

    [Fact]
    public async Task Simultaneous_calls_log_a_key_once()
    {
        var once = new OncePerKey(TimeSpan.FromMinutes(15), 1000);
        var results = await Task.WhenAll(Enumerable.Range(0, 200).Select(_ => Task.Run(() => once.ShouldLog("a", T0))));
        Assert.Single(results, r => r);
    }
}
