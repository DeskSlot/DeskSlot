namespace DeskSlot.WebTests;

/// <summary>The list of security headers that -Verify checks, equal to SecurityHeaders.</summary>
public class DeployHeaderListTests
{
    private static string Module()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "tools", "Deploy", "DeskSlot.Deploy.psm1"));
    }

    [Fact]
    public void Deploy_module_knows_the_security_headers_of_the_app()
    {
        // -Verify checks every header of SecurityHeaders with its exact value; this keeps the list in the
        // module equal to the code (a PowerShell string doubles each single quote).
        var module = Module();
        var block = module[module.IndexOf("$script:SecurityHeaders = [ordered]@{", StringComparison.Ordinal)..];
        block = block[..block.IndexOf('}')];
        var lines = block.Split('\n').Skip(1).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var expected = DeskSlot.Web.SecurityHeaders.Always.Select(h => $"'{h.Key}' = '{h.Value.Replace("'", "''")}'").ToList();
        Assert.Equal(expected, lines);
        Assert.Contains("$script:ForbiddenHeaders = @('Server', 'X-Powered-By')", module);
    }
}
