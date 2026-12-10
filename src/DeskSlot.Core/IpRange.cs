using System.Net;

namespace DeskSlot.Core;

public static class IpRange
{
    /// <summary>
    /// No restriction at all (empty list or "0.0.0.0"): outside Development the Settings tab then warns, and
    /// --show-ip-restriction reports it. One rule for both.
    /// </summary>
    public static bool IsUnrestricted(IEnumerable<string> ranges) => IsAllowed(null, ranges);

    /// <summary>An empty list or "0.0.0.0" means no restriction.</summary>
    public static bool IsAllowed(IPAddress? ip, IEnumerable<string> ranges)
    {
        var list = ranges.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim()).ToList();
        if (list.Count == 0) return true;
        foreach (var r in list)
        {
            if (r == "0.0.0.0" || r == "0.0.0.0/0") return true;
            if (ip is not null && Contains(r, ip)) return true;
        }
        return false;
    }

    /// <summary>Null if the entry is valid ("0.0.0.0", an IP address or a CIDR range); otherwise the reason, in Dutch for the user.</summary>
    public static string? ValidateEntry(string? entry)
    {
        var r = (entry ?? "").Trim();
        if (r.Length == 0) return "de regel is leeg.";
        if (r.Length > 50) return "de regel is te lang.";
        if (r == "0.0.0.0" || r == "0.0.0.0/0") return null;

        var parts = r.Split('/');
        if (parts.Length > 2) return "gebruik één '/' voor een CIDR-range, bijv. 192.0.2.0/24.";
        // IPAddress.TryParse also accepts "10" (= 0.0.0.10) and octal "010.0.0.1"; only plain notation is allowed.
        var isV6 = parts[0].Contains(':');
        if (!isV6 && !IsPlainIPv4(parts[0])) return "dit is geen geldig IP-adres (gebruik vier getallen van 0 tot 255, bijv. 192.0.2.10).";
        if (!IPAddress.TryParse(parts[0], out var net)) return "dit is geen geldig IP-adres.";
        if (parts.Length == 1) return null;

        var max = net.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? 128 : 32;
        if (!int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var bits) || bits < 0 || bits > max)
            return $"het getal na '/' moet tussen 0 en {max} liggen.";
        return null;
    }

    private static bool IsPlainIPv4(string s)
    {
        var octets = s.Split('.');
        return octets.Length == 4 && octets.All(o =>
            o.Length is >= 1 and <= 3 && o.All(char.IsAsciiDigit) && (o.Length == 1 || o[0] != '0') && int.Parse(o, System.Globalization.CultureInfo.InvariantCulture) <= 255);
    }

    public static List<string> Normalize(IEnumerable<string>? ranges) =>
        (ranges ?? Array.Empty<string>()).Select(r => (r ?? "").Trim()).Where(r => r.Length > 0).ToList();

    private static bool Contains(string range, IPAddress ip)
    {
        var parts = range.Split('/');
        if (!IPAddress.TryParse(parts[0], out var net)) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (net.IsIPv4MappedToIPv6) net = net.MapToIPv4();
        if (net.AddressFamily != ip.AddressFamily) return false;

        var a = net.GetAddressBytes();
        var b = ip.GetAddressBytes();
        var bits = a.Length * 8;
        if (parts.Length > 1 && !int.TryParse(parts[1], out bits)) return false;
        if (bits < 0 || bits > a.Length * 8) return false;

        for (var i = 0; i < a.Length && bits > 0; i++, bits -= 8)
        {
            var mask = bits >= 8 ? 0xFF : (0xFF << (8 - bits)) & 0xFF;
            if ((a[i] & mask) != (b[i] & mask)) return false;
        }
        return true;
    }
}
