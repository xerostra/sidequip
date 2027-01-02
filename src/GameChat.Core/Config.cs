using System;
using System.Collections.Generic;
using System.IO;

namespace GameChat
{
    public class Config
    {
        public string Key = "Oem3";   // the ` key; names follow Windows and are mapped on other systems
        public bool Local;
        public bool ShowEverywhere = true;   // over every program, but for the ones set otherwise
        public readonly Dictionary<string, bool> GameShow = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        public bool Shows(string game) { bool b; return GameShow.TryGetValue(game ?? "", out b) ? b : ShowEverywhere; }
        public void Show(string game, bool on) { if (on == ShowEverywhere) GameShow.Remove(game); else GameShow[game] = on; }
        public bool SnipOverlays;   // keep our own chat and pins in a snip
        public readonly Dictionary<string, string> GameRoom = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // programs with a room of their own
        public string RoomFor(string game) { string r; return GameRoom.TryGetValue(game ?? "", out r) ? r : null; }   // null = the main room
        public readonly HashSet<string> Solo = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // games where writing is only for yourself
        public bool Pictures = true, PinsWhilePlaying = true, Updates = true;
        public int FadeSeconds = 8;
        public bool AlwaysShow; public int Latest = 4;   // the last few messages stay on screen, as words only
        public Spot Everywhere = new Spot();
        public readonly Dictionary<string, Spot> GameSpot = new Dictionary<string, Spot>(StringComparer.OrdinalIgnoreCase);
        public bool Layouts;   // false: saved by a version where every program had its own
        public string Layout(string game) { return GameSpot.ContainsKey(game ?? "") ? game : ""; }   // "" = the one shared by every program
        public Spot SpotFor(string game) { Spot s; return GameSpot.TryGetValue(game, out s) ? s : Everywhere; }
        public readonly Dictionary<string, Box> GameCoords = new Dictionary<string, Box>(StringComparer.OrdinalIgnoreCase);   // where the game shows its coordinates, as parts of the screen
        public string Theme = GameChat.Theme.Start;
        public readonly Dictionary<string, string> GameTheme = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string ThemeFor(string game) { string t; return GameTheme.TryGetValue(game, out t) ? t : Theme; }
        public bool Block;   // false = keep game active, true = full block
        public readonly Dictionary<string, bool> PerGame = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        public bool FullBlock(string game) { bool b; return PerGame.TryGetValue(game, out b) ? b : Block; }

        public static Config Load(string path)
        {
            var c = new Config();
            if (!File.Exists(path)) return c;
            string section = "";
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    section = line.Substring(1, line.Length - 2).Trim();
                    if (section.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) section = section.Substring(0, section.Length - 4);
                    continue;
                }
                int eq = line.IndexOf('=');
                if (line.StartsWith("#") || eq < 1) continue;
                var k = line.Substring(0, eq).Trim().ToLowerInvariant();
                var v = line.Substring(eq + 1).Trim();
                bool b; int n; double d;
                if (k == "mode")
                {
                    var m = v.ToLowerInvariant();
                    if (m != "active" && m != "block") throw new Exception("mode in chat.ini must be active or block, not: " + v);
                    if (section == "") c.Block = m == "block"; else c.PerGame[section] = m == "block";
                }
                else if (k == "who" && section != "") { if (v.ToLowerInvariant() == "me") c.Solo.Add(section); }
                else if (k == "room" && section != "") { if (v != "") c.GameRoom[section] = v; }
                else if (k == "theme") { if (section == "") c.Theme = v; else c.GameTheme[section] = v; }
                else if (k == "x" || k == "y" || k == "width" || k == "height" || k == "textsize")
                {
                    Spot s; if (section == "") s = c.Everywhere; else if (!c.GameSpot.TryGetValue(section, out s)) c.GameSpot[section] = s = c.Everywhere.Copy();
                    if (k == "textsize") { if (int.TryParse(v, out n)) s.TextSize = Math.Max(12, Math.Min(28, n)); }
                    else if (Part(v, out d)) { if (k == "x") s.X = d; else if (k == "y") s.Y = d; else if (k == "width") s.Width = d; else s.Height = d; }
                }
                else if (k == "show" && section != "") { if (bool.TryParse(v, out b)) c.GameShow[section] = b; }
                else if (k == "coords" && section != "")
                {
                    var p = v.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); var box = new Box(); if (p.Length == 4 && Part(p[0], out box.X) && Part(p[1], out box.Y) && Part(p[2], out box.W) && Part(p[3], out box.H) && box.W > 0 && box.H > 0) c.GameCoords[section] = box;
                }
                else if (section != "") throw new Exception("Only mode, theme, room, position and size can be set per game in chat.ini, not: " + k);
                else if (k == "key") { c.Key = v == "`" ? "Oem3" : v; }
                else if (k == "service") c.Local = v.ToLowerInvariant() == "local";
                else if (k == "showeverywhere" && bool.TryParse(v, out b)) c.ShowEverywhere = b;
                else if (k == "layouts" && bool.TryParse(v, out b)) c.Layouts = b;
                else if (k == "snipoverlays" && bool.TryParse(v, out b)) c.SnipOverlays = b;
                else if (k == "pictures" && bool.TryParse(v, out b)) c.Pictures = b;
                else if (k == "pinswhileplaying" && bool.TryParse(v, out b)) c.PinsWhilePlaying = b;
                else if (k == "updates" && bool.TryParse(v, out b)) c.Updates = b;
                else if (k == "fadeseconds" && int.TryParse(v, out n) && n > 0) c.FadeSeconds = Math.Min(n, 30);
                else if (k == "alwaysshow" && bool.TryParse(v, out b)) c.AlwaysShow = b;
                else if (k == "latest" && int.TryParse(v, out n) && n > 0) c.Latest = Math.Min(n, 10);
            }
            return c;
        }

        static bool Part(string v, out double d) { return double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) && d >= 0 && d <= 1; }

        public void Save(string path)
        {
            Func<double, string> num = d => d.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
            Func<Spot, string[]> spot = s => new[] { "x=" + num(s.X), "y=" + num(s.Y), "# 0 = follows the text size", "width=" + num(s.Width), "height=" + num(s.Height), "textSize=" + s.TextSize };
            var o = new List<string> { "# Written by Timpa. Change these in the app, or here while it is closed.",
                "key=" + Key, "theme=" + Theme, "fadeSeconds=" + FadeSeconds, "layouts=" + (Layouts ? "true" : "false"), "alwaysShow=" + (AlwaysShow ? "true" : "false"), "latest=" + Latest, "showEverywhere=" + (ShowEverywhere ? "true" : "false"), "snipOverlays=" + (SnipOverlays ? "true" : "false"), "pictures=" + (Pictures ? "true" : "false"), "pinsWhilePlaying=" + (PinsWhilePlaying ? "true" : "false"), "updates=" + (Updates ? "true" : "false"),
                "# active = keep the game active, block = block everything", "mode=" + (Block ? "block" : "active") };
            o.AddRange(spot(Everywhere));
            if (Local) o.Add("service=local");
            var games = new SortedSet<string>(PerGame.Keys, StringComparer.OrdinalIgnoreCase); games.UnionWith(GameShow.Keys); games.UnionWith(GameTheme.Keys); games.UnionWith(GameRoom.Keys); games.UnionWith(GameSpot.Keys); games.UnionWith(Solo); games.UnionWith(GameCoords.Keys);
            foreach (var g in games)
            {
                o.Add(""); o.Add("[" + g + ".exe]");
                if (Solo.Contains(g)) o.Add("who=me");
                bool b; if (GameShow.TryGetValue(g, out b)) o.Add("show=" + (b ? "true" : "false")); if (PerGame.TryGetValue(g, out b)) o.Add("mode=" + (b ? "block" : "active"));
                string t; if (GameTheme.TryGetValue(g, out t)) o.Add("theme=" + t); if (GameRoom.TryGetValue(g, out t)) o.Add("room=" + t);
                Spot s; if (GameSpot.TryGetValue(g, out s)) o.AddRange(spot(s));
                Box w; if (GameCoords.TryGetValue(g, out w)) o.Add("coords=" + num(w.X) + " " + num(w.Y) + " " + num(w.W) + " " + num(w.H));
            }
            File.WriteAllLines(path + ".new", o);
            if (File.Exists(path)) File.Replace(path + ".new", path, null); else File.Move(path + ".new", path);
        }
    }
}
