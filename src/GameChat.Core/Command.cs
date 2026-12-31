using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GameChat
{
    // "/counter Deaths +F6 -F7" in the chat box makes a widget. Commands are never sent to anyone.
    public class Command
    {
        public string Kind, Takes, Example; public string[] Also = new string[0];

        public static readonly Command[] All = {
            new Command { Kind = "counter", Also = new[] { "count" }, Takes = "name number +key -key", Example = "Such as /counter Deaths +F6 -F7, to count up and down with F6 and F7 while you play." },
            new Command { Kind = "goal", Takes = "name now/goal +key -key", Example = "Such as /goal Titanium 0/40 +F6, to add one with F6 while you play." },
            new Command { Kind = "countdown", Also = new[] { "timer" }, Takes = "name time +key", Example = "Such as /countdown Boss 5:00 +F8. It starts right away, and F8 pauses it." },
            new Command { Kind = "stopwatch", Takes = "name +key", Example = "Such as /stopwatch Lap +F8. It starts right away, and F8 pauses it." },
            new Command { Kind = "clock", Also = new[] { "alarm", "remind" }, Takes = "name time", Example = "Such as /clock Bed 23:00, to be reminded at 23:00. It shows in every game." },
            new Command { Kind = "volume", Also = new[] { "sound" }, Takes = "+key -key", Example = "Such as /volume +PgUp -PgDn, to turn the game up and down while you play." },
            new Command { Kind = "note", Also = new[] { "todo" }, Takes = "line; another line", Example = "Such as /note Sell the relics; Find the key." } };

        static readonly Regex shape = new Regex(@"^/(?:([a-z]+)(?:\s+(.*))?)?$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        // Also while it is still being typed. "/r/games" and "//hello" are ordinary messages.
        public static bool Is(string text) { return shape.IsMatch(text ?? ""); }
        // "//counter" sends "/counter".
        public static string Plain(string text) { return text.StartsWith("//") && Is(text.Substring(1)) ? text.Substring(1) : text; }

        public static Command[] Find(string text)
        {
            var m = shape.Match(text ?? ""); if (!m.Success) return new Command[0]; var w = m.Groups[1].Value.ToLowerInvariant(); bool whole = Regex.IsMatch(text, @"\s");
            return All.Where(c => whole ? c.Kind == w || c.Also.Contains(w) : c.Kind.StartsWith(w) || w != "" && c.Also.Any(a => a.StartsWith(w))).ToArray();
        }

        // What Tab can make of it: commands first, then the names of widgets you already have.
        public static string[] Fill(string text, Func<string, IEnumerable<string>> names)
        {
            var found = Find(text); if (!Regex.IsMatch(text, @"\s")) return found.Select(c => "/" + c.Kind + " ").ToArray(); if (found.Length == 0) return new string[0];
            var m = Regex.Match(text, @"^(\S+)\s+(.*)$"); var rest = m.Groups[2].Value;
            return names(found[0].Kind).Where(n => n != "" && n.StartsWith(rest, StringComparison.CurrentCultureIgnoreCase)).Distinct().Select(n => m.Groups[1].Value + " " + n + " ").ToArray();
        }

        // Kind and text are filled in when it can be done, Trouble says why not.
        public class Order { public string Kind, Text = "", Up, Down, Trouble; }

        public static Order Read(string text)
        {
            var m = shape.Match(text); var word = m.Groups[1].Value.ToLowerInvariant(); var c = All.FirstOrDefault(x => x.Kind == word || x.Also.Contains(word));
            if (c == null) return new Order { Trouble = word == "" ? "Pick one of these, or keep typing." : "There is no /" + word + ". To send it as a message, start with two slashes." };
            var o = new Order { Kind = c.Kind, Text = m.Groups[2].Value.Trim() }; if (c.Kind == "note") { o.Text = Regex.Replace(o.Text, @"\s*;\s*", "\n"); return o; }
            bool timed = c.Kind == "countdown" || c.Kind == "stopwatch";
            o.Text = Regex.Replace(o.Text, @"(?<=^|\s)([+-])(\S+)", k =>
            {
                var key = Hotkey.Read(k.Groups[2].Value); if (key == null) return k.Value;   // part of the name
                if (key == "") { o.Trouble = k.Groups[2].Value.ToUpperInvariant() + " can't be used by itself, because games need it. Try " + k.Groups[1].Value + "Ctrl+" + Regex.Replace(k.Groups[2].Value, @"^.*\+(?=.)", "").ToUpperInvariant() + " or " + k.Groups[1].Value + "F6."; return ""; }
                if (k.Groups[1].Value == "+" || timed) o.Up = key; else o.Down = key; return "";
            }).Trim();
            if (c.Kind == "volume" && o.Text != "" && o.Trouble == null) o.Trouble = "Write only the keys, such as /volume +PgUp -PgDn.";
            if (o.Up != null && o.Up == o.Down) o.Trouble = "Use two different keys for up and down.";
            return o;
        }
    }
}
