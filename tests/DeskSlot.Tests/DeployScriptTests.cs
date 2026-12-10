using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>
/// Runs a test script of tools/ once in Windows PowerShell 5.1 (the PowerShell of Windows Server); every "Test '...'"
/// in it becomes its own xUnit test. Deploy.Tests.ps1 tests the deployment scripts (IIS itself by
/// hand, TECHNISCHE-NASLAG 8.6), Adfs.Tests.ps1 the ADFS script with fake ADFS cmdlets (no real ADFS), and
/// Release.Tests.ps1 the release script with a fake gh and a temporary Git repository (no GitHub).
/// </summary>
public abstract class PowerShellScriptRun
{
    public Dictionary<string, (bool Ok, string Message)> Results { get; } = new();
    public string Output { get; }

    protected PowerShellScriptRun(string testScript)
    {
        var resultFile = Path.Combine(Path.GetTempPath(), $"deskslot-scripttests-{Guid.NewGuid():N}.json");
        var start = new ProcessStartInfo("powershell.exe")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
        };
        // Started from PowerShell 7, PSModulePath points to its modules; Windows PowerShell 5.1 then loads the wrong
        // Microsoft.PowerShell.Security (Get-Acl). Without the variable 5.1 uses its own default.
        start.Environment.Remove("PSModulePath");
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", testScript, "-ResultFile", resultFile })
            start.ArgumentList.Add(a);
        using var p = Process.Start(start)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(300_000)) { p.Kill(); throw new TimeoutException($"{Path.GetFileName(testScript)} did not finish within 5 minutes."); }
        Output = stdout.Result + stderr.Result;
        try
        {
            if (!File.Exists(resultFile)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(resultFile));
            foreach (var r in doc.RootElement.EnumerateArray())
                Results[r.GetProperty("name").GetString()!] = (r.GetProperty("ok").GetBoolean(), r.GetProperty("message").GetString() ?? "");
        }
        finally { File.Delete(resultFile); }
    }

    /// <summary>The names of the tests in a test script ("Test '<name>'" at the start of a line).</summary>
    public static IEnumerable<object[]> NamesIn(string testScript) =>
        Regex.Matches(File.ReadAllText(testScript), @"^Test '((?:[^']|'')+)'", RegexOptions.Multiline).Select(m => new object[] { m.Groups[1].Value.Replace("''", "'") });
}

public sealed class DeployScriptRun : PowerShellScriptRun
{
    public DeployScriptRun() : base(DeployScriptTests.TestScript) { }
}

public sealed class AdfsScriptRun : PowerShellScriptRun
{
    public AdfsScriptRun() : base(AdfsScriptTests.TestScript) { }
}

public sealed class DependencySnapshotScriptRun : PowerShellScriptRun
{
    public DependencySnapshotScriptRun() : base(DependencySnapshotScriptTests.TestScript) { }
}

/// <summary>Submit-DependencySnapshot.ps1 with a fake gh and a temporary Git repository.</summary>
public class DependencySnapshotScriptTests : IClassFixture<DependencySnapshotScriptRun>
{
    private readonly DependencySnapshotScriptRun _run;

    public DependencySnapshotScriptTests(DependencySnapshotScriptRun run) => _run = run;

    internal static string TestScript => Path.Combine(DeployScriptTests.Root, "tools", "Dependencies", "tests", "Dependencies.Tests.ps1");

    public static IEnumerable<object[]> Names() => PowerShellScriptRun.NamesIn(TestScript);

    [Theory]
    [MemberData(nameof(Names))]
    public void Dependency_snapshot_script(string name)
    {
        Assert.True(_run.Results.TryGetValue(name, out var r), $"Geen uitkomst voor '{name}'. Uitvoer:\n{_run.Output}");
        Assert.True(r.Ok, r.Message);
    }

    [Fact]
    public void Every_dependency_snapshot_test_ran()
    {
        var names = Names().Select(n => (string)n[0]).ToList();
        Assert.True(names.Count >= 15, "te weinig tests gevonden in Dependencies.Tests.ps1");
        Assert.Equal(names.Distinct().Count(), names.Count);
        Assert.Equal(names.OrderBy(n => n), _run.Results.Keys.OrderBy(n => n));
    }
}

public sealed class SiteScriptRun : PowerShellScriptRun
{
    public SiteScriptRun() : base(SiteScriptTests.TestScript) { }
}

/// <summary>Publish-Site.Tests.ps1: the publish script of the site with a temporary source and target.</summary>
public class SiteScriptTests : IClassFixture<SiteScriptRun>
{
    private readonly SiteScriptRun _run;

    public SiteScriptTests(SiteScriptRun run) => _run = run;

    internal static string TestScript => Path.Combine(DeployScriptTests.Root, "tools", "Screenshots", "tests", "Publish-Site.Tests.ps1");

    public static IEnumerable<object[]> Names() => PowerShellScriptRun.NamesIn(TestScript);

    [Theory]
    [MemberData(nameof(Names))]
    public void Site_publish_script(string name)
    {
        Assert.True(_run.Results.TryGetValue(name, out var r), $"Geen uitkomst voor '{name}'. Uitvoer:\n{_run.Output}");
        Assert.True(r.Ok, r.Message);
    }

    [Fact]
    public void Every_site_script_test_ran()
    {
        var names = Names().Select(n => (string)n[0]).ToList();
        Assert.True(names.Count >= 9, "te weinig tests gevonden in Publish-Site.Tests.ps1");
        Assert.Equal(names.Distinct().Count(), names.Count);
        Assert.Equal(names.OrderBy(n => n), _run.Results.Keys.OrderBy(n => n));
    }
}

public sealed class ReleaseScriptRun : PowerShellScriptRun
{
    public ReleaseScriptRun() : base(ReleaseScriptTests.TestScript) { }
}

public class ReleaseScriptTests : IClassFixture<ReleaseScriptRun>
{
    private readonly ReleaseScriptRun _run;

    public ReleaseScriptTests(ReleaseScriptRun run) => _run = run;

    internal static string TestScript => Path.Combine(DeployScriptTests.Root, "tools", "Release", "tests", "Release.Tests.ps1");

    public static IEnumerable<object[]> Names() => PowerShellScriptRun.NamesIn(TestScript);

    [Theory]
    [MemberData(nameof(Names))]
    public void Release_script(string name)
    {
        Assert.True(_run.Results.TryGetValue(name, out var r), $"Geen uitkomst voor '{name}'. Uitvoer:\n{_run.Output}");
        Assert.True(r.Ok, r.Message);
    }

    [Fact]
    public void Every_release_test_ran()
    {
        var names = Names().Select(n => (string)n[0]).ToList();
        Assert.True(names.Count >= 15, "te weinig tests gevonden in Release.Tests.ps1");
        Assert.Equal(names.Distinct().Count(), names.Count);
        Assert.Equal(names.OrderBy(n => n), _run.Results.Keys.OrderBy(n => n));
    }
}

public class AdfsScriptTests : IClassFixture<AdfsScriptRun>
{
    private readonly AdfsScriptRun _run;

    public AdfsScriptTests(AdfsScriptRun run) => _run = run;

    internal static string TestScript => Path.Combine(DeployScriptTests.Root, "tools", "Adfs", "tests", "Adfs.Tests.ps1");

    public static IEnumerable<object[]> Names() => PowerShellScriptRun.NamesIn(TestScript);

    [Theory]
    [MemberData(nameof(Names))]
    public void Adfs_script(string name)
    {
        Assert.True(_run.Results.TryGetValue(name, out var r), $"Geen uitkomst voor '{name}'. Uitvoer:\n{_run.Output}");
        Assert.True(r.Ok, r.Message);
    }

    [Fact]
    public void Every_adfs_test_ran()
    {
        var names = Names().Select(n => (string)n[0]).ToList();
        Assert.True(names.Count >= 25, "te weinig tests gevonden in Adfs.Tests.ps1");
        Assert.Equal(names.Distinct().Count(), names.Count);
        Assert.Equal(names.OrderBy(n => n), _run.Results.Keys.OrderBy(n => n));
    }
}

public class DeployScriptTests : IClassFixture<DeployScriptRun>
{
    private readonly DeployScriptRun _run;

    public DeployScriptTests(DeployScriptRun run) => _run = run;

    internal static string Root => RepoRoot();
    internal static string Deploy => Path.Combine(Root, "tools", "Deploy");
    internal static string TestScript => Path.Combine(Deploy, "tests", "Deploy.Tests.ps1");
    /// <summary>The folders with scripts for Windows PowerShell 5.1 (BOM, neutral values).</summary>
    internal static string[] ScriptFolders => new[] { Deploy, Path.Combine(Root, "tools", "Adfs"), Path.Combine(Root, "tools", "Release"), Path.Combine(Root, "tools", "Screenshots"), Path.Combine(Root, "tools", "Dependencies") };

    /// <summary>The scripts in those folders; not the build output of tools/Screenshots (playwright.ps1 of Microsoft).</summary>
    internal static IEnumerable<string> ScriptFiles() =>
        ScriptFolders.SelectMany(d => Directory.EnumerateFiles(d, "*.ps*1", SearchOption.AllDirectories))
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar));

    public static IEnumerable<object[]> Names() => PowerShellScriptRun.NamesIn(TestScript);

    [Theory]
    [MemberData(nameof(Names))]
    public void Deployment_logic(string name)
    {
        Assert.True(_run.Results.TryGetValue(name, out var r), $"Geen uitkomst voor '{name}'. Uitvoer:\n{_run.Output}");
        Assert.True(r.Ok, r.Message);
    }

    [Fact]
    public void Every_script_test_ran()
    {
        var names = Names().Select(n => (string)n[0]).ToList();
        Assert.True(names.Count >= 50, "te weinig tests gevonden in Deploy.Tests.ps1");
        Assert.Equal(names.Distinct().Count(), names.Count);   // names are unique, otherwise a result would hide another
        Assert.Equal(names.OrderBy(n => n), _run.Results.Keys.OrderBy(n => n));
    }

    [Fact]
    public void Scripts_are_utf8_with_bom_for_windows_powershell()
    {
        // Windows PowerShell 5.1 reads a script without BOM as ANSI, which garbles the Dutch texts (é, ó, ë).
        foreach (var f in ScriptFiles())
        {
            var bytes = File.ReadAllBytes(f);
            Assert.True(bytes.Length > 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, $"{Path.GetFileName(f)} mist de UTF-8-BOM");
            Assert.Equal(-1, new UTF8Encoding(false, true).GetString(bytes, 3, bytes.Length - 3).IndexOf('�'));
        }
    }

    [Fact]
    public void The_offline_exceptions_of_the_publish_script_equal_those_of_the_offline_test()
    {
        var module = File.ReadAllText(Path.Combine(Deploy, "DeskSlot.Deploy.psm1"));
        var test = File.ReadAllText(Path.Combine(Root, "tests", "DeskSlot.Tests", "OfflineTests.cs"));
        var inModule = Regex.Matches(module, @"@\{ File = '([^']+)'; Text = '([^']+)' \}").Select(m => $"{m.Groups[1].Value}|{m.Groups[2].Value}").OrderBy(x => x).ToList();
        var inTest = Regex.Matches(test, @"\(""(lib/[^""]+)"", ""([^""]+)"",").Select(m => $"{m.Groups[1].Value}|{m.Groups[2].Value}").OrderBy(x => x).ToList();
        Assert.NotEmpty(inTest);
        Assert.Equal(inTest, inModule);
    }

    [Fact]
    public void Scripts_contain_only_neutral_example_values()
    {
        // No host names, domains or addresses of an organisation. Only the documentation examples.
        var allowedHosts = new Regex(@"(^|\.)(voorbeeld\.nl|example\.(nl|com|org))$|^(localhost|quilljs\.com|www\.youtube\.com|player\.vimeo\.com|deskslot\.nl|dotnet\.microsoft\.com|cdn\.voorbeeld\.nl|schemas\.microsoft\.com|schemas\.xmlsoap\.org|github\.com)$", RegexOptions.IgnoreCase);
        // lower case only: .NET names such as System.Net or ASP.NET are code, not host names
        var host = new Regex(@"\b(?:[a-z0-9-]+\.)+(?:nl|com|org|net|local|be|de|eu|io|int|lan|corp)\b");
        // not inside a longer dotted number such as the OID 1.3.6.1.5.5.7.3.1
        var ipv4 = new Regex(@"(?<![\d.])(?:\d{1,3}\.){3}\d{1,3}(?![\d.])");
        var allowedIp = new Regex(@"^(192\.0\.2\.|198\.51\.100\.|203\.0\.113\.|127\.0\.0\.1$|0\.0\.0\.0$)");
        var found = new List<string>();
        foreach (var f in ScriptFiles())
        {
            var text = File.ReadAllText(f);
            found.AddRange(host.Matches(text).Select(m => m.Value).Where(v => !allowedHosts.IsMatch(v) && !v.EndsWith(".ps1") && v != "appsettings.local")
                .Select(v => $"{Path.GetFileName(f)}: {v}"));
            found.AddRange(ipv4.Matches(text).Select(m => m.Value).Where(v => !allowedIp.IsMatch(v)).Select(v => $"{Path.GetFileName(f)}: {v}"));
            Assert.DoesNotMatch(@"S-1-5-21-(?!1111111111)", text);   // no real domain SIDs
        }
        Assert.True(found.Count == 0, "Niet-neutrale waarden in de uitrolscripts:\n" + string.Join("\n", found.Distinct()));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root (with DeskSlot.slnx) not found.");
    }
}
