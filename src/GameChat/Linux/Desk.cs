using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace GameChat.Linux
{
    // Sound, music and how busy the PC is, through what Linux desktops have in common: PulseAudio or PipeWire, and MPRIS players.
    internal static class Desk
    {
        static object At(object o, params string[] path) { foreach (var p in path) { var j = o as Json; if (j == null || !j.TryGetValue(p, out o)) return null; } return o; }
        static IEnumerable<object> Items(object o) { return o as object[] ?? new object[0]; }
        // The reader wants an object around it.
        static object Read(string s) { return string.IsNullOrWhiteSpace(s) ? null : At(MiniJson.Read("{\"all\":" + s + "}"), "all"); }

        // ---- Volume

        static readonly Dictionary<string, List<string>> streams = new Dictionary<string, List<string>>();   // one program can make several sounds
        static string Percent(double level) { return Math.Round(Math.Max(0, Math.Min(1, level)) * 100).ToString(CultureInfo.InvariantCulture) + "%"; }
        static double Level(string said) { var m = Regex.Match(said ?? "", @"(\d+)%"); return m.Success ? Math.Min(1, int.Parse(m.Groups[1].Value) / 100.0) : 1; }

        public static Sound[] Sounds(string game)
        {
            var main = Tool.Run("pactl", 2000, "get-sink-volume", "@DEFAULT_SINK@"); if (main == null) return Wired(game);
            var all = new List<Sound> { new Sound { Id = "", Name = "Everything", Level = Level(main), Muted = (Tool.Run("pactl", 2000, "get-sink-mute", "@DEFAULT_SINK@") ?? "").Contains("yes"), Playing = true } }; return all.Concat(Programs(Tool.Run("pactl", 2000, "-f", "json", "list", "sink-inputs"), game)).ToArray();
        }

        // Fedora comes without pactl, but with PipeWire's own two tools.
        static Sound[] Wired(string game)
        {
            bool off; var main = Wire("@DEFAULT_AUDIO_SINK@", out off); if (main == null) return new Sound[0];
            return new[] { new Sound { Id = "", Name = "Everything", Level = main.Value, Muted = off, Playing = true } }.Concat(Programs(FromWire(Tool.Run("pw-dump", 3000)), game)).ToArray();
        }
        // It says "Volume: 0.50 [MUTED]", and something else when there is no such thing.
        static double? Wire(string what, out bool muted) { var m = Regex.Match(Tool.Run("wpctl", 2000, "get-volume", what) ?? "", @"^Volume: (\d+(?:\.\d+)?)( \[MUTED\])?"); muted = m.Groups[2].Success; return m.Success ? Math.Min(1, double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)) : (double?)null; }
        // The same list as pactl gives. Volumes are kept as the third power of what sliders show.
        public static object[] FromWire(string dump)
        {
            return Items(Read(dump)).Where(o => At(o, "info", "props", "media.class") as string == "Stream/Output/Audio").Select(o =>
            {
                var p = Items(At(o, "info", "params", "Props")).FirstOrDefault(x => At(x, "channelVolumes") != null); var v = Items(At(p, "channelVolumes")).Select(x => Convert.ToDouble(x, CultureInfo.InvariantCulture)).DefaultIfEmpty(1).Max();
                return (object)new Json { { "index", "wire" + At(o, "id") }, { "properties", At(o, "info", "props") }, { "mute", At(p, "mute") }, { "corked", At(o, "info", "state") as string != "running" }, { "volume", new Json { { "all", new Json { { "value_percent", Percent(Math.Cbrt(v)) } } } } } };
            }).ToArray();
        }

        public static Sound[] Programs(string list, string game) { return Programs(Items(Read(list)).ToArray(), game); }
        static Sound[] Programs(object[] list, string game)
        {
            var found = new List<Sound>(); lock (streams)
            {
                streams.Clear(); foreach (var i in list)
                {
                    var name = At(i, "properties", "application.name") as string ?? ""; var program = At(i, "properties", "application.process.binary") as string ?? ""; if (program == "Timpa" || name == "Timpa" || program == "Sidequip" || name == "Sidequip" || program == "GameChat" || name == "GameChat") continue;
                    var id = name == "" ? program : name; if (id == "") id = At(i, "properties", "media.name") as string ?? "Something"; List<string> l; if (streams.TryGetValue(id, out l)) { l.Add(At(i, "index") + ""); continue; } streams[id] = new List<string> { At(i, "index") + "" };
                    var volume = At(i, "volume") as Json; var first = volume == null ? null : volume.Values.FirstOrDefault(); Func<string, bool> same = n => game != "" && string.Equals(Regex.Replace(n, @"\.exe$", "", RegexOptions.IgnoreCase), game, StringComparison.OrdinalIgnoreCase); bool mine = same(name) || same(program);
                    found.Add(new Sound { Id = id, Name = mine ? "This game" : Regex.Replace(id, @"\.exe$", "", RegexOptions.IgnoreCase), Game = mine, Level = Level(At(first, "value_percent") as string), Muted = At(i, "mute") is bool && (bool)At(i, "mute"), Playing = !(At(i, "corked") is bool && (bool)At(i, "corked")) });
                }
            }
            return found.OrderBy(s => !s.Game).ThenBy(s => !s.Playing).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public static void SetSound(string id, double level, bool muted)
        {
            if (id == "") { if (Tool.Run("pactl", 2000, "set-sink-volume", "@DEFAULT_SINK@", Percent(level)) == null) { SetWire("@DEFAULT_AUDIO_SINK@", level, muted); return; } Tool.Run("pactl", 2000, "set-sink-mute", "@DEFAULT_SINK@", muted ? "1" : "0"); return; }
            string[] which; lock (streams) { List<string> l; if (!streams.TryGetValue(id, out l)) return; which = l.ToArray(); } foreach (var n in which) { if (n.StartsWith("wire")) { SetWire(n.Substring(4), level, muted); continue; } Tool.Run("pactl", 2000, "set-sink-input-volume", n, Percent(level)); Tool.Run("pactl", 2000, "set-sink-input-mute", n, muted ? "1" : "0"); }
        }

        static void SetWire(string what, double level, bool muted) { Tool.Run("wpctl", 2000, "set-volume", what, Percent(level)); Tool.Run("wpctl", 2000, "set-mute", what, muted ? "1" : "0"); }

        public static bool? Mic() { var s = Tool.Run("pactl", 2000, "get-source-mute", "@DEFAULT_SOURCE@"); if (s == null) { bool off; return Wire("@DEFAULT_AUDIO_SOURCE@", out off) == null ? (bool?)null : off; } var from = s == null ? null : Tool.Run("pactl", 2000, "get-default-source"); return s == null || (from ?? "").Trim().EndsWith(".monitor") /* that one hears the speakers */ ? (bool?)null : s.Contains("yes"); }
        public static void SetMic(bool muted) { if (Tool.Run("pactl", 2000, "set-source-mute", "@DEFAULT_SOURCE@", muted ? "1" : "0") == null) Tool.Run("wpctl", 2000, "set-mute", "@DEFAULT_AUDIO_SOURCE@", muted ? "1" : "0"); }

        // ---- Music, from any player or browser that shows its songs on the desktop

        const string prefix = "org.mpris.MediaPlayer2.", path = "/org/mpris/MediaPlayer2";
        static object Call(params string[] what) { var said = Read(Tool.Run("busctl", 2000, new[] { "--user", "--json=short", "--timeout=1", "call" }.Concat(what).ToArray())); return Items(At(said, "data")).FirstOrDefault(); }

        public static Song[] Songs()
        {
            var ids = Items(Call("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "ListNames")).OfType<string>().Where(n => n.StartsWith(prefix)).OrderBy(n => n, StringComparer.Ordinal).Take(8).ToArray(); var all = new List<Song>();
            foreach (var id in ids)
            {
                var o = Call(id, path, "org.freedesktop.DBus.Properties", "GetAll", "s", "org.mpris.MediaPlayer2.Player"); if (o == null) continue; Func<object, string> tidy = s => { var t = Regex.Replace(s as string ?? "", @"[\p{Cc}\p{Cf}]+", " ").Trim(); return t.Length > 120 ? t.Substring(0, 120) : t; };
                Func<object, double> number = v => v is int ? (int)v : v is double ? (double)v : 0; double length = number(At(o, "Metadata", "data", "mpris:length", "data")) / 1e6, rate = number(At(o, "Rate", "data")); if (length < 1 || length > 360000 || At(o, "Position", "data") == null) length = 0;
                all.Add(new Song { Length = length, Was = number(At(o, "Position", "data")) / 1e6, Rate = rate > 0 && rate <= 16 ? rate : 1, Id = id, Player = Song.Named(Regex.Replace(id.Substring(prefix.Length), @"\.instance.*$", "")), Playing = At(o, "PlaybackStatus", "data") as string == "Playing", Title = tidy(At(o, "Metadata", "data", "xesam:title", "data")), Artist = tidy(string.Join(", ", Items(At(o, "Metadata", "data", "xesam:artist", "data")).OfType<string>())) });
            }
            return all.OrderBy(s => !s.Playing).ToArray();
        }

        public static bool Media(string what, string player)
        {
            if (player == null) { var s = Songs().FirstOrDefault(); if (s == null) return false; player = s.Id; } if (!player.StartsWith(prefix)) return false;
            if (what != "playpause") { var o = Call(player, path, "org.freedesktop.DBus.Properties", "GetAll", "s", "org.mpris.MediaPlayer2.Player"); var can = At(o, what == "next" ? "CanGoNext" : "CanGoPrevious", "data"); if (can is bool && !(bool)can) return false; }
            return Tool.Run("busctl", 2000, "--user", "--timeout=1", "call", player, path, "org.mpris.MediaPlayer2.Player", what == "next" ? "Next" : what == "previous" ? "Previous" : "PlayPause") != null;
        }

        // ---- How busy the PC is

        [DllImport("libnvidia-ml.so.1")] static extern int nvmlInit_v2();
        [DllImport("libnvidia-ml.so.1")] static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr device);
        [DllImport("libnvidia-ml.so.1")] static extern int nvmlDeviceGetUtilizationRates(IntPtr device, uint[] both);
        static readonly object gate = new object(); static IntPtr nvidia; static bool asked; static long idle0, all0; static double? processor;

        public static Load Load()
        {
            lock (gate)
            {
                var l = new Load { NoFrames = true };
                var n = File.ReadLines("/proc/stat").First().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Skip(1).Take(8).Select(long.Parse).ToArray(); long idle = n[3] + n[4], all = n.Sum(); if (all0 != 0 && all > all0) processor = Math.Max(0, Math.Min(1, 1 - (double)(idle - idle0) / (all - all0))); idle0 = idle; all0 = all; l.Processor = processor;
                double total = 0, free = 0; foreach (var line in File.ReadLines("/proc/meminfo").Take(5)) { if (line.StartsWith("MemTotal:")) total = Kb(line); if (line.StartsWith("MemAvailable:")) free = Kb(line); } l.MemoryAll = total; l.Memory = total - free; l.Graphics = Graphics(); return l;
            }
        }
        static double Kb(string line) { return double.Parse(Regex.Match(line, @"\d+").Value, CultureInfo.InvariantCulture) / 1048576; }
        static double? Graphics()
        {
            if (!asked) { asked = true; try { IntPtr h; if (nvmlInit_v2() == 0 && nvmlDeviceGetHandleByIndex_v2(0, out h) == 0) nvidia = h; } catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { } }
            if (nvidia != IntPtr.Zero) { var r = new uint[2]; if (nvmlDeviceGetUtilizationRates(nvidia, r) == 0) return r[0] / 100.0; }
            try { var most = Directory.GetDirectories("/sys/class/drm", "card?").Select(c => c + "/device/gpu_busy_percent").Where(File.Exists).Select(f => int.Parse(File.ReadAllText(f).Trim())).DefaultIfEmpty(-1).Max(); return most < 0 ? (double?)null : most / 100.0; } catch (Exception) { return null; }
        }

        // ---- The rest

        public static void Chime()
        {
            if (Tool.Run("canberra-gtk-play", 4000, "-i", "message-new-instant") != null) return;
            var f = new[] { "message-new-instant", "message", "complete", "bell" }.Select(n => "/usr/share/sounds/freedesktop/stereo/" + n + ".oga").FirstOrDefault(File.Exists); if (f != null && Tool.Run("pw-play", 4000, f) == null) Tool.Run("paplay", 4000, f);
        }

        // The trash can, as every Linux desktop keeps it. If that can't be done, the file stays where it is.
        public static void Recycle(string file)
        {
            if (!File.Exists(file) || Tool.Run("gio", 5000, "trash", "--", file) != null) return;
            var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME"); if (string.IsNullOrEmpty(data)) data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share"); var files = Path.Combine(data, "Trash/files"); var info = Path.Combine(data, "Trash/info");
            try
            {
                Directory.CreateDirectory(files); Directory.CreateDirectory(info); var name = Path.GetFileName(file); for (int i = 2; File.Exists(Path.Combine(files, name)) || File.Exists(Path.Combine(info, name + ".trashinfo")); i++) name = Path.GetFileNameWithoutExtension(file) + " " + i + Path.GetExtension(file);
                File.WriteAllText(Path.Combine(info, name + ".trashinfo"), "[Trash Info]\nPath=" + string.Join("/", Path.GetFullPath(file).Split('/').Select(Uri.EscapeDataString)) + "\nDeletionDate=" + DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + "\n"); File.Move(file, Path.Combine(files, name));
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // Tesseract, when it is installed. Otherwise coordinates still go along as a picture.
        public static string ReadText(Shot s) { return Tool.Run("tesseract", 5000, s.Crop(new Avalonia.PixelRect(0, 0, s.W, s.H), "text").Data, "stdin", "stdout", "--psm", "6"); }
    }
}
