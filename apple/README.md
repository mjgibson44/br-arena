# The Pit — native (Swift + Metal)

The same game as the web version at the top of this repository, written again from scratch for the
Mac and Apple TV. Nothing here is the web version's code and nothing here runs it: there is no
TypeScript, no three.js, no web view and no JavaScript engine in the app. The web version was the
specification; this is Swift, Metal, SwiftUI, AVAudioEngine and GameController.

What is in: the single-player game, whole.

- **Deathmatch** — the open arena, six bots, first to 20 kills.
- **Solo Royale** — nine bots, everyone starts on the rim, the ground falls away from the outside
  in, spare lives, last one standing wins.
- Regular and hard bots, the blast orb and the pulse repeater, boost, burst, pickups, the HUD
  (scores, kill feed, damage numbers, match stats), the menus and settings, and the sound.

What is not: anything online (matchmaking, teams, duos). That stays with the web version for now.

## Running it

Open `ThePit.xcodeproj` in Xcode (built here with Xcode 27; needs macOS 14 / tvOS 17 or later).

**Mac** — choose the `ThePit-macOS` scheme and Run. Or, from this folder:

```bash
xcodebuild -project ThePit.xcodeproj -scheme ThePit-macOS -configuration Release -derivedDataPath build build
```

```bash
open "build/Build/Products/Release/The Pit.app"
```

**Apple TV** — choose the `ThePit-tvOS` scheme and your Apple TV as the destination, pick your team
under *Signing & Capabilities* (and change the bundle identifier from `com.brarena.thepit` if Xcode
says it is taken), then Run. You need a controller with two sticks (PlayStation, Xbox or any MFi
pad): the Siri Remote can work the menus and pause, but it cannot steer and look.

## Controls

|                         | Keyboard and mouse | Controller      |
| ----------------------- | ------------------ | --------------- |
| Steer                   | W A S D / arrows   | Left stick      |
| Look                    | Mouse              | Right stick     |
| Boost                   | Space              | L2 or A         |
| Burst                   | Shift              | L1 or X         |
| Blast Orb               | Left click         | R2              |
| Pulse Repeater (hold)   | Right click        | R1              |
| Respawn (deathmatch)    | K                  | Y               |
| New match, once over    | Enter              | A               |
| Pause / menu            | Esc or P           | Menu            |

You are always skiing; boost is the one movement key. Controllers work on the Mac too.

## How it is put together

```
ThePit/
  Sim/      the game's rules: a fixed 120 Hz simulation in plain Swift, no graphics, no clock
  Render/   Metal: the ground, sky, collapse veil, beacons, bots, shots, particles (Shaders.metal)
  Game/     the frame loop that drives Sim and feeds Render, the HUD and the sound; settings
  Input/    keyboard, mouse and controllers, sampled into one command per simulation tick
  Audio/    every sound synthesised in code (no audio files), through AVAudioEngine
  UI/       the HUD (a SwiftUI Canvas) and the menus (SwiftUI)
  App/      the Mac app (AppKit) and the Apple TV app (UIKit); Capture.swift is the self-test
Tools/      the simulation as a command-line tool, and the check against the web version
project.yml the Xcode project is generated from this:  xcodegen generate
```

**The shaders are compiled when the game starts.** `Shaders.metal` is copied into the app as a text
file and handed to Metal at launch, rather than compiled by Xcode. That keeps the project buildable
without Xcode's separate Metal Toolchain download. It costs a fraction of a second at launch. If
you would rather compile them at build time, install the toolchain and move the file back into the
sources in `project.yml`, and load the default library in `Renderer.init`.

## Checking it

**The rules match the web version's.** `Tools/SimDump` runs the Swift simulation with a fixed script
of inputs and prints its state every tick; `Tools/parity/dump.ts` does the same with the web
version's simulation, and `compare.py` sets one against the other. From the repository's root:

```bash
npx vite build --ssr apple/Tools/parity/dump.ts --outDir /tmp/pit-parity --logLevel warn
```

```bash
node /tmp/pit-parity/dump.js deathmatch 2400 > /tmp/pit-parity/web.jsonl
```

```bash
swift run -c release --package-path apple SimDump deathmatch 2400 > /tmp/pit-parity/swift.jsonl
```

```bash
python3 apple/Tools/parity/compare.py /tmp/pit-parity/web.jsonl /tmp/pit-parity/swift.jsonl
```

Twenty seconds of deathmatch agree to about 1e-13 in every position; a royale agrees until the last
digit of a sine differs between JavaScript and Swift, which in a game about momentum eventually
grows. (Use `royale` in place of `deathmatch`, and add a seed after the tick count, to try others.)

**The app plays itself and takes pictures (Mac).** Started like this, it waits for the arena, plays
a match with a simple autopilot, pauses, and quits, saving what was on screen as PNGs:

```bash
"build/Build/Products/Release/The Pit.app/Contents/MacOS/The Pit" -capture /tmp/pit-shots -mode royale -seconds 40
```

`-mode deathmatch|royale`, `-seconds N`, `-seed N` (royale), `-limit N` (kills that win a
deathmatch, to see one end quickly), `-overlay` (also save what the window's own HUD layer drew).

## Not done yet

- **Apple TV has only been compiled, never run**: this machine had no tvOS simulator, and no device
  was to hand. Expect to tune things on the real thing (focus in the menus, overscan, stick feel).
- No app icon or tvOS Top Shelf image (needed before either can go to the App Store).
- Mouse look uses the system's pointer movement, so macOS's pointer acceleration applies; the web
  version asks the browser for raw movement.
- Online play, teams and duos.
