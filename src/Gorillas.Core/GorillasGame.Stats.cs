using System.Globalization;

namespace Gorillas.Core;

public sealed partial class GorillasGame
{
    /// <summary>
    /// Stats: the game-over banner (or "Game aborted"), the updated and re-sorted league
    /// table, and a prompt that waits for a key behind the sparkle border.
    /// </summary>
    private async Task ShowStatsAsync(int[] wins, double[] meanBananas, bool aborted)
    {
        if (aborted)
        {
            await SlidyAsync(GameData.Aborted);
            Color(2);
            Locate(4, 3);
            Print(new string('═', 76));
        }
        else
        {
            // Update and sort the league table
            await SlidyAsync(GameData.GameOver);
            Color(2);
            Locate(4, 3);
            Print(new string('═', 76));
            for (int l = 0; l < 2; l++)
            {
                PlayerRecord record = _league.Players[_pDefs[l] - 1];
                record.Rounds += wins[0] + wins[1];
                record.Won += wins[l];
                if (meanBananas[l] > 0)
                {
                    // Mean accuracy drifts towards this match's figure, kept to one decimal.
                    double average = record.Accu > 0 ? (record.Accu + meanBananas[l]) / 2 : meanBananas[l];
                    record.Accu = QbScreen.CInt(average * 10) / 10.0;
                }
            }

            SortLeague();

            bool decided = wins[0] != wins[1];
            for (int l = 0; l < 2; l++)
            {
                bool winner = wins[l] >= wins[1 - l];
                if (decided)
                {
                    Color(winner ? 2 : 4);
                    Locate(winner ? 5 : 6, 7); // the winner gets the upper line
                }
                else
                {
                    Color(9);
                    Locate(5 + l, 7);
                }

                string name = _players[l];
                string line = name + " " + new string('─', 20 - name.Length) + Num(wins[l]);
                if (decided)
                {
                    if (winner)
                        line += "←──── Winnar!";
                }
                else if (l == 0)
                {
                    line += "   (The game was a draw)";
                }

                int position = _league.Players.FindIndex(p => p.Name == name) + 1;
                if (position > 10)
                    line += new string(' ', Math.Max(0, 47 - line.Length)) + "(position " + position + "th)";
                Print(line);
            }
        }

        // Show league table no matter what
        Locate(8, 20);
        Color(9);
        Print("STATISTICS");
        Color(2);
        Locate(9, 3);
        Print("┌" + new string('─', 74) + "┐");
        for (int row = 10; row <= 20; row++)
        {
            Locate(row, 3);
            Print("│");
            Locate(row, 78);
            Print("│");
        }
        Locate(21, 3);
        Print("└" + new string('─', 74) + "┘");

        Color(3);
        Locate(9, 5);
        Print("Place");
        Locate(9, 12);
        Print("Player");
        Locate(9, 32);
        Print("Rounds");
        Locate(9, 54);
        Print("Mean Accuracy");
        Locate(9, 40);
        Print("Won");

        Color(5);
        int limit = Math.Min(PlayerCount, 10);
        for (int l = 1; l <= limit; l++)
        {
            PlayerRecord record = _league.Players[l - 1];
            bool playing = (_pDefs[0] == l || _pDefs[1] == l) && !aborted;
            Locate(l + 10, 6);
            Color(playing ? 11 : 5);
            Print((l < 10 ? "0" : "") + l + " ── ");
            Locate(l + 10, 12);
            Print(record.Name.PadRight(PlayerRecord.NameLength));

            Color(5);
            Locate(l + 10, 31);
            Print(Num(record.Rounds));
            Locate(l + 10, 39);
            Print(Num(record.Won));
            Locate(l + 10, 45);
            if (record.Rounds == 0)
            {
                Print("-");
            }
            else
            {
                Color(playing ? 11 : 13);
                Print("(" + record.WinPercent + "%)");
            }

            Locate(l + 10, 53);
            Color(5);
            if (record.Accu == 0)
            {
                Print(" -");
            }
            else
            {
                Print(" " + record.Accu.ToString("0.#", CultureInfo.InvariantCulture) + (record.Accu > 1 ? " bananas" : " banana"));
            }
        }

        // Only save stats if they have changed or if the file is absent
        if (!aborted || !_leagueFileExists)
        {
            Color(5);
            Locate(24, 3);
            Print("Saving stats...");
            try
            {
                _league.Save(LeaguePath);
                _leagueFileExists = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                EnterTextMode();
                Color(12);
                _screen.PrintLine("An error occurred trying to save the stats file GORILLAS.LGE");
                _screen.PrintLine("The statistics have not been saved.");
                Color(7);
                _screen.PrintLine("");
                await WaitKeyAsync();
                throw new GameExitException("The statistics could not be saved.");
            }
        }

        Color(15);
        Locate(24, 3);
        Print("Press a key... ");
        await SparklePauseAsync(0);
    }

    /// <summary>Orders the league by win rate, then by fewer bananas per kill, keeping the slot choices in step.</summary>
    private void SortLeague()
    {
        bool sorted;
        do
        {
            sorted = true;
            for (int l = 0; l < _league.Count - 1; l++)
            {
                PlayerRecord first = _league.Players[l];
                PlayerRecord next = _league.Players[l + 1];
                double firstRate = first.Rounds > 0 ? first.Won / (double)first.Rounds * 100 : 0;
                double nextRate = next.Rounds > 0 ? next.Won / (double)next.Rounds * 100 : 0;
                if (firstRate < nextRate || (firstRate == nextRate && first.Accu > next.Accu))
                {
                    (_league.Players[l], _league.Players[l + 1]) = (next, first);
                    for (int slot = 0; slot < 2; slot++)
                    {
                        if (_pDefs[slot] == l + 1)
                            _pDefs[slot]++;
                        else if (_pDefs[slot] == l + 2)
                            _pDefs[slot]--;
                    }
                    sorted = false;
                }
            }
        } while (!sorted);
    }
}
