using System.Globalization;

namespace DeskSlot.Core;

// The logo of the organisation in the PDFs. Only PNG and JPEG: PDFsharp/MigraDoc places those directly,
// without a new library. SVG is not supported: it would need a renderer (a new dependency) and an SVG can hold scripts
// and links to outside sources. The type is read from the content (the first bytes), never from the name or the
// type the browser gives.

public enum LogoType { Png, Jpeg }

/// <summary>The logo as stored: JSON under the Settings key "logo" (in the database, so also in the back-ups).</summary>
public sealed class LogoOptions
{
    public LogoType Type { get; set; }
    /// <summary>The file, base64.</summary>
    public string Data { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public int Size { get; set; }
}

/// <summary>The outcome of checking an uploaded file: the type and size in pixels, or a Dutch message.</summary>
public sealed record LogoCheck(bool Ok, LogoType Type, int Width, int Height, string? Error)
{
    public static LogoCheck Fail(string error) => new(false, default, 0, 0, error);
}

public static class LogoRules
{
    /// <summary>At most 512 KB (the proposal of the assignment): a logo for a header needs far less.</summary>
    public const int MaxBytes = 512 * 1024;
    /// <summary>Smallest and largest side in pixels: smaller is unreadable, larger only makes the PDF heavy.</summary>
    public const int MinSide = 16, MaxSide = 4000;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Checks the content: PNG or JPEG by the first bytes, the size in pixels from the file itself, and the limits.</summary>
    public static LogoCheck Check(byte[]? data)
    {
        if (data is null || data.Length == 0) return LogoCheck.Fail(LogoTexts.Empty);
        if (data.Length > MaxBytes) return LogoCheck.Fail(string.Format(LogoTexts.Culture, LogoTexts.TooLarge, MaxBytes / 1024));
        (LogoType Type, int W, int H)? found = IsPng(data) ? Png(data) : IsJpeg(data) ? Jpeg(data) : null;
        if (found is null) return LogoCheck.Fail(IsPng(data) || IsJpeg(data) ? LogoTexts.Damaged : LogoTexts.WrongType);
        var (type, w, h) = found.Value;
        if (w < MinSide || h < MinSide) return LogoCheck.Fail(string.Format(LogoTexts.Culture, LogoTexts.TooSmall, MinSide));
        if (w > MaxSide || h > MaxSide) return LogoCheck.Fail(string.Format(LogoTexts.Culture, LogoTexts.TooWide, MaxSide));
        return new LogoCheck(true, type, w, h, null);
    }

    /// <summary>The size in the fixed space (width and height in cm), with the same proportions as the picture.</summary>
    public static (double Width, double Height) Fit(int widthPx, int heightPx, double maxWidth, double maxHeight)
    {
        if (widthPx <= 0 || heightPx <= 0) return (maxWidth, maxHeight);
        var scale = Math.Min(maxWidth / widthPx, maxHeight / heightPx);
        return (widthPx * scale, heightPx * scale);
    }

    private static bool IsPng(byte[] d) => d.Length >= 8 && d.AsSpan(0, 8).SequenceEqual(PngSignature);
    private static bool IsJpeg(byte[] d) => d.Length >= 3 && d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF;

    /// <summary>PNG: the first chunk is IHDR with width and height (big-endian) at bytes 16 to 23.</summary>
    private static (LogoType, int, int)? Png(byte[] d)
    {
        if (d.Length < 33 || d[12] != (byte)'I' || d[13] != (byte)'H' || d[14] != (byte)'D' || d[15] != (byte)'R') return null;
        var w = BigEndian(d, 16);
        var h = BigEndian(d, 20);
        return w <= 0 || h <= 0 ? null : (LogoType.Png, w, h);
    }

    /// <summary>JPEG: walk the markers to the first frame header (SOF0 to SOF15, not DHT, JPG or DAC) with height and width.</summary>
    private static (LogoType, int, int)? Jpeg(byte[] d)
    {
        var i = 2;
        while (i + 3 < d.Length)
        {
            if (d[i] != 0xFF) return null;
            var marker = d[i + 1];
            if (marker == 0xFF) { i++; continue; }   // fill byte
            if (marker is 0xD8 or 0x01 or >= 0xD0 and <= 0xD7) { i += 2; continue; }   // markers without a length
            if (marker == 0xD9 || marker == 0xDA) return null;   // end or scan before a frame header
            var length = (d[i + 2] << 8) | d[i + 3];
            if (length < 2 || i + 2 + length > d.Length) return null;
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                if (length < 7) return null;
                var h = (d[i + 5] << 8) | d[i + 6];
                var w = (d[i + 7] << 8) | d[i + 8];
                return w <= 0 || h <= 0 ? null : (LogoType.Jpeg, w, h);
            }
            i += 2 + length;
        }
        return null;
    }

    private static int BigEndian(byte[] d, int at)
    {
        var v = ((long)d[at] << 24) | ((long)d[at + 1] << 16) | ((long)d[at + 2] << 8) | d[at + 3];
        return v > int.MaxValue ? -1 : (int)v;
    }
}

/// <summary>Texts of the logo. The screen texts are in LOGO_TXT in admin.js.</summary>
public static class LogoTexts
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("nl-NL");
    public const string Empty = "Kies een bestand.";
    /// <summary>{0} = the maximum in KB.</summary>
    public const string TooLarge = "Het bestand is te groot: hooguit {0} KB.";
    public const string WrongType = "Dit bestand is geen PNG of JPEG. Andere soorten (ook SVG) worden niet ondersteund.";
    public const string Damaged = "Het bestand lijkt een PNG of JPEG, maar is beschadigd of onvolledig.";
    /// <summary>{0} = the smallest side in pixels.</summary>
    public const string TooSmall = "Het logo is te klein: minstens {0} pixels breed en hoog.";
    /// <summary>{0} = the largest side in pixels.</summary>
    public const string TooWide = "Het logo is te groot: hooguit {0} pixels breed en hoog.";
    public const string NotPlaceable = "Dit bestand kan niet in de PDF worden geplaatst. Sla het opnieuw op als gewone PNG of JPEG en probeer het nog eens.";
    public const string NotBase64 = "Het bestand is niet goed aangekomen. Probeer het opnieuw.";

    // ---- audit: only added, replaced or removed, the type and the size; never the content ----

    public static string TypeName(LogoType t) => t == LogoType.Png ? "PNG" : "JPEG";
}
