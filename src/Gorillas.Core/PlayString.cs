namespace Gorillas.Core;

/// <summary>One note or rest of a PLAY string.</summary>
public readonly record struct Tone(double Frequency, double Seconds, double SustainSeconds)
{
    public bool IsRest => Frequency <= 0;
}

/// <summary>A parsed PLAY string.</summary>
public sealed class PlaySequence
{
    public PlaySequence(IReadOnlyList<Tone> tones, bool background)
    {
        Tones = tones;
        Background = background;
        Seconds = tones.Sum(t => t.Seconds);
    }

    public IReadOnlyList<Tone> Tones { get; }

    /// <summary>Music background mode (MB) was active when the first note was read.</summary>
    public bool Background { get; }

    /// <summary>Total running time, rests included.</summary>
    public double Seconds { get; }
}

/// <summary>
/// Translates QBasic PLAY command strings ("MBO0L32EFGEFDC") into timed tones with the
/// interpreter's semantics: T = quarter notes per minute, L n and note lengths as fractions
/// of a whole note, dotted values, octaves 0-6 with middle C opening octave 3, and MN/ML/MS
/// sustain (notes ring for their full length in background mode).
/// </summary>
public static class PlayString
{
    /// <summary>Clock ticks per second, the unit of SOUND's duration argument.</summary>
    public const double TicksPerSecond = 18.2;

    public const double MiddleC = 261.6255653005986;

    // Semitones above C for the notes A..G.
    private const string ScalePositions = "9B047259";

    /// <summary>Settings that carry over from one PLAY statement to the next, as in QBasic.</summary>
    public sealed class PlayState
    {
        public bool Background { get; set; }
        public int Octave { get; set; } = 4;
        public int Length { get; set; } = 4;
        public double LengthDots { get; set; } = 1;
        public int Tempo { get; set; } = 120;
        public double Sustain { get; set; } = 7.0 / 8; // MN
    }

    /// <summary>Parses a command string, updating the persistent state as the interpreter goes.</summary>
    public static PlaySequence Parse(string commands, PlayState state)
    {
        var tones = new List<Tone>();
        int index = 0;
        bool? backgroundAtFirstNote = null;

        while (index < commands.Length)
        {
            char command = char.ToUpperInvariant(commands[index++]);
            switch (command)
            {
                case >= 'A' and <= 'G':
                {
                    int semitone = ScalePositions[command - 'A'] - '0';
                    if (Take(commands, ref index, '#') || Take(commands, ref index, '+'))
                        semitone++;
                    else if (Take(commands, ref index, '-'))
                        semitone--;
                    int length = ReadNumber(commands, ref index);
                    double dots = ReadDots(commands, ref index);
                    Add(Frequency(state.Octave, semitone), length == 0
                        ? NoteSeconds(state.Length, state.Tempo, state.LengthDots * dots)
                        : NoteSeconds(length, state.Tempo, dots));
                    break;
                }

                case 'N':
                {
                    // N0 is a rest; otherwise the note counts from C at octave 0.
                    int note = Math.Clamp(ReadNumber(commands, ref index), 0, 84);
                    double seconds = NoteSeconds(state.Length, state.Tempo, state.LengthDots * ReadDots(commands, ref index));
                    Add(note == 0 ? 0 : Frequency((note - 1) / 12, (note - 1) % 12), seconds);
                    break;
                }

                case 'L':
                    state.Length = Math.Clamp(ReadNumber(commands, ref index), 1, 64);
                    state.LengthDots = ReadDots(commands, ref index);
                    break;

                case 'O':
                    state.Octave = Math.Clamp(ReadNumber(commands, ref index), 0, 6);
                    break;

                case '>':
                    state.Octave = Math.Min(6, state.Octave + 1);
                    break;

                case '<':
                    state.Octave = Math.Max(0, state.Octave - 1);
                    break;

                case 'T':
                    state.Tempo = Math.Clamp(ReadNumber(commands, ref index), 32, 255);
                    break;

                case 'P':
                {
                    int length = ReadNumber(commands, ref index);
                    double dots = ReadDots(commands, ref index);
                    Add(0, length == 0
                        ? NoteSeconds(state.Length, state.Tempo, state.LengthDots * dots)
                        : NoteSeconds(length, state.Tempo, dots));
                    break;
                }

                case 'M':
                    if (index < commands.Length)
                    {
                        switch (char.ToUpperInvariant(commands[index++]))
                        {
                            case 'F': state.Background = false; break;
                            case 'B': state.Background = true; break;
                            case 'N': state.Sustain = 7.0 / 8; break;
                            case 'L': state.Sustain = 1; break;
                            case 'S': state.Sustain = 3.0 / 4; break;
                        }
                    }
                    break;

                case 'X': // X VARPTR$(...) runs a substring; the game never uses it
                    while (index < commands.Length && commands[index++] != ';')
                    {
                    }
                    break;

                case 'V':
                    ReadNumber(commands, ref index);
                    break;
            }
        }

        return new PlaySequence(tones, backgroundAtFirstNote ?? false);

        void Add(double frequency, double seconds)
        {
            backgroundAtFirstNote ??= state.Background;
            tones.Add(new Tone(frequency, seconds, state.Background ? seconds : seconds * state.Sustain));
        }
    }

    /// <summary>Frequency of a note in Hz; octave 3 starts with middle C, like QBasic.</summary>
    public static double Frequency(int octave, int semitone) => MiddleC * Math.Pow(2, octave - 3 + semitone / 12.0);

    private static double NoteSeconds(int length, int tempo, double dots) => 4.0 / length * 60.0 / tempo * dots;

    private static int ReadNumber(string text, ref int index)
    {
        int value = 0;
        while (index < text.Length && char.IsAsciiDigit(text[index]))
        {
            value = value * 10 + (text[index] - '0');
            index++;
        }
        return value;
    }

    private static double ReadDots(string text, ref int index)
    {
        double factor = 1;
        for (double fraction = 0.5; index < text.Length && text[index] == '.'; index++, fraction /= 2)
            factor += fraction;
        return factor;
    }

    private static bool Take(string text, ref int index, char character)
    {
        if (index < text.Length && text[index] == character)
        {
            index++;
            return true;
        }
        return false;
    }
}
