namespace Gorillas.Core;

/// <summary>
/// Finds a throw that hits the opponent by replaying PlotShot's sampling of the banana against
/// the screen as it stands. The development tools use it to script a match; it would do for a
/// computer player as well.
/// </summary>
public static class AutoAim
{
    public readonly record struct Solution(int Angle, int Velocity);

    /// <summary>The slowest throw that lands on the opponent, trying whole angles and velocities; null if there is none.</summary>
    public static Solution? Find(QbScreen screen, GorillasGame.ShotContext shot)
    {
        for (int velocity = 30; velocity <= 200; velocity++)
        {
            for (int angle = 1; angle < 180; angle++)
            {
                if (HitsOpponent(screen, shot, angle, velocity))
                    return new Solution(angle, velocity);
            }
        }
        return null;
    }

    private static bool HitsOpponent(QbScreen screen, GorillasGame.ShotContext shot, int angleDegrees, int velocity)
    {
        double angle = (shot.Player == 1 ? 180 - angleDegrees : angleDegrees) / 180.0 * Math.PI;
        double vx = Math.Cos(angle) * velocity;
        double vy = Math.Sin(angle) * velocity;
        double startX = shot.StartX + (shot.Player == 1 ? 25 : 0); // the original's quirk for the second player
        double startY = shot.StartY - 7;
        for (int step = 1; step <= 400; step++)
        {
            double t = step * 0.1;
            double x = startX + vx * t + 0.5 * (shot.Wind / 5.0) * t * t;
            double y = startY + (-vy * t + 0.5 * shot.Gravity * t * t);
            if (y >= GorillasGame.ScrHeight - 7 || y < -4000 || Math.Abs(x) > 4000)
                return false;
            if (y <= 0 || x <= 3 || x >= GorillasGame.ScrWidth - 10)
                continue;

            int lookX = shot.Player == 0 ? 8 : -8;
            int attribute = screen.Point(QbScreen.CInt(x + lookX), QbScreen.CInt(y));
            if (attribute == 0 && shot.Player == 0)
                attribute = screen.Point(QbScreen.CInt(x + 4), QbScreen.CInt(y + 6));
            if (attribute != 0 && attribute != 3) // anything but sky and sun stops the banana
                return attribute == 1 && x >= shot.OtherX && x <= shot.OtherX + 29;
        }
        return false;
    }
}
