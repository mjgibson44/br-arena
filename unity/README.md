# The Pit, for Mac and Windows (Unity)

The same game as the web version (`src/`) and the native Apple one (`apple/`), built with Unity so
that one project makes both a Mac app and a Windows app. For now it is single player, like the Mac
app: deathmatch and solo battle royale against bots. Playing online is to come.

It has gone on ahead of the other two in what there is to play:

- **Four classes** (`Sim/Classes.cs`): Light (a little diamond: the smallest, a quarter faster,
  quick shots that do less, are little diamonds themselves, and come far more often: five blasts
  for a Rocket Guy's three), Rocket Guy (the ball: the game as it always was), Sniper (a tall thin
  pillar, under half as wide as the ball and well over half as high again: a bolt eight times as
  fast that does two thirds as much again and hardly splashes, drawn as a long rod; no repeater,
  but a scope on the second trigger that goes 4×, 8× and back) and Heavy (a great cube, nearly
  twice the ball's size: slow, more health; a big slow shell that bursts on anyone it hits but
  comes off the ground and bursts a moment later, over twice the splash; a slow, heavy repeater).
  Each is the size of what a shot has to hit, and they are meant to be told apart at a glance, so
  the Heavy is by far the easiest to hit and the Sniper the hardest from the side. Each class's
  weapons sound their own way: lower and longer the heavier they are. Chosen in the menu, changed
  in a match with 1 2 3 4, which costs you the life you are on.
- **Duos and Trios**: the battle royale in teams of two or three, with bots for team-mates, on a
  bigger bowl. (These two are in the web version, and are checked against it.)
- **Capture the Flag**, 16 a side, and **Domination**, 32 a side with five places to hold
  (`Sim/Frontier.cs`, `Sim/Objectives.cs`). Both are on Frontier, a longer map than the Dune Sea
  with a stone keep and gate at each end and things built across the middle (`Sim/Solids.cs` is
  what makes them solid). You are on Blue (`#3d8bff`) against Gold (`#ffc21a`): a pair that
  red-green colour blindness, much the commonest kind, does not confuse, and one much lighter
  than the other for anybody else. These two modes are not in the web version, so the check
  against it below covers the older modes only.
- **The Gorb** (`Sim/Gorb.cs`), in Capture the Flag and Domination: one to a side, a great cloud in
  its team's colour that flies low over the field and is seen from above. Nothing can hurt it, but
  enemies who boost up into it are hurt and its own side healed. Every kill its side makes earns it
  an orbo, spent on turrets, healing stations, walls, boost pads, a black hole that drags enemies
  in, and a laser that gathers for a second and a half before it burns. What it builds can be
  blasted down, and the bots shoot at it. Chosen as a fifth class in the menu, or with G in a
  match; as the Gorb, 1 to 5 choose, left click uses, right click fires the laser, Q turns walls
  and pads. Whichever side's Gorb no person is flying, a bot flies, building where there is a need.
  `-pitclass gorb` starts as it.

## How it is put together

Almost none of it is Unity. The game is plain C# that knows nothing about the engine, and Unity is
only asked for a window, the graphics card, the keys and the loudspeakers.

| Folder | What it is | Needs Unity? |
| --- | --- | --- |
| `Assets/Pit/Sim` | The simulation: movement, weapons, bots, the collapsing arena. The web version's `src/sim`, number for number. | no |
| `Assets/Pit/Audio` | Every sound, synthesised (there are no audio files). The Mac app's `Synth.swift`, sample for sample. | no |
| `Assets/Pit/App` | The game around the simulation: matches, settings, effects, the HUD and the menus, all worked out as lists of things to draw. | no |
| `Assets/Pit/Engine` | The Unity part: `PitApp` (the frame loop), `PitRenderer` and the shaders, `UiRenderer`, `PitInput`, `AudioOut`. | yes |
| `Assets/Pit/Editor` | The build script. | yes |
| `Assets/Pit/Net` | The start of playing online. Not finished, and not compiled (it waits for `PIT_ONLINE`). | no |
| `Tools/` | Command-line checks of everything that does not need Unity. | no |

There are no objects in the scene. `PitApp` makes itself when the program starts, and each frame
hands the graphics card one list of drawing commands: the world into a picture of its own (at
whatever resolution keeps the frame rate up), that picture onto the screen, and the interface over
it at full sharpness.

## Opening and building it

Install **Unity 6** (6000.3 LTS; this was last built with 6000.3.30f1) from Unity Hub, with
**Windows Build Support (Mono)** ticked so the Windows app can be made on a Mac. Then add this folder
(`unity/`) to Unity Hub as a project.

To play in the editor: **The Pit ▸ Open the empty scene**, then press Play.

To make the apps, use the **The Pit** menu, or from a terminal at the repository's root:

```bash
"/Applications/Unity/Hub/Editor/<version>/Unity.app/Contents/MacOS/Unity" -batchmode -quit -projectPath unity -executeMethod Pit.Editor.PitBuild.Mac -logFile -
```

```bash
"/Applications/Unity/Hub/Editor/<version>/Unity.app/Contents/MacOS/Unity" -batchmode -quit -projectPath unity -executeMethod Pit.Editor.PitBuild.Windows -logFile -
```

They land in `unity/Build/Mac/The Pit.app` and `unity/Build/Windows/` (copy the whole folder to a
Windows machine; `The Pit.exe` needs the files beside it).

The first time Unity opens the project it writes a `.meta` file beside every file under `Assets/`,
and `Assets/Pit/Boot.unity` (an empty scene) the first time it builds. Those belong in git.

### Launch options

For checking a build without a hand on the mouse:

| Option | What it does |
| --- | --- |
| `-pitdemo` | Start a match at once and let the game play itself. |
| `-pitmode <deathmatch\|royale\|duos\|teams\|ctf\|domination>` | ...of this kind, for this run only (the settings are left alone). `teams` is Trios. |
| `-pitclass <light\|rocket\|sniper\|heavy>` | ...as this class. |
| `-pitbots <n>` | A battle royale against this many bots, to try a crowd. In a team game, this many others in all, half on each side. |
| `-pitview <x,z,up,yaw,pitch>` | Take the picture from somewhere else than where you are: there on the map, that many metres above what is under it, looking that way (degrees: yaw 0 is towards -z, 90 towards -x; pitch below 0 is downwards). For looking at a map. |
| `-pitshot <file.png>` | Save a picture of the frame, then quit. |
| `-pitshot-after <seconds>` | ...that long after the arena is ready (6 if not given). |
| `-pitshot-size <WxH>` | ...as it would be in a window of that many pixels (`2560x1440@2` for a dense screen's two pixels to the point). 1920x1080 if there is no window to go by. |
| `-pitwindow` | A window, whatever the settings say. |
| `-pitzoom <1\|2>` | As a Sniper, hold the scope at its first step (4×) or its second (8×), for a picture down it. |
| `-pitparade` | Stand one bot of each class in a row on the ground in front of you (and hang one of each kind of shot above them), to look at them. |
| `-pitflat` | Draw the bots as flat shapes that face you, as they were before they were solids. |

The picture is drawn for the purpose rather than copied off the screen, so it works with Unity's own
`-batchmode` (no window at all), on a machine whose screen is asleep or locked:

```bash
"unity/Build/Mac/The Pit.app/Contents/MacOS/The Pit" -batchmode -pitdemo -pitmode royale -pitshot /tmp/pit.png -pitshot-after 10
```

That checks that the game loads, plays and draws. It does not check the window, the mouse and keys,
a controller, or the sound: those need someone at the machine.

## Checks that do not need Unity

These need the .NET SDK (`brew install dotnet`), and the first also needs `node`.

```bash
unity/Tools/parity/check.sh
```

Plays the same scripted matches in the web simulation and the C# one and compares every number of
every tick. Nothing is allowed to differ.

```bash
unity/Tools/AudioDump/parity/check.sh
```

Plays every sound through the C# synthesiser and through the Mac app's, and compares the samples.

```bash
dotnet build unity/Tools/GameTest -c Release && dotnet unity/Tools/GameTest/bin/Release/net11.0/GameTest.dll
```

The whole game with nothing on screen: loads the arena, plays a deathmatch and a battle royale by
itself, and fails if anything throws, is not a number, clips the sound, or leaves litter for the
garbage collector in ordinary play. Give it `objectives` instead to check the two team games: that
the map is the same from either end, that nobody starts inside a wall, and that a match between
bots gets somewhere (flags taken and brought home, places changing hands, nobody stuck on a corner).
`20 ctf domination` plays those two through the whole game for twenty seconds each.

```bash
dotnet build unity/Tools/UiPreview -c Release && dotnet unity/Tools/UiPreview/bin/Release/net11.0/UiPreview.dll
```

Draws the HUD and the menus to PNG files, to look at them without starting the game.

## Rules the plain C# keeps to

- C# 9 and .NET Standard 2.1, nothing unsafe, no reference to `UnityEngine`: it has to compile
  both in Unity and with `dotnet` for the checks above.
- Nothing is allocated in a frame of ordinary play. Unity's garbage collector stops the game to do
  its work, and that is felt as a hitch.
- The simulation runs at a fixed 120 steps a second and is the same arithmetic as the web
  version's, so that when online play arrives the two can share a match.
