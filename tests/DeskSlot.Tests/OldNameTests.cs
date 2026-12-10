using System.Text;

namespace DeskSlot.Tests;

/// <summary>
/// The app is called DeskSlot. The old working name may not come back in a file that becomes public: the same files as
/// <see cref="OrganisationDataTests"/> (everything in Git except the private files and binary files), case-insensitive.
/// A line that must keep the old name is listed per file, with a part of the line that must still be found and the
/// reason; a whole file only when it quotes private text verbatim (none at the moment). The private files
/// (<see cref="PrivateFiles"/>) are not checked: they stay in the private repository and may keep the old name.
/// </summary>
public class OldNameTests
{
    private const string OldName = "serviceplein";

    /// <summary>This test itself: it names the old name to find it.</summary>
    private const string Self = "tests/DeskSlot.Tests/OldNameTests.cs";

    /// <summary>Whole files that keep the old name, with the reason.</summary>
    public static readonly Dictionary<string, string> FileExceptions = new()
    {
    };

    public static readonly Dictionary<string, (string[] Parts, string Reason)> LineExceptions = new()
    {
    };

    [Fact]
    public void The_public_files_do_not_name_the_old_name()
    {
        var root = OrganisationDataTests.RepoRoot();
        var found = new List<string>();
        foreach (var file in OrganisationDataTests.GitFiles(root).Where(f => !OrganisationDataTests.IsPrivate(f) && f != Self && !FileExceptions.ContainsKey(f)))
        {
            var path = Path.Combine(root, file);
            if (!File.Exists(path)) continue;
            var bytes = File.ReadAllBytes(path);
            if (bytes.AsSpan(0, Math.Min(bytes.Length, 8000)).IndexOf((byte)0) >= 0) continue;
            string text;
            try { text = new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException) { continue; }
            var allowed = LineExceptions.GetValueOrDefault(file).Parts ?? [];
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
                if (lines[i].Contains(OldName, StringComparison.OrdinalIgnoreCase) && !allowed.Any(a => lines[i].Contains(a, StringComparison.Ordinal)))
                    found.Add($"{file}:{i + 1}: {lines[i].Trim()}");
        }
        Assert.True(found.Count == 0, $"{found.Count} regels met de oude naam (gebruik DeskSlot):\n" + string.Join("\n", found));
    }

    [Fact]
    public void Every_exception_still_exists()
    {
        var root = OrganisationDataTests.RepoRoot();
        // A private file is absent in the export; its exception only counts where the file is.
        Assert.All(FileExceptions.Keys.Where(f => !PrivateFiles.IsPrivate(f) || File.Exists(Path.Combine(root, f))),
            f => Assert.True(File.Exists(Path.Combine(root, f)), f));
        foreach (var (file, (parts, _)) in LineExceptions)
        {
            var path = Path.Combine(root, file);
            if (PrivateFiles.IsPrivate(file) && !File.Exists(path)) continue;
            Assert.True(File.Exists(path), file);
            var text = File.ReadAllText(path);
            Assert.All(parts, p => Assert.True(text.Contains(p, StringComparison.Ordinal), $"{file}: {p}"));
        }
    }
}
