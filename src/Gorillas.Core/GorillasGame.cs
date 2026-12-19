
namespace Gorillas.Core;

/// <summary>Where the program is, for hosts and tools that want to follow along.</summary>
public enum GamePhase
{
    Title,
    Setup,
    TitleCard,
    Battle,
    Stats,
    NowWhat,
    Extro,
}

/// <summary>Thrown by the game when it decides to terminate, as the original's SYSTEM did.</summary>
public sealed class GameExitException : Exception
{
    public GameExitException(string message) : base(message) { }
}

/// <summary>
/// QBasic GORILLAS 2.2 (Deluxe Edition), ported statement for statement from Gorillas.bas.
/// The program's flow is the original's: title and instructions, a setup screen with a
/// persistent league table, then best-of-N rounds of exploding bananas over a random
/// skyline until the players have had enough.
/// </summary>
public sealed partial class GorillasGame
{
    public const int ScrWidth = QbScreen.Width;
    public const int ScrHeight = QbScreen.Height;
    private const int MaxCol = QbScreen.Cols;

    // Attribute numbers the original used by name.
    private const int ObjectColor = 1;
    private const int WindowColor = 14;
    private const int SunAttr = 3;
    private const int ExplosionColor = 2;

    private const int SunHt = 43;
    private const int GorillaHeight = 25;
    private const int MaxPlayers = LeagueTable.MaxPlayers;

    private readonly IGameHost _host;
    private readonly QbScreen _screen;
    private readonly Random _random;
    private readonly string _dataDirectory;

    private GameSettings _settings = new();
    private LeagueTable _league = new();
    private ISound _sound = new NullSound();

    private readonly int[] _gorillaX = new int[2];
    private readonly int[] _gorillaY = new int[2];
    private readonly Building[] _buildings = new Building[31];
    private readonly int[] _pDefs = new int[2]; // 1-based league index of each player, 0 = undefined
    private string[] _players = new string[2];
    private double _leftAngle;
    private double _rightAngle;
    private int _leftVelocity;
    private int _rightVelocity;
    private int _gravity;
    private int _numGames;
    private int _wind;
    private int _lastBuilding;

    private QbScreen.Sprite _gorDown = null!;
    private QbScreen.Sprite _gorLeft = null!;
    private QbScreen.Sprite _gorRight = null!;
    private QbScreen.Sprite[] _bananas = [];

    private bool _gamePlayed;

    /// <summary>The screen the program is showing.</summary>
    public GamePhase Phase { get; private set; }

    /// <summary>The shot currently being aimed (or the last one); null until the first prompt.</summary>
    public ShotContext? Context { get; private set; }
    private bool _leagueFileExists;

    /// <param name="dataDirectory">Where Gorillas.ini and Gorillas.lge live.</param>
    /// <param name="randomSeed">Fixes the cityscapes and winds; null seeds from the clock.</param>
    public GorillasGame(QbScreen screen, IGameHost host, string dataDirectory, int? randomSeed = null)
    {
        _screen = screen;
        _host = host;
        _dataDirectory = dataDirectory;
        _random = randomSeed is { } seed ? new Random(seed) : new Random();
        _players = ["", ""];
    }

    private string IniPath => Path.Combine(_dataDirectory, GameSettings.FileName);
    private string LeaguePath => Path.Combine(_dataDirectory, LeagueTable.FileName);

    /// <summary>Runs the whole program; returns when the player quits or the game terminates itself.</summary>
    public async Task RunAsync()
    {
        _settings = GameSettings.Load(IniPath);
        if (!File.Exists(IniPath))
        {
            try
            {
                GameSettings.WriteTemplate(IniPath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _ = e; // A settings file is a convenience; the defaults work without it.
            }
        }

        _leagueFileExists = File.Exists(LeaguePath);
        if (_leagueFileExists)
        {
            try
            {
                _league = LeagueTable.Load(LeaguePath) ?? new LeagueTable();
            }
            catch (LeagueFileException e)
            {
                await ReportFatalAsync(
                    "An error occurred while attempting to read data from the league",
                    "table file, GORILLAS.LGE. Fix it, get it fixed, or delete it. Simple.",
                    $"({e.Message})");
                return;
            }
        }

        _gravity = _settings.DefaultGravity;
        _numGames = _settings.DefaultRoundQty;
        _sound = _settings.UseSound ? new QbSound() : new NullSound();
        try
        {
            EnterTextMode();
            Phase = GamePhase.Title;
            if (_settings.ShowIntro)
                await IntroAsync();

            bool more = true;
            while (more)
            {
                await GetInputsAsync();
                await GorillaIntroAsync();
                more = await PlayGameAsync();
            }

            await ExtroAsync();
        }
        catch (GameExitException)
        {
            // The program ended itself (for example because stats could not be saved).
        }
        finally
        {
            _sound.Dispose();
            _screen.Color(7, 0);
            _screen.Cls();
        }
    }

    // ---- Screen modes and small helpers -------------------------------------------------

    private void EnterTextMode()
    {
        _screen.ResetPalette();
        _screen.Color(7, 0);
        _screen.Cls();
    }

    /// <summary>SetScreen: the game's palette — dark blue sky, orange gorillas, yellow sun and windows.</summary>
    private void EnterGraphicsMode()
    {
        _screen.ResetPalette();
        foreach ((int attribute, int egaValue) in GameData.Palette)
            _screen.SetPalette(attribute, egaValue);
        _screen.Color(15, 0);
        _screen.Cls();
    }

    private Task RestAsync(double seconds) => _host.DelayAsync(seconds);

    private Task PlayAsync(string commands) => _settings.UseSound ? _sound.PlayAsync(commands) : Task.CompletedTask;

    /// <summary>FNRan: a random integer from 1 to max.</summary>
    private int FNRan(int max) => _random.Next(1, max + 1);

    private int Pick(int count) => FNRan(count) - 1;

    private Task DoBeepAsync() => PlayAsync("O2A24");

    private Task AlertSndAsync() => PlayAsync(">>B10<<");

    /// <summary>PRINT of a number: QBasic puts a space in front of non-negative values.</summary>
    private static string Num(double value) => value < 0 ? value.ToString() : " " + value.ToString();

    private static string Num(int value) => value < 0 ? value.ToString() : " " + value;

    private void Color(int foreground, int background = -1) => _screen.Color(foreground, background);

    private void Background(int color) => _screen.Background(color);

    private void Locate(int row, int col) => _screen.Locate(row, col);

    private void Print(string text) => _screen.Print(text);

    private void ClearRow(int row)
    {
        _screen.Locate(row, 1);
        _screen.Space(MaxCol);
    }

    private void FlushKeys() => _host.FlushKeys();

    private Task<QbKey> WaitKeyAsync() => _host.WaitKeyAsync();

    private bool KeyPressed() => _host.PollKey() is not null;

    /// <summary>Shows an error the original printed before quitting with SYSTEM, then waits for a key.</summary>
    private async Task ReportFatalAsync(params string[] lines)
    {
        EnterTextMode();
        Print("");
        _screen.PrintLine("");
        Color(12);
        foreach (string line in lines)
            _screen.PrintLine(line);
        Color(7);
        _screen.PrintLine("");
        await WaitKeyAsync();
    }

    // ---- Sliding text and the sparkle border ---------------------------------------------

    /// <summary>Centres text into an 80-column line the way Slidy pads it before printing.</summary>
    private static string Pad(string text)
    {
        string padded = new string(' ', QbScreen.CInt(MaxCol / 2.0 - text.Length / 2.0)) + text;
        return padded.Length >= MaxCol ? padded[..MaxCol] : padded.PadRight(MaxCol);
    }

    /// <summary>Slidy: shows a block of centred, coloured lines, optionally sliding them in.</summary>
    private async Task SlidyAsync(GameData.SlideLine[] lines)
    {
        if (!_settings.UseSlidingText)
        {
            foreach (GameData.SlideLine line in lines)
            {
                Color(line.Color, 0);
                Locate(line.Row, 1);
                Print(Pad(line.Text));
            }
            return;
        }

        for (int shown = 1; shown <= MaxCol; shown++)
        {
            foreach (GameData.SlideLine line in lines)
            {
                string text = Pad(line.Text);
                Color(line.Color, 0);
                if (line.Direction < 0)
                {
                    Locate(line.Row, MaxCol + 1 - shown);
                    Print(text[..shown]);
                }
                else
                {
                    Locate(line.Row, 1);
                    Print(text[^shown..]);
                }
            }
            await _host.DelayAsync(0.012);
        }
    }

    /// <summary>
    /// SparklePause: a border of marching asterisks around rows 1-22 until a key is pressed,
    /// or until the optional number of seconds have passed.
    /// </summary>
    private async Task SparklePauseAsync(double seconds)
    {
        FlushKeys();
        Color(12, 0);
        string stars = string.Concat(Enumerable.Repeat("*    ", 17)); // 85 characters, shifted by the phase
        const double frameSeconds = 0.04;
        long frameLimit = seconds > 0 ? (long)Math.Ceiling(seconds / frameSeconds) : long.MaxValue;
        for (long frame = 0; frame < frameLimit; frame++)
        {
            int phase = (int)(frame % 5) + 1;
            Locate(1, 1);
            Print(stars.Substring(phase - 1, MaxCol));
            Locate(22, 1);
            Print(stars.Substring(6 - phase - 1, MaxCol));
            for (int row = 2; row <= 21; row++)
            {
                string mark = (phase + row) % 5 == 1 ? "*" : " ";
                Locate(row, MaxCol);
                Print(mark);
                Locate(23 - row, 1);
                Print(mark);
            }

            if (KeyPressed())
                break;
            if (await _host.WaitKeyAsync(frameSeconds) is not null)
                break;
        }
    }

    // ---- Intro and extro -------------------------------------------------------------------

    /// <summary>Intro: title screen, then the instructions.</summary>
    private async Task IntroAsync()
    {
        await PlayAsync("MBT160O2"); // Initialise sound
        FlushKeys();
        await SlidyAsync(GameData.TitleScreen);
        await SparklePauseAsync(5);

        // Clear the border and the title, keep the instructions' rows free.
        for (int row = 10; row <= 16; row += 2)
            ClearRow(row);
        ClearRow(1);
        ClearRow(22);
        for (int row = 1; row <= 22; row++)
        {
            Locate(row, 1);
            Print(" ");
            Locate(row, MaxCol);
            Print(" ");
        }

        await SlidyAsync(GameData.Instructions);
        await SparklePauseAsync(0);
    }

    /// <summary>Extro: thanks and a random parting phrase.</summary>
    private async Task ExtroAsync()
    {
        EnterTextMode();
        Phase = GamePhase.Extro;
        await SlidyAsync(GameData.Thanks);
        int pick = QbScreen.CInt(_random.NextDouble() * (GameData.PartingPhrases.Length - 1));
        await SlidyAsync([GameData.PartingPhrases[pick]]);
        await _host.WaitKeyAsync(3.8);
    }
}
