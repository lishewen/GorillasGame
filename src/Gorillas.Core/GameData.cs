namespace Gorillas.Core;

/// <summary>All the DATA statements of the original, as typed structures.</summary>
internal static class GameData
{
    /// <summary>One line of a "sliding text" screen: text, colour attribute, slide direction (-1 from the right) and row.</summary>
    internal readonly record struct SlideLine(string Text, int Color, int Direction, int Row);

    /// <summary>SetScreen: the attributes the game remaps — dark blue sky, orange gorillas, yellow sun and windows.</summary>
    internal static readonly (int Attribute, int EgaValue)[] Palette =
    [
        (0, 1), (1, 46), (2, 44), (3, 54), (5, 7), (6, 4), (7, 3), (9, 63), (10, 24), (14, 55),
    ];

    internal static readonly SlideLine[] TitleScreen =
    [
        new("      Q B a s i c  G O R I L L A S  v2.2", 15, 1, 4),
        new("────────────────────────────", 7, -1, 5),
        new("DELUXE EDITION", 15, 1, 6),
        new("Original program (c)1990 Microsoft Corporation", 3, 1, 10),
        new("Gorillas Deluxe (c)1997-2007 Daniel Beardsmore", 2, -1, 12),
    ];

    internal static readonly SlideLine[] Instructions =
    [
        new("INSTRUCTIONS", 9, 1, 8),
        new("Your mission is to hit your opponent with an exploding", 11, 1, 10),
        new("banana by varying the angle and power of your throw, taking", 11, -1, 11),
        new("into account wind speed, gravity, and the city skyline.", 11, 1, 12),
        new("The wind speed is shown by a directional arrow at the bottom", 11, -1, 14),
        new("of the playing field, its length relative to its strength.", 11, 1, 15),
        new("Zero degrees is horizontal, towards your opponent, with 90 degrees", 11, -1, 16),
        new("being vertically upwards, and so on. Angles can be from 0 to", 11, 1, 17),
        new("360 degrees and velocity can range from 1 to 200.", 11, -1, 18),
        new("Press any key to continue...", 15, 1, 20),
    ];

    internal static readonly SlideLine[] Ready = [new("Prepare for battle!", 12, 1, 1)];
    internal static readonly SlideLine[] Setup = [new("Game Setup", 14, -1, 1)];
    internal static readonly SlideLine[] GameOver = [new("Game Over!", 14, -1, 3)];
    internal static readonly SlideLine[] Aborted = [new("Game aborted", 12, -1, 3)];
    internal static readonly SlideLine[] NowWhat = [new("Now What?", 14, 1, 1)];
    internal static readonly SlideLine[] Thanks = [new("Thank you for playing Gorillas!", 11, 1, 8)];

    internal static readonly SlideLine[] PartingPhrases =
    [
        new("May the Schwarz be with you!", 14, -1, 14),
        new("Live long and prosper.", 14, -1, 14),
        new("Goodbye!", 14, -1, 14),
        new("So long!", 14, -1, 14),
        new("Adios!", 14, -1, 14),
    ];

    /// <summary>
    /// The four banana frames, indexed by rotation step: left, up, down, right. Decoded from
    /// the EGA PUT arrays of the original (all pixels are attribute 14).
    /// </summary>
    internal static readonly string[][] BananaFrames =
    [
        // 6x7
        ["..EE..", "..EEE.", "...EEE", "...EEE", "...EEE", "..EEE.", "..EE.."],
        // 9x4
        ["..EEEEE..", ".EEEEEEE.", "EEEEEEEEE", "E......EE"],
        // 9x4
        ["E......EE", "EEEEEEEEE", ".EEEEEEE.", "..EEEEE.."],
        // 6x7
        ["EE....", "EEE...", ".EEE..", ".EEE..", ".EEE..", "EEE...", "EE...."],
    ];

    /// <summary>Outline of the vector explosion, as 39 normalised (x, y) points forming a closed loop.</summary>
    internal static readonly double[] ExplosionOutline =
    [
        0.582, 0.988, 0.608, 0.850, 0.663, 0.788, 0.738, 0.800,
        0.863, 0.838, 0.813, 0.713, 0.819, 0.650, 0.875, 0.588,
        1.000, 0.563, 0.850, 0.450, 0.825, 0.400, 0.830, 0.340,
        0.925, 0.238, 0.775, 0.243, 0.694, 0.225, 0.650, 0.188, 0.630, 0.105,
        0.625, 0.025, 0.535, 0.150, 0.475, 0.175, 0.425, 0.150,
        0.325, 0.044, 0.325, 0.150, 0.315, 0.208, 0.288, 0.250, 0.225, 0.275,
        0.053, 0.288, 0.150, 0.392, 0.175, 0.463, 0.144, 0.525,
        0.025, 0.638, 0.163, 0.650, 0.225, 0.693, 0.250, 0.775,
        0.225, 0.905, 0.360, 0.825, 0.450, 0.823, 0.525, 0.863,
        0.582, 0.988,
    ];
}
