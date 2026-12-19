using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Gorillas.Core;

namespace Gorillas.Dump;

/// <summary>Writes emulated screens and sprites to PNG files for eyeballing without a game window.</summary>
internal static class Png
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>Writes an emulated screen as RGB, scaled by an integer factor.</summary>
    public static void Save(QbScreen screen, string path, int scale = 2)
    {
        int width = QbScreen.Width * scale;
        int height = QbScreen.Height * scale;
        var lookup = new byte[16 * 3];
        for (int i = 0; i < 16; i++)
        {
            uint rgb = screen.Palette[i];
            lookup[i * 3] = (byte)(rgb >> 16);
            lookup[i * 3 + 1] = (byte)(rgb >> 8);
            lookup[i * 3 + 2] = (byte)rgb;
        }

        // Raw scanlines: a filter byte (none) followed by 8-bit RGB samples.
        byte[] attributes = screen.Attributes;
        var raw = new byte[(width * 3 + 1) * height];
        for (int y = 0; y < height; y++)
        {
            int source = y / scale * QbScreen.Width;
            int dest = y * (width * 3 + 1) + 1;
            for (int x = 0; x < width; x++)
            {
                int entry = attributes[source + x / scale] * 3;
                raw[dest++] = lookup[entry];
                raw[dest++] = lookup[entry + 1];
                raw[dest++] = lookup[entry + 2];
            }
        }
        Write(path, width, height, colourType: 2, raw);
    }

    /// <summary>Writes a square of RGBA pixels, one row after another.</summary>
    public static void SaveRgba(byte[] rgba, int size, string path)
    {
        var raw = new byte[(size * 4 + 1) * size];
        for (int y = 0; y < size; y++)
            Array.Copy(rgba, y * size * 4, raw, y * (size * 4 + 1) + 1, size * 4);
        Write(path, size, size, colourType: 6, raw);
    }

    // Raw scanlines carry a filter byte (none) in front of each row.
    private static void Write(string path, int width, int height, int colourType, byte[] raw)
    {
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
            zlib.Write(raw);

        using var output = File.Create(path);
        output.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        Chunk(output, "IHDR", new byte[]
        {
            (byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width,
            (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height,
            8, (byte)colourType, 0, 0, 0, // 8-bit samples, no interlace
        });
        Chunk(output, "IDAT", compressed.ToArray());
        Chunk(output, "IEND", []);
    }

    private static void Chunk(Stream output, string type, byte[] data)
    {
        var typeBytes = Encoding.ASCII.GetBytes(type);
        var buffer = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buffer, (uint)data.Length);
        output.Write(buffer);
        output.Write(typeBytes);
        output.Write(data);
        uint crc = Crc(typeBytes, data);
        BinaryPrimitives.WriteUInt32BigEndian(buffer, crc);
        output.Write(buffer);
    }

    private static uint Crc(byte[] type, byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte[] part in new[] { type, data })
            foreach (byte b in part)
                crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFF;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
