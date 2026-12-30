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
        public string Font = "Segoe UI";
        public string Text = "#F4F7F5", Notice = "#C4D0D6", Own = "#FFC857", Plate = "#BF101B23", Edge, Panel = "#D9172430", PanelEdge, Field = "#F20D161D", Accent = "#FFC857";
        public string[] People = { "#7FD1FF", "#FF9E8A", "#9BE28F", "#D6B0FF", "#FFB3D9", "#6FE3D2" };
        public double Corner = 3;
        public bool Shadow, BoldNames = true, BoldText, Faces;

        // The look people start with. The values above are only what a theme file gets for things it doesn't mention.
        public const string Start = "Sherbet";
        public static Theme Default()
        {
            return new Theme { Name = Start, Font = "Segoe UI Variable Text, Segoe UI Variable, Segoe UI, Inter, Noto Sans", Text = "#FFF4EE", Notice = "#D9C3CF", Own = "#FF9DAC", People = new[] { "#8ED6FF", "#FFC38F", "#9FE8B6", "#D5B8FF", "#FFE38A", "#86E3DA" },
                Plate = "#DB281C27", Panel = "#F0281C27", Field = "#FF1B121A", Accent = "#FF8FA0", Corner = 13, Separator = "  ", Motion = "slide", Faces = true };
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
                    case "font":
                        // Names of installed fonts only: interface toolkits may otherwise accept file paths and web addresses here.
                        if (!Regex.IsMatch(v, @"^[\p{L}\p{N} ,\-]{1,100}$")) throw new Exception("font must be the name of an installed font");
                        t.Font = v; break;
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

        public Theme Get(string name) { Theme t; return themes.TryGetValue(name ?? "", out t) ? t : themes[Theme.Start]; }
        public bool Has(string name) { return themes.ContainsKey(name); }
        public IEnumerable<Theme> All { get { return themes.Values; } }
    }
}
