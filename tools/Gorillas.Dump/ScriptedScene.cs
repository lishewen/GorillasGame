using Gorillas.Core;

namespace Gorillas.Dump;

/// <summary>
/// Drives a complete game session from a script with no window, no clock and no sound,
/// saving screenshots at the marked points. Script steps (one per line, or ';'-separated):
///   S:file.png   save a screenshot when the game next asks for a key, or as soon as any T:/D:
///                steps in front of it have elapsed; "@@" becomes a running number, and files
///                named "turn…" are dropped once the match is over
///   K:text       type text; Enter, Tab, Esc, Bksp, Del, Up, Down, Left, Right are key names
///   A            aim: compute a shot that hits the opponent and type it
///   T:n / D:n    let up to n animation ticks / pauses pass (cut short when a key is wanted)
/// </summary>
internal static class ScriptedScene
{
    private sealed class ScriptEndException(string message) : Exception(message);

    /// <param name="keepData">Leave the folder's Gorillas.lge alone, so that the session finds the players an earlier one left.</param>
    /// <param name="settings">Lines for Gorillas.ini on top of the silence, such as UseOldExplosions=YES.</param>
    public static void Run(string output, string scriptPath, int seed, bool keepData, IEnumerable<string> settings)
    {
        string script = string.Join(";", File.ReadAllLines(scriptPath)
            .Select(line => line.Split('#')[0].Trim())
            .Where(line => line.Length > 0));
        string dataDirectory = Path.Combine(output, "data");
        if (!keepData && Directory.Exists(dataDirectory))
            Directory.Delete(dataDirectory, true);
        // Nobody is at the machine: keep the session silent.
        Directory.CreateDirectory(dataDirectory);
        File.WriteAllText(Path.Combine(dataDirectory, GameSettings.FileName),
            "UseSound = NO" + Environment.NewLine + string.Join(Environment.NewLine, settings) + Environment.NewLine);

        var screen = new QbScreen(PixelFont.Create());
        var host = new ScriptHost(screen, output, script);
        var game = new GorillasGame(screen, host, dataDirectory, seed);
        host.Game = game;

        try
        {
            game.RunAsync().GetAwaiter().GetResult();
            Console.WriteLine("game finished");
        }
        catch (ScriptEndException e)
        {
            Console.WriteLine($"script ended: {e.Message}");
        }
        Console.WriteLine($"{host.Snapshots} screenshots");
    }

    private sealed class ScriptHost(QbScreen screen, string output, string script) : IGameHost
    {
        private static readonly Dictionary<string, QbKey> NamedKeys = new()
        {
            ["Enter"] = new QbKey('\r'), ["Tab"] = new QbKey('\t'), ["Esc"] = new QbKey('\x1b'),
            ["Bksp"] = new QbKey('\b'), ["Del"] = QbKey.Extended(QbKey.ScanDelete),
            ["Up"] = QbKey.Extended(QbKey.ScanUp), ["Down"] = QbKey.Extended(QbKey.ScanDown),
            ["Left"] = QbKey.Extended(QbKey.ScanLeft), ["Right"] = QbKey.Extended(QbKey.ScanRight),
        };

        private readonly string[] _steps = script.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        private readonly Queue<QbKey> _typed = new();
        private int _index;
        private int _pending;
        private bool _started;
        private bool _afterWait; // the step that finished last was a T: or D: one
        private int _idle;
        private int _turn;
        private static readonly bool Trace = Environment.GetEnvironmentVariable("GORILLAS_TRACE") == "1";

        public GorillasGame? Game { get; set; }
        public int Snapshots { get; private set; }
        public CancellationToken CancellationToken => CancellationToken.None;

        public Task DelayAsync(double seconds)
        {
            Consume("D");
            return Task.CompletedTask;
        }

        public Task WaitTickAsync()
        {
            Consume("T");
            return Task.CompletedTask;
        }

        public QbKey? PollKey() => NextKey();

        public void FlushKeys() { }

        public Task<QbKey> WaitKeyAsync() =>
            Task.FromResult(NextKey() ?? throw new ScriptEndException("out of script while waiting for a key"));

        public Task<QbKey?> WaitKeyAsync(double timeoutSeconds) => Task.FromResult(NextKey());

        private QbKey? NextKey()
        {
            // Keys queued by a K: or A step play out without touching the script position.
            if (_typed.Count > 0)
            {
                _idle = 0;
                return _typed.Dequeue();
            }

            // Outside a match, whatever is left of the per-turn blocks no longer applies.
            if (Game is { Phase: not GamePhase.Battle })
            {
                while (_index < _steps.Length
                       && (!_steps[_index].StartsWith("K:") && !_steps[_index].StartsWith("S:") || _steps[_index].StartsWith("S:turn")))
                    _index++;
            }

            // A key requested while a wait step is pending ends that step early.
            while (_index < _steps.Length && (_steps[_index].StartsWith("T:") || _steps[_index].StartsWith("D:")))
                Advance();
            Snap();
            if (_index >= _steps.Length)
            {
                if (++_idle > 500000)
                    throw new ScriptEndException("idle: nothing left to do");
                return null;
            }

            string step = _steps[_index];
            if (step.StartsWith("K:"))
            {
                string text = step[2..];
                if (NamedKeys.TryGetValue(text, out QbKey named))
                    _typed.Enqueue(named);
                else
                    foreach (char c in text)
                        _typed.Enqueue(new QbKey(c));
                Advance();
            }
            else if (step == "A")
            {
                Aim();
                Advance();
            }
            else
            {
                return null; // not something a key request can use: keep waiting
            }

            _idle = 0;
            return _typed.Dequeue();
        }

        private void Consume(string prefix)
        {
            // A frame queued behind T:/D: steps is taken once they have elapsed; any other frame
            // waits for the game to ask for a key, by which time the screen is complete.
            if (_afterWait)
                Snap();
            if (_index >= _steps.Length)
            {
                Idle();
                return;
            }

            // A pause after ticks (or ticks after a pause) means the previous wait is over.
            string step = _steps[_index];
            bool otherWait = (prefix == "D" && step.StartsWith("T:")) || (prefix == "T" && step.StartsWith("D:"));
            if (otherWait && _started)
            {
                Advance();
                Snap();
                if (_index >= _steps.Length)
                {
                    Idle();
                    return;
                }
                step = _steps[_index];
            }

            if (!step.StartsWith(prefix))
            {
                Idle();
                return;
            }

            int count = int.TryParse(step[2..], out int n) ? n : 1;
            if (!_started)
            {
                _pending = count;
                _started = true;
            }
            _idle = 0;
            if (--_pending <= 0)
                Advance();
        }

        private void Advance()
        {
            if (Trace)
                Console.WriteLine($"      step {_index}: {_steps[_index]} done");
            _afterWait = _steps[_index].StartsWith("T:") || _steps[_index].StartsWith("D:");
            _index++;
            _pending = 0;
            _started = false;
        }

        private void Snap()
        {
            while (_index < _steps.Length && _steps[_index].StartsWith("S:"))
            {
                string name = _steps[_index][2..];
                if (name.StartsWith("turn"))
                    name = name.Replace("@@", (++_turn).ToString("00"));
                string file = Path.Combine(output, name);
                Png.Save(screen, file);
                Console.WriteLine($"  {name}  [{Game?.Phase}]");
                Snapshots++;
                Advance();
            }
        }

        private void Idle()
        {
            if (++_idle > 500000)
                throw new ScriptEndException("idle: the script is not making progress");
        }

        /// <summary>Types a throw that lands on the opponent, found by replaying the banana's flight against the screen.</summary>
        private void Aim()
        {
            GorillasGame.ShotContext c = Game?.Context ?? throw new ScriptEndException("aim: no shot is being aimed");
            if (AutoAim.Find(screen, c) is { } solution)
            {
                Console.WriteLine($"  aim: player {c.Player + 1}, angle {solution.Angle}, velocity {solution.Velocity}");
                Type(solution.Angle.ToString());
                _typed.Enqueue(new QbKey('\r'));
                Type(solution.Velocity.ToString());
                _typed.Enqueue(new QbKey('\r'));
            }
            else
            {
                Console.WriteLine($"  aim: no solution for player {c.Player + 1}, lobbing blindly");
                Type("45\r60\r");
            }
        }

        private void Type(string text)
        {
            foreach (char c in text)
                _typed.Enqueue(new QbKey(c));
        }
    }
}
