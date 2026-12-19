using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Gorillas.Core;

/// <summary>
/// An 8x14, 1-bit text font for the emulated screen. Printables are rasterised once from a
/// monospaced Windows font through GDI with antialiasing off, so they look like a hinted
/// bitmap font; the box-drawing and block characters the game uses are authored as pixel
/// patterns so they always join up.
/// </summary>
public sealed class PixelFont
{
    public const int GlyphW = QbScreen.CharW;
    public const int GlyphH = QbScreen.CharH;

    /// <summary>Row the glyph baseline sits under; row 13 below it is left for descenders.</summary>
    private const int BaselineRow = 12;

    private static readonly string[] PreferredFamilies = { "Consolas", "Lucida Console", "Courier New" };

    // CP437 characters used by the game beyond ASCII, with hand-drawn patterns below.
    private const string BoxChars = "┌┐└┘─│═║╔╗╚╝█▓→←♦";
    // Latin-1 characters that the system font supplies.
    private const string ExtraChars = "²°";

    private readonly byte[][] _glyphs = new byte[256][];
    private readonly Dictionary<char, byte> _codes = new();

    public string FamilyName { get; }
    public int EmHeight { get; }

    private PixelFont((string Family, int EmHeight) choice)
    {
        FamilyName = choice.Family;
        EmHeight = choice.EmHeight;
        for (int c = 0; c < BoxChars.Length; c++)
            _codes[BoxChars[c]] = (byte)(128 + c);
        // After the box characters: two characters in one cell would leave only the glyph drawn last.
        for (int c = 0; c < ExtraChars.Length; c++)
            _codes[ExtraChars[c]] = (byte)(128 + BoxChars.Length + c);
    }

    /// <summary>The characters beyond ASCII that the font can draw.</summary>
    public IEnumerable<char> ExtendedCharacters => _codes.Keys;

    /// <summary>Font cell index for a character; unknown characters render blank.</summary>
    public byte CodeOf(char ch)
    {
        if (ch >= 32 && ch < 127)
            return (byte)ch;
        return _codes.TryGetValue(ch, out byte code) ? code : (byte)0;
    }

    /// <summary>One glyph row as a bit mask, MSB = leftmost pixel.</summary>
    public byte Row(int code, int y) => _glyphs[code]?[y] ?? 0;

    public static PixelFont Create()
    {
        using var rasteriser = new GlyphRasteriser();
        var font = new PixelFont(rasteriser.ChooseFont());
        for (int c = 32; c < 127; c++)
            font._glyphs[c] = rasteriser.Rasterise((char)c);
        foreach (char ch in ExtraChars)
            font._glyphs[font._codes[ch]] = rasteriser.Rasterise(ch);
        font.DrawBoxCharacters();
        return font;
    }

    private void DrawBoxCharacters()
    {
        Set('─', H(7, 0, 7));
        Set('│', V(3, 0, 13));
        Set('═', H(5, 0, 7), H(9, 0, 7));
        Set('║', V(3, 0, 13), V(5, 0, 13));
        Set('┌', H(7, 3, 7), V(3, 0, 7));
        Set('┐', H(7, 0, 3), V(3, 0, 7));
        Set('└', H(7, 3, 7), V(3, 7, 13));
        Set('┘', H(7, 0, 3), V(3, 7, 13));
        Set('╔', H(5, 3, 7), H(9, 3, 7), V(3, 0, 9), V(5, 0, 9));
        Set('╗', H(5, 0, 3), H(9, 0, 3), V(3, 0, 9), V(5, 0, 9));
        Set('╚', H(5, 3, 7), H(9, 3, 7), V(3, 5, 13), V(5, 5, 13));
        Set('╝', H(5, 0, 3), H(9, 0, 3), V(3, 5, 13), V(5, 5, 13));
        Set('█', H(0, 0, 7), H(1, 0, 7), H(2, 0, 7), H(3, 0, 7), H(4, 0, 7), H(5, 0, 7), H(6, 0, 7),
            H(7, 0, 7), H(8, 0, 7), H(9, 0, 7), H(10, 0, 7), H(11, 0, 7), H(12, 0, 7), H(13, 0, 7));

        var shade = new byte[GlyphH];
        for (int y = 0; y < GlyphH; y++)
            shade[y] = (byte)(y % 2 == 0 ? 0b10101010 : 0b01010101);
        Set('▓', shade);
        Set('→', new byte[] { 0, 0, 0, 0, 0, 0x02, 0x04, 0xFF, 0x04, 0x02, 0, 0, 0, 0 });
        Set('←', new byte[] { 0, 0, 0, 0, 0, 0x40, 0x20, 0xFF, 0x20, 0x40, 0, 0, 0, 0 });
        Set('♦', new byte[] { 0, 0, 0, 0x18, 0x3C, 0x7E, 0xFF, 0x7E, 0x3C, 0x18, 0, 0, 0, 0 });
    }

    /// <summary>ORs the strokes into the glyph for ch.</summary>
    private void Set(char ch, params byte[][] strokes)
    {
        var rows = new byte[GlyphH];
        foreach (byte[] stroke in strokes)
            for (int y = 0; y < GlyphH; y++)
                rows[y] |= stroke[y];
        _glyphs[_codes[ch]] = rows;
    }

    // Each stroke is a full 14-row mask; H sets a horizontal segment, V a vertical one.
    private static byte[] H(int row, int from, int to)
    {
        var mask = new byte[GlyphH];
        for (int x = from; x <= to; x++)
            mask[row] |= (byte)(1 << (7 - x));
        return mask;
    }

    private static byte[] V(int col, int from, int to)
    {
        var mask = new byte[GlyphH];
        for (int y = from; y <= to; y++)
            mask[y] |= (byte)(1 << (7 - col));
        return mask;
    }

    /// <summary>
    /// Renders ASCII 32..126 into 8x14 cells using GDI: the largest em size whose character
    /// advance still fits the cell, drawn without antialiasing with the baseline on row 12.
    /// </summary>
    private sealed class GlyphRasteriser : IDisposable
    {
        private const uint FixedPitchModern = 0x01 | 0x30;
        private const uint NonAntialiased = 3;
        private const int TransparentBackground = 1;
        private const int DefaultCharSet = 1;

        private readonly IntPtr _dc = Native.CreateCompatibleDC(IntPtr.Zero);
        private IntPtr _bitmap;
        private IntPtr _font;
        private unsafe byte* _bits;

        public unsafe byte[] Rasterise(char ch)
        {
            if (_bits == null)
                CreateSurface();
            int top = BaselineRow + 1 - Metrics().Ascent;
            Native.TextOutW(_dc, 0, top, ch.ToString(), 1);
            Native.GdiFlush();
            var rows = new byte[GlyphH];
            for (int y = 0; y < GlyphH; y++)
                for (int x = 0; x < GlyphW; x++)
                    if (_bits[(y * GlyphW + x) * 4] > 127)
                        rows[y] |= (byte)(1 << (7 - x));
            new Span<byte>(_bits, GlyphW * GlyphH * 4).Clear();
            return rows;
        }

        private unsafe void CreateSurface()
        {
            var info = new Native.BITMAPINFO
            {
                Header = new Native.BITMAPINFOHEADER
                {
                    Size = Marshal.SizeOf<Native.BITMAPINFOHEADER>(),
                    Width = GlyphW,
                    Height = -GlyphH, // negative = top-down rows
                    Planes = 1,
                    BitCount = 32,
                },
            };
            _bitmap = Native.CreateDIBSection(_dc, ref info, 0, out IntPtr bits, IntPtr.Zero, 0);
            if (_bitmap == IntPtr.Zero)
                throw new Win32Exception("CreateDIBSection failed");
            Native.SelectObject(_dc, _bitmap);
            _bits = (byte*)bits;
            Native.SetBkMode(_dc, TransparentBackground);
            Native.SetTextColor(_dc, 0xFFFFFF);
        }

        public (string Family, int EmHeight) ChooseFont()
        {
            var installed = new HashSet<string>(Native.InstalledFontFamilies(), StringComparer.OrdinalIgnoreCase);
            string family = PreferredFamilies.FirstOrDefault(installed.Contains) ?? "Courier New";
            for (int em = 16; em >= 12; em--)
            {
                SelectFont(family, em);
                if (Metrics().AveCharWidth <= GlyphW)
                    return (family, em);
            }

            SelectFont(family, 12);
            return (family, 12);
        }

        private void SelectFont(string family, int em)
        {
            if (_font != IntPtr.Zero)
                Native.DeleteObject(_font);
            _font = Native.CreateFontW(-em, 0, 0, 0, 400, 0, 0, 0, DefaultCharSet, 0, 0, NonAntialiased,
                FixedPitchModern, family);
            Native.SelectObject(_dc, _font);
        }

        private Native.TEXTMETRIC Metrics()
        {
            Native.GetTextMetricsW(_dc, out Native.TEXTMETRIC metrics);
            return metrics;
        }

        public void Dispose()
        {
            if (_font != IntPtr.Zero)
                Native.DeleteObject(_font);
            if (_bitmap != IntPtr.Zero)
                Native.DeleteObject(_bitmap);
            Native.DeleteDC(_dc);
        }
    }

    private static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct BITMAPINFOHEADER
        {
            public int Size, Width, Height;
            public ushort Planes, BitCount;
            public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter;
            public uint ColorsUsed, ColorsImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct BITMAPINFO
        {
            public BITMAPINFOHEADER Header;
            public uint Colors;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        internal struct TEXTMETRIC
        {
            public int Height, Ascent, Descent, InternalLeading, ExternalLeading, AveCharWidth, MaxCharWidth, Weight, Overhang;
            public int DigitizedAspectX, DigitizedAspectY;
            public ushort FirstChar, LastChar, DefaultChar, BreakChar;
            public byte Italic, Underlined, StruckOut, PitchAndFamily, CharSet;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private struct LOGFONT
        {
            public int Height, Width, Escapement, Orientation, Weight;
            public byte Italic, Underline, StrikeOut, CharSet, OutPrecision, ClipPrecision, Quality, PitchAndFamily;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string FaceName;
        }

        private delegate int EnumFontFamiliesProc(ref LOGFONT logFont, IntPtr metric, uint fontType, IntPtr parameter);

        [DllImport("gdi32.dll")]
        internal static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")]
        internal static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")]
        internal static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO info, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        internal static extern IntPtr CreateFontW(int height, int width, int escapement, int orientation, int weight, uint italic,
            uint underline, uint strikeOut, uint charSet, uint outputPrecision, uint clipPrecision, uint quality, uint pitchAndFamily, string face);
        [DllImport("gdi32.dll")]
        internal static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")]
        internal static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")]
        internal static extern bool SetBkMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")]
        internal static extern int SetTextColor(IntPtr dc, int color);
        [DllImport("gdi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        internal static extern bool TextOutW(IntPtr dc, int x, int y, string text, int length);
        [DllImport("gdi32.dll")]
        internal static extern bool GetTextMetricsW(IntPtr dc, out TEXTMETRIC metrics);
        [DllImport("gdi32.dll")]
        internal static extern bool GdiFlush();
        [DllImport("gdi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int EnumFontFamiliesW(IntPtr dc, string? family, EnumFontFamiliesProc proc, IntPtr parameter);

        internal static IEnumerable<string> InstalledFontFamilies()
        {
            var names = new List<string>();
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
            try
            {
                EnumFontFamiliesW(dc, null, (ref LOGFONT logFont, IntPtr metric, uint fontType, IntPtr parameter) =>
                {
                    names.Add(logFont.FaceName);
                    return 1;
                }, IntPtr.Zero);
            }
            finally
            {
                DeleteDC(dc);
            }
            return names;
        }
    }
}
