using System.Text.RegularExpressions;

namespace DeskSlot.Core;

/// <summary>
/// The version of the application: semantic MAJOR.MINOR.PATCH from Directory.Build.props, read from the
/// built assembly, with the commit that the .NET SDK adds to the informational version ("0.1.0+&lt;commit&gt;") when it
/// builds from a Git repository. Never fetched from the internet.
/// </summary>
public sealed record AppVersion(string Version, string? Commit, string Runtime)
{
    private static readonly Regex Semantic = new(@"^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z", RegexOptions.CultureInvariant);
    private static readonly Regex CommitHash = new(@"^[0-9a-fA-F]{7,64}\z", RegexOptions.CultureInvariant);

    /// <summary>True only for MAJOR.MINOR.PATCH: three numbers, no leading zeros, no "v", no suffix.</summary>
    public static bool IsSemantic(string? version) => version is not null && Semantic.IsMatch(version);

    /// <summary>From the informational version of an assembly and the description of the running .NET runtime.</summary>
    public static AppVersion From(string? informationalVersion, string runtime)
    {
        var text = (informationalVersion ?? "").Trim();
        var plus = text.IndexOf('+');
        var version = plus >= 0 ? text[..plus] : text;
        var commit = plus >= 0 ? text[(plus + 1)..] : null;
        return new AppVersion(version, commit is not null && CommitHash.IsMatch(commit) ? commit.ToLowerInvariant() : null, runtime.Trim());
    }
}
