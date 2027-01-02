using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace GameChat
{
    public class Item { public string Text; public bool Done; }

    // The rules of the small helpers people can pin: counter, goal, countdown, stopwatch and note.
    // One line of text describes each of them, such as "Titanium 12/40" or "Boss 5:00".
    public static class Widget
    {
        public const int Most = 999999999; const double Longest = 359999;   // 99:59:59
        public static readonly string[] Kinds = { "counter", "goal", "countdown", "stopwatch", "note", "clock", "reset", "break", "volume", "microphone", "music", "performance", "shape", "own" };
        public static readonly string[] Forms = { "box", "circle", "triangle", "star", "line", "arrow", "cross" };
        // Useful in whatever you play, so they aren't tied to one game.
        public static bool Everywhere(string kind) { return kind == "clock" || kind == "plan" || Single(kind); }
        // A second one would show the same.
        public static bool Single(string kind) { return kind == "break" || Bare(kind); }
        // Nice to have, but not in the way while playing, unless you say so.
        public static bool Quiet(string kind) { return kind == "volume" || kind == "music" || kind == "reset" || kind == "break"; }
        // Nothing to fill in, except keys.
        public static bool Bare(string kind) { return kind == "volume" || kind == "microphone" || kind == "music" || kind == "performance"; }
        public static bool Counts(Pin p) { return p.Kind == "counter" || p.Kind == "goal"; }

        public static Pin Make(string kind, string text)
        {
            var p = new Pin { Kind = kind, Hide = Quiet(kind), Message = new Message { Old = true }, Goal = 10, Length = kind == "countdown" ? 300 : kind == "break" ? 3600 : 0 }; if (kind == "reset") { p.At = 0; p.Utc = true; }
            if (kind == "own") Own.Add(p, "number"); if (kind == "note") AddLines(p, text); else Set(p, text); return p;
        }

        static int Number(string s) { int n; return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n) ? Math.Min(n, Most) : Most; }

        // What isn't mentioned stays as it was.
        public static void Set(Pin p, string text)
        {
            text = Clean(text); Match m;
            if (p.Kind == "counter" && (m = Regex.Match(text, @"^(.*?)(?:^|\s)(\d{1,12})$")).Success) { p.Count = Number(m.Groups[2].Value); text = m.Groups[1].Value; }
            else if (p.Kind == "goal" && (m = Regex.Match(text, @"^(.*?)(?:^|\s)(?:(\d{1,12})\s*/\s*)?(\d{1,12})$")).Success) { if (m.Groups[2].Success) p.Count = Number(m.Groups[2].Value); p.Goal = Math.Max(1, Number(m.Groups[3].Value)); text = m.Groups[1].Value; }
            else if (p.Kind == "countdown" || p.Kind == "break")
            {
                double t = -1;
                if ((m = Regex.Match(text, @"^(.*?)(?:^|\s)(?:(\d{1,3}):)?(\d{1,5}):([0-5]\d)$")).Success) t = (m.Groups[2].Success ? Number(m.Groups[2].Value) * 3600.0 : 0) + Number(m.Groups[3].Value) * 60.0 + Number(m.Groups[4].Value);
                else if ((m = Regex.Match(text, @"^(.*?)(?:^|\s)(?=\d)(?:(\d{1,3})\s*h)?\s*(?:(\d{1,5})\s*m(?:in)?)?\s*(?:(\d{1,6})\s*s(?:ec)?)?$", RegexOptions.IgnoreCase)).Success) t = (m.Groups[2].Success ? Number(m.Groups[2].Value) * 3600.0 : 0) + (m.Groups[3].Success ? Number(m.Groups[3].Value) * 60.0 : 0) + (m.Groups[4].Success ? Number(m.Groups[4].Value) : 0);
                else if ((m = Regex.Match(text, @"^(.*?)(?:^|\s)(\d{1,5})$")).Success) t = Number(m.Groups[2].Value) * 60.0;   // a plain number is minutes
                if (t > 0) { p.Length = Math.Max(p.Kind == "break" ? 60 : 0, Math.Min(Longest, t)); Reset(p); text = m.Groups[1].Value; }
            }
            else if (p.Kind == "clock") { int at = TimeOfDay(text, out text); if (at >= 0) p.At = at; }
            else if (p.Kind == "reset") ResetTime(p, text, out text);
            p.Message.Text = text.Trim();
        }

        // ---- The clock, with a time to be reminded of

        // The time at the end, such as "23:00", "22.30" or "7:30 pm", in minutes since midnight. Before is what comes in front of it. -1 when there is none.
        static int TimeOfDay(string text, out string before)
        {
            before = text; var m = Regex.Match(text, @"^(.*?)(?:^|\s)(\d{1,2})(?:[:.]([0-5]\d))?\s*([ap]m)?$", RegexOptions.IgnoreCase); if (!m.Success || !m.Groups[3].Success && !m.Groups[4].Success) return -1;
            int h = Number(m.Groups[2].Value), min = m.Groups[3].Success ? Number(m.Groups[3].Value) : 0; if (m.Groups[4].Success) { if (h < 1 || h > 12) return -1; h = h % 12 + (char.ToLowerInvariant(m.Groups[4].Value[0]) == 'p' ? 12 : 0); }
            if (h > 23) return -1; before = m.Groups[1].Value; return h * 60 + min;
        }
        public static string TimeText(int at) { return DateTime.Today.AddMinutes(at).ToString("t"); }   // the way this PC writes it
        // For the editor: the same, unless that couldn't be read back.
        public static string TimeTyped(int at) { if (at < 0) return ""; string rest; var t = Clean(TimeText(at)); return TimeOfDay(t, out rest) == at && rest == "" ? t : (at / 60).ToString("00") + ":" + (at % 60).ToString("00"); }
        // Until it is that time again, for a clock on the wall.
        public static TimeSpan Left(Pin p, DateTime local) { var d = local.Date.AddMinutes(p.At) - local; return d <= TimeSpan.Zero ? d + TimeSpan.FromDays(1) : d; }
        public static string LeftText(TimeSpan t) { return "in " + Long((int)Math.Ceiling(t.TotalMinutes)); }
        public static string Long(int m) { return m >= 1440 ? m / 1440 + " d" + (m % 1440 < 60 ? "" : " " + m % 1440 / 60 + " h") : m >= 60 ? m / 60 + " h" + (m % 60 == 0 ? "" : " " + m % 60 + " min") : m + " min"; }
        // Once, when that time went by since the last look. Not hours later, after the PC slept.
        public static bool Passed(Pin p, DateTime from, DateTime to)
        {
            if (p.Kind != "clock" || p.At < 0) return false; var t = to.Date.AddMinutes(p.At); if (t > to) t = t.AddDays(-1); return t > from && (to - t).TotalMinutes < 10;
        }
        public static bool JustPassed(Pin p, DateTime local) { return p.Kind == "clock" && p.At >= 0 && Left(p, local).TotalMinutes > 24 * 60 - 5; }

        // From separate fields. Says what is wrong, or null when it's done.
        public static string Fill(Pin p, string name, string now, string goal, string time)
        {
            int n = 0, g = 0; var t = new Pin { Kind = "countdown", Message = new Message() }; Func<string, bool> whole = s => Regex.IsMatch((s ?? "").Trim(), @"^\d{1,12}$");
            if (p.Kind == "counter" || p.Kind == "goal") { if (!whole(now)) return "The count has to be a whole number."; n = Number(now.Trim()); }
            if (p.Kind == "goal") { if (!whole(goal) || (g = Number(goal.Trim())) < 1) return "The goal has to be a whole number above 0."; }
            if (p.Kind == "countdown") { Set(t, time); if (t.Length <= 0 || t.Message.Text != "") return "Write the time as 5:00, 90s or 1h30m."; }
            if (p.Kind == "clock")
            {
                var none = ""; int at = string.IsNullOrWhiteSpace(time) ? -1 : TimeOfDay(Clean(time), out none); if (at < 0 && !string.IsNullOrWhiteSpace(time) || none != "") return "Write the time as 23:00 or 11 pm, or leave it empty."; p.At = at;
            }
            if (p.Kind == "break") { t.Kind = "countdown"; Set(t, time); if (t.Length < 60 || t.Message.Text != "") return "Write how long as 45 min or 1 h 30 min."; if (p.Length != t.Length) { p.Length = t.Length; Reset(p); } }
            if (p.Kind == "reset") { var rest = ""; var r = new Pin(); if (!ResetTime(r, Clean(time), out rest) || rest != "") return "Write the time as 15:00, 15:00 UTC or Tue 15:00 UTC."; p.At = r.At; p.Day = r.Day; p.Utc = r.Utc; }
            p.Message.Text = Clean(name); if (p.Kind == "counter" || p.Kind == "goal") p.Count = n; if (p.Kind == "goal") p.Goal = g;
            if (p.Kind == "countdown" && p.Length != t.Length) { p.Length = t.Length; Reset(p); }   // a new name leaves it running
            return null;
        }

        public static void Bump(Pin p, int by) { p.Count = (int)Math.Max(0, Math.Min((long)Most, (long)p.Count + by)); }

        // ---- Time. Only the moment it started is kept, so it goes on correctly after a restart.

        public static bool Timed(Pin p) { return p.Kind == "countdown" || p.Kind == "stopwatch"; }
        public static bool Running(Pin p) { return p.Started != null; }
        public static double Elapsed(Pin p, DateTime now) { return Math.Max(0, Math.Min(Longest, p.Before + (p.Started == null ? 0 : Math.Max(0, (now - p.Started.Value).TotalSeconds)))); }
        public static double Shown(Pin p, DateTime now) { return p.Kind == "countdown" ? Math.Max(0, p.Length - Elapsed(p, now)) : Elapsed(p, now); }
        public static void Toggle(Pin p, DateTime now)
        {
            if (p.Started != null) { p.Before = Elapsed(p, now); p.Started = null; return; }
            if (p.Kind == "countdown" && Shown(p, now) <= 0) Reset(p);   // start again after it ran out
            p.Started = now;
        }
        public static void Reset(Pin p) { p.Before = 0; p.Started = null; }
        // True once, when a countdown runs out.
        public static bool RanOut(Pin p, DateTime now) { if (p.Kind != "countdown" || p.Started == null || Shown(p, now) > 0) return false; p.Before = p.Length; p.Started = null; return true; }

        // A countdown shows 0:01 until it is really over.
        public static string Clock(double seconds, bool up = false) { int s = (int)(up ? Math.Ceiling(seconds) : seconds + 1e-6), h = s / 3600; return h > 0 ? h + ":" + (s / 60 % 60).ToString("00") + ":" + (s % 60).ToString("00") : s / 60 + ":" + (s % 60).ToString("00"); }

        // ---- When a game starts its day or week over, such as "Weekly Tue 15:00 UTC"

        static readonly string[] days = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };
        static bool ResetTime(Pin p, string text, out string before)
        {
            before = text; bool utc = false; int day = -1; var t = Regex.Replace(text, @"(?<=[\d\spm])\s*(utc|gmt)$", m => { utc = true; return ""; }, RegexOptions.IgnoreCase); string rest; int at = TimeOfDay(t, out rest); if (at < 0) return false;
            var d = Regex.Match(rest, @"^(.*?)(?:^|\s)(sun|mon|tue|wed|thu|fri|sat)(?:day|sday|nesday|rsday|urday|s|rs)?$", RegexOptions.IgnoreCase); if (d.Success) { day = Array.FindIndex(days, x => x.Equals(d.Groups[2].Value, StringComparison.OrdinalIgnoreCase)); rest = d.Groups[1].Value; }
            p.At = at; p.Day = day; p.Utc = utc; before = rest; return true;
        }
        public static string ResetTyped(Pin p) { return (p.Day < 0 ? "" : days[p.Day] + " ") + (p.At / 60).ToString("00") + ":" + (p.At % 60).ToString("00") + (p.Utc ? " UTC" : ""); }
        public static DateTime NextReset(Pin p, DateTime utc)
        {
            var here = p.Utc ? utc : utc.ToLocalTime(); var d = here.Date.AddMinutes(p.At); if (p.Day >= 0) d = d.AddDays((p.Day - (int)d.DayOfWeek + 7) % 7); if (d <= here) d = d.AddDays(p.Day >= 0 ? 7 : 1); return p.Utc ? d : d.ToUniversalTime();
        }
        public static string ResetText(Pin p, DateTime utc) { var l = NextReset(p, utc).ToLocalTime(); return (p.Day < 0 ? "Every day" : "Every " + l.ToString("dddd")) + " at " + l.ToString("t"); }

        // ---- Plans: something to do together, announced in the room

        public static bool Crossed(DateTime when, DateTime from, DateTime to) { return when > from && when <= to && (to - when).TotalMinutes < 10; }
        public static string When(DateTime utc) { var l = utc.ToLocalTime(); int n = (l.Date - DateTime.Today).Days; return (n == 0 ? "today" : n == 1 ? "tomorrow" : n > 1 && n < 7 ? l.ToString("dddd") : l.ToString("D")) + " at " + l.ToString("t"); }
        public static void Tell(Message m, string what, DateTime utc) { m.Plan = what; m.At = utc; m.Text = "Let's play! " + what + ", " + When(utc); }

        // ---- Notes

        // "#ff8fa0", "FF8FA0" or "f8a" as #FF8FA0. Null for anything else.
        public static string Color(string s)
        {
            s = (s ?? "").Trim().TrimStart('#').ToUpperInvariant(); if (Regex.IsMatch(s, @"^[0-9A-F]{3}\z")) s = string.Concat(s.Select(c => new string(c, 2))); return Regex.IsMatch(s, @"^[0-9A-F]{6}\z") ? "#" + s : null;
        }

        public static int AddLines(Pin p, string text) { int n = 0; foreach (var l in (text ?? "").Split('\n').Select(Clean)) if (l != "" && p.Items.Count < 50) { p.Items.Add(new Item { Text = l }); n++; } return n; }
        public static string Clean(string s) { s = Regex.Replace(s ?? "", @"[\s\p{Cc}]+", " ").Trim(); return s.Length > 200 ? s.Substring(0, char.IsHighSurrogate(s[199]) ? 199 : 200) : s; }
    }
}
