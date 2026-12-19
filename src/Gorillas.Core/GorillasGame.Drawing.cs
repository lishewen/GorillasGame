namespace Gorillas.Core;

public sealed partial class GorillasGame
{
    private const double Pi = Math.PI;
    private const int ArmsDown = 3;
    internal const int LeftUp = 2;
    private const int RightUp = 1;

    /// <summary>Scl: in the 640x350 mode this is plain rounding to the nearest integer.</summary>
    private static int Scl(double n) => QbScreen.CInt(n);

    /// <summary>Draws the three gorilla poses once and captures them as sprites; decodes the bananas.</summary>
    private void BuildSprites()
    {
        const int x = 286, y = 175;
        _gorDown = DrawGorilla(x, y, ArmsDown);
        _screen.Cls();
        _gorLeft = DrawGorilla(x, y, LeftUp);
        _screen.Cls();
        _gorRight = DrawGorilla(x, y, RightUp);
        _screen.Cls();
        _bananas = GameData.BananaFrames.Select(QbScreen.Sprite.FromArt).ToArray();
    }

    // ---- GorillaIntro: the menu, and the two gorillas playing their tune ---------------------

    /// <summary>
    /// "Prepare for battle!" menu (skipped when the league table does not exist yet, in which
    /// case the intro is compulsory), then the title card with the starring gorillas.
    /// </summary>
    private async Task GorillaIntroAsync()
    {
        Phase = GamePhase.TitleCard;
        bool showIntro = !_leagueFileExists;
        if (_leagueFileExists)
        {
            EnterTextMode();
            Locate(1, 36);
            Print(new string(' ', 10));
            await SlidyAsync(GameData.Ready);
            Color(2);
            Locate(15, 31);
            Print(new string('═', 19));
            Color(9);
            Locate(17, 34);
            Print("= View Intro");
            Locate(18, 34);
            Print("= Play Game");
            Locate(19, 34);
            Print("= Quit Gorillas");
            Locate(21, 34);
            Print("Your Choice?");
            Color(12);
            Locate(17, 32);
            Print("V");
            Locate(18, 32);
            Print("P");
            Locate(19, 32);
            Print("Q");

            QbKey choice;
            do
            {
                choice = await WaitKeyAsync();
            } while (!(choice.Is('Q') || choice.Is('V') || choice.Is('P')));
            if (choice.Is('V'))
                showIntro = true;
            if (choice.Is('Q'))
            {
                if (_gamePlayed)
                    await ExtroAsync();
                throw new GameExitException("Quit Gorillas");
            }
        }

        EnterGraphicsMode();
        BuildSprites();
        if (!showIntro)
            return;

        // A sunrise of ever wider rings behind the title card.
        double radius = 100;
        double yStep = 1;
        do
        {
            _screen.Circle(319, 190, radius, 8, aspect: .5);
            _screen.Circle(319, 187, radius, 11, aspect: .5);
            radius += yStep;
            yStep *= 1.1;
        } while (320 + radius < 640);
        _screen.Paint(0, 0, 8, 11);

        _screen.Line(142, 20, 491, 20, 3);
        _screen.Line(491, 20, 491, 95, 3);
        _screen.Line(491, 95, 317, 156, 3);
        _screen.Line(317, 156, 142, 95, 3);
        _screen.Line(142, 95, 142, 20, 3);
        _screen.Paint(317, 40, 0, 3);

        Color(11);
        Center(2, " QBasic G O R I L L A S ");
        Color(9);
        Center(4, "STARRING:");
        string both = _players[0] + " AND " + _players[1];
        Color(3);
        Center(5, new string('─', both.Length));
        Color(2);
        Center(6, both);
        Color(9);

        const int x = 286, y = 175;
        _screen.Put(x - 13, y, _gorDown);
        _screen.Put(x + 47, y, _gorDown);
        await RestAsync(1);
        if (KeyPressed())
            return;

        // Jaws: each phrase swaps which gorilla has which arm up.
        string[] phrases =
        [
            "t120o1l16b9n0baan0bn0bn0baaan0b9n0baan0b",
            "o2l16e-9n0e-d-d-n0e-n0e-n0e-d-d-d-n0e-9n0e-d-d-n0e-",
            "o2l16g-9n0g-een0g-n0g-n0g-eeen0g-9n0g-een0g-",
            "o2l16b9n0baan0g-n0g-n0g-eeen0o1b9n0baan0b",
        ];
        for (int i = 0; i < phrases.Length; i++)
        {
            bool leftUp = i % 2 == 0;
            _screen.Put(x - 13, y, leftUp ? _gorLeft : _gorRight);
            _screen.Put(x + 47, y, leftUp ? _gorRight : _gorLeft);
            if (_settings.UseSound)
                await _sound.PlayAsync(phrases[i]);
            else
                await RestAsync(0.18);
            await RestAsync(0.3);
            if (KeyPressed())
                return;
        }

        for (int i = 0; i < 4; i++)
        {
            _screen.Put(x - 13, y, _gorLeft);
            _screen.Put(x + 47, y, _gorRight);
            if (_settings.UseSound)
                await _sound.PlayAsync("T160O0L32EFGEFDC");
            else
                await RestAsync(0.18);
            await RestAsync(0.1);
            _screen.Put(x - 13, y, _gorRight);
            _screen.Put(x + 47, y, _gorLeft);
            if (_settings.UseSound)
                await _sound.PlayAsync("T160O0L32EFGEFDC");
            else
                await RestAsync(0.18);
            await RestAsync(0.1);
            if (KeyPressed())
                return;
        }

        await RestAsync(1);
    }

    /// <summary>VictoryDance: the surviving gorilla waves its arms.</summary>
    private async Task VictoryDanceAsync(int player)
    {
        for (int i = 0; i < 4; i++)
        {
            _screen.Put(_gorillaX[player], _gorillaY[player], _gorLeft);
            if (_settings.UseSound)
                await _sound.PlayAsync("MFO0L32EFGEFDC");
            else
                await RestAsync(0.2);
            await RestAsync(0.2);
            _screen.Put(_gorillaX[player], _gorillaY[player], _gorRight);
            if (_settings.UseSound)
                await _sound.PlayAsync("MFO0L32EFGEFDC");
            else
                await RestAsync(0.2);
            await RestAsync(0.2);
        }
    }

    // ---- The scene ----------------------------------------------------------------------------

    private readonly record struct Building(int X, int Top);

    /// <summary>MakeCityScape: a random skyline with a sloping trend, plus the wind and its arrow.</summary>
    private void MakeCityScape()
    {
        const int bottomLine = 335;
        const int htInc = 10;
        const int defBWidth = 37;
        const int randomHeight = 120;
        const int windowWidth = 3;
        const int windowHeight = 6;
        const int windowStepY = 15;
        const int windowStepX = 10;

        int x = 2;

        // The sloping trend of the cityscape; a "V" is the most common shape.
        int slope = FNRan(6);
        int newHt = slope switch
        {
            1 => 15, // upward
            2 => 130, // downward
            6 => 130, // inverted "V"
            _ => 15, // "V"
        };

        int current = 0;
        do
        {
            switch (slope)
            {
                case 1: newHt += htInc; break;
                case 2: newHt -= htInc; break;
                case >= 3 and <= 5: newHt += x > ScrWidth / 2 ? -2 * htInc : 2 * htInc; break;
            }

            // Width, trimmed if the building would run off the screen.
            int width = FNRan(defBWidth) + defBWidth;
            if (x + width > ScrWidth)
                width = ScrWidth - x - 2;

            // Height, kept within the screen so a gorilla fits on the roof.
            int height = FNRan(randomHeight) + newHt;
            if (height < htInc)
                height = htInc;
            if (bottomLine - height <= GorillaHeight)
                height = GorillaHeight - 5;

            _buildings[current] = new Building(x, bottomLine - height);
            int buildingColor = FNRan(3) + 4;

            // Outline first (in the sky colour), then the filled block.
            _screen.Line(x - 1, bottomLine + 1, x + width + 1, bottomLine - height - 1, 0, box: true);
            _screen.Line(x, bottomLine, x + width, bottomLine - height, buildingColor, fill: true);

            // Windows: a grid of 4x7 lit or dark panes.
            for (int c = x + 3; c < x + width - 3; c += windowStepX)
            {
                for (int i = height - 3; i >= 7; i -= windowStepY)
                {
                    int windowColor = FNRan(4) == 1 ? 8 : WindowColor;
                    _screen.Line(c, bottomLine - i, c + windowWidth, bottomLine - i + windowHeight, windowColor, fill: true);
                }
            }

            x = x + width + 2;
            current++;
        } while (x <= ScrWidth - htInc);
        _lastBuilding = current;

        // Wind speed, with a one-in-three chance of a gust.
        _wind = FNRan(10) - 5;
        if (FNRan(3) == 1)
            _wind += _wind > 0 ? FNRan(10) : -FNRan(10);

        // Wind speed arrow
        if (_wind != 0)
        {
            int windLine = _wind * 3 * (ScrWidth / 320);
            int middle = ScrWidth / 2;
            _screen.Line(middle, ScrHeight - 5, middle + windLine, ScrHeight - 5, ExplosionColor);
            int arrowDir = _wind > 0 ? -2 : 2;
            _screen.Line(middle + windLine, ScrHeight - 5, middle + windLine + arrowDir, ScrHeight - 5 - 2, ExplosionColor);
            _screen.Line(middle + windLine, ScrHeight - 5, middle + windLine + arrowDir, ScrHeight - 5 + 2, ExplosionColor);
        }
    }

    /// <summary>PlaceGorillas: puts the gorillas on the second or third building from each edge.</summary>
    private void PlaceGorillas()
    {
        const int xAdj = 14;
        const int yAdj = 30;
        for (int i = 0; i < 2; i++)
        {
            int building = i == 0 ? FNRan(2) - 1 : _lastBuilding - 1 - FNRan(2);
            int width = _buildings[building + 1].X - _buildings[building].X;
            _gorillaX[i] = Scl(_buildings[building].X + width / 2.0 - xAdj);
            _gorillaY[i] = _buildings[building].Top - yAdj;
            _screen.Put(_gorillaX[i], _gorillaY[i], _gorDown);
        }
    }

    /// <summary>DoSun: draws the sun at the top of the screen, shocked ("o" mouth) or smiling.</summary>
    private void DoSun(bool shocked)
    {
        const int x = ScrWidth / 2, y = 25;

        //clear old sun
        _screen.Line(x - 22, y - 18, x + 22, y + 18, 0, fill: true);

        //body
        _screen.Circle(x, y, 12, SunAttr);
        _screen.Paint(x, y, SunAttr);

        //rays
        _screen.Line(x - 20, y, x + 20, y, SunAttr);
        _screen.Line(x, y - 15, x, y + 15, SunAttr);
        _screen.Line(x - 15, y - 10, x + 15, y + 10, SunAttr);
        _screen.Line(x - 15, y + 10, x + 15, y - 10, SunAttr);
        _screen.Line(x - 8, y - 13, x + 8, y + 13, SunAttr);
        _screen.Line(x - 8, y + 13, x + 8, y - 13, SunAttr);
        _screen.Line(x - 18, y - 5, x + 18, y + 5, SunAttr);
        _screen.Line(x - 18, y + 5, x + 18, y - 5, SunAttr);

        //mouth
        if (shocked)
        {
            _screen.Circle(x, y + 5, 3, 0);
            _screen.Paint(x, y + 5, 0, 0);
        }
        else
        {
            _screen.Circle(x, y, 8, 0, 210 * Pi / 180, 330 * Pi / 180);
        }

        //eyes
        _screen.Circle(x - 3, y - 2, 1, 0);
        _screen.Circle(x + 3, y - 2, 1, 0);
        _screen.PSet(x - 3, y - 2, 0);
        _screen.PSet(x + 3, y - 2, 0);
    }

    /// <summary>
    /// DrawGorilla: draws a gorilla with the given arms and returns it as a 30x30 sprite.
    /// x, y is the sprite's reference point, 15 pixels in from its left edge.
    /// </summary>
    internal QbScreen.Sprite DrawGorilla(int x, int y, int arms)
    {
        //head
        _screen.Line(x - 4, y, x + 3, y + 6, ObjectColor, fill: true);
        _screen.Line(x - 5, y + 2, x + 4, y + 4, ObjectColor, fill: true);

        //eyes/brow
        _screen.Line(x - 3, y + 2, x + 2, y + 2, 0);

        //nose
        for (int i = -2; i <= -1; i++)
        {
            _screen.PSet(x + i, y + 4, 0);
            _screen.PSet(x + i + 3, y + 4, 0);
        }

        //neck
        _screen.Line(x - 3, y + 7, x + 2, y + 7, ObjectColor);

        //body
        _screen.Line(x - 8, y + 8, x + 7, y + 14, ObjectColor, fill: true);
        _screen.Line(x - 6, y + 15, x + 5, y + 20, ObjectColor, fill: true);

        //legs
        for (int i = 0; i <= 4; i++)
        {
            _screen.Circle(x + i, y + 25, 10, ObjectColor, 3 * Pi / 4, 9 * Pi / 8);
            _screen.Circle(x - 6 + i, y + 25, 10, ObjectColor, 15 * Pi / 8, Pi / 4);
        }

        //chest
        _screen.Circle(x - 5, y + 10, 5, 0, 3 * Pi / 2, 0);
        _screen.Circle(x + 5, y + 10, 5, 0, Pi, 3 * Pi / 2);

        //arms: five overlapping arcs make a thick limb
        for (int i = -5; i <= -1; i++)
        {
            switch (arms)
            {
                case RightUp:
                    _screen.Circle(x + i, y + 14, 9, ObjectColor, 3 * Pi / 4, 5 * Pi / 4);
                    _screen.Circle(x + 5 + i, y + 4, 9, ObjectColor, 7 * Pi / 4, Pi / 4);
                    break;
                case LeftUp:
                    _screen.Circle(x + i, y + 4, 9, ObjectColor, 3 * Pi / 4, 5 * Pi / 4);
                    _screen.Circle(x + 5 + i, y + 14, 9, ObjectColor, 7 * Pi / 4, Pi / 4);
                    break;
                default: // Both arms down
                    _screen.Circle(x + i, y + 14, 9, ObjectColor, 3 * Pi / 4, 5 * Pi / 4);
                    _screen.Circle(x + 5 + i, y + 14, 9, ObjectColor, 7 * Pi / 4, Pi / 4);
                    break;
            }
        }

        return _screen.Get(x - 15, y - 1, x + 14, y + 28);
    }

    /// <summary>DrawBan: draws (or erases) the banana at a rotation step 0-3.</summary>
    private void DrawBan(double x, double y, int rotation, bool draw) =>
        _screen.Put(x, y, _bananas[rotation], xor: !draw);

    // ---- Explosions ---------------------------------------------------------------------------

    /// <summary>DoExplosion: the old expanding ring, or the new burst that also blasts a hole in whatever it touches.</summary>
    private async Task DoExplosionAsync(double x, double y)
    {
        if (_settings.UseOldExplosions)
        {
            await PlayAsync("MBO0L32EFGEFDC");
            int radius = ScrHeight / 50;
            for (double c = 0; c <= radius; c += .5)
                _screen.Circle(x, y, c, ExplosionColor);
            for (double c = radius; c >= 0; c -= .5)
            {
                _screen.Circle(x, y, c, 0);
                await RestAsync(0.005);
            }
            return;
        }

        double outer = _settings.NewExplosionRadius;
        double[] widths = [outer, .9 * outer, .6 * outer, .45 * outer];
        double[] heights = widths.Select(w => .825 * w).ToArray();
        int[] colors = [4, 2, 3, 9];
        await PlayAsync("MBO0L32EFGEFDC");

        // Smoke disc that covers the blast area.
        _screen.Circle(x, y, 1.175 * widths[0], 10);
        _screen.Paint(x, y, 10, 10);

        for (int i = 0; i < widths.Length; i++)
        {
            double left = x - widths[i];
            double top = y - heights[i];
            int points = GameData.ExplosionOutline.Length / 2;
            double PointX(int p) => left + GameData.ExplosionOutline[p * 2] * 2 * widths[i];
            double PointY(int p) => top + GameData.ExplosionOutline[p * 2 + 1] * 2 * heights[i];
            for (int p = 1; p < points; p++)
                _screen.Line(Scl(PointX(p - 1)), Scl(PointY(p - 1)), Scl(PointX(p)), Scl(PointY(p)), colors[i]);
            _screen.Paint(left + widths[i], top + widths[i], colors[i], colors[i]);
        }

        await RestAsync(0.1);

        // The flash goes, and takes the scenery inside it along.
        _screen.Circle(x, y, 1.175 * widths[0], 0);
        _screen.Paint(x, y, 0, 0);
    }

    /// <summary>ExplodeGorilla: the direct-hit blast centred on the unlucky gorilla.</summary>
    private async Task ExplodeGorillaAsync(double x, double y, int playerHit)
    {
        double centerX = _gorillaX[playerHit] + 3.5 + 5;
        double centerY = _gorillaY[playerHit] + 12;
        await PlayAsync("MBO0L16EFGEFDC");

        for (int i = 1; i <= 16; i++)
            _screen.Circle(centerX, centerY, i, i % 2 + 1, aspect: -1.57);
        await RestAsync(0.05);
        for (int i = 24; i >= 1; i--)
            _screen.Circle(centerX, centerY, i, 0, aspect: -1.57);
    }
}
