using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;
using Gorillas.Core;

namespace Gorillas;

/// <summary>
/// The interpreter's share of the work, done in a window: Rest becomes Task.Delay, every
/// animation step is released in step with the display's frames, and typed keys queue up
/// for INKEY$. All members run on the UI thread.
/// </summary>
public sealed class WindowGameHost : IGameHost, IDisposable
{
    private const double TickSeconds = 0.02;

    // The DOS keyboard buffer held fifteen keystrokes; anything beyond that was dropped.
    private const int KeyBufferSize = 15;

    // Without a frame for this long the window is not being rendered (minimised, say), and the timer takes over.
    private const double FrameSilenceSeconds = 0.1;

    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(5) };
    private readonly Queue<QbKey> _keys = new();
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TaskCompletionSource<QbKey>? _keyWaiter;
    private TaskCompletionSource? _promptWatcher;
    private TaskCompletionSource? _tickWaiter;
    private bool _ticking; // steps are being taken back to back: keep the rhythm
    private bool _watchingFrames;
    private double _nextTick;
    private double _lastFrame = -1;

    public WindowGameHost()
    {
        _timer.Tick += (_, _) =>
        {
            // Only when no frames come, as while the window is minimised, does the timer keep the steps going.
            if (_clock.Elapsed.TotalSeconds - _lastFrame > FrameSilenceSeconds)
                Pump();
        };
    }

    /// <summary>
    /// An animation step was released. While frames flow this is raised inside the rendering
    /// callback, so a host that shows a frame right away gets the step in with the frame being
    /// prepared.
    /// </summary>
    public event Action? Stepped;

    public CancellationToken CancellationToken => _cancellation.Token;

    /// <summary>Hands a keystroke to the game: to the prompt waiting for it, otherwise to the buffer.</summary>
    public void PushKey(QbKey key)
    {
        if (_keyWaiter is { } waiter)
        {
            _keyWaiter = null;
            waiter.TrySetResult(key);
        }
        else if (_keys.Count < KeyBufferSize)
        {
            _keys.Enqueue(key);
        }
    }

    public Task DelayAsync(double seconds) => Task.Delay(TimeSpan.FromSeconds(seconds), CancellationToken);

    public QbKey? PollKey() => _keys.TryDequeue(out QbKey key) ? key : null;

    public void FlushKeys() => _keys.Clear();

    public Task<QbKey> WaitKeyAsync()
    {
        CancellationToken.ThrowIfCancellationRequested();
        if (_keys.TryDequeue(out QbKey key))
            return Task.FromResult(key);
        _keyWaiter = new TaskCompletionSource<QbKey>();
        _promptWatcher?.TrySetResult();
        _promptWatcher = null;
        return _keyWaiter.Task;
    }

    /// <summary>For tools that drive a session: completes once the game is waiting for a key.</summary>
    internal Task WaitForPromptAsync()
    {
        if (_keyWaiter is not null)
            return Task.CompletedTask;
        _promptWatcher ??= new TaskCompletionSource();
        return _promptWatcher.Task;
    }

    public async Task<QbKey?> WaitKeyAsync(double timeoutSeconds)
    {
        Task<QbKey> key = WaitKeyAsync();
        await Task.WhenAny(key, Task.Delay(TimeSpan.FromSeconds(timeoutSeconds), CancellationToken));
        // A key may have arrived after the timeout, but before this continuation got to run:
        // it was handed to the prompt, so it must not be dropped.
        if (key.IsCompleted)
            return await key;
        _keyWaiter = null; // the prompt is over; keys typed from now on wait in the buffer
        return null;
    }

    public Task WaitTickAsync()
    {
        CancellationToken.ThrowIfCancellationRequested();
        if (!_ticking)
            _nextTick = _clock.Elapsed.TotalSeconds + TickSeconds;
        _ticking = true;
        _tickWaiter = new TaskCompletionSource();
        // A step belongs on a frame; the timer only steps in when none are rendered.
        if (!_watchingFrames)
        {
            CompositionTarget.Rendering += OnRendering;
            _watchingFrames = true;
        }
        _timer.Start();
        return _tickWaiter.Task;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        _lastFrame = _clock.Elapsed.TotalSeconds;
        Pump();
    }

    /// <summary>Releases the pending animation step once it is due, and raises <see cref="Stepped"/>.</summary>
    private void Pump()
    {
        if (_tickWaiter is not { } waiter)
        {
            // A frame or a tick went by with nobody waiting: this run of steps is over.
            StopTicking();
            return;
        }
        double now = _clock.Elapsed.TotalSeconds;
        if (now < _nextTick)
            return;

        // Keep the rhythm across missed deadlines, but never fire a burst to catch up.
        _nextTick = now - _nextTick > 4 * TickSeconds ? now + TickSeconds : _nextTick + TickSeconds;
        _tickWaiter = null;
        // The game continues at once when its continuation runs inline; otherwise it does so from
        // the dispatcher queue, always before the next frame or tick. Either way the rhythm holds
        // until a callback finds nobody asking for a step.
        waiter.TrySetResult();
        Stepped?.Invoke();
    }

    private void StopTicking()
    {
        _ticking = false;
        _timer.Stop();
        if (_watchingFrames)
        {
            CompositionTarget.Rendering -= OnRendering;
            _watchingFrames = false;
        }
    }

    public void Dispose()
    {
        StopTicking();
        _cancellation.Cancel();
        _tickWaiter?.TrySetCanceled(CancellationToken);
        _keyWaiter?.TrySetCanceled(CancellationToken);
    }
}
