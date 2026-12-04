// Everything drawn over the game, once a frame: the HUD, and over that the menu when it is up.
//
// This is all the engine has to call. It hands over a list to fill with triangles, a font, and
// what the mouse, the keys and the controller did since last time; it gets the list back full, and
// is told whether the mouse should be let loose for the menu.

using System;

namespace Pit.App
{
    public sealed class UiRoot
    {
        public readonly HudModel Hud;
        public readonly MenuModel Menu;

        /// <summary>The menu is up: the mouse is a pointer, there to be seen, and not the game's to look about with.</summary>
        public bool WantsPointer { get; private set; }

        private readonly UiDraw draw = new UiDraw();
        private readonly UiContext context = new UiContext();
        private readonly HudView hudView = new HudView();
        private readonly MenuView menuView = new MenuView();

        public UiRoot(HudModel hud, MenuModel menu)
        {
            Hud = hud;
            Menu = menu;
        }

        /// <summary>
        /// Empty the list and fill it with this frame's HUD (when it is showing) and menu (when it is
        /// up), and let the menu act on `input`. The screen is `widthPx` by `heightPx` pixels, and is
        /// laid out in points, `pixelsPerPoint` pixels to each.
        /// </summary>
        public void Frame(DrawList list, IUiFont font, UiInput input, int widthPx, int heightPx, double pixelsPerPoint, double dt)
        {
            list.Clear();
            WantsPointer = Menu.Visible;
            if (widthPx <= 0 || heightPx <= 0) return;
            double scale = pixelsPerPoint > 0 ? pixelsPerPoint : 1;
            double width = widthPx / scale;
            double height = heightPx / scale;
            draw.Begin(list, font, scale);
            hudView.Draw(draw, Hud, width, height);
            if (!Menu.Visible) return;

            // The press that brought the menu up is not also a press on it.
            bool deaf = Menu.Fresh;
            Menu.Fresh = false;
            if (deaf) context.Reset();
            // In a window too small for the card, the whole menu is drawn smaller.
            double fit = Math.Min(1, Math.Min(width / (MenuView.CardWidth + 32), height / (MenuView.CardHeight + 32)));
            if (fit < 0.4) fit = 0.4;
            draw.Begin(list, font, scale * fit);
            context.Begin(draw, input, 1 / (scale * fit), deaf);
            menuView.Draw(draw, context, Menu, width / fit, height / fit);
            context.End();
            // (A button may have taken the menu down again.)
            WantsPointer = Menu.Visible;
        }
    }
}
