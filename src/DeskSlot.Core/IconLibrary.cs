namespace DeskSlot.Core;

/// <summary>Fixed icon set. The keys must match wwwroot/js/icons.js; add a new icon in both places.
/// A service icon is one key ("laptop") or a combination of two different keys ("laptop&amp; phone").</summary>
public static class IconLibrary
{
    public const char Separator = '&';

    public static readonly IReadOnlyList<string> Keys = new[]
    {
        "laptop", "phone", "monitor", "tablet", "cable", "charger", "keyboard", "mouse", "headset", "dockingstation",
        "printer", "accesscard", "simcard", "usbstick", "bag", "case", "webcam", "powerbank", "securitykey", "return",
        "newstarter", "leaver", "account", "repair", "pickup", "general"
    };

    /// <summary>One known key, or two different known keys joined by <see cref="Separator"/>; nothing else.</summary>
    public static bool IsValid(string? key)
    {
        if (key == null) return false;
        var parts = key.Split(Separator);
        return parts.Length switch
        {
            1 => Keys.Contains(parts[0]),
            2 => Keys.Contains(parts[0]) && Keys.Contains(parts[1]) && parts[0] != parts[1],
            _ => false
        };
    }
}
