using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Gorillas;
using Gorillas.Core;

namespace Gorillas.Check;

/// <summary>
/// Plays the game through the real window layer, in real time, without putting a window on
/// screen: the view lives in a window that is never shown. Keys are raised as the ones the
/// window hands to the game, frames are read back with RenderTargetBitmap, and every frame is
/// checked to be an exact whole-number magnification of the emulated screen.
/// Usage: Gorillas.Check &lt;output-directory&gt; &lt;script-file&gt;
/// Script steps (one per line):
///   S:file.png  save a frame ("@@" becomes a running number in "turn…" names)
///   K:text      type at the next prompt (Enter, Tab, Esc, Bksp, Del, Up, Down, Left, Right are key names)
///   A           aim and throw at the next prompt; the first frame saved after it must show the
///               thrower exactly as it was before the throw
///   P           wait for the next prompt
///   W:seconds   wait
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("usage: Gorillas.Check <output-directory> <script-file>");
            return 2;
        }

        // After every await the game continues on this thread, as it would under a message loop.
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        // Rendering in software, on this thread: with the hardware path the frames below would be
        // read back while the render thread is still uploading the bitmap, and come out torn.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        var session = new Session(args[0], args[1]);
        Task run = session.RunAsync();
        var frame = new DispatcherFrame();
        _ = run.ContinueWith(_ => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
        Dispatcher.PushFrame(frame);
        return session.Failed ? 1 : 0;
    }

    private sealed class Session(string output, string scriptPath)
    {
        private const int PromptTimeoutSeconds = 60;
        private const int KeyPauseMilliseconds = 40;

        private static readonly Dictionary<string, QbKey> NamedKeys = new()
        {
            ["Enter"] = new QbKey('\r'), ["Tab"] = new QbKey('\t'), ["Esc"] = new QbKey('\x1b'),
            ["Bksp"] = new QbKey('\b'), ["Del"] = QbKey.Extended(QbKey.ScanDelete),
            ["Up"] = QbKey.Extended(QbKey.ScanUp), ["Down"] = QbKey.Extended(QbKey.ScanDown),
            ["Left"] = QbKey.Extended(QbKey.ScanLeft), ["Right"] = QbKey.Extended(QbKey.ScanRight),
        };

        private readonly string[] _steps = File.ReadAllLines(scriptPath)
            .Select(line => line.Split('#')[0].Trim())
            .Where(line => line.Length > 0)
            .ToArray();

        private readonly QbScreen _screen = new(PixelFont.Create());
        private readonly List<long> _stepTimes = [];
        private ScreenView _view = null!;
        private WindowGameHost _host = null!;
        private GorillasGame _game = null!;
        private HwndSource _source = null!;
        private Task _play = null!;
        private string _output = "";
        private int _frames;
        private int _turn;
        private byte[]? _throwerBefore; // the thrower's 30x30 area while it was still aiming
        private (int X, int Y) _thrower;

        public bool Failed { get; private set; }

        public async Task RunAsync()
        {
            _output = Path.GetFullPath(output);
            string data = Path.Combine(_output, "data");
            Directory.CreateDirectory(data);
            // A first-ever session, and a silent one: nobody is at the machine.
            File.Delete(Path.Combine(data, LeagueTable.FileName));
            File.WriteAllText(Path.Combine(data, GameSettings.FileName), "UseSound = NO" + Environment.NewLine);
            CheckFont(_screen.Font);

            _view = new ScreenView(_screen);
            _host = new WindowGameHost();
            _view.KeyPressed += _host.PushKey;
            _host.Stepped += _view.Present;
            _host.Stepped += () => _stepTimes.Add(Stopwatch.GetTimestamp());

            // A window that is never shown: a real presentation source, so that layout and DPI
            // behave exactly as in the visible one. With a size given; left to default, WPF would
            // shrink the window to whatever its content asks for.
            _source = new HwndSource(new HwndSourceParameters("Gorillas check")
            {
                Width = QbScreen.Width * 3,
                Height = QbScreen.Height * 3,
                WindowStyle = unchecked((int)0x04000000), // WS_CLIPSIBLINGS, and no WS_VISIBLE
            });
            // Windows gives even an unshown window a frame: size it so that the client area has
            // exactly the room for three times the picture.
            GetWindowRect(_source.Handle, out RECT outer);
            GetClientRect(_source.Handle, out RECT client);
            SetWindowPos(_source.Handle, IntPtr.Zero, 0, 0,
                outer.Width + QbScreen.Width * 3 - client.Width, outer.Height + QbScreen.Height * 3 - client.Height, 0x16);

            _source.RootVisual = _view;
            _view.UpdateLayout();
            DpiScale dpi = VisualTreeHelper.GetDpi(_view);
            Console.WriteLine($"view {_view.ActualWidth:0.##}x{_view.ActualHeight:0.##} DIP at {dpi.DpiScaleX:0.##}x, magnification {_view.Scale}");

            _game = new GorillasGame(_screen, _host, data);
            _play = _game.RunAsync();
            try
            {
                foreach (string step in _steps)
                    await RunStepAsync(step);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.GetBaseException().Message);
                Failed = true;
            }
            finally
            {
                _host.Dispose(); // as closing the window would
                try
                {
                    await _play;
                }
                catch (OperationCanceledException)
                {
                }
            }
            string outcome = Failed ? "something went wrong" : "all exact";
            Console.WriteLine($"{_frames} frames saved, {outcome}");
        }

        private async Task RunStepAsync(string step)
        {
            if (step.StartsWith("S:"))
            {
                Snapshot(step[2..]);
            }
            else if (step.StartsWith("K:"))
            {
                await PromptAsync();
                string text = step[2..];
                if (NamedKeys.TryGetValue(text, out QbKey named))
                {
                    Press(named);
                    await Task.Delay(TimeSpan.FromMilliseconds(KeyPauseMilliseconds));
                }
                else
                {
                    await TypeAsync(text);
                }
            }
            else if (step == "A")
            {
                await PromptAsync();
                GorillasGame.ShotContext shot = _game.Context
                    ?? throw new InvalidOperationException("aim: no shot is being aimed");
                _thrower = (shot.StartX, shot.StartY);
                _throwerBefore = GorillaArea(shot.StartX, shot.StartY);
                if (AutoAim.Find(_screen, shot) is { } solution)
                {
                    Console.WriteLine($"  aim: player {shot.Player + 1}, angle {solution.Angle}, velocity {solution.Velocity}");
                    await TypeAsync(solution.Angle.ToString() + "\r" + solution.Velocity + "\r");
                }
                else
                {
                    await TypeAsync("45\r60\r");
                }
                _stepTimes.Clear();
            }
            else if (step.StartsWith("W:"))
            {
                await Task.Delay(TimeSpan.FromSeconds(double.Parse(step[2..], CultureInfo.InvariantCulture)));
                if (_stepTimes.Count > 1)
                {
                    // From the banana's first step in the window to its last: about fifty a second, as Rest .02 made them.
                    double seconds = (_stepTimes[^1] - _stepTimes[0]) / (double)Stopwatch.Frequency;
                    Console.WriteLine($"  {_stepTimes.Count} animation steps in {seconds:0.00} s: {(_stepTimes.Count - 1) / seconds:0.0} a second");
                    _stepTimes.Clear();
                }
            }
            else if (step == "P")
            {
                await PromptAsync();
            }
            else if (!step.StartsWith("T:") && !step.StartsWith("D:")) // time passes for real here
            {
                throw new InvalidOperationException($"unknown step: {step}");
            }
        }

        /// <summary>Waits until the game asks for a key, as a player looks at the screen first.</summary>
        private async Task PromptAsync()
        {
            Task prompt = _host.WaitForPromptAsync();
            if (prompt.IsCompleted)
                return;
            Task finished = await Task.WhenAny(prompt, _play, Task.Delay(TimeSpan.FromSeconds(PromptTimeoutSeconds)));
            if (finished == _play)
                throw new InvalidOperationException("the game ended while a prompt was expected");
            if (finished != prompt)
                throw new TimeoutException("the game never asked for a key");
        }

        // Typed at a person's pace: the next field clears the keyboard buffer when it opens, as
        // it did under QBasic, so keys sent faster than the game takes them would be dropped.
        private async Task TypeAsync(string text)
        {
            foreach (char ch in text)
            {
                Press(new QbKey(ch));
                await Task.Delay(TimeSpan.FromMilliseconds(KeyPauseMilliseconds));
            }
        }

        /// <summary>
        /// Every character beyond ASCII needs a font cell of its own. "²" and "♦" once shared one,
        /// and the game's "m/s²" came out as "m/s♦".
        /// </summary>
        private void CheckFont(PixelFont font)
        {
            var byCell = new Dictionary<byte, char>();
            foreach (char ch in font.ExtendedCharacters)
            {
                byte cell = font.CodeOf(ch);
                if (byCell.TryGetValue(cell, out char other))
                {
                    Failed = true;
                    Console.WriteLine($"  font: U+{(int)other:X4} and U+{(int)ch:X4} share cell {cell}");
                }
                else
                {
                    byCell[cell] = ch;
                }
            }
        }

        /// <summary>
        /// One keystroke for the view, raised as the window's own input brings it there: a key
        /// down for Enter and the other special keys, text input for a character.
        /// </summary>
        private void Press(QbKey key)
        {
            if (key.IsExtended || key.Char is '\r' or '\t' or '\x1b' or '\b')
            {
                Key windowsKey = key.IsExtended
                    ? key.Scan switch
                    {
                        QbKey.ScanUp => Key.Up, QbKey.ScanDown => Key.Down, QbKey.ScanLeft => Key.Left,
                        QbKey.ScanRight => Key.Right, _ => Key.Delete,
                    }
                    : key.Char switch { '\r' => Key.Return, '\t' => Key.Tab, '\x1b' => Key.Escape, _ => Key.Back };
                _view.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, _source, 0, windowsKey) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            }
            else
            {
                var composition = new TextComposition(InputManager.Current, _view, key.Char.ToString());
                _view.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition) { RoutedEvent = TextCompositionManager.PreviewTextInputEvent });
            }
        }

        /// <summary>The colour attributes of the 30x30 area a gorilla sprite covers when put at (x, y).</summary>
        private byte[] GorillaArea(int x, int y)
        {
            var area = new byte[30 * 30];
            for (int row = 0; row < 30; row++)
                Array.Copy(_screen.Attributes, (y + row) * QbScreen.Width + x, area, row * 30, 30);
            return area;
        }

        /// <summary>
        /// Renders the window's client area as the screen would show it, saves it, and checks it
        /// against the emulated screen pixel by pixel: the view must sit centred with nothing
        /// around it, and every emulated pixel must come out as one square block of exactly its colour.
        /// </summary>
        private void Snapshot(string name)
        {
            // The view presents the game's drawing through its own dispatcher work, as in the
            // application: this must only wait for that work. Calling Present here would hide a
            // view that is never told about the drawing (and did).
            var frame = new DispatcherFrame();
            _view.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            if (_screen.Dirty)
            {
                Failed = true;
                Console.WriteLine($"  {name}  the view did not present the game's drawing: the screen is still dirty");
            }
            // A throw first raises the thrower's arm, then puts the arms-down sprite over it. That
            // sprite's sky-coloured background must take the raised arm away again.
            if (_throwerBefore is { } before)
            {
                _throwerBefore = null;
                byte[] now = GorillaArea(_thrower.X, _thrower.Y);
                int changed = now.Where((attribute, i) => attribute != before[i]).Count();
                Console.WriteLine(changed == 0
                    ? $"  {name}  the thrower looks exactly as before the throw"
                    : $"  {name}  the thrower does not look as before the throw: {changed} pixels of its area differ");
                if (changed != 0)
                    Failed = true;
            }
            DpiScale dpi = VisualTreeHelper.GetDpi(_view);
            GetClientRect(_source.Handle, out RECT client);
            var render = new RenderTargetBitmap(client.Width, client.Height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            render.Render(_view); // with the view's place in the window, as on screen
            var pixels = new byte[render.PixelWidth * render.PixelHeight * 4];
            render.CopyPixels(pixels, render.PixelWidth * 4, 0);

            Vector offset = VisualTreeHelper.GetOffset(_view);
            int scale = _view.Scale;
            int left = (int)Math.Round(offset.X * dpi.DpiScaleX), top = (int)Math.Round(offset.Y * dpi.DpiScaleY);
            int width = scale * QbScreen.Width, height = scale * QbScreen.Height;
            var expected = new uint[16];
            for (int i = 0; i < 16; i++)
                expected[i] = 0xFF000000 | _screen.Palette[i];

            long off = 0;
            for (int y = 0; y < render.PixelHeight; y++)
            {
                bool row = y >= top && y < top + height;
                for (int x = 0; x < render.PixelWidth; x++)
                {
                    uint colour = 0; // the window's black around the picture renders transparent
                    if (row && x >= left && x < left + width)
                        colour = expected[_screen.Attributes[(y - top) / scale * QbScreen.Width + (x - left) / scale]];
                    if (BitConverter.ToUInt32(pixels, (y * render.PixelWidth + x) * 4) != colour)
                        off++;
                }
            }

            bool centred = left * 2 == client.Width - width && top * 2 == client.Height - height;
            if (off != 0 || !centred)
                Failed = true;
            if (name.StartsWith("turn"))
                name = name.Replace("@@", (++_turn).ToString("00"));
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(render));
            using (FileStream stream = File.Create(Path.Combine(_output, name)))
                encoder.Save(stream);
            _frames++;
            string place = $"{width}x{height} at ({left},{top}) in {client.Width}x{client.Height}";
            string verdict = off == 0 ? "exact" : off + " pixels off";
            Console.WriteLine($"  {name}  [{_game.Phase}] {place}, {verdict}{(centred ? "" : ", not centred")}");
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
            public int Width => Right - Left;
            public int Height => Bottom - Top;
        }

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr window, out RECT rect);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out RECT rect);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    }
}
