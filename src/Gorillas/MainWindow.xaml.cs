using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Gorillas.Core;

namespace Gorillas;

/// <summary>The game window: a black screen with the picture centred, as large as fits sharply.</summary>
public partial class MainWindow : Window
{
    private const int LargestOpeningScale = 3;
    private const double OpeningCaptionAllowance = 60; // device pixels, so that the title bar and the taskbar keep their room

    private readonly ScreenView _view;
    private bool _fullScreen;

    public MainWindow(ScreenView view)
    {
        InitializeComponent();
        _view = view;
        Content = view;
        Activated += (_, _) => _view.Focus(); // keystrokes go to the game whenever the window is used
    }

    // From here on the window handle exists, and so does the frame Windows puts around its client area.
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr handle = new WindowInteropHelper(this).Handle;
        uint dpi = GetDpiForSystem();
        var frame = new RECT();
        AdjustWindowRectExForDpi(ref frame, unchecked((uint)GetWindowLong(handle, -16)), bMenu: false,
            unchecked((uint)GetWindowLong(handle, -20)), dpi);
        double frameWidth = frame.Right - frame.Left;
        double frameHeight = frame.Bottom - frame.Top;

        // Open at the largest whole magnification the screen has room for, up to three times.
        Rect work = SystemParameters.WorkArea;
        int scale = Math.Min(
            (int)(work.Width * dpi / 96 / QbScreen.Width),
            (int)((work.Height * dpi / 96 - OpeningCaptionAllowance) / QbScreen.Height));
        scale = Math.Clamp(scale, 1, LargestOpeningScale);

        double unitsPerPixel = 96.0 / dpi;
        MinWidth = (QbScreen.Width + frameWidth) * unitsPerPixel;
        MinHeight = (QbScreen.Height + frameHeight) * unitsPerPixel;
        Width = (QbScreen.Width * scale + frameWidth) * unitsPerPixel;
        Height = (QbScreen.Height * scale + frameHeight) * unitsPerPixel;

        // In the middle of the main screen, the one the sizes were worked out for.
        Left = work.Left + (work.Width - Width) / 2;
        Top = work.Top + (work.Height - Height) / 2;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.System && e.SystemKey == Key.Enter)
        {
            e.Handled = true;
            ToggleFullScreen();
        }
    }

    /// <summary>Alt+Enter: the whole window the program had to itself under DOS, without borders.</summary>
    private void ToggleFullScreen()
    {
        _fullScreen = !_fullScreen;
        if (_fullScreen)
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll")]
    private static extern int AdjustWindowRectExForDpi(ref RECT rect, uint style, bool bMenu, uint exStyle, uint dpi);
}
