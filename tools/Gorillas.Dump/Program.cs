using System.IO;
using Gorillas.Core;

namespace Gorillas.Dump;

/// <summary>
/// Renders emulated screens to PNG for eyeballing without a game window, and makes the
/// application icon from the game's own gorilla.
/// Usage: Gorillas.Dump &lt;output-directory&gt; [test] [icon] [script &lt;script-file&gt;] [--seed n] [--keep] [--set name=value ...]
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("usage: Gorillas.Dump <output-directory> [test] [icon] [script <script-file>] [--seed n] [--keep] [--set name=value ...]");
            return 2;
        }

        string output = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(output);
        int seed = Environment.TickCount;
        bool keepData = false;
        var settings = new List<string>();
        var jobs = new List<Action>();
        try
        {
            for (int i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "test":
                        string file = Path.Combine(output, "test.png");
                        jobs.Add(() => TestScene(file));
                        break;
                    case "icon":
                        jobs.Add(() => Icon.Save(Path.Combine(output, "gorillas.ico")));
                        break;
                    case "script":
                        string scriptFile = args[++i];
                        jobs.Add(() => ScriptedScene.Run(output, scriptFile, seed, keepData, settings));
                        break;
                    case "--seed":
                        seed = int.Parse(args[++i]);
                        break;
                    case "--keep":
                        keepData = true;
                        break;
                    case "--set":
                        string setting = args[++i];
                        if (!setting.Contains('='))
                            return 2;
                        settings.Add(setting);
                        break;
                    default:
                        Console.Error.WriteLine($"unknown argument: {args[i]}");
                        return 2;
                }
            }

            // Options are read first so that --seed and --keep apply wherever they appear.
            foreach (Action job in jobs)
                job();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 1;
        }

        return 0;
    }

    // Exercises the font, box characters, palette and every graphics primitive on one screen.
    private static void TestScene(string path)
    {
        var screen = new QbScreen(PixelFont.Create());
        Console.WriteLine($"font family: {screen.Font.FamilyName}, em {screen.Font.EmHeight}px");

        for (int row = 1; row <= 2; row++)
        {
            screen.Locate(row, 1);
            for (int col = 0; col < QbScreen.Cols; col++)
                screen.Print(((char)(32 + (row - 1) * QbScreen.Cols + col)).ToString());
        }

        screen.Locate(3, 1);
        for (int col = 0; col < 95 - 2 * QbScreen.Cols; col++)
            screen.Print(((char)(32 + 2 * QbScreen.Cols + col)).ToString());
        screen.Color(2, 0);
        screen.Print("╔" + new string('═', 78) + "╗");
        screen.Color(2, 0);
        for (int row = 4; row <= 6; row++)
        {
            screen.Locate(row, 1);
            screen.Print("║");
            screen.Locate(row, QbScreen.Cols);
            screen.Print("║");
        }
        screen.PrintLine("╚" + new string('═', 78) + "╝");
        screen.Color(9);
        screen.PrintLine(" ┌─────┐  Use arrow keys, press [ENTER], [N] new, [R] rename, [DEL]  █ ▓ ♦ → ← ²");
        screen.PrintLine(" └─────┘  The quick brown fox jumps over the lazy dog. 0123456789 lI1| O0o");
        screen.Color(15);
        screen.Center(10, " Centered message on row 10 ");
        screen.Locate(11, 3);
        screen.Color(15, 9);
        screen.Print(" 45");
        screen.Color(15, 0);
        screen.Print("  field on blue");

        // Game palette below.
        screen.ResetPalette();
        foreach ((int attribute, int egaValue) in GameData.Palette)
            screen.SetPalette(attribute, egaValue);
        for (int y = 12 * QbScreen.CharH; y < QbScreen.Height; y++)
            Array.Fill(screen.Attributes, (byte)0, y * QbScreen.Width, QbScreen.Width);

        screen.Line(20, 200, 200, 330, 5, fill: true);
        screen.Line(20, 200, 200, 330, 14);
        screen.Circle(320, 250, 60, 3);
        screen.Paint(320, 250, 3);
        screen.Circle(320, 250, 40, 14, 210 * Math.PI / 180, 330 * Math.PI / 180);
        screen.Circle(320, 250, 8, 0);
        screen.Paint(320, 255, 0, 0);
        screen.Circle(500, 260, 50, 2, 0, 0, -1.57);
        screen.Circle(600, 300, 3, 9);
        screen.Circle(580, 300, 1, 0);
        screen.PSet(575, 300, 0);
        screen.Line(450, 190, 470, 340, 14, box: true);
        screen.Line(440, 190, 460, 340, 14, fill: true);

        var banana = QbScreen.Sprite.FromArt("..EE..", "..EEE.", "...EEE", "...EEE", "...EEE", "..EEE.", "..EE..");
        screen.Put(530, 180, banana);
        screen.Put(550, 180, banana, xor: true);
        screen.Put(550, 180, banana, xor: true);

        screen.Color(12);
        screen.Locate(14, 3);
        screen.Print("Player 1");
        screen.Color(9);
        screen.Center(25, "3 > Score < 2");
        Png.Save(screen, path);
        Console.WriteLine($"wrote {path}");
    }
}
