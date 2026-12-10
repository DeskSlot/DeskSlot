using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeskSlot.Core;

/// <summary>
/// The icon in the tab of the browser: an icon of the fixed set (wwwroot/js/icons.js) in
/// the colour of the token --pri of tokens.css, light and dark. A favicon is loaded as an image, without tokens.css or
/// CSS variables, so the app builds it from tokens.css at start (like MailColors and ReportStyle): no colour outside
/// tokens.css, no text in the icon, nothing to load and no script.
/// </summary>
public static partial class Favicon
{
    public const string Path = "/favicon.svg";
    public const string ContentType = "image/svg+xml";
    /// <summary>The namespace of SVG: a name, not an address that is loaded.</summary>
    public const string Namespace = "http://www.w3.org/2000/svg";
    /// <summary>The icon of the fixed set: neutral, the icon of the app for "anything else" (there is no calendar).</summary>
    public const string IconKey = "general";
    /// <summary>The token with the colour of the lines: the blue of the app.</summary>
    public const string Token = "pri";

    /// <summary>The SVG, from the text of icons.js and of tokens.css. Without the icon: null. Without the token: the lines in black.</summary>
    public static string? Build(string iconsJs, string tokensCss)
    {
        var body = IconBody(iconsJs, IconKey);
        if (body is null) return null;
        var light = Colour(LightBlock(tokensCss), Token);
        var dark = Colour(DarkBlock(tokensCss), Token);
        // Inside an image an @media on prefers-color-scheme follows the colour scheme of the browser (the tab bar).
        var style = light is not null && dark is not null && dark != light ? $"<style>@media (prefers-color-scheme: dark){{svg{{stroke:{dark}}}}}</style>" : "";
        return "<svg xmlns=\"" + Namespace + "\" width=\"64\" height=\"64\" viewBox=\"0 0 64 64\" fill=\"none\" " +
            $"stroke=\"{light ?? "currentColor"}\" stroke-width=\"3\" stroke-linecap=\"round\" stroke-linejoin=\"round\">" + style + body + "</svg>";
    }

    /// <summary>The drawing ("body") of one key in the list of icons.js; null when the key or the list is not there.</summary>
    public static string? IconBody(string iconsJs, string key)
    {
        var m = ListPattern().Match(iconsJs ?? "");
        if (!m.Success) return null;
        try
        {
            using var doc = JsonDocument.Parse(m.Groups["list"].Value);
            foreach (var icon in doc.RootElement.EnumerateArray())
                if (icon.TryGetProperty("key", out var k) && k.GetString() == key && icon.TryGetProperty("body", out var b))
                    return b.GetString();
        }
        catch (JsonException) { }
        return null;
    }

    /// <summary>The first :root block (the light values).</summary>
    public static string LightBlock(string css)
    {
        var m = Regex.Match(css ?? "", @":root\s*\{(?<b>[^}]*)\}");
        return m.Success ? m.Groups["b"].Value : "";
    }

    /// <summary>The :root block inside @media (prefers-color-scheme: dark) (not the one for printing).</summary>
    public static string DarkBlock(string css)
    {
        var m = Regex.Match(css ?? "", @"@media\s*\(\s*prefers-color-scheme\s*:\s*dark\s*\)\s*\{\s*:root\s*\{(?<b>[^}]*)\}");
        return m.Success ? m.Groups["b"].Value : "";
    }

    public static string? Colour(string block, string name)
    {
        var m = Regex.Match(block, $@"--{name}\s*:\s*(?<v>#(?:[0-9a-fA-F]{{6}}|[0-9a-fA-F]{{3}}))\s*;");
        return m.Success ? m.Groups["v"].Value.ToLowerInvariant() : null;
    }

    [GeneratedRegex(@"const\s+list\s*=\s*(?<list>\[.*?\n\s*\]);", RegexOptions.Singleline)]
    private static partial Regex ListPattern();
}
