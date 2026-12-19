using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Gorillas.Core;

namespace Gorillas;

/// <summary>
/// The game's monitor: shows the emulated screen magnified by a whole number of device pixels
/// so that the 640x350 picture stays sharp, and reports keystrokes the way INKEY$ sees them.
/// </summary>
public sealed class ScreenView : FrameworkElement
{
    /// <summary>Magnification when the space available is unknown.</summary>
    public const int FallbackScale = 2;

    private readonly QbScreen _screen;
    private readonly WriteableBitmap _bitmap =
        new(QbScreen.Width, QbScreen.Height, 96, 96, PixelFormats.Bgra32, null);
    private readonly byte[] _pixels = new byte[QbScreen.Width * QbScreen.Height * 4];
    private bool _presentQueued;
    private int _scale = 1;

    public ScreenView(QbScreen screen)
    {
        _screen = screen;
        Focusable = true;
        SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        // Every keystroke belongs to the game: no IME candidate window in the way.
        InputMethod.SetIsInputMethodEnabled(this, false);
        InputMethod.SetPreferredImeState(this, InputMethodState.Off);
        _screen.Changed += QueuePresent;
        if (_screen.Dirty)
            QueuePresent(); // drawn before this view was attached: Changed will not come again
    }

    /// <summary>A key for INKEY$: a typed character, or an extended key (arrows, Delete).</summary>
    public event Action<QbKey>? KeyPressed;

    /// <summary>Device pixels per emulated pixel; 1 when the window is too small for more.</summary>
    public int Scale => _scale;

    /// <summary>Puts whatever the game has drawn since the last frame on screen.</summary>
    public void Present()
    {
        if (!_screen.Dirty)
            return;
        _screen.CopyTo(_pixels);
        _bitmap.WritePixels(new Int32Rect(0, 0, QbScreen.Width, QbScreen.Height), _pixels, QbScreen.Width * 4, 0);
        _screen.ConsumeDirty();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        drawing.DrawImage(_bitmap, new Rect(RenderSize));
    }

    protected override Size MeasureOverride(Size availableSize) => Fit(availableSize);

    protected override Size ArrangeOverride(Size finalSize) => Fit(finalSize);

    /// <summary>The picture at the largest whole magnification that fits, in device-independent units.</summary>
    private Size Fit(Size available)
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double byWidth = available.Width * dpi.DpiScaleX / QbScreen.Width;
        double byHeight = available.Height * dpi.DpiScaleY / QbScreen.Height;
        double limit = Math.Min(byWidth, byHeight);
        _scale = double.IsInfinity(limit) ? FallbackScale : Math.Max(1, (int)Math.Floor(limit + 1e-6));
        return new Size(QbScreen.Width * _scale / dpi.DpiScaleX, QbScreen.Height * _scale / dpi.DpiScaleY);
    }

    // Drawing can happen anywhere inside the game's flow; one copy is made per batch, in time
    // for the next frame to be rendered.
    private void QueuePresent()
    {
        if (_presentQueued)
            return;
        _presentQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            _presentQueued = false;
            Present();
        });
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (SpecialKey(e.Key) is { } key)
        {
            e.Handled = true; // Tab must not move the focus, Escape must not do anything else
            KeyPressed?.Invoke(key);
        }
    }

    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        base.OnPreviewTextInput(e);
        // The control characters came through OnPreviewKeyDown already.
        foreach (char ch in e.Text)
            if (ch >= ' ' && ch != '\x7f')
                KeyPressed?.Invoke(new QbKey(ch));
        e.Handled = e.Text.Length > 0;
    }

    /// <summary>Keys INKEY$ does not report as plain characters: QBasic's own codes, and Chr(0) plus a scan code.</summary>
    private static QbKey? SpecialKey(Key key) => key switch
    {
        Key.Return => new QbKey('\r'),
        Key.Escape => new QbKey('\x1b'),
        Key.Tab => new QbKey('\t'),
        Key.Back => new QbKey('\b'),
        Key.Delete => QbKey.Extended(QbKey.ScanDelete),
        Key.Up => QbKey.Extended(QbKey.ScanUp),
        Key.Down => QbKey.Extended(QbKey.ScanDown),
        Key.Left => QbKey.Extended(QbKey.ScanLeft),
        Key.Right => QbKey.Extended(QbKey.ScanRight),
        _ => null,
    };
}
