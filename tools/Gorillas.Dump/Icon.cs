using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Gorillas.Core;

namespace Gorillas.Dump;

/// <summary>
/// Makes the application's icon out of the game's own gorilla sprite, so that the taskbar
/// shows the same animal as the game. Sizes up to 48 pixels are stored as plain bitmaps and
/// the larger ones as PNG, which is how Windows itself keeps its icons.
/// </summary>
internal static class Icon
{
    private static readonly int[] Sizes = [16, 24, 32, 48, 64, 96, 128, 256];

    public static void Save(string path)
    {
        var screen = new QbScreen(PixelFont.Create());
        screen.ResetPalette();
        foreach ((int attribute, int egaValue) in GameData.Palette)
            screen.SetPalette(attribute, egaValue);
        var game = new GorillasGame(screen, new SilentHost(), Path.GetTempPath(), 0);
        QbScreen.Sprite gorilla = game.DrawGorilla(286, 175, GorillasGame.LeftUp);
        byte[] rgba = Paint(gorilla, screen);

        var bodies = Sizes
            .Select(size => size <= 48
                ? Bitmap(Resample(rgba, gorilla.Width, gorilla.Height, size), size)
                : Deflate(Resample(rgba, gorilla.Width, gorilla.Height, size), size))
            .ToList();

        using var output = File.Create(path);
        using var writer = new BinaryWriter(output);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)Sizes.Length);
        int offset = 6 + 16 * Sizes.Length;
        for (int i = 0; i < Sizes.Length; i++)
        {
            writer.Write((byte)(Sizes[i] == 256 ? 0 : Sizes[i])); // 0 stands for 256
            writer.Write((byte)(Sizes[i] == 256 ? 0 : Sizes[i]));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write((uint)bodies[i].Length);
            writer.Write((uint)offset);
            offset += bodies[i].Length;
        }
        foreach (byte[] body in bodies)
            writer.Write(body);

        Png.SaveRgba(Resample(rgba, gorilla.Width, gorilla.Height, 256), 256, Path.ChangeExtension(path, ".png"));
        Console.WriteLine($"wrote {path} ({offset} bytes)");
    }

    /// <summary>
    /// Colours the sprite with the game's palette. Sky pixels reachable from the border become
    /// transparent; the enclosed ones are eyes, brow and chest and keep the sky colour.
    /// </summary>
    private static byte[] Paint(QbScreen.Sprite gorilla, QbScreen screen)
    {
        int width = gorilla.Width, height = gorilla.Height;
        var outside = new bool[width * height];
        var pending = new Stack<int>();
        void Visit(int x, int y)
        {
            if ((uint)x < (uint)width && (uint)y < (uint)height && !outside[y * width + x] && gorilla[x, y] == 0)
            {
                outside[y * width + x] = true;
                pending.Push(y * width + x);
            }
        }
        for (int x = 0; x < width; x++)
        {
            Visit(x, 0);
            Visit(x, height - 1);
        }
        for (int y = 0; y < height; y++)
        {
            Visit(0, y);
            Visit(width - 1, y);
        }
        while (pending.Count > 0)
        {
            int index = pending.Pop();
            Visit(index % width - 1, index / width);
            Visit(index % width + 1, index / width);
            Visit(index % width, index / width - 1);
            Visit(index % width, index / width + 1);
        }

        var rgba = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            uint colour = screen.Palette[gorilla.Pixels[i]];
            rgba[i * 4] = (byte)(colour >> 16);
            rgba[i * 4 + 1] = (byte)(colour >> 8);
            rgba[i * 4 + 2] = (byte)colour;
            rgba[i * 4 + 3] = (byte)(gorilla.Pixels[i] == 0 && outside[i] ? 0 : 255);
        }
        return rgba;
    }

    /// <summary>
    /// Scales to the requested size. A whole multiple of the sprite is centred so that the
    /// pixels stay square and sharp; anything else gets the average of the pixels it covers.
    /// </summary>
    private static byte[] Resample(byte[] source, int width, int height, int size)
    {
        var target = new byte[size * size * 4];
        int multiple = size / width;
        if (multiple >= 1 && width * multiple * 16 >= size * 15)
        {
            int margin = (size - width * multiple) / 2;
            for (int y = 0; y < height * multiple; y++)
                for (int x = 0; x < width * multiple; x++)
                    Array.Copy(source, (y / multiple * width + x / multiple) * 4, target, ((y + margin) * size + x + margin) * 4, 4);
            return target;
        }

        for (int dy = 0; dy < size; dy++)
        {
            double sy0 = (double)dy * height / size, sy1 = (double)(dy + 1) * height / size;
            for (int dx = 0; dx < size; dx++)
            {
                double sx0 = (double)dx * width / size, sx1 = (double)(dx + 1) * width / size;
                double r = 0, g = 0, b = 0, a = 0;
                for (int y = (int)sy0; y < height && y < sy1; y++)
                {
                    double coverY = Math.Min(y + 1, sy1) - Math.Max(y, sy0);
                    for (int x = (int)sx0; x < width && x < sx1; x++)
                    {
                        int i = (y * width + x) * 4;
                        double alpha = coverY * (Math.Min(x + 1, sx1) - Math.Max(x, sx0)) * source[i + 3] / 255;
                        r += source[i] * alpha;
                        g += source[i + 1] * alpha;
                        b += source[i + 2] * alpha;
                        a += alpha;
                    }
                }
                int t = (dy * size + dx) * 4;
                target[t] = (byte)Math.Round(a > 0 ? r / a : 0);
                target[t + 1] = (byte)Math.Round(a > 0 ? g / a : 0);
                target[t + 2] = (byte)Math.Round(a > 0 ? b / a : 0);
                target[t + 3] = (byte)Math.Round(a);
            }
        }
        return target;
    }

    /// <summary>An icon directory entry's image in ICO's own format: a header, bottom-up BGRA rows, then a transparency mask.</summary>
    private static byte[] Bitmap(byte[] rgba, int size)
    {
        int maskStride = (size + 31) / 32 * 4;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(40u);
        writer.Write(size);
        writer.Write(size * 2);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(0u);
        writer.Write((uint)(size * size * 4 + maskStride * size));
        writer.Write(0);
        writer.Write(0);
        writer.Write(0u);
        writer.Write(0u);
        for (int y = size - 1; y >= 0; y--)
            for (int x = 0; x < size; x++)
                writer.Write(rgba, (y * size + x) * 4, 4);
        for (int y = size - 1; y >= 0; y--)
            for (int group = 0; group < size; group += 32)
            {
                uint mask = 0;
                for (int bit = 0; bit < 32 && group + bit < size; bit++)
                    if (rgba[(y * size + group + bit) * 4 + 3] == 0)
                        mask |= 0x80000000u >> bit;
                writer.Write(mask);
            }
        return stream.ToArray();
    }

    /// <summary>An icon directory entry's image as a PNG file without the usual signature.</summary>
    private static byte[] Deflate(byte[] rgba, int size)
    {
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (int y = 0; y < size; y++)
            {
                zlib.WriteByte(0); // filter: none
                zlib.Write(rgba, y * size * 4, size * 4);
            }
        }

        using var png = new MemoryStream();
        using var writer = new BinaryWriter(png);
        var buffer = new byte[4];
        void Chunk(string type, byte[] data)
        {
            byte[] name = Encoding.ASCII.GetBytes(type);
            uint crc = 0xFFFFFFFF;
            foreach (byte[] part in new[] { name, data })
                foreach (byte b in part)
                {
                    crc ^= b;
                    for (int k = 0; k < 8; k++)
                        crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
                }
            BinaryPrimitives.WriteUInt32BigEndian(buffer, (uint)data.Length);
            writer.Write(buffer);
            writer.Write(name);
            writer.Write(data);
            BinaryPrimitives.WriteUInt32BigEndian(buffer, crc ^ 0xFFFFFFFF);
            writer.Write(buffer);
        }
        Chunk("IHDR", new byte[] { 0, 0, 0, (byte)size, 0, 0, (byte)(size >> 8), (byte)size, 8, 6, 0, 0, 0 });
        Chunk("IDAT", compressed.ToArray());
        Chunk("IEND", []);
        return png.ToArray();
    }

    /// <summary>The game only draws here; nothing is ever waited for.</summary>
    private sealed class SilentHost : IGameHost
    {
        public CancellationToken CancellationToken => CancellationToken.None;
        public Task DelayAsync(double seconds) => Task.CompletedTask;
        public Task WaitTickAsync() => Task.CompletedTask;
        public QbKey? PollKey() => null;
        public void FlushKeys() { }
        public Task<QbKey> WaitKeyAsync() => throw new InvalidOperationException("The icon does not play.");
        public Task<QbKey?> WaitKeyAsync(double timeoutSeconds) => throw new InvalidOperationException("The icon does not play.");
    }
}
