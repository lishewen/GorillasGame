namespace Gorillas.Core;

/// <summary>
/// Emulates the slice of QBasic SCREEN 9 (640x350, 16 colours) that Gorillas relies on:
/// a framebuffer of colour attributes, the graphics statements, sprites (GET/PUT) and
/// LOCATE/PRINT text on an 80x25 grid of 8x14 cells.
/// </summary>
public sealed class QbScreen
{
    public const int Width = 640;
    public const int Height = 350;
    public const int Cols = 80;
    public const int Rows = 25;
    public const int CharW = Width / Cols;
    public const int CharH = Height / Rows;

    /// <summary>CIRCLE's default y/x radius ratio in SCREEN 9: 4/3 * (350/640).</summary>
    public const double DefaultAspect = 4.0 / 3.0 * Height / Width;

    // Power-on palette register values: each entry is a 6-bit EGA colour (R'G'B'RGB).
    private static readonly byte[] DefaultEgaValues = { 0, 1, 2, 3, 4, 5, 20, 7, 56, 57, 58, 59, 60, 61, 62, 63 };

    private readonly byte[] _attr = new byte[Width * Height];
    private readonly uint[] _rgb = new uint[16];
    private int _row = 1;
    private int _col = 1;
    private int _fg = 15;
    private int _bg;

    public QbScreen(PixelFont font)
    {
        Font = font;
        // Not through ResetPalette: that would mark the blank screen dirty before anyone has
        // subscribed to Changed, and the first real drawing would then find it dirty already and
        // raise no event.
        LoadDefaultPalette();
    }

    public PixelFont Font { get; }

    private bool _dirty;

    /// <summary>Set whenever anything was drawn; the host clears it after presenting the frame.</summary>
    public bool Dirty => _dirty;

    /// <summary>Raised when the screen becomes dirty, so that a host can schedule a frame instead of polling.</summary>
    public event Action? Changed;

    private void MarkDirty()
    {
        if (!_dirty)
            Changed?.Invoke();
        _dirty = true;
    }

    /// <summary>Colour attribute of every pixel, row-major.</summary>
    public byte[] Attributes => _attr;

    /// <summary>Current colour of each of the 16 attributes, as 0x00RRGGBB.</summary>
    public IReadOnlyList<uint> Palette => _rgb;

    public int CursorRow => _row;
    public int CursorCol => _col;

    /// <summary>QBasic's CINT: converts to integer, rounding halves to even.</summary>
    public static int CInt(double value) => (int)Math.Round(value, MidpointRounding.ToEven);

    /// <summary>Converts a 6-bit EGA palette value to 0x00RRGGBB.</summary>
    public static uint EgaValueToRgb(int value)
    {
        int r = ((value & 4) != 0 ? 0xAA : 0) + ((value & 32) != 0 ? 0x55 : 0);
        int g = ((value & 2) != 0 ? 0xAA : 0) + ((value & 16) != 0 ? 0x55 : 0);
        int b = ((value & 1) != 0 ? 0xAA : 0) + ((value & 8) != 0 ? 0x55 : 0);
        return (uint)(r << 16 | g << 8 | b);
    }

    public void ResetPalette()
    {
        LoadDefaultPalette();
        MarkDirty();
    }

    private void LoadDefaultPalette()
    {
        for (int i = 0; i < 16; i++)
            _rgb[i] = EgaValueToRgb(DefaultEgaValues[i]);
    }

    /// <summary>PALETTE attribute, egaValue.</summary>
    public void SetPalette(int attribute, int egaValue)
    {
        _rgb[attribute & 15] = EgaValueToRgb(egaValue);
        MarkDirty();
    }

    public void ConsumeDirty() => _dirty = false;

    /// <summary>Writes the frame as 32-bit BGRA pixels (bottom-up rows are the caller's business).</summary>
    public void CopyTo(Span<byte> bgra32)
    {
        for (int i = 0; i < _attr.Length; i++)
        {
            uint rgb = _rgb[_attr[i]];
            bgra32[i * 4] = (byte)rgb;
            bgra32[i * 4 + 1] = (byte)(rgb >> 8);
            bgra32[i * 4 + 2] = (byte)(rgb >> 16);
            bgra32[i * 4 + 3] = 0xFF;
        }
    }

    // ---- Text: COLOR / LOCATE / PRINT ----------------------------------------------------

    /// <summary>COLOR foreground[, background]. Pass -1 to leave the background alone.</summary>
    public void Color(int foreground, int background = -1)
    {
        _fg = foreground & 15;
        if (background >= 0)
            _bg = background & 15;
    }

    /// <summary>COLOR , background: changes the background and leaves the foreground alone.</summary>
    public void Background(int background) => _bg = background & 15;

    public void Locate(int row, int col)
    {
        _row = Math.Clamp(row, 1, Rows);
        _col = Math.Clamp(col, 1, Cols);
    }

    /// <summary>PRINT text$; — no newline, cursor stays after the text.</summary>
    public void Print(string text)
    {
        foreach (char ch in text)
            PutChar(ch);
        MarkDirty();
    }

    /// <summary>PRINT text$</summary>
    public void PrintLine(string text)
    {
        Print(text);
        _col = 1;
        _row = Math.Min(_row + 1, Rows);
    }

    /// <summary>PRINT SPACE$(n);</summary>
    public void Space(int count) => Print(new string(' ', count));

    /// <summary>PRINT TAB(col);</summary>
    public void Tab(int col) => Locate(_row, col);

    /// <summary>Center: centres text on a row (LOCATE rounds the half-width like QBasic does).</summary>
    public void Center(int row, string text)
    {
        Locate(row, CInt(Cols / 2.0 - text.Length / 2.0 + 1));
        Print(text);
    }

    private void PutChar(char ch)
    {
        if (_col > Cols)
        {
            _col = 1;
            _row = Math.Min(_row + 1, Rows);
        }

        int code = Font.CodeOf(ch);
        int px = (_col - 1) * CharW;
        int py = (_row - 1) * CharH;
        byte fg = (byte)_fg;
        byte bg = (byte)_bg;
        for (int y = 0; y < CharH; y++)
        {
            byte bits = Font.Row(code, y);
            int index = (py + y) * Width + px;
            for (int x = 0; x < CharW; x++)
                _attr[index + x] = (bits & (1 << (7 - x))) != 0 ? fg : bg;
        }

        _col++;
    }

    // ---- Graphics -------------------------------------------------------------------------

    /// <summary>CLS</summary>
    public void Cls()
    {
        Array.Fill(_attr, (byte)0);
        _row = 1;
        _col = 1;
        MarkDirty();
    }

    public void PSet(int x, int y, int color)
    {
        if ((uint)x < Width && (uint)y < Height)
            _attr[y * Width + x] = (byte)color;
        MarkDirty();
    }

    /// <summary>POINT; pixels outside the screen read as the background attribute.</summary>
    public int Point(int x, int y) =>
        (uint)x < Width && (uint)y < Height ? _attr[y * Width + x] : 0;

    /// <summary>LINE (x1,y1)-(x2,y2), color[, [B][F]]</summary>
    public void Line(int x1, int y1, int x2, int y2, int color, bool box = false, bool fill = false)
    {
        if (box || fill)
        {
            int left = Math.Min(x1, x2);
            int right = Math.Max(x1, x2);
            int top = Math.Min(y1, y2);
            int bottom = Math.Max(y1, y2);
            if (fill)
            {
                FillRect(left, top, right, bottom, color);
            }
            else
            {
                FillRect(left, top, right, top, color);
                FillRect(left, bottom, right, bottom, color);
                FillRect(left, top, left, bottom, color);
                FillRect(right, top, right, bottom, color);
            }
        }
        else
        {
            Bresenham(x1, y1, x2, y2, color);
        }

        MarkDirty();
    }

    private void FillRect(int left, int top, int right, int bottom, int color)
    {
        int x0 = Math.Max(left, 0);
        int x1 = Math.Min(right, Width - 1);
        int y0 = Math.Max(top, 0);
        int y1 = Math.Min(bottom, Height - 1);
        for (int y = y0; y <= y1; y++)
            Array.Fill(_attr, (byte)color, y * Width + x0, x1 - x0 + 1);
    }

    private void Bresenham(int x0, int y0, int x1, int y1, int color)
    {
        int dx = Math.Abs(x1 - x0);
        int sx = x0 < x1 ? 1 : -1;
        int dy = -Math.Abs(y1 - y0);
        int sy = y0 < y1 ? 1 : -1;
        int err = dx + dy;
        while (true)
        {
            PSet(x0, y0, color);
            if (x0 == x1 && y0 == y1)
                break;
            int e2 = 2 * err;
            if (e2 >= dy)
            {
                err += dy;
                x0 += sx;
            }
            if (e2 <= dx)
            {
                err += dx;
                y0 += sy;
            }
        }
    }

    /// <summary>
    /// CIRCLE (cx,cy), radius, color[, [start][, [end][, aspect]]].
    /// Angles are in radians, counter-clockwise with 0 at three o'clock; a negative start or
    /// end also draws a radius to that end. A negative aspect swaps which axis the radius
    /// applies to. Pixels are sampled along the true arc, so curves stay 8-connected.
    /// </summary>
    public void Circle(double cx, double cy, double radius, int color, double? start = null, double? end = null, double? aspect = null)
    {
        int x = CInt(cx);
        int y = CInt(cy);
        int r = CInt(radius);
        if (r <= 0)
        {
            PSet(x, y, color);
            return;
        }

        double asp = aspect is { } a && a != 0 ? a : DefaultAspect;
        double rx = asp > 0 ? r : r / -asp;
        double ry = asp > 0 ? r * asp : r;
        rx = Math.Max(rx, 1);
        ry = Math.Max(ry, 1);

        double from = start ?? 0;
        double to = end ?? 2 * Math.PI;
        bool radiusToStart = false;
        bool radiusToEnd = false;
        if (from < 0)
        {
            from += 2 * Math.PI;
            radiusToStart = true;
        }
        if (to < 0)
        {
            to += 2 * Math.PI;
            radiusToEnd = true;
        }
        if (to <= from)
            to += 2 * Math.PI;

        int steps = (int)Math.Ceiling((to - from) * Math.Max(rx, ry) * 3) + 8;
        for (int i = 0; i <= steps; i++)
        {
            double angle = from + (to - from) * i / steps;
            PSet(CInt(x + rx * Math.Cos(angle)), CInt(y - ry * Math.Sin(angle)), color);
        }

        if (radiusToStart)
            Bresenham(x, y, CInt(x + rx * Math.Cos(from)), CInt(y - ry * Math.Sin(from)), color);
        if (radiusToEnd)
            Bresenham(x, y, CInt(x + rx * Math.Cos(to)), CInt(y - ry * Math.Sin(to)), color);
    }

    /// <summary>
    /// PAINT (x,y)[, color[, boundary]]: floods every pixel reachable from the seed that is
    /// not the boundary colour, whatever its current colour. Without a boundary, the paint
    /// colour is the boundary.
    /// </summary>
    public void Paint(double px, double py, int color, int? boundary = null)
    {
        int x = CInt(px);
        int y = CInt(py);
        byte fill = (byte)color;
        byte bound = (byte)(boundary ?? color);
        if ((uint)x >= Width || (uint)y >= Height || _attr[y * Width + x] == bound)
            return;

        // Scanline flood fill, 4-connected. Pixels may already be the fill colour, so the
        // bookkeeping keeps its own "seen" marks rather than relying on the painted colour.
        var seen = new bool[Width * Height];
        var pending = new Stack<int>();
        pending.Push(y * Width + x);
        while (pending.Count > 0)
        {
            int index = pending.Pop();
            if (seen[index])
                continue;
            int rowStart = index / Width * Width;
            int col = index % Width;
            int left = col;
            while (left > 0 && IsUnpainted(rowStart + left - 1))
                left--;
            int right = col;
            while (right < Width - 1 && IsUnpainted(rowStart + right + 1))
                right++;
            for (int c = left; c <= right; c++)
            {
                seen[rowStart + c] = true;
                _attr[rowStart + c] = fill;
                if (rowStart > 0 && IsUnpainted(rowStart - Width + c))
                    pending.Push(rowStart - Width + c);
                if (rowStart < (Height - 1) * Width && IsUnpainted(rowStart + Width + c))
                    pending.Push(rowStart + Width + c);
            }
        }

        MarkDirty();

        bool IsUnpainted(int i) => !seen[i] && _attr[i] != bound;
    }

    // ---- Sprites (GET / PUT) ---------------------------------------------------------------

    /// <summary>
    /// A rectangular block of colour attributes. PUT writes all of them, attribute 0 included:
    /// with the game's palette that is the colour of the sky, and it is what takes a gorilla's
    /// raised arm away again when the arms-down sprite is put over it.
    /// </summary>
    public sealed class Sprite
    {
        public Sprite(int width, int height, byte[] pixels)
        {
            Width = width;
            Height = height;
            Pixels = pixels;
        }

        public int Width { get; }
        public int Height { get; }
        public byte[] Pixels { get; }

        public byte this[int x, int y] => Pixels[y * Width + x];

        /// <summary>Builds a sprite from rows of attribute digits ('.' or '0' = attribute 0), MSB on the left.</summary>
        public static Sprite FromArt(params string[] rows)
        {
            int width = rows[0].Length;
            var pixels = new byte[width * rows.Length];
            for (int y = 0; y < rows.Length; y++)
                for (int x = 0; x < width; x++)
                {
                    char c = rows[y][x];
                    pixels[y * width + x] = c == '.' ? (byte)0 : byte.Parse(c.ToString(), System.Globalization.NumberStyles.HexNumber);
                }
            return new Sprite(width, rows.Length, pixels);
        }
    }

    /// <summary>GET (x1,y1)-(x2,y2), array</summary>
    public Sprite Get(int x1, int y1, int x2, int y2)
    {
        int width = Math.Abs(x2 - x1) + 1;
        int height = Math.Abs(y2 - y1) + 1;
        int left = Math.Min(x1, x2);
        int top = Math.Min(y1, y2);
        var pixels = new byte[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int sx = left + x;
                int sy = top + y;
                if ((uint)sx < Width && (uint)sy < Height)
                    pixels[y * width + x] = _attr[sy * Width + sx];
            }
        return new Sprite(width, height, pixels);
    }

    /// <summary>
    /// PUT (x,y), array: PSET, which stores every attribute of the array, 0 included, or XOR.
    /// </summary>
    public void Put(double x, double y, Sprite sprite, bool xor = false)
    {
        int left = CInt(x);
        int top = CInt(y);
        for (int sy = 0; sy < sprite.Height; sy++)
        {
            int py = top + sy;
            if ((uint)py >= Height)
                continue;
            for (int sx = 0; sx < sprite.Width; sx++)
            {
                byte pixel = sprite[sx, sy];
                int px = left + sx;
                if ((uint)px >= Width)
                    continue;
                int index = py * Width + px;
                _attr[index] = xor ? (byte)(_attr[index] ^ pixel) : pixel;
            }
        }
        MarkDirty();
    }
}
