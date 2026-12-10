using System.Text.RegularExpressions;
using System.Xml.Linq;
using DeskSlot.Core;

namespace DeskSlot.Tests;

/// <summary>
/// The favicon is an icon of the fixed set, in the light and dark --pri of the real
/// tokens.css, without text, script or a reference to anything else.
/// </summary>
public class FaviconTests
{
    private static string Wwwroot => Path.Combine(InlineStyleTests.RepoRoot(), "src", "DeskSlot.Web", "wwwroot");
    private static string Tokens => File.ReadAllText(Path.Combine(Wwwroot, "css", "tokens.css"));
    private static string Icons => File.ReadAllText(Path.Combine(Wwwroot, "js", "icons.js"));

    private static string Svg => Favicon.Build(Icons, Tokens) ?? throw new InvalidOperationException("geen favicon");

    [Fact]
    public void The_icon_is_the_drawing_of_the_fixed_set()
    {
        Assert.Contains(Favicon.IconKey, IconLibrary.Keys);
        var body = Favicon.IconBody(Icons, Favicon.IconKey);
        Assert.False(string.IsNullOrEmpty(body));
        Assert.Contains(body!, Svg);
    }

    [Fact]
    public void The_colours_come_from_the_light_and_dark_token_of_the_real_tokens_css()
    {
        var light = Regex.Match(Tokens, @":root\s*\{[^}]*--pri\s*:\s*(#[0-9a-fA-F]{6})").Groups[1].Value.ToLowerInvariant();
        var dark = Regex.Match(Tokens, @"prefers-color-scheme\s*:\s*dark\s*\)\s*\{\s*:root\s*\{[^}]*--pri\s*:\s*(#[0-9a-fA-F]{6})").Groups[1].Value.ToLowerInvariant();
        Assert.NotEqual("", light);
        Assert.NotEqual("", dark);
        Assert.Contains($"stroke=\"{light}\"", Svg);
        Assert.Contains($"@media (prefers-color-scheme: dark){{svg{{stroke:{dark}}}}}", Svg);
        // Every colour in the icon is one of these two.
        foreach (Match m in Regex.Matches(Svg, @"#[0-9a-fA-F]{3,8}\b"))
            Assert.Contains(m.Value.ToLowerInvariant(), new[] { light, dark });
    }

    [Fact]
    public void The_icon_is_valid_xml_without_script_text_or_a_reference()
    {
        var doc = XDocument.Parse(Svg);
        XNamespace svg = "http://www.w3.org/2000/svg";
        Assert.Equal(svg + "svg", doc.Root!.Name);
        var names = doc.Descendants().Select(e => e.Name.LocalName).ToHashSet();
        foreach (var bad in new[] { "script", "text", "a", "image", "use", "foreignObject", "iframe" }) Assert.DoesNotContain(bad, names);
        foreach (var attr in doc.Descendants().SelectMany(e => e.Attributes()))
        {
            Assert.DoesNotContain(attr.Name.LocalName, new[] { "href", "src" });
            Assert.False(attr.Name.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase), attr.Name.LocalName);
        }
        // The only address is the namespace of SVG itself; nothing is loaded.
        Assert.Single(Regex.Matches(Svg, "https?://"));
        Assert.DoesNotContain("url(", Svg);
        Assert.DoesNotContain("@import", Svg);
    }

    [Fact]
    public void Without_the_icon_there_is_no_favicon_and_without_tokens_the_lines_follow_the_text_colour()
    {
        Assert.Null(Favicon.Build("", Tokens));
        var plain = Favicon.Build(Icons, "")!;
        Assert.Contains("stroke=\"currentColor\"", plain);
        Assert.DoesNotContain("<style>", plain);
    }
}
