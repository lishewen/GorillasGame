using System.Runtime.InteropServices;

namespace Gorillas.Core;

/// <summary>The two sound statements Gorillas uses.</summary>
public interface ISound : IDisposable
{
    /// <summary>PLAY command-string$. Returns when the music ends, or immediately in background (MB) mode.</summary>
    Task PlayAsync(string commands);

    /// <summary>SOUND frequency, duration — duration is in clock ticks of 1/18.2 s.</summary>
    void Sound(int frequency, double ticks);
}

/// <summary>What the game hears when sound is switched off or nobody is listening.</summary>
public sealed class NullSound : ISound
{
    public Task PlayAsync(string commands) => Task.CompletedTask;
    public void Sound(int frequency, double ticks) { }
    public void Dispose() { }
}

/// <summary>
/// PC speaker style synthesis through a small software mixer: a band-limited square wave
/// per voice, mixed on a dedicated thread and streamed with waveOut. Music queued in
/// background mode shares the stream with foreground tunes and sound effects.
/// </summary>
public sealed class QbSound : ISound
{
    private const int SampleRate = 44100;
    private const int BufferFrames = 1024;
    private const int BufferCount = 4;
    private const double MasterGain = 0.3;
    private const double FadeSeconds = 0.002;
    private const double HarmonicCutoff = 0.45;

    private const ushort WaveFormatPcm = 1;
    private const uint WaveMapper = 0xFFFFFFFF;
    private const uint CallbackEvent = 0x00050000;
    private const uint WhdrDone = 0x1;

    private readonly object _gate = new();
    private readonly List<Voice> _voices = new();
    private readonly MusicVoice _music = new();
    private readonly PlayString.PlayState _playState = new(); // persists between statements, as in QBasic
    private bool _started;
    private bool _stopped;
    private IntPtr _device;
    private AutoResetEvent? _bufferDone;
    private Thread? _thread;
    private WAVEHDR[]? _headers;
    private byte[][]? _buffers;
    private GCHandle _headersPin;
    private GCHandle[] _bufferPins = [];
    private IntPtr[] _headerPointers = [];

    /// <summary>Plays the string; in foreground mode the task completes when the last note ends.</summary>
    public async Task PlayAsync(string commands)
    {
        PlaySequence sequence = PlayString.Parse(commands, _playState);
        if (sequence.Tones.Count == 0)
            return;

        lock (_gate)
        {
            if (sequence.Background)
            {
                _music.Enqueue(sequence.Tones);
                Start();
                return;
            }
        }

        if (!HasDevice)
        {
            // No wave device: keep the timing a foreground tune would have imposed.
            await Task.Delay(TimeSpan.FromSeconds(sequence.Seconds));
            return;
        }

        var voice = new ToneVoice(sequence.Tones);
        lock (_gate)
        {
            _voices.Add(voice);
        }
        await voice.Completion.Task;
    }

    public void Sound(int frequency, double ticks)
    {
        double seconds = ticks / PlayString.TicksPerSecond;
        lock (_gate)
        {
            if (!HasDevice)
                return;
            _voices.Add(new ToneVoice([new Tone(frequency, seconds, seconds)]));
        }
    }

    private bool HasDevice
    {
        get
        {
            lock (_gate)
            {
                Start();
                return _device != IntPtr.Zero;
            }
        }
    }

    // Opens the wave device and starts mixing; called under _gate.
    private void Start()
    {
        if (_started)
            return;
        _started = true;
        try
        {
            Open();
        }
        catch (Exception)
        {
            _device = IntPtr.Zero;
        }
        if (_device == IntPtr.Zero)
            return;

        _thread = new Thread(Mix) { IsBackground = true, Name = "Gorillas audio" };
        _thread.Start();
    }

    private void Open()
    {
        var format = new WAVEFORMATEX
        {
            FormatTag = WaveFormatPcm,
            Channels = 1,
            SamplesPerSec = SampleRate,
            BitsPerSample = 16,
        };
        format.BlockAlign = (ushort)(format.Channels * format.BitsPerSample / 8);
        format.AvgBytesPerSec = format.SamplesPerSec * format.BlockAlign;

        _bufferDone = new AutoResetEvent(false);
        uint error = waveOutOpen(out _device, WaveMapper, ref format, _bufferDone.SafeWaitHandle.DangerousGetHandle(),
            IntPtr.Zero, CallbackEvent);
        if (error != 0)
        {
            _device = IntPtr.Zero;
            return;
        }

        _headers = new WAVEHDR[BufferCount];
        _buffers = new byte[BufferCount][];
        _bufferPins = new GCHandle[BufferCount];
        _headerPointers = new IntPtr[BufferCount];
        _headersPin = GCHandle.Alloc(_headers, GCHandleType.Pinned);
        for (int i = 0; i < BufferCount; i++)
        {
            _buffers[i] = new byte[BufferFrames * 2];
            _bufferPins[i] = GCHandle.Alloc(_buffers[i], GCHandleType.Pinned);
            IntPtr header = Marshal.UnsafeAddrOfPinnedArrayElement(_headers, i);
            _headerPointers[i] = header;
            _headers[i].lpData = Marshal.UnsafeAddrOfPinnedArrayElement(_buffers[i], 0);
            _headers[i].dwBufferLength = (uint)_buffers[i].Length;
            waveOutPrepareHeader(_device, header, (uint)Marshal.SizeOf<WAVEHDR>());
            _headers[i].dwFlags |= WhdrDone; // free until submitted
        }
    }

    // Streaming loop: waits for a buffer to come back, refills it and queues it again.
    private void Mix()
    {
        int next = 0;
        while (!_stopped)
        {
            if ((_headers![next].dwFlags & WhdrDone) == 0)
            {
                _bufferDone!.WaitOne(100);
                continue;
            }
            if (_stopped)
                break;
            Fill(_buffers![next]);
            waveOutWrite(_device, _headerPointers[next], (uint)Marshal.SizeOf<WAVEHDR>());
            next = (next + 1) % BufferCount;
        }

        waveOutReset(_device);
        for (int i = 0; i < BufferCount; i++)
            waveOutUnprepareHeader(_device, _headerPointers[i], (uint)Marshal.SizeOf<WAVEHDR>());
        waveOutClose(_device);
    }

    private void Fill(byte[] pcm)
    {
        Span<short> samples = MemoryMarshal.Cast<byte, short>(pcm);
        lock (_gate)
        {
            for (int i = 0; i < samples.Length; i++)
            {
                float sum = _music.Next();
                for (int v = _voices.Count - 1; v >= 0; v--)
                {
                    sum += _voices[v].Next();
                    if (_voices[v].Done)
                        _voices.RemoveAt(v);
                }
                samples[i] = (short)(Math.Clamp(sum * MasterGain, -1f, 1f) * short.MaxValue);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_stopped)
                return;
            _stopped = true;
        }

        _bufferDone?.Set();
        _thread?.Join();

        lock (_gate)
        {
            foreach (Voice voice in _voices)
                voice.Complete();
            _voices.Clear();
        }

        if (_headersPin.IsAllocated)
            _headersPin.Free();
        foreach (GCHandle pin in _bufferPins)
            if (pin.IsAllocated)
                pin.Free();
        _bufferDone?.Dispose();
    }

    /// <summary>Advances a tone by one sample and returns its value.</summary>
    private static float Sample(ref double phase, in Tone tone, double elapsed)
    {
        if (elapsed >= tone.SustainSeconds)
            return 0;
        double envelope = Math.Min(1, Math.Min(elapsed, tone.SustainSeconds - elapsed) / FadeSeconds);
        double angle = 2 * Math.PI * phase;
        double value = Math.Sin(angle);
        if (tone.Frequency * 3 < SampleRate * HarmonicCutoff)
            value += Math.Sin(3 * angle) / 3;
        if (tone.Frequency * 5 < SampleRate * HarmonicCutoff)
            value += Math.Sin(5 * angle) / 5;
        phase += tone.Frequency / SampleRate;
        phase -= Math.Floor(phase);
        return (float)(value * 0.75 * envelope);
    }

    private abstract class Voice
    {
        public bool Done { get; protected set; }

        public abstract float Next();

        /// <summary>Releases anyone waiting on this voice.</summary>
        public virtual void Complete() { }
    }

    /// <summary>A fixed run of tones, as played by a foreground tune or a SOUND.</summary>
    private sealed class ToneVoice(IReadOnlyList<Tone> tones) : Voice
    {
        private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _index;
        private double _elapsed;
        private double _phase;

        public TaskCompletionSource Completion => _completion;

        public override float Next()
        {
            if (_index >= tones.Count)
            {
                Done = true;
                _completion.TrySetResult();
                return 0;
            }
            float value = Sample(ref _phase, tones[_index], _elapsed);
            _elapsed += 1.0 / SampleRate;
            if (_elapsed >= tones[_index].Seconds)
            {
                _index++;
                _elapsed = 0;
            }
            return value;
        }

        public override void Complete() => _completion.TrySetResult();
    }

    /// <summary>The background music channel: notes queue up and play one after another.</summary>
    private sealed class MusicVoice : Voice
    {
        private readonly Queue<Tone> _queue = new();
        private Tone _current;
        private double _elapsed;
        private double _phase;

        public void Enqueue(IEnumerable<Tone> tones)
        {
            foreach (Tone tone in tones)
                _queue.Enqueue(tone);
        }

        public override float Next()
        {
            if (_current.Seconds == 0 && !_queue.TryDequeue(out _current))
                return 0;
            float value = Sample(ref _phase, _current, _elapsed);
            _elapsed += 1.0 / SampleRate;
            if (_elapsed >= _current.Seconds)
            {
                _current = default;
                _elapsed = 0;
            }
            return value;
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WAVEFORMATEX
    {
        public ushort FormatTag, Channels;
        public uint SamplesPerSec, AvgBytesPerSec;
        public ushort BlockAlign, BitsPerSample, cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEHDR
    {
        public IntPtr lpData;
        public uint dwBufferLength, dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags, dwLoops;
        public IntPtr lpNext, reserved;
    }

    [DllImport("winmm.dll")]
    private static extern uint waveOutOpen(out IntPtr device, uint deviceId, ref WAVEFORMATEX format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")]
    private static extern uint waveOutPrepareHeader(IntPtr device, IntPtr header, uint size);
    [DllImport("winmm.dll")]
    private static extern uint waveOutUnprepareHeader(IntPtr device, IntPtr header, uint size);
    [DllImport("winmm.dll")]
    private static extern uint waveOutWrite(IntPtr device, IntPtr header, uint size);
    [DllImport("winmm.dll")]
    private static extern uint waveOutReset(IntPtr device);
    [DllImport("winmm.dll")]
    private static extern uint waveOutClose(IntPtr device);
}
