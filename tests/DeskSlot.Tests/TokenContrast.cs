using System.Globalization;
using System.Text.RegularExpressions;

namespace DeskSlot.Tests;

/// <summary>
/// Reads the colour tokens of the app and computes the contrast ratio of WCAG 2.1 (relative luminance).
/// Shared by the contrast tests of the tokens and of the announcement banner.
/// </summary>
public static class TokenContrast
{
    public const string LightBlock = ":root {";
    public const string DarkBlock = "@media (prefers-color-scheme: dark)";
    public const string PrintBlock = "@media print and (prefers-color-scheme: dark)";

    public static string CssPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DeskSlot.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DeskSlot.Web", "wwwroot", "css", "tokens.css");
    }

    public static string Css() => File.ReadAllText(CssPath());

    /// <summary>The tokens in one block, as written there (no fallback).</summary>
    public static Dictionary<string, string> Block(string css, string start)
    {
        var i = css.IndexOf(start, StringComparison.Ordinal);
        if (i < 0) throw new InvalidOperationException("Blok niet gevonden: " + start);
        var body = css[i..css.IndexOf('}', i)];
        return Regex.Matches(body, @"(--[\w-]+)\s*:\s*([^;]+);").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Trim());
    }

    /// <summary>The tokens as the browser sees them: light, or dark on top of light (a token the dark block does not set keeps its light value).</summary>
    public static Dictionary<string, string> Theme(string css, bool dark)
    {
        var tokens = Block(css, LightBlock);
        if (dark) foreach (var (k, v) in Block(css, DarkBlock)) tokens[k] = v;
        return tokens;
    }

    /// <summary>A token as an opaque hex colour; a transparent rgba() is mixed with the colour behind it.</summary>
    public static string Color(Dictionary<string, string> tokens, string name, string? behind = null)
    {
        var v = tokens[name];
        var m = Regex.Match(v, @"^rgba\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*([\d.]+)\s*\)$");
        if (!m.Success) return v;
        if (behind is null) throw new InvalidOperationException($"{name} is transparant; geef de kleur erachter.");
        var back = Rgb(Color(tokens, behind));
        var a = double.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
        var mixed = Enumerable.Range(0, 3).Select(i => (int)Math.Round(a * int.Parse(m.Groups[i + 1].Value) + (1 - a) * back[i])).ToArray();
        return $"#{mixed[0]:x2}{mixed[1]:x2}{mixed[2]:x2}";
    }

    private static int[] Rgb(string hex)
    {
        hex = hex.TrimStart('#');
        if (hex.Length == 3) hex = string.Concat(hex.Select(c => $"{c}{c}"));
        return Enumerable.Range(0, 3).Select(i => int.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber)).ToArray();
    }

    public static double Luminance(string hex)
    {
        double Channel(int c)
        {
            var v = c / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        var rgb = Rgb(hex);
        return 0.2126 * Channel(rgb[0]) + 0.7152 * Channel(rgb[1]) + 0.0722 * Channel(rgb[2]);
    }

    public static double Contrast(string a, string b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }
}
