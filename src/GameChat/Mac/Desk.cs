using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Avalonia;

namespace GameChat.Mac
{
    // Sound, music and how busy the Mac is. macOS lets nobody set the volume of a single program, so there is only one for everything.
    internal static unsafe class Desk
    {
        static uint Code(string four) { return (uint)(four[0] << 24 | four[1] << 16 | four[2] << 8 | four[3]); }

        // ---- Volume and microphone

        static uint Device(bool mic) { uint d = 0, n = 4; var a = new M.Address { What = Code(mic ? "dIn " : "dOut"), Side = Code("glob") }; return M.AudioObjectGetPropertyData(1, ref a, 0, IntPtr.Zero, ref n, &d) == 0 ? d : 0; }
        static M.Address At(string what, bool mic) { return new M.Address { What = Code(what), Side = Code(mic ? "inpt" : "outp") }; }
        static bool Can(uint d, string what, bool mic) { byte can; var a = At(what, mic); return M.AudioObjectHasProperty(d, ref a) != 0 && M.AudioObjectIsPropertySettable(d, ref a, out can) == 0 && can != 0; }
        static float? Level(uint d, bool mic) { float v = 0; uint n = 4; var a = At("vmvc", mic); return M.AudioObjectHasProperty(d, ref a) != 0 && M.AudioObjectGetPropertyData(d, ref a, 0, IntPtr.Zero, ref n, &v) == 0 ? v : (float?)null; }
        static void SetLevel(uint d, bool mic, float v) { var a = At("vmvc", mic); if (Can(d, "vmvc", mic)) M.AudioObjectSetPropertyData(d, ref a, 0, IntPtr.Zero, 4, &v); }
        static bool Muted(uint d, bool mic) { uint v = 0, n = 4; var a = At("mute", mic); return M.AudioObjectHasProperty(d, ref a) != 0 && M.AudioObjectGetPropertyData(d, ref a, 0, IntPtr.Zero, ref n, &v) == 0 && v != 0; }
        static void SetMuted(uint d, bool mic, bool on) { uint v = on ? 1u : 0; var a = At("mute", mic); if (Can(d, "mute", mic)) M.AudioObjectSetPropertyData(d, ref a, 0, IntPtr.Zero, 4, &v); }

        // A screen or a digital output often has no volume of its own.
        public static Sound[] Sounds() { var d = Device(false); var l = d == 0 ? null : Level(d, false); return l == null ? new Sound[0] : new[] { new Sound { Id = "", Name = "Everything", Level = l.Value, Muted = Muted(d, false), Playing = true } }; }
        public static void SetSound(string id, double level, bool muted) { var d = Device(false); if (id != "" || d == 0) return; SetLevel(d, false, (float)Math.Max(0, Math.Min(1, level))); SetMuted(d, false, muted); }

        // Many microphones can't be muted, only turned all the way down.
        static float before;
        public static bool? Mic() { var d = Device(true); if (d == 0) return null; if (Can(d, "mute", true)) return Muted(d, true); return Can(d, "vmvc", true) ? Level(d, true) < .001f : (bool?)null; }
        public static void SetMic(bool on) { var d = Device(true); if (d == 0) return; if (Can(d, "mute", true)) { SetMuted(d, true, on); return; } var l = Level(d, true); if (l == null) return; if (on) { if (l > .001f) before = l.Value; SetLevel(d, true, 0); } else if (l < .001f) SetLevel(d, true, before > .001f ? before : .75f); }

        // ---- Music. Only from players that let themselves be asked: macOS doesn't tell other programs what a browser plays.

        static readonly string[] players = { "com.spotify.client", "Spotify", "com.apple.Music", "Apple Music" }; static readonly HashSet<string> asked = new HashSet<string>();
        static bool Running(string id) { return M.Pool(() => { var s = M.Text(id); try { return M.Call(M.Call(M.Class("NSRunningApplication"), "runningApplicationsWithBundleIdentifier:", s), "count") != IntPtr.Zero; } finally { M.CFRelease(s); } }); }
        // The first time, the Mac asks whether Sidequip may do this, and waits for the answer.
        static string Tell(string id, string what) { bool first; lock (asked) first = asked.Add(id); return Tool.Run("osascript", first ? 60000 : 2000, "-e", "tell application id \"" + id + "\"" + (what.Contains('\n') ? "\n" + what + "\nend tell" : " to " + what)); }
        // Radio has no length, so the times may be missing. Whole seconds, because a Mac may write a part with a comma.
        const string Ask = "set r to (player state as text) & linefeed & (name of current track) & linefeed & (artist of current track)\ntry\nset r to r & linefeed & (player position div 1) & linefeed & (duration of current track div 1)\nend try\nreturn r";

        public static Song[] Songs()
        {
            var all = new List<Song>(); for (int i = 0; i < players.Length; i += 2) if (Running(players[i])) all.Add(Heard(players[i], players[i + 1], Tell(players[i], Ask))); return all.OrderBy(s => !s.Playing).ToArray();
        }
        public static Song Heard(string id, string name, string said)
        {
            var l = (said ?? "").Split('\n'); Func<int, string> line = i => { var t = i < l.Length ? Regex.Replace(l[i], @"[\p{Cc}\p{Cf}]+", " ").Trim() : ""; return t.Length > 120 ? t.Substring(0, 120) : t; }; double at, length; double.TryParse(line(3), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out at); double.TryParse(line(4), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out length); if (id == "com.spotify.client") length /= 1000; if (!(length >= 1 && length < 360000)) length = 0;
            return new Song { Was = at, Length = length, Id = id, Player = name, Playing = line(0) == "playing", Title = line(1), Artist = line(2) };
        }
        public static bool Media(string what, string player)
        {
            if (player == null) { var s = Songs().FirstOrDefault(); if (s == null) return false; player = s.Id; } if (!players.Contains(player) || !Running(player)) return false; return Tell(player, what == "next" ? "next track" : what == "previous" ? "previous track" : "playpause") != null;
        }

        // ---- How busy the Mac is

        static readonly object gate = new object(); static uint[] last; static double? processor; static readonly uint host = OperatingSystem.IsMacOS() ? M.mach_host_self() : 0;
        static long Number(string name) { long v = 0; var n = (UIntPtr)8; return M.sysctlbyname(name, out v, ref n, IntPtr.Zero, UIntPtr.Zero) == 0 ? v : 0; }
        // Ticks spent on programs, on the system, on nothing, and on programs that give way to others. They start over now and then.
        public static double? Busy(uint[] was, uint[] now) { if (was == null) return null; var d = new double[4]; for (int i = 0; i < 4; i++) d[i] = unchecked(now[i] - was[i]); var all = d.Sum(); return all <= 0 ? (double?)null : Math.Max(0, Math.Min(1, 1 - d[2] / all)); }
        // The way Activity Monitor counts: what programs keep, what the system keeps, and what is squeezed together.
        public static double Used(uint[] v, long page) { return ((double)v[35] - v[22] + v[3] + v[32]) * page / 1073741824; }
        public static double? Graphics(string said) { var all = Regex.Matches(said ?? "", "\"Device Utilization %\"=(\\d+)").Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToArray(); return all.Length == 0 ? (double?)null : Math.Min(1, all.Max() / 100.0); }

        public static Load Load()
        {
            var g = Graphics(Tool.Run("ioreg", 2000, "-r", "-d", "1", "-w", "0", "-c", "IOAccelerator")); lock (gate)
            {
                var l = new Load { NoFrames = true, Graphics = g, MemoryAll = Number("hw.memsize") / 1073741824.0 }; uint n = 4; var t = new uint[4]; if (M.host_statistics(host, 3, t, ref n) == 0) { processor = Busy(last, t) ?? processor; last = t; } l.Processor = processor;
                n = 38; var v = new uint[64]; if (M.host_statistics64(host, 4, v, ref n) == 0 && n >= 36) l.Memory = Used(v, Number("hw.pagesize")); return l;
            }
        }

        // ---- The rest

        public static void Chime() { Tool.Run("afplay", 4000, "/System/Library/Sounds/Glass.aiff"); }
        public static void Recycle(string file) { M.Pool(() => { var s = M.Text(file); try { return M.Yes(M.Call(M.Class("NSFileManager"), "defaultManager"), "trashItemAtURL:resultingItemURL:error:", M.Call(M.Class("NSURL"), "fileURLWithPath:", s), IntPtr.Zero, IntPtr.Zero); } finally { M.CFRelease(s); } }); }

        // The Mac's own reader of text in pictures.
        static readonly Lazy<bool> vision = new Lazy<bool>(() => { IntPtr h; return NativeLibrary.TryLoad("/System/Library/Frameworks/Vision.framework/Vision", out h) && M.Class("VNRecognizeTextRequest") != IntPtr.Zero; });
        public static string ReadText(Shot s)
        {
            if (!vision.Value) return null; var png = s.Crop(new PixelRect(0, 0, s.W, s.H), "text").Data; return M.Pool(() =>
            {
                IntPtr data; fixed (byte* p = png) data = M.Call(M.Class("NSData"), "dataWithBytes:length:", (IntPtr)p, (IntPtr)png.Length); var with = M.Call(M.Class("NSDictionary"), "dictionary");
                var ask = M.Call(M.Call(M.Class("VNRecognizeTextRequest"), "alloc"), "init"); var on = M.Call(M.Call(M.Class("VNImageRequestHandler"), "alloc"), "initWithData:options:", data, with);
                try
                {
                    M.Flag(ask, "setUsesLanguageCorrection:", false); if (!M.Yes(on, "performRequests:error:", M.Call(M.Class("NSArray"), "arrayWithObject:", ask), IntPtr.Zero)) return ""; var found = M.Call(ask, "results"); var lines = new List<string>(); if (found == IntPtr.Zero) return "";
                    for (long i = 0, n = (long)M.Call(found, "count"); i < n; i++) { var best = M.Call(M.Call(found, "objectAtIndex:", (IntPtr)i), "topCandidates:", (IntPtr)1); if ((long)M.Call(best, "count") > 0) lines.Add(M.Said(M.Call(M.Call(best, "objectAtIndex:", IntPtr.Zero), "string"))); } return string.Join("\n", lines);
                }
                finally { M.Call(on, "release"); M.Call(ask, "release"); }
            });
        }
    }
}
