using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Tests;

/// <summary>
/// Tests (a) and (b). (a) No new audit line stores a Dutch text in Action or a fixed Dutch word in Who.
/// (b) Every key has its text, and every key is shown in the test of the tab (<see cref="AuditDisplayTests"/>).
/// Also: a line that cannot be shown never gives an error, but its stored values.
/// </summary>
public class AuditKeyTests
{
    private static string Src => Path.Combine(InlineStyleTests.RepoRoot(), "src");

    private static IEnumerable<(string File, int Line, string Call)> AuditCalls()
    {
        foreach (var f in Directory.EnumerateFiles(Src, "*.cs", SearchOption.AllDirectories))
        {
            if (f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") || f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;
            var t = File.ReadAllText(f);
            foreach (Match m in Regex.Matches(t, @"\bAudit\.Add\("))
            {
                var call = HtmlSinkTests.ReadUntil(t, m.Index + m.Length, ')');
                yield return (Path.GetRelativePath(Src, f), t.AsSpan(0, m.Index).Count('\n') + 1, Regex.Replace(call, @"\s+", " "));
            }
        }
    }

    // ---- (a) ----

    [Fact]
    public void Every_key_is_lower_case_ascii_area_dot_event()
    {
        Assert.NotEmpty(AuditKeys.All);

        Assert.All(AuditKeys.All, k => Assert.Matches(@"^[a-z][a-z0-9-]*(\.[a-z0-9-]+)+$", k));
        Assert.Equal(AuditKeys.All.Count, AuditKeys.All.Distinct().Count());
    }

    [Fact]
    public void Who_is_never_a_fixed_dutch_word_in_the_code()
    {
        var bad = new List<string>();
        foreach (var (file, line, call) in AuditCalls())
        {
            var who = call.Split(',').ElementAtOrDefault(1)?.Trim() ?? "";
            if (who.StartsWith('"')) bad.Add($"{file}:{line}: {call}");
        }
        // The old fallback for an unknown name and the old fixed words, anywhere in the code that writes audit lines.
        foreach (var f in Directory.EnumerateFiles(Src, "*.cs", SearchOption.AllDirectories))
        {
            var t = File.ReadAllText(f);
            if (Regex.IsMatch(t, @"Identity\?\.Name \?\? ""onbekend""")) bad.Add($"{Path.GetRelativePath(Src, f)}: ?? \"onbekend\" (use AuditWho.Of)");
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void A_name_that_looks_like_a_key_is_stored_differently_and_shown_as_typed()
    {
        Assert.Equal("~~system", AuditWho.Name("~system"));
        Assert.Equal("~system", AuditWho.Display(AuditWho.Name("~system")));
        Assert.Equal("systeem", AuditWho.Display(AuditWho.System));
        Assert.Equal("systeem", AuditWho.Display("systeem"));   // an old line
        Assert.Equal("beheerder", AuditWho.Display(AuditWho.Name("beheerder")));
        Assert.Equal(AuditWho.Unknown, AuditWho.Name(null));
        Assert.Equal(AuditWho.Unknown, AuditWho.Of(null));
        Assert.Equal("opdrachtregel", AuditWho.Display(AuditWho.CommandLine));
        Assert.Equal("SSO", AuditWho.Display(AuditWho.Sso));
        Assert.Equal("onbekend", AuditWho.Display(AuditWho.Unknown));
        Assert.Equal("~onbekend-iets", AuditWho.Display("~onbekend-iets"));   // not a key: as stored
    }

    [Fact]
    public void An_audit_line_can_only_be_added_with_a_key()
    {
        // The only way to add a line is Audit.Add(db, who, AuditEvent): no overload with a free text for Action any more.
        var adds = typeof(Audit).GetMethods().Where(m => m.Name == nameof(Audit.Add)).ToList();
        Assert.Single(adds);
        Assert.Equal(new[] { typeof(AppDbContext), typeof(string), typeof(AuditEvent) }, adds[0].GetParameters().Select(p => p.ParameterType));
        // And nowhere in the code is a line made by hand.
        var byHand = Directory.EnumerateFiles(Src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"AuditLog\.Add\(|new AuditEntry")).Select(f => Path.GetRelativePath(Src, f)).ToList();
        Assert.Equal(new[] { Path.Combine("DeskSlot.Data", "Audit.cs") }, byHand);
    }

    [Fact]
    public void An_event_with_an_unknown_key_cannot_be_made() =>
        Assert.Throws<ArgumentException>(() => AuditEvent.Of("geen.sleutel-die-bestaat"));

    // ---- (b) ----

    [Fact]
    public void Every_key_has_its_text_and_every_text_has_a_key()
    {
        Assert.Equal(AuditKeys.All.Order(), AuditTexts.Kinds.Keys.Order());
    }

    [Fact]
    public void Every_key_is_shown_in_the_test_of_the_tab()
    {
        var shown = AuditDisplayTests.Cases.Values.Select(c => c().Action).Where(AuditKeys.LooksLikeKey).ToHashSet();
        Assert.Equal(AuditKeys.All.Order(), shown.Order());
    }

    // ---- lines that cannot be shown ----

    private static AuditEntry Line(string who, string action, string details) => new() { Who = who, Action = action, Details = details };

    [Fact]
    public void An_old_dutch_line_is_shown_as_stored_without_a_problem()
    {
        var v = AuditView.Show(Line("systeem", "back-up gemaakt", "bestand x"), out var problem);
        Assert.False(problem);
        Assert.Equal(("systeem", "back-up gemaakt", "bestand x"), v);
    }

    [Theory]
    [InlineData("geen.sleutel-die-bestaat", "")]
    [InlineData("nog.een-onbekende", "{\"a\":1}")]
    public void An_unknown_key_is_shown_as_stored_and_reported(string action, string details)
    {
        var v = AuditView.Show(Line(AuditWho.System, action, details), out var problem);
        Assert.True(problem);
        Assert.Equal(("systeem", action, details), v);
    }

    [Fact]
    public void Unreadable_json_or_a_missing_value_is_shown_as_stored_and_reported()
    {
        foreach (var key in AuditKeys.All)
        {
            foreach (var details in new[] { "{niet te lezen", "[1,2]" })
            {
                var v = AuditView.Show(Line("beheerder", key, details), out var problem);
                Assert.True(problem, $"{key} met {details}");
                Assert.Equal(("beheerder", key, details), v);
            }
        }
        // A key with required values: an empty object misses them.
        foreach (var key in AuditKeys.All.Where(k => !RendersWithoutValues(k)))
        {
            var v = AuditView.Show(Line("beheerder", key, "{}"), out var problem);
            Assert.True(problem, key);
            Assert.Equal(("beheerder", key, "{}"), v);
        }
    }

    private static bool RendersWithoutValues(string key)
    {
        try { AuditTexts.Render(key, new AuditParams(new JsonObject())); return true; }
        catch (AuditParamException) { return false; }
    }
}
