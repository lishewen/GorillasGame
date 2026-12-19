namespace Gorillas.Core;

public sealed partial class GorillasGame
{
    private enum FieldKind
    {
        Text = -1,
        Numeric = 0,
        NumericTab = 1, // numeric, and Tab is allowed while the field is still empty
    }

    private enum EscapeMode
    {
        None = 0, // ignored
        Restore = -1, // put the previous value back and leave
        Clear = 1, // leave with an empty value
    }

    /// <summary>State of the Game Setup screen while a player slot is being assigned.</summary>
    private sealed class SetupState
    {
        public int Fld = 1; // 1..4: Player 1, Player 2, rounds, gravity
        public bool Active; // the field is being edited, which drives the highlight colours
        public bool Complete;
        public int X = 1, Y = 1; // cursor bar position in the four-column player grid
        public int N; // league index of the player under the cursor
        public int Mov; // 1 once the cursor bar is in use
        public int Cur = 1; // 1 shows the cursor bar, 0 removes it
        public int CStat; // colour scheme used by Curs
        public bool Finished;
        public string RoundsText = "";
        public string GravityText = "";
    }

    private int PlayerCount => _league.Count;

    private string PlayerName(int leagueIndex) =>
        leagueIndex >= 1 && leagueIndex <= _league.Count ? _league.Players[leagueIndex - 1].Name : "";

    private static int WhereX(int leagueIndex) => ((leagueIndex - 1) % 4) * 19 + 3;
    private static int WhereY(int leagueIndex) => (leagueIndex - 1) / 4 + 13;

    // ---- GetInputs: the Game Setup screen -------------------------------------------------------

    /// <summary>Gets the two competing players, the round count and the gravity for the match.</summary>
    private async Task GetInputsAsync()
    {
        var s = new SetupState();
        Phase = GamePhase.Setup;
        EnterTextMode();
        await SlidyAsync(GameData.Setup);
        Color(2);
        Locate(2, 1);
        Print(new string('═', 80)); // Show screen title

        // Display fields, then the chosen players
        for (int fld = 1; fld <= 4; fld++)
            SetupFields(s, fld);
        SetupFields(s, 0);

        // Fill in players box
        s.CStat = 0;
        for (int n = 1; n <= PlayerCount; n++)
            Curs(s, n);
        if (_pDefs[1] > 0) // highlight the opponent player
        {
            s.N = _pDefs[1];
            s.CStat = 2;
            Curs(s, s.N);
        }

        s.RoundsText = _numGames.ToString();
        s.GravityText = _gravity.ToString();
        while (!s.Complete)
        {
            s.Active = true;
            if (PlayerCount >= 2)
                SetupFields(s, s.Fld);

            switch (s.Fld)
            {
                case 1 or 2: await ManagePlayersAsync(s); break;
                case 3: await EditRoundsAsync(s); break;
                case 4: await EditGravityAsync(s); break;
            }

            s.Active = false;
            SetupFields(s, s.Fld);
            if (!s.Complete)
            {
                s.Fld++;
                if (s.Fld == 5)
                    s.Fld = 1;
            }
            // Ready to start, but a slot was never filled: back to the top.
            if (s.Complete && (_pDefs[0] == 0 || _pDefs[1] == 0))
            {
                s.Fld = 1;
                s.Complete = false;
            }
        }

        _players[0] = PlayerName(_pDefs[0]);
        _players[1] = PlayerName(_pDefs[1]);
        _numGames = (int)Val(s.RoundsText);
        _gravity = (int)Val(s.GravityText);

        // Clear most of the screen
        Background(0);
        for (int row = 3; row <= 24; row++)
            ClearRow(row);
    }

    // ---- Field display ---------------------------------------------------------------------------

    /// <summary>SetupFields: redraws whichever part the field number names.</summary>
    private void SetupFields(SetupState s, int fld)
    {
        if ((fld == 1 && s.Active) || (fld == 2 && !s.Active))
            DrawPlayerBox(doubleLine: s.Active);
        Color(s.Active ? 15 : 8);
        switch (fld)
        {
            case 0:
                for (int slot = 1; slot <= 2; slot++)
                {
                    Locate(8 + (slot * 2 - 2), 22);
                    if (_pDefs[slot - 1] > 0)
                    {
                        Color(10, 0);
                        Print(PlayerName(_pDefs[slot - 1]).PadRight(PlayerRecord.NameLength));
                    }
                    else
                    {
                        Color(8, 0);
                        Print("<undefined>");
                    }
                }
                break;
            case 1:
                Locate(8, 11);
                Print("Player 1 =");
                break;
            case 2:
                Locate(10, 11);
                Print("Player 2 =");
                break;
            case 3:
                string prompt = "Maximum rounds? (1 - 99, Default =" + Num(_settings.DefaultRoundQty) + "):";
                Locate(20, 50 - prompt.Length);
                Print(prompt);
                break;
            case 4:
                Locate(22, 13);
                Print("Gravity in m/s² (1 - 99, Earth = 10):");
                break;
        }
    }

    /// <summary>DrawBox: the frame around the player list; double-lined while a slot is being chosen.</summary>
    private void DrawPlayerBox(bool doubleLine)
    {
        Color(2, 0);
        string top = doubleLine ? "╔" + new string('═', 78) + "╗" : "┌" + new string('─', 78) + "┐";
        string bottom = doubleLine ? "╚" + new string('═', 78) + "╝" : "└" + new string('─', 78) + "┘";
        string side = doubleLine ? "║" : "│";
        Locate(12, 1);
        Print(top);
        Locate(18, 1);
        Print(bottom);
        for (int row = 13; row <= 17; row++)
        {
            Locate(row, 1);
            Print(side);
            Locate(row, MaxCol);
            Print(side);
        }
    }

    /// <summary>Curs: prints one player's name in the scheme CStat selects, padded to its slot.</summary>
    private void Curs(SetupState s, int leagueIndex)
    {
        var (foreground, background) = s.CStat switch
        {
            1 => (11, 1), // cyan on blue: cursor bar on a free player
            2 => (4, 0), // red: taken by the opponent
            3 => (4, 1),
            4 => (2, 0), // green: taken by this slot
            5 => (2, 1),
            _ => (15, 0),
        };
        Color(foreground, background);
        string name = PlayerName(leagueIndex);
        Locate(WhereY(leagueIndex), WhereX(leagueIndex));
        Print(name + (leagueIndex < PlayerCount ? "," : leagueIndex == PlayerCount ? "." : " "));
        _screen.Space(17 - name.Length);
    }

    /// <summary>Move: shows or removes the cursor bar, picking its colour from who has the player.</summary>
    private void Move(SetupState s)
    {
        int which = 1; // 1 free, 0 the opponent's, 2 this slot's
        if (_pDefs[3 - s.Fld - 1] == s.N)
            which = 0;
        if (_pDefs[s.Fld - 1] == s.N)
            which = 2;
        s.CStat = which == 1 ? s.Cur : which == 0 ? s.Cur + 2 : s.Cur + 4;
        Curs(s, s.N);
    }

    // ---- Prompts ---------------------------------------------------------------------------------

    private void ClearRows(int first, int last)
    {
        for (int row = first; row <= last; row++)
            ClearRow(row);
    }

    /// <summary>Diamonds: the green bullets that mark prompt lines.</summary>
    private void Diamonds(int count)
    {
        Color(2);
        for (int row = 3; row < 3 + count; row++)
        {
            Locate(row, 3);
            Print("♦");
        }
    }

    /// <summary>ShowPrompts: the help lines for whatever is being edited.</summary>
    private void ShowPrompts(int fieldNum)
    {
        switch (fieldNum)
        {
            case 1 or 2: // player list manipulation
                Background(0);
                ClearRows(3, 6);
                Diamonds(4);
                Color(9);
                Locate(3, 5);
                Print("Use arrow keys to choose " + (fieldNum == 1 ? "LEFT" : "RIGHT") + " HAND player and press [ENTER] to confirm.");
                Locate(4, 5);
                Print("Type [N] to create a new player (up to 20 players).");
                Locate(5, 5);
                Print("Type [R] to rename a player.");
                Locate(6, 5);
                Print("Type [DELETE] to delete a player.");
                break;

            case 11:
                Diamonds(3);
                Color(9);
                Locate(4, 5);
                Print("Press [Y] to delete the player, OR");
                Locate(5, 5);
                Print("Press [N] to cancel");
                break;

            case 12 or -12:
                Background(0);
                ClearRows(3, 6);
                Diamonds(1);
                if (fieldNum == 12)
                {
                    Locate(6, 3);
                    Print("♦");
                }
                Color(9);
                Locate(3, 5);
                Print("Enter name of new player and press [ENTER] when done. You may as well");
                Locate(4, 5);
                Print("specify the player's full name as you only ever have to enter it");
                Locate(5, 5);
                Print("once.");
                if (fieldNum == 12)
                {
                    Locate(6, 5);
                    Print("Or press [ESC] to cancel.");
                }
                break;

            case 13:
                Background(0);
                ClearRows(3, 6);
                Diamonds(3);
                Color(9);
                Locate(3, 5);
                Print("Edit name of player and press [ENTER] when done.");
                Locate(4, 5);
                Print("Pressing [DELETE] will clear the name field.");
                Locate(5, 5);
                Print("Press [ESC] if you want to undo the changes.");
                break;

            case 3:
                Background(0);
                ClearRows(3, 6);
                Diamonds(1);
                Color(9);
                Locate(3, 5);
                Print("Enter input and press [ENTER] for the next field.");
                break;

            case 4:
                Diamonds(2);
                Color(9);
                Locate(3, 5);
                Print("Enter input and press [ENTER] to finish and play the game.");
                Locate(4, 5);
                Print("Or press [TAB] to return to the first entry.");
                Locate(6, 5);
                Print("Competition gravity is 17 m/s².");
                break;
        }
    }

    // ---- Rounds and gravity ----------------------------------------------------------------------

    private async Task EditRoundsAsync(SetupState s)
    {
        ShowPrompts(3);
        Color(15, 9);
        s.RoundsText = await GetInputFieldAsync(20, 51, s.RoundsText, FieldKind.Numeric, -99, EscapeMode.None);
        Color(15, 0);
        s.RoundsText = s.RoundsText.TrimStart('*');
        Locate(20, 51);
        Print(s.RoundsText);
        _screen.Space(3 - s.RoundsText.Length);
    }

    private async Task EditGravityAsync(SetupState s)
    {
        ShowPrompts(4);
        Color(15, 9);
        s.GravityText = await GetInputFieldAsync(22, 51, s.GravityText, FieldKind.Numeric, -99, EscapeMode.None);
        Color(15, 0);
        if (s.GravityText.StartsWith('*'))
            s.GravityText = s.GravityText[1..];
        else
            s.Complete = true;
        Locate(22, 51);
        Print(s.GravityText);
        _screen.Space(4 - s.GravityText.Length);
    }

    // ---- The player list -------------------------------------------------------------------------

    /// <summary>ManagePlayers: lets a slot pick a league player with the cursor bar.</summary>
    private async Task ManagePlayersAsync(SetupState s)
    {
        bool compulsory = false;
        while (PlayerCount < 2) // there is nothing to choose from yet
        {
            compulsory = true;
            await CreatePlayerAsync(s, compulsory);
            if (PlayerCount == 2)
                SetupFields(s, s.Fld); // finally ready to highlight the Player field
        }
        compulsory = false;

        int opp = 3 - s.Fld; // the other slot
        ShowPrompts(s.Fld);
        if (_pDefs[s.Fld - 1] > 0) // put the cursor bar on the currently selected player
        {
            s.X = (_pDefs[s.Fld - 1] - 1) % 4 + 1;
            s.Y = (_pDefs[s.Fld - 1] - 1) / 4 + 1;
        }
        else if (_pDefs[opp - 1] != 1) // otherwise on the first free player
        {
            s.X = 1;
            s.Y = 1;
        }
        else
        {
            s.X = 2;
            s.Y = 1;
        }

        s.Finished = false;
        s.Mov = PlayerCount > 1 ? 1 : 0;
        while (!s.Finished)
        {
            bool defSwap = false; // Enter will swap the two slots over
            s.N = (s.Y - 1) * 4 + s.X;
            Locate(8 + (s.Fld * 2 - 2), 22);
            bool takenByOpponent = (_pDefs[s.Fld - 1] == 0 || _pDefs[opp - 1] == 0) && _pDefs[opp - 1] == s.N;
            if (!takenByOpponent)
            {
                Color(2, 0);
                Print(PlayerName(s.N).PadRight(PlayerRecord.NameLength));
            }
            else
            {
                Color(12, 0);
                Print("Can't have.      ");
            }

            int opponent = _pDefs[opp - 1];
            if (opponent == s.N && _pDefs[s.Fld - 1] > 0)
            {
                Locate(8 + (opp * 2 - 2), 23 + PlayerName(opponent).Length);
                Color(2, 0);
                Print("(→ " + PlayerName(_pDefs[s.Fld - 1]) + ")");
                Color(2);
                Locate(7, 3);
                Print("♦");
                Color(9);
                Locate(7, 5);
                Print("Pressing [ENTER] now will switch the players over.");
                defSwap = true;
            }

            if (s.Mov == 1)
            {
                s.Cur = 1;
                Move(s);
            }

            QbKey key = await WaitKeyAsync();
            Color(1, 0);
            if (defSwap)
            {
                Locate(8 + (opp * 2 - 2), 23 + PlayerName(opponent).Length);
                _screen.Space(21);
                Locate(7, 3);
                _screen.Space(52);
            }

            // Move cursor bar, manipulate players, and select a player to compete
            switch (key)
            {
                case { IsExtended: true } k when k.IsScan(QbKey.ScanUp) && s.Y > 1:
                    s.Cur = 0;
                    Move(s);
                    s.Y--;
                    s.Mov = 1;
                    break;
                case { IsExtended: true } k when k.IsScan(QbKey.ScanDown) && s.Y * 4 + s.X <= PlayerCount:
                    s.Cur = 0;
                    Move(s);
                    s.Y++;
                    s.Mov = 1;
                    break;
                case { IsExtended: true } k when k.IsScan(QbKey.ScanLeft) && (s.X > 1 || s.Y > 1):
                    s.Cur = 0;
                    Move(s);
                    s.Mov = 1;
                    if (s.X > 1)
                        s.X--;
                    else
                    {
                        s.X = 4;
                        s.Y--;
                    }
                    break;
                case { IsExtended: true } k when k.IsScan(QbKey.ScanRight)
                                         && ((s.X < 4 && (s.Y - 1) * 4 + s.X + 1 <= PlayerCount) || s.Y * 4 + 1 <= PlayerCount):
                    s.Cur = 0;
                    Move(s);
                    s.Mov = 1;
                    if (s.X < 4 && (s.Y - 1) * 4 + s.X + 1 <= PlayerCount)
                        s.X++;
                    else
                    {
                        s.X = 1;
                        s.Y++;
                    }
                    break;
                case { IsTab: true } or { IsEnter: true }:
                    int thisSlot = _pDefs[s.Fld - 1];
                    if (key.IsEnter && opponent == s.N && thisSlot > 0)
                    {
                        // Swap player definitions
                        (_pDefs[0], _pDefs[1]) = (_pDefs[1], _pDefs[0]);
                        Background(0);
                        s.Finished = true;
                        s.CStat = 2;
                        Curs(s, s.N);
                        if (s.Fld == 2)
                        {
                            s.N = _pDefs[opp - 1];
                            Curs(s, s.N);
                        }
                    }
                    else if (key.IsEnter && opponent != s.N)
                    {
                        // Define player
                        if (thisSlot != s.N)
                        {
                            int wanted = s.N;
                            if (thisSlot > 0) // remove the green highlight from the old choice
                            {
                                s.N = thisSlot;
                                s.CStat = 0;
                                Curs(s, s.N);
                            }
                            s.N = wanted;
                        }
                        _pDefs[s.Fld - 1] = s.N;
                        s.Finished = true;
                        s.CStat = 2;
                        Curs(s, s.N);
                    }
                    else if (!key.IsEnter)
                    {
                        if (thisSlot > 0)
                        {
                            // Abort change to definition, and move to next field
                            s.Finished = true;
                            s.Cur = 0;
                            Move(s); // Remove cursor bar
                            s.N = thisSlot;
                            s.CStat = 2;
                            Curs(s, s.N); // Red highlight
                        }
                        else if (opponent != s.N)
                        {
                                                       // Player undefined, so define it
                            _pDefs[s.Fld - 1] = s.N;
                            s.Finished = true;
                            s.CStat = 2;
                            Curs(s, s.N);
                        }
                        else
                        {
                            await AlertSndAsync();
                        }
                    }
                    else
                    {
                        await AlertSndAsync();
                    }

                    if (s.Finished)
                    {
                        Locate(8 + (s.Fld * 2 - 2), 22);
                        Color(10, 0);
                        Print(PlayerName(_pDefs[s.Fld - 1]).PadRight(PlayerRecord.NameLength));
                        if (defSwap)
                        {
                            Locate(8 + (opp * 2 - 2), 22);
                            Print(PlayerName(_pDefs[opp - 1]));
                        }
                    }
                    break;
                case { IsExtended: false } k when k.Is('N'):
                    await CreatePlayerAsync(s, compulsory);
                    break;
                case { IsExtended: false } k when k.Is('R'):
                    await RenamePlayerAsync(s);
                    break;
                case { IsDelete: true }:
                    await DeletePlayerAsync(s);
                    break;
                default:
                    await AlertSndAsync(); // Incorrect key pressed
                    break;
            }
        }
    }

    /// <summary>CreatePlayer: types a new name straight into the next free slot of the list.</summary>
    private async Task CreatePlayerAsync(SetupState s, bool compulsory)
    {
        if (PlayerCount >= MaxPlayers)
        {
            await AlertSndAsync();
            return;
        }

        ShowPrompts(compulsory ? -12 : 12);
        int slot = PlayerCount + 1;
        int nx = WhereX(slot);
        int ny = WhereY(slot);
        s.CStat = 0;
        Curs(s, slot);
        Color(10, 1);

        // The original left the cursor bar behind when the new player was typed elsewhere.
        if (s.Mov == 1)
        {
            s.Cur = 0;
            Move(s);
        }

        string name = "";
        int outcome;
        do
        {
            outcome = 1;
            // Prevent ESCAPE key when players not yet created
            name = (await GetInputFieldAsync(ny, nx, name, FieldKind.Text, PlayerRecord.NameLength,
                PlayerCount < 2 ? EscapeMode.None : EscapeMode.Restore)).TrimEnd();
            if (name.Trim().Length == 0)
            {
                outcome = 2;
            }
            else
            {
                for (int other = 1; other <= PlayerCount; other++)
                {
                    if (PlayerName(other) == name)
                    {
                        await AlertSndAsync();
                        outcome = 0;
                    }
                }
            }
        } while (outcome == 0);

        if (outcome == 1)
        {
            _league.Players.Add(new PlayerRecord { Name = name });
            await DoBeepAsync();
            s.X = (PlayerCount - 1) % 4 + 1;
            s.Y = (PlayerCount - 1) / 4 + 1;
            s.N = (s.Y - 1) * 4 + s.X;
            s.CStat = 0;
            Curs(s, s.N);
        }
        else
        {
            int wanted = s.N;
            s.N = PlayerCount + 1;
            s.CStat = 0;
            Curs(s, s.N);
            s.N = wanted;
            s.Cur = 1;
            Move(s);
        }

        ShowPrompts(s.Fld);
    }

    /// <summary>RenamePlayer: edits the name under the cursor in place.</summary>
    private async Task RenamePlayerAsync(SetupState s)
    {
        ShowPrompts(13);
        s.CStat = 0;
        Curs(s, s.N);
        Color(10, 1);
        int n = s.N;
        bool unique;
        do
        {
            string name = (await GetInputFieldAsync(WhereY(n), WhereX(n), PlayerName(n), FieldKind.Text,
                PlayerRecord.NameLength, EscapeMode.Restore)).TrimEnd();
            _league.Players[n - 1].Name = name.StartsWith('*') ? name[1..] : name;
            unique = _league.Players.Count(p => p.Name == _league.Players[n - 1].Name) <= 1;
            if (!unique)
                await AlertSndAsync();
        } while (!unique);
        await DoBeepAsync();

        s.CStat = 1;
        Curs(s, s.N);
        ShowPrompts(s.Fld);
        for (int slot = 1; slot <= 2; slot++)
        {
            if (_pDefs[slot - 1] == n)
            {
                Color(10, 0);
                Locate(8 + (slot * 2 - 2), 22);
                Print(PlayerName(_pDefs[slot - 1]).PadRight(PlayerRecord.NameLength));
            }
        }
    }

    /// <summary>DeletePlayer: asks for confirmation, then removes a player and repairs the slots.</summary>
    private async Task DeletePlayerAsync(SetupState s)
    {
        int fld = s.Fld;
        int opp = 3 - s.Fld;
        int n = s.N;
        int nextAction = 0;
        if (n == _pDefs[opp - 1] && !(fld == 1 && PlayerCount > 2))
            nextAction = 1;

        if (_pDefs[fld - 1] > 0)
        {
            Color(10, 0);
            Locate(8 + (fld * 2 - 2), 22);
            Print(PlayerName(_pDefs[fld - 1]));
        }
        Color(0, 0);
        ClearRows(3, 7);
        ShowPrompts(11);
        Locate(3, 3);
        Color(4);
        Print("Do you want to delete the player `" + PlayerName(n) + "'?");
        if (_settings.UseSound)
            _sound.Sound(800, 4.55); // BEEP
        QbKey answer;
        do
        {
            answer = await WaitKeyAsync();
        } while (!answer.Is('Y') && !answer.Is('N'));

        Color(0, 0);
        ClearRow(3);
        if (!answer.Is('Y'))
        {
            ShowPrompts(fld);
            return;
        }

        // Corrects PDefs (selected players) values and display
        const string undefined = "<undefined>      ";
        if (fld == 2 && _pDefs[1] == 0 && n == _pDefs[opp - 1])
        {
            Color(8, 0);
            Locate(10, 22);
            Print(undefined);
        }
        for (int slot = 1; slot <= 2; slot++)
        {
            if (_pDefs[slot - 1] == n)
            {
                Color(8, 0);
                Locate(8 + (slot * 2 - 2), 22);
                Print(undefined);
                _pDefs[slot - 1] = 0;
            }
            else if (_pDefs[slot - 1] > n)
            {
                _pDefs[slot - 1]--;
            }
        }
        if (PlayerCount == 2 && _pDefs[fld - 1] == 0 && _pDefs[opp - 1] > 0)
        {
            Color(8, 0);
            Locate(8 + (fld * 2 - 2), 22);
            Print(undefined);
        }

        // Tidies up the player list: everyone after the deleted one moves up a slot.
        int vacated = PlayerCount;
        _league.Players.RemoveAt(n - 1);
        for (int moved = n; moved < vacated; moved++)
        {
            s.N = moved;
            s.CStat = _pDefs[opp - 1] == moved ? 2 : 0;
            Curs(s, moved);
        }
        s.N = vacated;
        s.CStat = 0;
        Curs(s, s.N);
        s.N = n;

        if (s.N > PlayerCount)
        {
            s.N--;
            s.X--;
            if (s.X == 0)
            {
                s.X = 1;
                s.Y--;
                if (s.Y == 0)
                    s.Y = 1;
            }
        }

        if (PlayerCount > 0)
            ShowPrompts(fld);
        if (nextAction > 0)
        {
            s.CStat = 0;
            Curs(s, s.N); // Remove cursor bar
        }

        if (_pDefs[fld - 1] > 0)
        {
            s.X = (_pDefs[fld - 1] - 1) % 4 + 1;
            s.Y = (_pDefs[fld - 1] - 1) / 4 + 1;
        }
        else if (s.N == _pDefs[opp - 1])
        {
            if (s.N > 1)
            {
                s.X--; // Back one player
                if (s.X == 0)
                {
                    s.Y--;
                    s.X = 4;
                }
            }
            else if (s.N < PlayerCount)
            {
                s.X++; // Fwd one player
                if (s.X == 5)
                {
                    s.Y++;
                    s.X = 1;
                }
            }
        }

        if (nextAction == 1)
        {
            s.Active = false;
            SetupFields(s, s.Fld);
            (s.Fld, opp) = (opp, s.Fld);
            s.Active = true;
            SetupFields(s, s.Fld);
        }

        // Ensure always 2 players minimum
        if (PlayerCount == 1)
            await CreatePlayerAsync(s, compulsory: true);
    }

    // ---- Get$: the one-line input field ------------------------------------------------------------

    /// <summary>
    /// Get$: edits a value in place with a blinking cursor. Numeric fields only accept digits
    /// up to max (a negative max also forbids a leading zero). Tab returns the value prefixed
    /// with "*" so the caller can tell it was tabbed away rather than confirmed; the escape
    /// key restores the previous value or clears the field, depending on esc.
    /// </summary>
    private async Task<string> GetInputFieldAsync(int row, int col, string prev, FieldKind kind, int max, EscapeMode esc)
    {
        bool isText = kind == FieldKind.Text;
        bool tabWhileEmpty = kind == FieldKind.NumericTab;
        bool leadingZeroOk = isText || max > 0;
        max = Math.Abs(max);

        string hold = prev;
        Locate(row, col);
        // Print the value and blank the rest of the field's width.
        Print(hold);
        _screen.Space(isText ? max - hold.Length + 1 : Num(max).Length - hold.Length);
        FlushKeys();

        bool done = false;
        while (!done)
        {
            QbKey key = default;
            bool accepted = false;
            while (!accepted)
            {
                bool cursorOn = true;
                Locate(row, col + hold.Length);
                Print(isText && hold.Length == max ? "█" : "_");
                QbKey? pressed;
                while ((pressed = await _host.WaitKeyAsync(0.5)) is null)
                {
                    cursorOn = !cursorOn;
                    Locate(row, col + hold.Length);
                    Print(cursorOn ? (isText && hold.Length == max ? "█" : "_") : " ");
                }

                Locate(row, col + hold.Length);
                Print(" ");
                key = pressed.Value;
                accepted = key.IsDelete || key.IsEnter || key.IsTab || key.IsBackspace || key.IsEscape
                    || (!key.IsExtended && (char.IsAsciiDigit(key.Char) || (isText && (char.IsAsciiLetter(key.Char) || "- .'!".Contains(key.Char)))));
                if (!accepted)
                {
                    await DoBeepAsync();
                    FlushKeys();
                }
            }

            if (key.IsDelete)
            {
                Locate(row, col);
                _screen.Space(hold.Length);
                hold = "";
            }
            else if (!key.IsExtended && (char.IsAsciiLetterOrDigit(key.Char) || (isText && "- .'!".Contains(key.Char))))
            {
                if (!isText)
                {
                    bool leadingZero = key.Char == '0' && (!leadingZeroOk && hold.Length == 0 || hold == "0");
                    if (!leadingZero && Val(hold + key.Char) <= max)
                    {
                        hold += key.Char;
                        Locate(row, col);
                        Print(hold);
                    }
                    else
                    {
                        await DoBeepAsync();
                    }
                }
                else if (hold.Length < max)
                {
                    hold += key.Char;
                    Locate(row, col);
                    Print(hold);
                }
                else
                {
                    await DoBeepAsync();
                }
            }
            else if (key.IsBackspace)
            {
                if (hold.Length > 0)
                {
                    hold = hold[..^1];
                    Locate(row, col);
                    Print(hold + " ");
                }
                else
                {
                    await DoBeepAsync();
                }
            }
            else if (key.IsTab)
            {
                if ((hold.Length > 0 && !isText) || tabWhileEmpty)
                {
                    hold = "*" + hold;
                    done = true;
                }
                else
                {
                    await DoBeepAsync();
                }
            }
            else if (key.IsEnter)
            {
                if (hold.Length > 0)
                    done = true;
                else
                    await DoBeepAsync();
            }
            else if (key.IsEscape)
            {
                if (esc == EscapeMode.Restore)
                    hold = prev;
                if (esc == EscapeMode.Clear)
                    hold = "";
                done = esc != EscapeMode.None;
            }
        }

        return hold;
    }
}
