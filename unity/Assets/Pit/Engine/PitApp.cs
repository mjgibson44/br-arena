// The whole of the game, as far as Unity is concerned: one object, made when the program starts,
// that is called once for every frame the display shows.
//
// There is nothing in the scene but this. No objects stand for the orbs or the sand: each frame the
// game works out what there is to see (in plain C#, see Assets/Pit/App) and this hands the result
// to the graphics card as one list of drawing commands. Unity is here for the window, the graphics
// card, the keys and the loudspeakers, on a Mac and on Windows alike.
//
// Launch options, for checking a build without a hand on the mouse:
//
//   -pitdemo             start a match at once and let the game play itself
//   -pitmode <name>      ...of this kind: deathmatch, royale, duos, teams (which is trios), ctf or
//                        domination (the settings are left alone)
//   -pitclass <name>     ...as this class: light, rocket, sniper or heavy
//   -pitshot <file.png>  save a picture of the frame, then quit
//   -pitshot-after <s>   ...this many seconds in (6, if not given)
//   -pitshot-size <WxH>  ...as it would be in a window of this many pixels (or WxH@2 for a dense
//                        screen's two pixels to the point)
//   -pitwindow           a window, whatever the settings say
//   -pitflat             the bots as flat shapes that face you, as they were before they were solids
//   -pitbots <n>         a battle royale against this many bots, to try a crowd (in a team game,
//                        this many others in all: half of them on each side, near enough)
//   -pitview <x,z,up,yaw,pitch>  the picture from somewhere else than where you are: there on the
//                        map, that many metres above what is under it, looking that way (degrees:
//                        yaw 0 is towards -z and 90 towards -x; pitch below 0 is downwards)
//   -pitparade           the bots stood in a row in front of you, to look at them, and one of each
//                        class's shots hung over them
//   -pitdamage <0..1>    ...each of them as cracked as one that has lost this much of its health
//   -pitzoom <1|2>       as a Sniper, the scope held at its first step (4x) or its second (8x)
//
// The picture is drawn for the purpose, not copied off the screen, so it can be taken with no
// screen at all: add Unity's own -batchmode and no window ever opens.

using System;
using System.Globalization;
using System.IO;
using Pit.App;
using UnityEngine;
using UnityEngine.Rendering;
using PitGame = Pit.App.Game;

namespace Pit.Engine
{
    public sealed class PitApp : MonoBehaviour
    {
        /// <summary>The size of a window, when the game is not filling the screen.</summary>
        private const int WindowWidth = 1600;
        private const int WindowHeight = 900;
        /// <summary>The interface is never laid out for a screen shorter than this many points: on a small window it is drawn smaller instead.</summary>
        private const double LeastHeight = 720;

        private PitGame game;
        private PitRenderer world;
        private UiRenderer ui;
        private UnityFont font;
        private PitInput input;
        private UiRoot root;
        private AudioOut sound;
        private UnityEngine.Camera eye;
        private CommandBuffer commands;
        private readonly DrawList list = new DrawList();

        private bool focused = true;
        private bool pointerTaken;
        private bool appliedFullscreen;
        private bool appliedVSync;
        private bool appliedAny;
        private bool failed;
        private bool unattended;

        private bool demo;
        private bool windowOnly;
        private string modeAsked;
        private string classAsked;
        private int botsAsked;
        private double[] viewAsked;
        private int zoomAsked;
        private string shotPath;
        private double shotAfter = 6;
        private double shotClock;
        private int shotFrames = -1;
        private int shotWidth;
        private int shotHeight;
        private double shotScale;

        private static PitApp only;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (only != null) return;
            var holder = new GameObject("The Pit");
            DontDestroyOnLoad(holder);
            only = holder.AddComponent<PitApp>();
        }

        private void Awake()
        {
            ReadOptions();

            // As many frames as the display shows, and no more: see ApplyDisplay.
            Application.targetFrameRate = -1;
            // (Sound first: asking for a shorter buffer starts the audio again from nothing.)
            int rate = AudioOut.Configure();

            game = new PitGame(Path.Combine(Application.persistentDataPath, "settings.json"), rate);
            if (botsAsked > 0) game.CrowdBots = botsAsked;
            game.ViewFrom = viewAsked;
            game.ZoomHeld = zoomAsked;
            if (modeAsked != null)
            {
                // For this run only: nothing is written to the settings unless they are changed.
                Pit.Sim.GameMode asked;
                if (Pit.Sim.Modes.TryParse(modeAsked, out asked)) game.Settings.Data.Mode = asked;
            }
            if (classAsked != null && Pit.Sim.Classes.Parse(classAsked) >= 0) game.Settings.Data.Class = Pit.Sim.Classes.Parse(classAsked);
            game.Log = Debug.Log;
            game.Menu.OnQuit = Quit;

            // A camera that looks at nothing: it is there to give the frame somewhere to go.
            eye = gameObject.AddComponent<UnityEngine.Camera>();
            eye.cullingMask = 0;
            eye.clearFlags = CameraClearFlags.SolidColor;
            eye.backgroundColor = PitRenderer.ClearColor;
            eye.allowHDR = false;
            eye.allowMSAA = false;
            eye.useOcclusionCulling = false;
            eye.depth = 0;

            gameObject.AddComponent<AudioListener>();
            sound = gameObject.AddComponent<AudioOut>();
            sound.Sfx = game.Sfx;

            world = new PitRenderer();
            ui = new UiRenderer();
            font = new UnityFont();
            input = new PitInput();
            root = new UiRoot(game.Hud, game.Menu);

            commands = new CommandBuffer();
            commands.name = "The Pit";
            eye.AddCommandBuffer(CameraEvent.AfterEverything, commands);

            if (demo) game.Autopilot = new Autopilot().Drive;
            if (demo || shotPath != null)
            {
                // Nobody is at the controls: carry on whether or not this is the window in front.
                unattended = true;
                Application.runInBackground = true;
            }
            if (shotPath != null && shotWidth == 0 && Application.isBatchMode)
            {
                // No window to take the size of.
                shotWidth = 1920;
                shotHeight = 1080;
            }
            // (With no display to keep step with, do not simply spin.)
            if (Application.isBatchMode) Application.targetFrameRate = 120;
            ApplyDisplay();
            game.Load();
        }

        private void ReadOptions()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "-pitdemo") demo = true;
                else if (a == "-pitwindow") windowOnly = true;
                else if (a == "-pitflat") BotViews.Flat = true;
                else if (a == "-pitbots" && i + 1 < args.Length)
                {
                    int n;
                    if (int.TryParse(args[++i], out n) && n > 0 && n < 256) botsAsked = n;
                }
                else if (a == "-pitparade") BotViews.Parade = true;
                else if (a == "-pitdamage" && i + 1 < args.Length)
                {
                    double d;
                    if (double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d >= 0 && d <= 1) BotViews.ParadeDamage = d;
                }
                else if (a == "-pitzoom" && i + 1 < args.Length)
                {
                    int n;
                    if (int.TryParse(args[++i], out n) && n >= 0 && n <= 2) zoomAsked = n;
                }
                else if (a == "-pitview" && i + 1 < args.Length)
                {
                    string[] parts = args[++i].Split(',');
                    var v = new double[5];
                    bool good = parts.Length == 5;
                    for (int k = 0; good && k < 5; k++) good = double.TryParse(parts[k], NumberStyles.Float, CultureInfo.InvariantCulture, out v[k]);
                    if (good) viewAsked = v;
                }
                else if (a == "-pitmode" && i + 1 < args.Length) modeAsked = args[++i];
                else if (a == "-pitclass" && i + 1 < args.Length) classAsked = args[++i];
                else if (a == "-pitshot" && i + 1 < args.Length) shotPath = args[++i];
                else if (a == "-pitshot-after" && i + 1 < args.Length)
                {
                    double s;
                    if (double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out s) && s >= 0) shotAfter = s;
                }
                else if (a == "-pitshot-size" && i + 1 < args.Length)
                {
                    // 1920x1080, or 3024x1964@2
                    string[] parts = args[++i].Split('@');
                    string[] size = parts[0].Split('x');
                    int w;
                    int h;
                    double k;
                    if (size.Length == 2 && int.TryParse(size[0], out w) && int.TryParse(size[1], out h) && w >= 320 && h >= 200 && w <= 8192 && h <= 8192)
                    {
                        shotWidth = w;
                        shotHeight = h;
                        if (parts.Length > 1 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out k) && k >= 0.5 && k <= 4) shotScale = k;
                    }
                }
            }
        }

        // --- the window ---------------------------------------------------------------------

        /// <summary>Make the window and the frame rate what the settings ask for, when they have changed.</summary>
        private void ApplyDisplay()
        {
            SettingsData s = game.Settings.Data;
            bool fullscreen = s.Fullscreen && !windowOnly;
            if (!appliedAny || appliedVSync != s.VSync)
            {
                appliedVSync = s.VSync;
                // In step with the display, or as fast as it will go.
                QualitySettings.vSyncCount = s.VSync ? 1 : 0;
            }
            if (!appliedAny || appliedFullscreen != fullscreen)
            {
                appliedFullscreen = fullscreen;
                // (Inside the editor the window is the editor's; with no screen there is none.)
                if (!Application.isEditor && !Application.isBatchMode)
                {
                    if (fullscreen)
                    {
                        // The screen as it is: nothing changes mode, and other windows can still be switched to.
                        Display d = Display.main;
                        Screen.SetResolution(d.systemWidth, d.systemHeight, FullScreenMode.FullScreenWindow);
                    }
                    else
                    {
                        // (Asked for in pixels: on a dense screen, twice as many for the same size of window.)
                        Display d = Display.main;
                        double k = ScreenScale(d.systemHeight);
                        double fit = Math.Min(1, Math.Min(d.systemWidth * 0.88 / (WindowWidth * k), d.systemHeight * 0.8 / (WindowHeight * k)));
                        Screen.SetResolution((int)Math.Round(WindowWidth * k * fit), (int)Math.Round(WindowHeight * k * fit), FullScreenMode.Windowed);
                    }
                }
            }
            appliedAny = true;
        }

        /// <summary>
        /// How many pixels of this screen go to one of the interface's points: 2 on a dense display,
        /// 1 on an ordinary one, and on Windows whatever the system's own scaling is set to.
        /// </summary>
        private static double PixelsPerPoint(int heightPx)
        {
            double scale = ScreenScale(heightPx);
            // A small window on a dense screen: fewer pixels to the point, rather than a cramped layout.
            double most = heightPx / LeastHeight;
            if (scale > most) scale = Math.Max(0.5, most);
            return scale;
        }

        /// <summary>How dense the screen is, as far as can be told. (`heightPx` is only gone by when the screen will not say.)</summary>
        private static double ScreenScale(int heightPx)
        {
            double dpi = Screen.dpi;
            bool windows = Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor;
            if (dpi <= 0) return heightPx >= 1800 ? 2 : 1;
            if (windows) return Math.Max(1, Math.Round(dpi / 96.0 * 4) / 4);
            return dpi >= 150 ? 2 : 1;
        }

        /// <summary>While the game is being played the mouse is for looking with: hidden, and held where it is.</summary>
        private void TakePointer(bool take)
        {
            if (take == pointerTaken) return;
            pointerTaken = take;
            Cursor.lockState = take ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !take;
            input.PointerChanged();
        }

        private void OnApplicationFocus(bool has)
        {
            if (unattended) return;
            focused = has;
            if (game == null || failed) return;
            game.SetForeground(has);
            if (!has) TakePointer(false);
        }

        private void OnApplicationPause(bool paused)
        {
            if (game == null || failed || unattended) return;
            if (paused)
            {
                game.SetForeground(false);
                TakePointer(false);
            }
            else if (focused)
            {
                game.SetForeground(true);
            }
        }

        private void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // --- a frame ------------------------------------------------------------------------

        private void Update()
        {
            if (failed) return;
            try
            {
                Frame();
            }
            catch (Exception e)
            {
                // Say so once, and stop: better a still screen and a line in the log than the same
                // failure sixty times a second.
                failed = true;
                Debug.LogException(e);
                commands.Clear();
                TakePointer(false);
                if (shotPath != null) Application.Quit(1);
            }
        }

        private void Frame()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            double dt = Time.unscaledDeltaTime;
            int width = Math.Max(1, Screen.width);
            int height = Math.Max(1, Screen.height);
            double scale = PixelsPerPoint(height);
            if (shotWidth > 0)
            {
                // A picture has been asked for at a size of its own: everything is laid out for that.
                width = shotWidth;
                height = shotHeight;
                scale = shotScale > 0 ? shotScale : 1;
            }

            ApplyDisplay();

            // The hands.
            bool playing = game.State == GameState.Playing;
            input.Play(game.Input, playing && focused, pointerTaken);
            PadState pad;
            PadPresses presses;
            input.Pad(out pad, out presses);
            game.Pad(pad, presses, input.PadConnected, dt);

            // The match, and what there is to see of it.
            bool moved = game.Frame(now, width / scale, height / scale);

            if (demo && game.State == GameState.Menu && game.Menu.Loading == null && !game.Menu.Paused) game.Play();

            // The HUD and the menu, which may act on what was pressed (and so start or stop play).
            UiInput hands = input.Menus(dt, !pointerTaken, height);
            root.Frame(list, font, hands, width, height, scale, dt);
            if (font.Rebuilt)
            {
                // Asking for those letters moved every letter in the font's texture: lay it all out
                // again where they are now, with nothing pressed this time.
                font.Rebuilt = false;
                var quiet = new UiInput();
                quiet.PointerX = hands.PointerX;
                quiet.PointerY = hands.PointerY;
                quiet.PointerDown = hands.PointerDown;
                quiet.Typed = "";
                quiet.Clipboard = "";
                root.Frame(list, font, quiet, width, height, scale, 0);
                font.Rebuilt = false;
            }
            ui.Upload(list);

            TakePointer(game.State == GameState.Playing && focused && !root.WantsPointer);

            // The frame itself: the world into a picture of its own, at whatever size keeps the frame
            // rate up; that picture onto the screen; and the interface over it, sharp at any size.
            int drawWidth;
            int drawHeight;
            PitRenderer.DrawableSize(width, height, scale, game.RenderScale, out drawWidth, out drawHeight);
            RenderTexture was = world.Target;
            bool stale = was == null || was.width != drawWidth || was.height != drawHeight;
            commands.Clear();
            if (moved || stale)
            {
                BotViews bots = game.Bots;
                world.Draw(
                    commands, game.Ground, game.Camera, game.PlayTime, game.CollapseRadius, game.Air, game.Effects,
                    bots, drawWidth, drawHeight);
            }
            commands.Blit(world.Target, BuiltinRenderTextureType.CameraTarget);
            ui.Draw(commands, BuiltinRenderTextureType.CameraTarget, width, height, font.Texture);

            Shot(dt, width, height, drawWidth, drawHeight);
        }

        /// <summary>Asked for a picture: take it once the match has been going long enough, and leave.</summary>
        private void Shot(double dt, int width, int height, int drawWidth, int drawHeight)
        {
            if (shotPath == null) return;
            if (shotFrames >= 0)
            {
                if (++shotFrames > 2) Quit();
                return;
            }
            if (game.State == GameState.Loading) return;
            shotClock += dt;
            if (shotClock < shotAfter) return;
            shotFrames = 0;

            // The frame again, into a picture of its own rather than onto the screen: the same
            // commands, so what is saved is what would have been seen.
            var picture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            picture.Create();
            var again = new CommandBuffer();
            BotViews bots = game.Bots;
            world.Draw(
                again, game.Ground, game.Camera, game.PlayTime, game.CollapseRadius, game.Air, game.Effects,
                bots, drawWidth, drawHeight);
            again.Blit(world.Target, picture);
            ui.Draw(again, picture, width, height, font.Texture);
            Graphics.ExecuteCommandBuffer(again);
            again.Release();

            RenderTexture before = RenderTexture.active;
            RenderTexture.active = picture;
            var pixels = new Texture2D(width, height, TextureFormat.RGB24, false, true);
            pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
            RenderTexture.active = before;
            File.WriteAllBytes(shotPath, pixels.EncodeToPNG());
            Destroy(pixels);
            picture.Release();
            Destroy(picture);
            Debug.Log(
                "[the pit] picture saved to " + shotPath + " (" + width + " by " + height + ", world at " + drawWidth + " by " + drawHeight + ", " + game.Effects.Additive.InstanceCount
                + " lights, " + list.VertexCount + " corners of interface, frame " + game.Hud.FrameMs.ToString("F2", CultureInfo.InvariantCulture) + " ms)");
        }

        // --- leaving ------------------------------------------------------------------------

        private void OnApplicationQuit()
        {
            if (game != null) game.Shutdown();
        }

        private void OnDestroy()
        {
            if (sound != null) sound.Sfx = null;
            if (eye != null && commands != null) eye.RemoveCommandBuffer(CameraEvent.AfterEverything, commands);
            if (commands != null) commands.Release();
            if (input != null) input.Dispose();
            if (font != null) font.Dispose();
            if (ui != null) ui.Dispose();
            if (world != null) world.Dispose();
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}
