using System.Diagnostics;
using DeskSlot.Core;

namespace DeskSlot.WebTests;

/// <summary>
/// The commands that the deployment script runs (tools/Install-DeskSlot.ps1), as a real process on the database of a
/// running app: the first output line names the database, the exit codes are what the script reads, and the Settings
/// tab of the running app stops warning at once.
/// </summary>
[Collection(WebCollection.Name)]
public class IpRestrictionCommandTests : IClassFixture<ProductionApp>
{
    private readonly ProductionApp _app;

    public IpRestrictionCommandTests(ProductionApp app) => _app = app;

    private (int Code, string[] Out, string Err) Run(params string[] args)
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "DeskSlot.Web.exe"))
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            WorkingDirectory = Path.GetTempPath()   // a command finds the same database from any folder
        };
        foreach (var a in args) start.ArgumentList.Add(a);
        start.Environment["ConnectionStrings__Default"] = $"Data Source={_app.DatabasePath}";
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        using var p = Process.Start(start)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        Assert.True(p.WaitForExit(60_000), "the command did not stop within a minute");
        return (p.ExitCode, stdout.Result.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries), stderr.Result);
    }

    [Fact]
    public async Task Set_and_show_ip_restriction_work_on_the_database_of_the_running_app()
    {
        var client = await AdminSession.LoginAsync(_app, "uitrolscript");
        Assert.True((bool)(await AdminSession.SettingsAsync(client))["warnNoRestriction"]!);

        var before = Run(CommandLine.ShowIpRestriction);
        Assert.Equal(2, before.Code);
        Assert.Equal($"Database: {_app.DatabasePath}", before.Out[0]);
        Assert.Contains(IpRestrictionTexts.NotRestricted, before.Out);

        var set = Run(CommandLine.SetIpRestriction, $"{AdminSession.Address},192.0.2.0/24");
        Assert.Equal(0, set.Code);
        Assert.Equal($"Database: {_app.DatabasePath}", set.Out[0]);
        Assert.Contains(IpRestrictionTexts.Done($"{AdminSession.Address}, 192.0.2.0/24"), set.Out);

        // the running app reads the settings fresh: the tab no longer warns
        Assert.False((bool)(await AdminSession.SettingsAsync(client))["warnNoRestriction"]!);
        var after = Run(CommandLine.ShowIpRestriction);
        Assert.Equal(0, after.Code);
        Assert.Contains(IpRestrictionTexts.Restricted, after.Out);

        var again = Run(CommandLine.SetIpRestriction, $"{AdminSession.Address},192.0.2.0/24");
        Assert.Equal(0, again.Code);
        Assert.Contains(IpRestrictionTexts.Unchanged($"{AdminSession.Address}, 192.0.2.0/24"), again.Out);

        var refused = Run(CommandLine.SetIpRestriction, "0.0.0.0");
        Assert.Equal(1, refused.Code);
        Assert.Contains(IpRestrictionTexts.Unrestricted, refused.Err);
        var wrong = Run(CommandLine.SetIpRestriction, "192.0.2.300");
        Assert.Equal(1, wrong.Code);
        Assert.Contains("IP-regel 1", wrong.Err);
        Assert.Equal(0, Run(CommandLine.ShowIpRestriction).Code);   // still restricted

        Assert.Equal(1, Run(CommandLine.SetIpRestriction).Code);   // no ranges: usage, before the database
        Assert.Equal(0, Run(CommandLine.ResetIpRestriction).Code);
        Assert.Equal(2, Run(CommandLine.ShowIpRestriction).Code);
    }
}
