using System.Globalization;
using System.Text;

namespace Gorillas.Core;

/// <summary>Contents of Gorillas.ini; field names are the original keys.</summary>
public sealed class GameSettings
{
    public const string FileName = "Gorillas.ini";

    public bool UseSound { get; set; } = true;
    public bool UseOldExplosions { get; set; }
    public int NewExplosionRadius { get; set; } = 40;
    public bool UseSlidingText { get; set; }
    public int DefaultGravity { get; set; } = 17;
    public int DefaultRoundQty { get; set; } = 4;
    public bool ShowIntro { get; set; } = true;

    /// <summary>Parsed for compatibility; the rewrite always runs the 640x350 EGA look.</summary>
    public bool ForceCGA { get; set; }

    public static GameSettings Load(string path)
    {
        var settings = new GameSettings();
        if (!File.Exists(path))
            return settings;

        foreach (string rawLine in File.ReadLines(path))
        {
            string line = rawLine.Trim();
            int equals = line.IndexOf('=');
            if (equals <= 0)
                continue;
            string key = line[..equals].Trim().ToUpperInvariant();
            string value = line[(equals + 1)..].Trim();
            switch (key)
            {
                case "USESOUND": settings.UseSound = ParseBool(value, settings.UseSound); break;
                case "USEOLDEXPLOSIONS": settings.UseOldExplosions = ParseBool(value, settings.UseOldExplosions); break;
                case "NEWEXPLOSIONRADIUS": settings.NewExplosionRadius = ParseInt(value, settings.NewExplosionRadius); break;
                case "USESLIDINGTEXT": settings.UseSlidingText = ParseBool(value, settings.UseSlidingText); break;
                case "DEFAULTGRAVITY": settings.DefaultGravity = Range(ParseInt(value, settings.DefaultGravity), 1, 99, settings.DefaultGravity); break;
                case "DEFAULTROUNDQTY": settings.DefaultRoundQty = Range(ParseInt(value, settings.DefaultRoundQty), 1, 99, settings.DefaultRoundQty); break;
                case "SHOWINTRO": settings.ShowIntro = ParseBool(value, settings.ShowIntro); break;
                case "FORCECGA": settings.ForceCGA = ParseBool(value, settings.ForceCGA); break;
            }
        }
        return settings;
    }

    /// <summary>Writes the defaults with their meaning as comments, for players to edit.</summary>
    public static void WriteTemplate(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join(Environment.NewLine, new[]
        {
            "; QBasic GORILLAS settings. YES/NO, TRUE/FALSE and 1/0 all work for switches.",
            "",
            "UseSound = YES",
            "UseOldExplosions = NO",
            "; Radius of the explosion, which also blasts holes in buildings (new style only).",
            "NewExplosionRadius = 40",
            "; Slide the title and instructions text in from the sides.",
            "UseSlidingText = NO",
            "DefaultGravity = 17",
            "DefaultRoundQty = 4",
            "ShowIntro = YES",
            "; Kept for compatibility with the original ini; there is no CGA mode any more.",
            "ForceCGA = NO",
            "",
        }));
    }

    private static bool ParseBool(string value, bool fallback)
    {
        switch (value.ToUpperInvariant())
        {
            case "YES": case "TRUE": case "1": return true;
            case "NO": case "FALSE": case "0": return false;
            default: return fallback;
        }
    }

    private static int ParseInt(string value, int fallback) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) ? result : fallback;

    private static int Range(int value, int min, int max, int fallback) => value >= min && value <= max ? value : fallback;
}

/// <summary>One row of the Gorillas.lge league table.</summary>
public sealed class PlayerRecord
{
    public const int NameLength = 17;

    public string Name { get; set; } = "";
    public int Rounds { get; set; }
    public int Won { get; set; }
    public double Accu { get; set; }

    /// <summary>Win rate in percent, 0 for players who never played.</summary>
    public int WinPercent => Rounds == 0 ? 0 : QbScreen.CInt((double)Won / Rounds * 100);
}

/// <summary>Exception thrown for a league table file that cannot be read.</summary>
public sealed class LeagueFileException : IOException
{
    public LeagueFileException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>The persistent player list with lifetime statistics (Gorillas.lge).</summary>
public sealed class LeagueTable
{
    public const int MaxPlayers = 20;
    public const string FileName = "Gorillas.lge";

    public List<PlayerRecord> Players { get; } = new();

    public int Count => Players.Count;

    /// <summary>Returns null when the file does not exist yet; throws when it exists but is damaged.</summary>
    public static LeagueTable? Load(string path)
    {
        if (!File.Exists(path))
            return null;

        string[] lines;
        try
        {
            lines = File.ReadAllLines(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new LeagueFileException($"Could not open {path}.", e);
        }

        if (lines.Length == 0 || !int.TryParse(lines[0].Trim(), out int count) || count < 0 || count > MaxPlayers || 1 + count * 2 > lines.Length)
            throw new LeagueFileException($"Bad header or truncated player list in {path}.");

        var table = new LeagueTable();
        for (int i = 0; i < count; i++)
        {
            string name = lines[1 + i * 2].Trim();
            string[] stats = lines[2 + i * 2].Split(new[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (name.Length == 0 || name.Length > PlayerRecord.NameLength || stats.Length != 3
                || !int.TryParse(stats[0], out int rounds) || !int.TryParse(stats[1], out int won) || !double.TryParse(stats[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double accu))
                throw new LeagueFileException($"Bad entry for player {i + 1} in {path}.");
            table.Players.Add(new PlayerRecord { Name = name, Rounds = rounds, Won = won, Accu = accu });
        }
        return table;
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var text = new StringBuilder();
        text.Append(Players.Count).Append("\r\n");
        foreach (PlayerRecord p in Players)
            text.Append(p.Name.PadRight(PlayerRecord.NameLength)).Append("\r\n")
                .Append(p.Rounds).Append(' ').Append(p.Won).Append(' ').Append(FormatAccu(p.Accu)).Append("\r\n");
        File.WriteAllText(path, text.ToString());
    }

    /// <summary>Singles print without a trailing ".0" in QBasic, so the file stays compatible.</summary>
    public static string FormatAccu(double accu) => accu.ToString(accu == Math.Truncate(accu) ? "0" : "0.0", CultureInfo.InvariantCulture);
}
