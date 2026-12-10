using System.Reflection;
using System.Xml.Linq;
using DeskSlot.Core;

namespace DeskSlot.Tests;

/// <summary>The version of the app: MAJOR.MINOR.PATCH in Directory.Build.props, read from the built file.</summary>
public class AppVersionTests
{
    [Theory]
    [InlineData("0.1.0")]
    [InlineData("1.0.0")]
    [InlineData("0.10.2")]
    [InlineData("12.345.6789")]
    public void A_semantic_version_is_accepted(string version) => Assert.True(AppVersion.IsSemantic(version));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0.1")]
    [InlineData("1")]
    [InlineData("v0.1.0")]
    [InlineData("01.1.0")]
    [InlineData("0.01.0")]
    [InlineData("0.1.0-beta")]
    [InlineData("0.1.0+abc1234")]
    [InlineData("0.1.0.0")]
    [InlineData(" 0.1.0")]
    [InlineData("0.1.0\n")]
    [InlineData("a.b.c")]
    public void Anything_else_is_refused(string? version) => Assert.False(AppVersion.IsSemantic(version));

    [Fact]
    public void The_commit_comes_from_the_informational_version_and_only_when_it_is_a_hash()
    {
        var v = AppVersion.From("0.1.0+FA0E8DA1234567", ".NET 10.0.12");
        Assert.Equal("0.1.0", v.Version);
        Assert.Equal("fa0e8da1234567", v.Commit);
        Assert.Equal(".NET 10.0.12", v.Runtime);
        Assert.Null(AppVersion.From("0.1.0", ".NET").Commit);
        Assert.Null(AppVersion.From("0.1.0+niet-een-hash", ".NET").Commit);
        Assert.Equal("", AppVersion.From(null, ".NET").Version);
    }

    [Fact]
    public void Directory_build_props_has_one_semantic_version_and_the_built_files_carry_it()
    {
        var props = XDocument.Load(Path.Combine(DeployScriptTests.Root, "Directory.Build.props"));
        var versions = props.Descendants("Version").Select(e => e.Value).ToList();
        Assert.Single(versions);
        Assert.True(AppVersion.IsSemantic(versions[0]), $"De versie \"{versions[0]}\" in Directory.Build.props is geen MAJOR.MINOR.PATCH.");
        var built = typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        Assert.Equal(versions[0], AppVersion.From(built, "").Version);
    }
}
