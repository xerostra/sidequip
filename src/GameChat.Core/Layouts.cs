using System;
using System.Linq;

namespace GameChat
{
    // Where the chat is and which widgets are there. One layout is shared by every program; a program only has one of its own when you ask for it.
    // It has one when it's in Config.GameSpot, and its widgets carry its name. Those of the shared layout carry none.
    public static class Layouts
    {
        // A program starts its own with everything it showed until now.
        public static void Own(Config cfg, PinStore pins, string game)
        {
            if (game == "" || cfg.Layout(game) != "") return; pins.Fork(game); cfg.GameSpot[game] = cfg.Everywhere.Copy();
        }

        // The layout of one program becomes the shared one. Widgets that were only in the shared one stay there.
        public static void Everywhere(Config cfg, PinStore pins, string game)
        {
            if (cfg.Layout(game) == "") return; pins.Merge(game); cfg.Everywhere = cfg.GameSpot[game]; cfg.GameSpot.Remove(game);
        }

        // Back to the shared one. What was only there goes.
        public static void Shared(Config cfg, PinStore pins, string game)
        {
            if (cfg.Layout(game) == "") return; pins.Drop(game); cfg.GameSpot.Remove(game);
        }

        // Until 0.2, widgets belonged to the program they were made in, and so did the place of the chat. True when something changed.
        public static bool Bring(Config cfg, PinStore pins)
        {
            bool was = cfg.Layouts; var all = pins.All;
            if (!was)
            {
                Func<Pin, bool> shared = p => Widget.Everywhere(p.Kind) || p.Group != null && all.Any(o => o.Group == p.Group && Widget.Everywhere(o.Kind));   // these already showed everywhere
                var own = all.Where(p => p.Game != "" && !shared(p)).Select(p => p.Game).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(); foreach (var p in all.Where(shared).ToArray()) p.Game = "";
                foreach (var g in cfg.GameSpot.Keys.Except(own, StringComparer.OrdinalIgnoreCase).ToArray()) cfg.GameSpot.Remove(g);
                foreach (var g in own) pins.Fork(g); pins.Save(); cfg.Layouts = true;
            }
            // Widgets of a program without a layout would never be seen.
            foreach (var g in pins.All.Select(p => p.Game).Where(g => g != "" && cfg.Layout(g) == "").ToArray()) { cfg.GameSpot[g] = cfg.Everywhere.Copy(); was = false; }
            return !was;
        }
    }
}
