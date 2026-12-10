using DeskSlot.Core;

namespace DeskSlot.Tests;

/// <summary>Singular only for exactly 1; 0 and more are plural ("0 afspraken", "1 afspraak", "2 afspraken").</summary>
public class PluralTests
{
    [Theory]
    [InlineData(0, "veel")]
    [InlineData(1, "een")]
    [InlineData(2, "veel")]
    [InlineData(21, "veel")]
    public void Only_one_is_singular(int count, string expected) => Assert.Equal(expected, Plural.Pick(count, "een", "veel"));

    [Fact]
    public void The_screens_have_no_fixed_plural_any_more()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DeskSlot.slnx"))) root = Path.GetDirectoryName(root)!;
        foreach (var file in new[] { Path.Combine("admin", "admin.js"), Path.Combine("js", "app.js") })
        {
            var text = File.ReadAllText(Path.Combine(root, "src", "DeskSlot.Web", "wwwroot", file));
            Assert.Contains("const plural = (n, one, other) => n === 1 ? one : other;", text);
            foreach (var fixedPlural in new[] { "moment(en)", "plek(ken)", "afspraak(en)" }) Assert.DoesNotContain(fixedPlural, text);
        }
    }
}
