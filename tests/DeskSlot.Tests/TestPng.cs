using System.IO.Compression;

namespace DeskSlot.Tests;

/// <summary>A tiny artificial PNG for the tests: never a real logo.</summary>
internal static class TestPng
{
    /// <param name="compress">False: stored without compression, for a large file (the logo near 512 KB).</param>
    public static byte[] Make(int width, int height, bool compress = true)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BE(ihdr, 0, width); BE(ihdr, 4, height);
        ihdr[8] = 8; ihdr[9] = 2;   // 8 bits, RGB
        Chunk(ms, "IHDR", ihdr);
        using var raw = new MemoryStream();
        for (var y = 0; y < height; y++)
        {
            raw.WriteByte(0);   // no filter
            for (var x = 0; x < width; x++) { raw.WriteByte((byte)(x * 5)); raw.WriteByte(60); raw.WriteByte((byte)(200 - y)); }
        }
        using var z = new MemoryStream();
        using (var zs = new ZLibStream(z, compress ? CompressionLevel.Optimal : CompressionLevel.NoCompression, leaveOpen: true)) raw.WriteTo(zs);
        Chunk(ms, "IDAT", z.ToArray());
        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void BE(byte[] b, int at, int v) { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BE(len, 0, data.Length); s.Write(len);
        var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(td);
        var crc = new byte[4]; BE(crc, 0, (int)Crc(td)); s.Write(crc);
    }

    private static uint Crc(byte[] d)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in d)
        {
            c ^= b;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        }
        return c ^ 0xFFFFFFFFu;
    }
}
