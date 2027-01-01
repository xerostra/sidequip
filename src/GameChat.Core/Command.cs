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
            new Command { Kind = "clock", Also = new[] { "alarm", "remind" }, Takes = "name time", Example = "Such as /clock Bed 23:00, to be reminded at 23:00. It shows everywhere." },
            new Command { Kind = "plan", Also = new[] { "together" }, Takes = "what time", Example = "Such as /plan Raid 21:00. Everyone in the room sees it in their own time and is reminded." },
            new Command { Kind = "whisper", Also = new[] { "w", "tell", "msg" }, Takes = "name message", Example = "Such as /w Rin meet me at the base. Only Rin gets it. Tab goes through the names." },
            new Command { Kind = "reply", Also = new[] { "r" }, Takes = "message", Example = "Answers the last person who whispered to you, and only them." },
            new Command { Kind = "room", Also = new[] { "channel" }, Takes = "name", Example = "Such as /room Astroneer, to chat there whenever you're in this program. Tab goes through your rooms." },
            new Command { Kind = "ignore", Also = new[] { "block" }, Takes = "name", Example = "Such as /ignore Rin, to see nothing Rin writes, whispers or plans. Rin isn't told." },
            new Command { Kind = "unignore", Also = new[] { "unblock" }, Takes = "name", Example = "To hear from someone again. Tab goes through who you ignore." },
            new Command { Kind = "here", Also = new[] { "pos", "where", "xyz" }, Takes = "what", Example = "Such as /here cave with titanium. Adds the coordinates on your screen, and you check them before sending." },
            new Command { Kind = "reset", Takes = "name time", Example = "Such as /reset Weekly Tue 15:00 UTC, to see how long until this game starts its week over." },
            new Command { Kind = "break", Also = new[] { "rest" }, Takes = "time", Example = "Such as /break 1h, to be reminded to rest after every hour." },
            new Command { Kind = "volume", Also = new[] { "sound" }, Takes = "+key -key", Example = "Such as /volume +PgUp -PgDn, to turn the program you're in up and down." },
            new Command { Kind = "microphone", Also = new[] { "mic", "mute" }, Takes = "+key", Example = "Such as /mic +F9, to mute and unmute your microphone while you play, and see which it is." },
            new Command { Kind = "music", Also = new[] { "song" }, Takes = "+key -key", Example = "Such as /music +F10 -F11, to pause with F10 and go to the next song with F11." },
            new Command { Kind = "performance", Also = new[] { "fps" }, Takes = "", Example = "Frames per second, and how busy your PC is." },
            new Command { Kind = "note", Also = new[] { "todo" }, Takes = "line; another line", Example = "Such as /note Sell the relics; Find the key." } };

        public bool Private { get { return Kind == "whisper" || Kind == "reply"; } }

        public bool Person { get { return Kind == "ignore" || Kind == "unignore"; } }

        // Splits "Rin Two hello" into who and what. The longest name that fits wins. Null when nobody is called that.
        public static string Whom(string text, IEnumerable<string> people, out string words)
        {
            var who = people.Where(n => text.StartsWith(n, StringComparison.CurrentCultureIgnoreCase) && (text.Length == n.Length || char.IsWhiteSpace(text[n.Length]))).OrderByDescending(n => n.Length).FirstOrDefault(); words = who == null ? text : text.Substring(who.Length).Trim(); return who;
        }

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
            var o = new Order { Kind = c.Kind, Text = m.Groups[2].Value.Trim() }; if (c.Private || c.Person || c.Kind == "here" || c.Kind == "room") return o; if (c.Kind == "note") { o.Text = Regex.Replace(o.Text, @"\s*;\s*", "\n"); return o; }
            if (c.Kind == "plan") { var p = Widget.Make("clock", o.Text); if (p.At < 0 || p.Message.Text == "") o.Trouble = "Write what and when, such as /plan Raid 21:00."; return o; }
            bool timed = c.Kind == "countdown" || c.Kind == "stopwatch" || c.Kind == "microphone";
            o.Text = Regex.Replace(o.Text, @"(?<=^|\s)([+-])(\S+)", k =>
            {
                var key = Hotkey.Read(k.Groups[2].Value); if (key == null) return k.Value;   // part of the name
                if (key == "") { o.Trouble = k.Groups[2].Value.ToUpperInvariant() + " can't be used by itself, because games need it. Try " + k.Groups[1].Value + "Ctrl+" + Regex.Replace(k.Groups[2].Value, @"^.*\+(?=.)", "").ToUpperInvariant() + " or " + k.Groups[1].Value + "F6."; return ""; }
                if (k.Groups[1].Value == "+" || timed) o.Up = key; else o.Down = key; return "";
            }).Trim();
            if (Widget.Bare(c.Kind) && o.Text != "" && o.Trouble == null) o.Trouble = c.Kind == "performance" ? "Write just /performance." : "Write only the keys. " + c.Example;
            if (c.Kind == "break" && o.Text != "" && o.Trouble == null && Widget.Fill(Widget.Make("break", ""), "", "", "", o.Text) != null) o.Trouble = "Write how long, such as /break 1h or /break 45 min.";
            if (o.Up != null && o.Up == o.Down) o.Trouble = "Use two different keys for up and down.";
            return o;
        }
    }
}
