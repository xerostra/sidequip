using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace GameChat
{
    // A look for the chat. Plain data only: a theme from a stranger can't run code, load files or reach the internet.
    public class Theme
    {
        public string Name = "Classic", Author = "", Separator = ": ", Motion = "fade";
        public string Font = "Segoe UI", Big;   // Big = for titles and large numbers, null = the same one
        public string Text = "#F4F7F5", Notice = "#C4D0D6", Own = "#FFC857", Plate = "#BF101B23", Edge, Panel = "#D9172430", PanelEdge, Field = "#F20D161D", Accent = "#FFC857";
        public string[] People = { "#7FD1FF", "#FF9E8A", "#9BE28F", "#D6B0FF", "#FFB3D9", "#6FE3D2" };
        public string[] Colors;   // the 16 to pick from for notes; null = made from the other colors
        public double Corner = 3;
        public bool Shadow, BoldNames = true, BoldText, Faces;

        // The look people start with. The values above are only what a theme file gets for things it doesn't mention.
        public const string Start = "Graphite";
        public static Theme Default()
        {
            return new Theme { Name = Start, Font = "Hanken Grotesk, Segoe UI Variable Text, Segoe UI, Inter, Noto Sans", Big = "Gabarito, Segoe UI Variable Display, Segoe UI, Inter, Noto Sans", Text = "#F4F4F2", Notice = "#A9ACB3", Own = "#FFD91A", People = new[] { "#8CC8FF", "#FF9F8C", "#86DDA9", "#C9B2FF", "#F7A8C4", "#7FDAD6" }, Colors = "#F4F4F2 #F2D675 #FFC48A #FF9F8C #F7A8C4 #C9B2FF #A6B6FF #8CC8FF #7FDAD6 #86DDA9 #C6DE86 #A9ACB3 #6C7078 #3F4248 #2A2C31 #17181B".Split(' '),
                Plate = "#E017181B", Panel = "#F217181B", Field = "#FF0F1012", Accent = "#FFD91A", Corner = 12, Separator = "  ", Motion = "slide", Faces = true };
        }

        // What the theme gives, filled up with the colors it has anyway, their darker sisters, and then plain ones.
        public string[] Sixteen()
        {
            Func<string, string> solid = c => "#" + c.Substring(c.Length - 6).ToUpperInvariant(); Func<string, string> dark = c => "#" + string.Concat(Enumerable.Range(0, 3).Select(i => (System.Convert.ToInt32(c.Substring(c.Length - 6 + i * 2, 2), 16) * 55 / 100).ToString("X2")));
            var own = new[] { Accent, Own }.Concat(People).ToArray(); return (Colors ?? new string[0]).Concat(own).Concat(new[] { Text, Notice, Panel ?? Plate }).Where(c => c != null).Select(solid).Concat(own.Select(dark))
                .Concat("#FFFFFF #F2706B #FFB45C #FFE38A #9BE28F #6FE3D2 #7FD1FF #9AA8FF #D6B0FF #FFB3D9 #C4C4C4 #8A8A8A #5A5A5A #3A3A3A #1E1E1E #000000".Split(' ')).Distinct().Take(16).ToArray();
        }

        static string ParseColor(string v, string key)
        {
            if (v.ToLowerInvariant() == "none") return null;
            if (!Regex.IsMatch(v, "^#([0-9a-fA-F]{6}|[0-9a-fA-F]{8})$")) throw new Exception(key + " must be a color like #FFC857, not: " + v);
            return v;
        }

        static bool ParseBool(string v, string key) { bool b; if (!bool.TryParse(v, out b)) throw new Exception(key + " must be true or false, not: " + v); return b; }

        public static Theme Load(string path)
        {
            if (new FileInfo(path).Length > 20000) throw new Exception("the file is too big for a theme");
            var t = new Theme { Name = Path.GetFileNameWithoutExtension(path) };
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim(); int eq = line.IndexOf('=');
                if (line.StartsWith("//") || eq < 1) continue;
                string k = line.Substring(0, eq).Trim().ToLowerInvariant(), v = line.Substring(eq + 1).Trim();
                switch (k)
                {
                    case "author": t.Author = v.Length > 60 ? v.Substring(0, 60) : v; break;
                    case "font": case "bigfont":
                        // Names of installed fonts only: interface toolkits may otherwise accept file paths and web addresses here.
                        if (!Regex.IsMatch(v, @"^[\p{L}\p{N} ,\-]{1,100}$")) throw new Exception("font must be the name of an installed font");
                        if (k == "font") t.Font = v; else t.Big = v; break;
                    case "text": t.Text = ParseColor(v, k) ?? t.Text; break;
                    case "notice": t.Notice = ParseColor(v, k) ?? t.Notice; break;
                    case "own": t.Own = ParseColor(v, k) ?? t.Own; break;
                    case "accent": t.Accent = ParseColor(v, k) ?? t.Accent; break;
                    case "field": t.Field = ParseColor(v, k); break;
                    case "plate": t.Plate = ParseColor(v, k); break;
                    case "edge": t.Edge = ParseColor(v, k); break;
                    case "panel": t.Panel = ParseColor(v, k); break;
                    case "paneledge": t.PanelEdge = ParseColor(v, k); break;
                    case "people": var p = v.Split(',').Select(c => ParseColor(c.Trim(), k)).Where(c => c != null).Take(24).ToArray(); if (p.Length > 0) t.People = p; break;
                    case "colors": t.Colors = v.Split(',').Select(c => ParseColor(c.Trim(), k)).Where(c => c != null).Take(16).ToArray(); if (t.Colors.Length == 0) t.Colors = null; break;
                    case "corner": double d; if (!double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) || !(d >= 0 && d <= 30)) throw new Exception("corner must be from 0 to 30"); t.Corner = d; break;
                    case "separator": v = v.Trim('"'); t.Separator = v.Length > 5 ? v.Substring(0, 5) : v; break;
                    case "motion": v = v.ToLowerInvariant(); if (v != "none" && v != "fade" && v != "slide") throw new Exception("motion must be none, fade or slide"); t.Motion = v; break;
                    case "shadow": t.Shadow = ParseBool(v, k); break;
                    case "boldnames": t.BoldNames = ParseBool(v, k); break;
                    case "faces": t.Faces = ParseBool(v, k); break;
                    case "boldtext": t.BoldText = ParseBool(v, k); break;
                }   // unknown settings are skipped, so newer themes still load
            }
            return t;
        }
    }

    public class ThemeStore
    {
        public readonly string Folder;   // where people put their own
        readonly string[] folders;
        public string Problem = "";
        Dictionary<string, Theme> themes = new Dictionary<string, Theme>(StringComparer.OrdinalIgnoreCase);
        string stamp;

        // Later folders win, so a personal theme can replace a built-in one.
        public ThemeStore(params string[] folders) { this.folders = folders; Folder = folders[folders.Length - 1]; Refresh(); }

        // True if any file was added, removed or edited since last time, so authors see changes at once.
        public bool Refresh()
        {
            var files = folders.Where(Directory.Exists).SelectMany(d => new DirectoryInfo(d).GetFiles("*.theme").OrderBy(f => f.Name).Take(200)).ToArray();
            var now = string.Join("|", files.Select(f => f.FullName + f.LastWriteTimeUtc.Ticks + "." + f.Length));
            if (now == stamp) return false;
            stamp = now; Problem = "";
            var found = new Dictionary<string, Theme>(StringComparer.OrdinalIgnoreCase); found[Theme.Start] = Theme.Default();
            foreach (var f in files)
                try { var t = Theme.Load(f.FullName); found[t.Name] = t; }
                catch (Exception e) { Problem = f.Name + ": " + e.Message; Theme last; var n = Path.GetFileNameWithoutExtension(f.Name); if (themes.TryGetValue(n, out last)) found[n] = last; }
            themes = found; return true;
        }

        // A look of your own to start from, with every setting explained. The one you have already is never written over.
        public const string Mine = "My theme";
        public string Make()
        {
            var to = Path.Combine(Folder, Mine + ".theme"); if (File.Exists(to)) return to;
            Directory.CreateDirectory(Folder); File.WriteAllText(to, File.ReadAllText(Path.Combine(folders[0], "template", Mine + ".theme"))); return to;
        }

        public Theme Get(string name) { Theme t; return themes.TryGetValue(name ?? "", out t) ? t : themes[Theme.Start]; }
        public bool Has(string name) { return themes.ContainsKey(name); }
        public IEnumerable<Theme> All { get { return themes.Values; } }
    }
}
