namespace Gorillas.Core;

public sealed partial class GorillasGame
{
    /// <summary>A turn's outcome: Hit is 0 for a miss, -1 when a gorilla was blown up, 1 when the players aborted.</summary>
    private readonly record struct ShotResult(int Hit, int Tosser);

    /// <summary>Where a shot starts from and what acts on it; lets tools reason about the shot being aimed.</summary>
    public readonly record struct ShotContext(int Player, int StartX, int StartY, int OtherX, int OtherY, int Wind, int Gravity);

    // ---- PlayGame: the best-of-N rounds ------------------------------------------------------

    /// <summary>Plays a match and shows the statistics; returns true for "Another game? [Y]".</summary>
    private async Task<bool> PlayGameAsync()
    {
        Phase = GamePhase.Battle;
        int j = 1;
        bool aborted = false;
        int minRounds = _numGames / 2 + 1;
        var totalWins = new int[2];
        var meanBananas = new double[2];
        var thrown = new int[2]; // bananas thrown so far this round
        var bananasPerWin = new int[2][];
        for (int p = 0; p < 2; p++)
            bananasPerWin[p] = new int[_numGames];

        for (int round = 1; round <= _numGames && totalWins[0] < minRounds && totalWins[1] < minRounds; round++)
        {
            EnterGraphicsMode();
            MakeCityScape();
            PlaceGorillas();
            DoSun(shocked: false);
            _leftAngle = _rightAngle = 0;
            _leftVelocity = _rightVelocity = 0;
            await PlayAsync("MBT160O1L8<G>CDEDCDL4ECC");
            int turn = 1;
            ShotResult shot = default;
            while (shot.Hit == 0)
            {
                j = 1 - j;
                int tosser = j; // Player 1 throws first, then the players alternate
                Color(12);
                Locate(1, 2);
                Print(_players[0]);
                Locate(1, MaxCol - _players[1].Length);
                Print(_players[1]);
                Color(9);
                Center(23, Num(totalWins[0]) + " > Score < " + totalWins[1] + " ");

                shot = await DoShotAsync(tosser, _gorillaX[tosser], _gorillaY[tosser], turn,
                    _gorillaX[1 - tosser], _gorillaY[1 - tosser]);
                if (shot.Hit == 1)
                {
                    aborted = true;
                    break;
                }

                // If the throw was fatal, shot.Tosser now names the player who WON.
                if (shot.Tosser == tosser)
                    thrown[shot.Tosser]++;
                if (shot.Hit != 0)
                {
                    totalWins[shot.Tosser]++;
                    if (shot.Tosser == tosser)
                        bananasPerWin[shot.Tosser][totalWins[shot.Tosser] - 1] = thrown[shot.Tosser];
                }

                turn++;
            }

            if (aborted)
                break;
            thrown[0] = thrown[1] = 0;
            await RestAsync(1);
        }

        // A match played to the end feeds the league table's mean-accuracy figures.
        if (!aborted)
        {
            _gamePlayed = true;
            for (int p = 0; p < 2; p++)
            {
                int wins = 0;
                for (int w = 0; w < totalWins[p]; w++)
                {
                    if (bananasPerWin[p][w] > 0)
                    {
                        meanBananas[p] += bananasPerWin[p][w];
                        wins++;
                    }
                }
                if (meanBananas[p] > 0)
                    meanBananas[p] /= wins;
            }
        }

        Phase = GamePhase.Stats;
        EnterTextMode();
        await ShowStatsAsync(totalWins, meanBananas, aborted);
        Phase = GamePhase.NowWhat;
        _screen.Cls();
        await SlidyAsync(GameData.NowWhat);
        Color(2);
        Locate(2, 1);
        Print(new string('═', 80));
        Locate(4, 4);
        Print("Another game? [Y/N]");
        QbKey answer;
        do
        {
            answer = await WaitKeyAsync();
        } while (!answer.Is('Y') && !answer.Is('N'));
        return answer.Is('Y');
    }

    // ---- DoShot: reading the angle and velocity, then firing --------------------------------

    /// <summary>
    /// Prompts player for a shot and fires it. The result's Tosser is the thrower, or the
    /// opponent when the thrower blew himself up.
    /// </summary>
    private async Task<ShotResult> DoShotAsync(int player, int x, int y, int turn, int otherX, int otherY)
    {
        Context = new ShotContext(player, x, y, otherX, otherY, _wind, _gravity);
        int locateCol = player == 0 ? 2 : 67;
        double previousAngle = player == 0 ? _leftAngle : _rightAngle;
        int previousVelocity = player == 0 ? _leftVelocity : _rightVelocity;

        // The earlier throws' values stay on screen as the defaults (turn > 2).
        Locate(2, locateCol + 3);
        Print("Angle:");
        Locate(3, locateCol);
        Print("Velocity:");
        string angleText = "";
        string velocityText = "";
        if (turn > 2)
        {
            Print(Num(previousVelocity));
            angleText = previousAngle.ToString();
            velocityText = previousVelocity.ToString();
        }
        FlushKeys();

        double angle = 0;
        int velocity = 0;
        bool fire = false;
        while (!fire)
        {
            do
            {
                angleText = await GetInputFieldAsync(2, locateCol + 10, angleText, FieldKind.Numeric, 360, EscapeMode.Clear);
                if (angleText.Length == 0 && await AbortPromptAsync())
                    return new ShotResult(1, player);
            } while (angleText.Length == 0);
            angleText = angleText.TrimStart('*');
            angle = Val(angleText);

            do
            {
                velocityText = await GetInputFieldAsync(3, locateCol + 10, velocityText, FieldKind.NumericTab, -200, EscapeMode.Clear);
                if (velocityText.Length == 0 && await AbortPromptAsync())
                    return new ShotResult(1, player);
            } while (velocityText.Length == 0);

            // Tab on the velocity goes back to the angle with both values as the new defaults.
            fire = !velocityText.StartsWith('*');
            if (!fire)
            {
                velocityText = velocityText[1..];
                previousAngle = angle;
                previousVelocity = QbScreen.CInt(Val(velocityText));
            }
        }

        velocity = QbScreen.CInt(Val(velocityText));
        if (player == 0)
        {
            _leftAngle = angle;
            _leftVelocity = velocity;
        }
        else
        {
            _rightAngle = angle;
            _rightVelocity = velocity;
            angle = 180 - angle;
        }

        // Erase input
        for (int row = 1; row <= 3; row++)
        {
            Locate(row, 2);
            _screen.Space(17);
            Locate(row, MaxCol - 17);
            _screen.Space(17);
        }

        // Hit is true if a gorilla gets hit.
        int playerHit = await PlotShotAsync(x, y, angle, velocity, player, otherX, otherY);
        if (playerHit < 0)
            return new ShotResult(0, player);

        if (playerHit != player && turn < 3)
        {
            // Killed opponent in one shot
            await RestAsync(0.8);
            await PlayAsync("MFO2L24A+>DFA+FD<A+>DFA+FD<A+>DFA+FD<A+4MB");
            Color(12);
            for (int message = 0; message < 3; message++)
            {
                Center(1, "IN ONE THROW!");
                await RestAsync(0.25);
                Center(1, new string(' ', 14));
                RestoreSun();
                await RestAsync(0.25);
            }
        }
        else
        {
            await RestAsync(0.9);
        }

        // Whoever is left standing dances.
        if (playerHit == player)
            player = 1 - player;
        await VictoryDanceAsync(player);
        return new ShotResult(-1, player);
    }

    /// <summary>AbortGame: flashes "Abort game? [Y/N]" over the sun until answered; true if Y.</summary>
    private async Task<bool> AbortPromptAsync()
    {
        int visible = 1; // 2 while the prompt is on screen
        bool abort = false, answered = false;
        const double waitSeconds = 0.05;
        long waits = 0, nextToggle = 0;
        Color(14);
        while (!answered)
        {
            if (waits >= nextToggle)
            {
                if (visible == 1)
                {
                    Center(1, " Abort game? [Y/N] ");
                }
                else
                {
                    Center(1, new string(' ', 19));
                    RestoreSun();
                }
                visible = 2 / visible;
                nextToggle = waits + (long)(0.5 / waitSeconds);
            }

            if (await _host.WaitKeyAsync(waitSeconds) is { } k)
            {
                if (k.Is('Y'))
                {
                    abort = true;
                    answered = true;
                }
                else if (k.Is('N'))
                {
                    answered = true;
                }
            }
            else
            {
                waits++;
            }
        }

        if (abort)
            return true;
        if (visible == 2)
        {
            Center(1, new string(' ', 19));
            DoSun(shocked: false);
        }
        Color(15);
        return false;
    }

    // ---- PlotShot: the banana's flight --------------------------------------------------------

    /// <summary>Animates one banana and its effects; returns the gorilla that was hit, or -1.</summary>
    private async Task<int> PlotShotAsync(int startX, int startY, double angleDegrees, int velocity, int player, int otherX, int otherY)
    {
        double angleAsEntered = angleDegrees;
        double angle = angleDegrees / 180 * Math.PI;
        double initXVel = Math.Cos(angle) * velocity;
        double initYVel = Math.Sin(angle) * velocity;
        double oldx = startX;
        double oldy = startY;

        // draw gorilla toss
        _screen.Put(startX, startY, player == 0 ? _gorLeft : _gorRight);
        await PlayAsync("MBO0L32A-L64CL16BL64A+");
        await RestAsync(0.1);
        _screen.Put(startX, startY, _gorDown);

        const int adjust = 4;
        int direction = player == 0 ? -4 : 4; // +ve for the right-hand player
        bool impact = false;
        bool sunHit = false;
        bool shotInSun = false;
        bool onScreen = true; // FALSE if the banana is off the side
        int playerHit = -1;
        bool needErase = false;
        bool bounced = false;

        // banana sound effect
        const int doooMinVeloc = 40;
        double pitch = 9800;
        double pitchDec = 100;
        double pitchDecDec = (initYVel - doooMinVeloc) / (200 - doooMinVeloc) * 1.2 - .5;

        double timeToLeave = 9999; // when the banana stops moving after leaving the screen; 9999 = unused

        double startPosX = startX;
        double startPosY = startY - adjust - 3;
        if (player == 1)
            startPosX += 25;
        double x = startX;
        double y = startY;
        int pointval = 0;
        if (velocity < 2) // Shot too slow - hit self
        {
            x = startX;
            y = startY;
            pointval = ObjectColor;
        }

        // Predicted x-coordinate when the banana reaches the bottom of the screen
        double fallDist = startPosY - (ScrHeight - 7);
        double t2 = (-initYVel - Math.Sqrt(initYVel * initYVel + 2 * (-_gravity) * fallDist)) / (-_gravity);
        double xPredicted = initXVel * t2 + (t2 * t2 * _wind) / 10 + startPosX;
        if (player == 1)
            xPredicted += 25;

        // MissedDist is negative for a miss beyond the edge, positive for a landing on screen
        double missedDist = direction > 0 ? xPredicted : ScrWidth - xPredicted;
        // A shot going backwards counts as a miss
        if (Math.Sign(direction) == Math.Sign(initXVel))
            missedDist = -missedDist;

        double t = 0;
        int rot = 0;
        int oldrot = 0;
        while (!impact && onScreen)
        {
            await _host.WaitTickAsync();

            if (needErase)
            {
                needErase = false;
                DrawBan(oldx, oldy, oldrot, draw: false);
            }

            x = startPosX + (initXVel * t) + (.5 * (_wind / 5.0) * t * t);
            y = startPosY + ((-1 * (initYVel * t)) + (.5 * _gravity * t * t)) * (ScrHeight / 350.0);

            if (y > oldy && initYVel > doooMinVeloc && !bounced && missedDist > -175)
            {
                if (_settings.UseSound)
                    _sound.Sound((int)pitch, 1);
                if (pitch - pitchDec >= 37)
                {
                    pitch -= pitchDec;
                    pitchDec -= pitchDecDec;
                }
            }

            if (y >= ScrHeight - 7)
            {
                // Bounce while there is still vertical speed, otherwise the banana stops here.
                if (initYVel > 2 && timeToLeave == 9999)
                {
                    bounced = true;
                    await PlayAsync("O4A64");
                    initYVel = Math.Sqrt(initYVel * initYVel - (2 * _gravity * (startPosY - (ScrHeight - 7)))) * .4;
                    startPosX = x;
                    y = ScrHeight - 7;
                    startPosY = y;
                    t = 0;
                }
                else
                {
                    onScreen = false;
                    DoSun(shocked: false);
                    if (timeToLeave == 9999) // because its velocity ran out
                        await PlayAsync("O0A4");
                    else if (Math.Sign(direction) != Math.Sign(initXVel)) // or it bounced off screen
                        await FailureMessageAsync(missedDist, y);
                }
            }

            // If the banana leaves the screen and will not come back, give it a moment first.
            if ((x >= ScrWidth - 10 || x <= 3) && (xPredicted >= ScrWidth - 10 || xPredicted <= 3))
            {
                if (t > timeToLeave)
                {
                    onScreen = false;
                    DoSun(shocked: false);
                    if (Math.Sign(direction) != Math.Sign(initXVel))
                        await FailureMessageAsync(missedDist, y);
                }
                else if (timeToLeave == 9999)
                {
                    timeToLeave = y <= 0 ? t + 1.5 : t + 4;
                }
            }

            if (onScreen && y > 0 && x > 3 && x < (ScrWidth - 10))
            {
                // check it: sample the leading edge of the banana (both samples for player 1)
                int lookY = 0;
                int lookX = player == 0 ? 8 : -8;
                do
                {
                    pointval = _screen.Point(QbScreen.CInt(x + lookX), QbScreen.CInt(y + lookY));
                    if (pointval == 0)
                    {
                        impact = false;
                        if (shotInSun && (Math.Abs(ScrWidth / 2 - x) > 20 || y > SunHt))
                            shotInSun = false;
                    }
                    else if (pointval == SunAttr && y < SunHt)
                    {
                        if (!sunHit)
                            DoSun(shocked: true);
                        sunHit = true;
                        shotInSun = true;
                    }
                    else
                    {
                        impact = true;
                        DoSun(shocked: false);
                    }

                    lookX += direction;
                    lookY += 6;
                } while (!impact && lookX == 4);

                // plot it, unless it is passing through the sun
                if (!shotInSun && !impact)
                {
                    rot = QbScreen.CInt(t * 10) % 4;
                    DrawBan(x, y, rot, draw: true);
                    needErase = true;
                }

                oldrot = rot;
            }

            oldx = x;
            oldy = y;
            t += .1;
        }

        if (pointval == ObjectColor)
        {
            playerHit = x < ScrWidth / 2.0 ? 0 : 1;
            if (playerHit == player)
            {
                Color(2);
                DoSun(shocked: true); // hehehe
                Center(1, "Now that was pretty dumb.");
            }
            await ExplodeGorillaAsync(x, y, playerHit);
            if (playerHit == player)
                await RestAsync(0.75);
        }
        else if (impact)
        {
            await DoExplosionAsync(x + adjust, y + adjust);

            // Where would the shot have come down to the thrower's height again?
            initXVel = Math.Cos(angle) * velocity;
            initYVel = Math.Sin(angle) * velocity;
            startPosX = startX;
            if (player == 1)
                startPosX += 25;
            startPosY = startY - adjust - 3;
            double timeBack = (2 * initYVel) / _gravity;
            double xReturned = initXVel * timeBack + .5 * (_wind / 5.0) * timeBack * timeBack + startPosX;
            if (player == 1)
                xReturned += 25;

            // If the shot went the right way but was too feeble, say so.
            double third = Math.Abs((otherX - startX) / 3.0);
            double sixth = Math.Abs((otherX - startX) / 6.0);
            if (Math.Sign(direction) != Math.Sign(initXVel)
                && ((Math.Abs(xReturned - startX) < third && angleAsEntered > 60) || Math.Abs(xReturned - startX) < sixth))
            {
                string message = Pick(3) switch
                {
                    0 => "Aren't your little muscles strong enough?",
                    1 => "Now that was feeble.",
                    _ => "You can do better than that!",
                };
                await PlayAsync("MBO2L24BAGFEDCO1C2");
                await DoMessageAsync(message);
                RestoreSun();
            }
        }

        //redraw gorillas
        if (playerHit < 0)
        {
            _screen.Put(startX, startY, _gorDown);
            _screen.Put(otherX, otherY, _gorDown);
        }

        // Message for a backwards-tossed shot
        if (Math.Sign(direction) == Math.Sign(initXVel) && playerHit != player)
        {
            await PlayAsync("MBO1L24BAGFEDCO0C2");
            await DoMessageAsync("You're not supposed to throw it that way.");
            RestoreSun();
        }

        return playerHit;
    }

    /// <summary>VAL: reads the leading digits of a string as a number.</summary>
    private static double Val(string text)
    {
        double value = 0;
        foreach (char c in text)
        {
            if (!char.IsAsciiDigit(c))
                break;
            value = value * 10 + (c - '0');
        }
        return value;
    }

    // ---- Messages shown over the sun ---------------------------------------------------------

    /// <summary>DoMessage: shows a line on row 1 for two seconds, then clears it.</summary>
    private async Task DoMessageAsync(string message)
    {
        Color(2);
        Center(1, message);
        await RestAsync(2);
        Center(1, new string(' ', message.Length));
    }

    /// <summary>RestoreSun: redraws the sun rays that a message on row 1 wiped out.</summary>
    private void RestoreSun()
    {
        const int x = ScrWidth / 2, y = 25;
        _screen.Line(x, y - 15, x, y, SunAttr);
        _screen.Line(x - 8, y - 13, x, y, SunAttr);
        _screen.Line(x, y, x + 8, y - 13, SunAttr);
    }

    /// <summary>FailureMessage: picks a taunt according to how far the shot overshot.</summary>
    private async Task FailureMessageAsync(double missedDistance, double y)
    {
        missedDistance = Math.Abs(missedDistance);
        string message;
        if (y > 0)
        {
            // The player saw the banana land
            message = missedDistance switch
            {
                >= 1 and <= 155 => Pick(2) == 0 ? "That went a wee bit far, didn't it?" : "It seems you overdid that a little.",
                <= 640 => Pick(4) == 0 ? "I think you need glasses." : "Hmmm...that wasn't good.",
                <= 1500 => "WHAT? That went MILES OFF!",
                _ => Pick(2) == 0 ? "WHAT ARE YOU PLAYING AT?" : "Temper temper",
            };
        }
        else
        {
            message = missedDistance switch
            {
                >= 1 and <= 155 => "A little nearer and you might stand a chance",
                <= 640 => Pick(2) == 0 ? "Nope. That was too far off." : "\"Hello? I'm over here!\"",
                <= 1500 => Pick(2) == 0 ? "Whoa! Go easy with it!" : "You must be JOKING!",
                _ => "You weren't supposed to put it into orbit.",
            };
        }

        if (message is null)
            return;
        await PlayAsync("MBO1L24BAGFEDCO0C2");
        await DoMessageAsync(message);
        RestoreSun();
    }

    private void Center(int row, string text) => _screen.Center(row, text);
}
