using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GameChat
{
    // Keys that work a widget while playing, written as "F6" or "Ctrl+K". The same names on every system.
    public static class Hotkey
    {
        // Rarely used by games, so they may be used alone. F12 belongs to Windows.
        static readonly string[] alone = Enumerable.Range(1, 24).Where(i => i != 12).Select(i => "F" + i).Concat(Enumerable.Range(0, 10).Select(i => "NumPad" + i)).Concat(new[] { "Add", "Subtract", "Multiply", "Divide", "Decimal", "Insert", "Delete", "Home", "End", "PageUp", "PageDown", "Pause", "Scroll" }).ToArray();
        static readonly string[] together = Enumerable.Range('A', 26).Select(c => ((char)c).ToString()).Concat(Enumerable.Range(0, 10).Select(i => "D" + i)).Concat(new[] { "Up", "Down", "Left", "Right", "OemPlus", "OemMinus", "OemComma", "OemPeriod" }).ToArray();
        public static IEnumerable<string> Names { get { return alone.Concat(together); } }

        static readonly Dictionary<string, string> labels = new Dictionary<string, string> { { "Add", "Num+" }, { "Subtract", "Num-" }, { "Multiply", "Num*" }, { "Divide", "Num/" }, { "Decimal", "Num." }, { "PageUp", "PgUp" }, { "PageDown", "PgDn" }, { "Scroll", "ScrollLock" }, { "OemPlus", "=" }, { "OemMinus", "-" }, { "OemComma", "," }, { "OemPeriod", "." } };
        static string Short(string name) { string s; return labels.TryGetValue(name, out s) ? s : name.StartsWith("NumPad") ? "Num" + name.Substring(6) : name.Length == 2 && name[0] == 'D' ? name.Substring(1) : name; }

        public static string Base(string key) { return key.Substring(key.LastIndexOf('+') + 1); }
        public static bool Has(string key, string mod) { return key.StartsWith(mod + "+") || key.Contains("+" + mod + "+"); }
        public static string Label(string key) { var b = Base(key); return key.Substring(0, key.Length - b.Length) + Short(b); }

        // "" when it can't be used, such as a letter by itself: the game needs those.
        public static string From(string name, bool ctrl, bool alt, bool shift)
        {
            if (!alone.Contains(name) && !(together.Contains(name) && (ctrl || alt)) || alt && name == "F4") return "";
            return (ctrl ? "Ctrl+" : "") + (alt ? "Alt+" : "") + (shift ? "Shift+" : "") + name;
        }

        // What someone typed, such as "ctrl+k" or "num+". Null when it isn't a key at all.
        public static string Read(string typed)
        {
            bool ctrl = false, alt = false, shift = false; Match m;
            while ((m = Regex.Match(typed, @"^(ctrl|alt|shift)\+(?=.)", RegexOptions.IgnoreCase)).Success) { var w = m.Groups[1].Value.ToLowerInvariant(); if (w == "ctrl") ctrl = true; else if (w == "alt") alt = true; else shift = true; typed = typed.Substring(m.Length); }
            var name = Names.FirstOrDefault(n => string.Equals(n, typed, StringComparison.OrdinalIgnoreCase) || string.Equals(Short(n), typed, StringComparison.OrdinalIgnoreCase));
            return name == null ? null : From(name, ctrl, alt, shift);
        }
    }
}
