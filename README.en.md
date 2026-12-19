# Gorillas

English | [简体中文](README.md)

A Windows rewrite of the QBasic classic **GORILLAS 2.2 Deluxe Edition** (IBM/Microsoft 1990, expanded 1997–2007 by Daniel Beardsmore, [original program and source on the author's page](https://telcontar.net/Misc/Gorillas/)): **.NET 11 + C# + WPF**, with no third-party libraries.

Two gorillas stand on rooftops and throw exploding bananas by angle and power, with wind, gravity, and buildings taken into account — whoever blows up the opponent first wins.

## Running

To just play, download the latest zip from [Releases](https://github.com/lishewen/GorillasGame/releases), unzip it, and start `Gorillas.exe`. It needs the [.NET 11 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/11.0).

To run from the source, Windows and the .NET 11 SDK are required.

```
dotnet run --project src/Gorillas
```

Or build a release and run it:

```
dotnet build Gorillas.slnx -c Release
src\Gorillas\bin\Release\net11.0-windows\Gorillas.exe
```

`Gorillas.exe --data <directory>` puts the settings file and the league table in the given directory; without arguments they are in `%LocalAppData%\Gorillas`.

## Keys

| Screen | Keys |
| --- | --- |
| Title, instructions, intro cards | Any key to continue |
| Game Setup | The arrow keys move the cursor bar in the list, `Enter` selects a player; `N` creates, `R` renames, `Delete` removes |
| Rounds, gravity | Digits, `Enter` confirms, `Delete` clears; pressing `Tab` in the gravity field returns to the player list |
| Prepare for battle! | `V` plays the intro, `P` starts the fight right away, `Q` quits |
| Battle | Angle (0–360) `Enter`, power (1–200) `Enter`; pressing `Tab` in the power field returns to the angle; clearing a field and pressing `Esc` asks *Abort game? [Y/N]* |
| Any time | `Alt+Enter` toggles between a borderless maximized window and a normal window |

Keys typed too early into an input field are dropped: when the next field opens, the keyboard buffer is cleared as in the original.

## Graphics and Sound

- A simulated EGA `SCREEN 9`: 640×350, a 16-color palette, an 80×25 text grid of 8×14 cells, with the game's palette remapping (dark blue sky, orange gorillas, yellow sun).
- The picture in the window is always an **integer multiple** of the simulated screen (in device pixels); while the window is resized it automatically picks the largest multiple that fits, so nothing blurs. At startup it takes the largest multiple that fits the primary screen, at most 3×.
- Text is rasterized with Consolas (falling back to Lucida Console, then Courier New, if it is missing) onto the 8×14 bitmap grid; box-drawing and block characters are hand-drawn bitmaps.
- Sound is PC-speaker-style square waves, mixed in software and played through `waveOut`; `PLAY` and `SOUND` statements are interpreted by QBasic's rules.
- Gorilla and banana sprites are written exactly as QBasic's `PUT … PSET` does; attribute 0 in a sprite is the sky color, and after a throw it is exactly this background of the "arms down" sprite that covers the raised arm.

EGA 640×350 pixels were not square to begin with (stretched about 1.37× taller on a 4:3 CRT); like common screenshots of the original, this version displays square pixels, so circles drawn at the default aspect ratio, such as the sun, come out squashed, matching raw framebuffer dumps.

## Settings

`%LocalAppData%\Gorillas\Gorillas.ini`, generated on first run, with comments:

| Key | Default | Meaning |
| --- | --- | --- |
| `UseSound` | `YES` | Enables sound |
| `UseOldExplosions` | `NO` | The original's early small-dot explosions (the new explosion digs a crater) |
| `NewExplosionRadius` | `40` | Radius of the new explosion |
| `UseSlidingText` | `NO` | Title, instructions, and similar text slide in from the sides |
| `DefaultGravity` | `17` | Default gravity in the setup screen |
| `DefaultRoundQty` | `4` | Default number of rounds |
| `ShowIntro` | `YES` | Show the title and instructions screens first on startup |
| `ForceCGA` | `NO` | Kept only for compatibility with the original's ini; there is no CGA mode |

`Gorillas.lge` in the same directory is the league table (up to 20 players, recording rounds, rounds won, and average bananas used); its format is compatible with the original. When the file is corrupted, the program reports and exits as the original does, with the specific reason added to the message.

## Structure

```
Gorillas.slnx
Directory.Build.props          shared properties
src/Gorillas.Core/             game core, no WPF reference
  QbScreen                     EGA screen: palette, LINE/CIRCLE/PAINT/PSET/GET/PUT, LOCATE/PRINT
  PixelFont                    8×14 bitmap font
  PlayString, QbSound          PLAY / SOUND
  GameData, GameSettings       the original's DATA, ini and league table
  GorillasGame.*               the game itself, split by the original's subroutines
  AutoAim                      replays the banana's samples to find a hit; for the development tools
src/Gorillas/                  WPF shell
  ScreenView                   picture: integer scaling, key translation
  WindowGameHost               window implementation of IGameHost: Rest, animation ticks, keyboard buffer
  MainWindow, App              window and startup
tools/Gorillas.Dump            saves pictures as PNG with no window; generates the icon
tools/Gorillas.Check           runs the window layer in real time with no window and checks pixel by pixel
```

The core obtains through `IGameHost` what the original program got from the interpreter: waiting (`DelayAsync`), animation ticks (`WaitTickAsync`, equivalent to `Rest .02`), and the keyboard (`INKEY$`). The window implementation aligns ticks to display frames, about 50 ticks per second; when the window is minimized and there are no frames to align to, a timer takes over.

## Development Tools

Both tools run with no window on screen and make no sound; after code changes, re-check like this:

```
dotnet run --project tools/Gorillas.Check -- out tools/Gorillas.Check/scripts/smoke.txt
```

It runs the game on the real `ScreenView` and `WindowGameHost` (the view lives in a window that is never shown) and feeds keystrokes at a human pace. The path from the picture to the view is identical to the app's: as soon as the game draws, `QbScreen` raises `Changed`, and the view schedules its own presentation; the tool does not present on its behalf, only waits for the view to finish, then reads the window's client area back with `RenderTargetBitmap` and compares it pixel by pixel against the simulated screen, also reporting the animation tick rate. The exit code is 0 when everything matches. The tool runs under software rendering: on the hardware path the readback collides with the render thread's uploads and comes back torn. At startup it also checks the font: every character beyond ASCII must have a font cell of its own.

```
dotnet run --project tools/Gorillas.Dump -- out script tools/Gorillas.Dump/scripts/first-run.txt --seed 7
```

Runs a full game from a script, headless and without a clock, saving PNGs at the marked points. Other uses:

- `test` draws the font, the box-drawing characters, the palette, and each drawing statement onto one image
- `icon` generates `gorillas.ico` from the game's own gorilla sprites (that is where `src/Gorillas/gorillas.ico` comes from)
- `--keep` keeps the league table in `out\data`; `scripts/second-run.txt` must run after `first-run.txt` with `--keep`
- `--set name=value` writes a setting into `Gorillas.ini`, for example `--set UseOldExplosions=YES`
- `GORILLAS_TRACE=1` prints the execution of each script step

Script syntax (shared by both tools, one step per line, anything after `#` is a comment):

| Step | Meaning |
| --- | --- |
| `S:file.png` | Saves one picture; `@@` in the file name is replaced by a sequence number, and names starting with `turn…` are discarded after the round ends |
| `K:text` | Types when the game asks for keys; `Enter` `Tab` `Esc` `Bksp` `Del` `Up` `Down` `Left` `Right` are key names |
| `A` | Auto-aims and throws when the game asks for keys; in the first frame saved afterwards, the thrower must be pixel-identical to before the throw |
| `T:n` / `D:n` | (Dump only) lets at most n animation ticks / pauses pass |
| `W:seconds` | (Check only) waits |
| `P` | (Check only) waits for the next key prompt |

## Relation to the Original

Flow, physics, on-screen text, palette, sound, settings, and the league table are ported statement by statement from the original `Gorillas.bas` (in the download package on the [author's page](https://telcontar.net/Misc/Gorillas/)), including these quirks of the original itself:

- The two gorillas' sample points for detecting the banana are asymmetric: the left one checks one extra point, so it is hit more easily.
- `XPredicted` adds 25 extra pixels for the right-hand player, so the predicted trajectory and the actual throw do not match exactly.
- Keys typed into the keyboard buffer ahead of time are cleared when the next field opens.
- Player names are case-sensitive; two names count as the same only when they are identical character by character.

Original bugs fixed along the way:

- After creating a player, the cursor bar in the list was left at its old position.
- The original's message for a corrupted league table was two lines of boilerplate; this version adds the specific reason in parentheses.

Intentional differences:

- Timing does not depend on the wall clock: animation advances by frames (about 50 ticks per second) and waits use `Task.Delay`, so there is none of the original's pacing drift on fast machines.
- Closing the window exits, equivalent to the original's `SYSTEM`; the same applies when the program ends itself, for example on `Q` or a failed save.

## Verification

With no window on screen: Release and Debug both compile with no warnings; `Gorillas.Check` runs the first session at 150% DPI and 3× scaling, all 14 frames match the simulated screen pixel by pixel, the thrower is pixel-identical to before the throw in the first frame after each of the two throws, and animation runs at about 45–50 ticks per second; the two `Gorillas.Dump` scripts walk through the first session (a complete game through the stats screen and the end card) and the second session (menu, creating/renaming/undoing/deleting players, `Tab` jumping back, aborting the game, old-style explosions, sliding text, a corrupted league file), with every picture checked one by one.

A real window on the desktop (capturing the game window's own rectangle from the screen): title → instructions → setup (creating two players, selection, rounds, gravity) → intro card → two throws (an explosion where the banana hits a building, a chunk of rooftop blown off), driven by the keyboard messages delivered to the window (`WM_KEYDOWN`, `WM_CHAR`, `WM_SYSKEYDOWN` — the kinds the system generates for keystrokes). Captured frames, scaled back down to 640×350, match the check tool's expected frames pixel by pixel (the setup screens differ only by the few pixels the window's rounded-corner border presses in, and the title and instructions only by the phase of the marching-asterisk border); at 3×, 6× fullscreen, 2×, and 1× the scaling is a strict integer multiple, with no blur or misalignment; `Alt+Enter` enters borderless fullscreen (client area 3840×2160) and restores. With sound on, audio peaks were measured from outside the process: the tone after confirming the player name was read from the game's own audio session; the sounds at the intro card and the explosions line up with the game by time of occurrence, the loudest explosion reaching 96% of full scale. Earlier, buffer queuing and the return timing of `PLAY` in the foreground/background were verified with an inaudible 19 kHz signal.

On-screen verification caught one defect that the tools with no window on screen had missed: the `QbScreen` constructor marked the empty screen as "dirty", and at that point no one had subscribed to `Changed` yet, so when the game made its first draw the event was no longer raised and the real window stayed black from start to finish; the check tool at the time called `Present()` itself on every frame, which covered it up. The defect is fixed (the constructor no longer marks the screen dirty; if the view attaches while unpresented content exists, one presentation is issued), and the check tool now goes through the same event path as the app.

Actual play on screen then turned up one more defect: after a throw, the gorilla's raised arm stayed on the screen, looking like an extra hand. The cause was that `PUT` treated attribute 0 in the sprite as transparent, while QBasic's `PUT … PSET` writes 0 through unchanged. It was changed to match QBasic, and the check tool's `A` step gained a matching check (with the old logic put back in, it reported 53 pixels on the thrower that differed from before the throw). The other visible effects of this fix were also checked: a frame-by-frame comparison against the old results for the same seed showed differences only in the arm area on the gorilla, and in the gap left when the banana square overlaps a building (now the whole square rather than the banana's shape) — the original does the latter too. The only thing left untried is a physical keyboard: keystrokes are delivered as messages.

One more was found while reading the source: `²` and `♦` were assigned to the same font cell, and the diamond, drawn last, covered the superscript 2, so the setup screen's “Gravity in m/s²” came out as “m/s♦”. Looking through the pictures one by one, I took it for a superscript 2 and did not notice. It is fixed (the characters beyond ASCII each take a cell of their own in turn), and the check tool now checks the font at startup; with the old code put back, it reports that two characters share cell 144 and fails with exit code 1. Every non-ASCII character used by the original and by the port was also compared: all the ones the port uses are in the font, and no others collide.

## License

The code in this repository is released under the [MIT license](LICENSE).

The source of the original program (© 1990 Microsoft Corp and/or IBM Corp) and of the Deluxe Edition expansion (© 1997–2007 Daniel Beardsmore) is not in this repository; the copyright belongs to its respective owners, and the source can be obtained from the [author's page](https://telcontar.net/Misc/Gorillas/).
