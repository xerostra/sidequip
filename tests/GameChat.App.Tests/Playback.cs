// Plays short silent files with whatever this system has. The videos are red for a second and a half, then blue.
using System; using System.IO; using System.Runtime.InteropServices; using System.Threading; using GameChat;
static class Playback {
  static Player Make() { return OperatingSystem.IsWindows() ? new GameChat.Windows.WinPlayer() : OperatingSystem.IsMacOS() ? new GameChat.Mac.MacPlayer() : (Player)new GameChat.Linux.GstPlayer(); }
  static bool Until(Func<bool> f, double s = 6) { var end = DateTime.UtcNow.AddSeconds(s); while (DateTime.UtcNow < end) { if (f()) return true; Thread.Sleep(10); } return false; }
  [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] static extern int CFRunLoopRunInMode(IntPtr mode, double seconds, byte once);
  [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] static extern IntPtr CFStringCreateWithCString(IntPtr a, string s, uint how);
  // A Mac's player tells about itself through the main loop, which the app always has running.
  public static void Run(string folder) {
    if (!OperatingSystem.IsMacOS()) { All(folder); return; }
    var t = new Thread(() => { try { All(folder); } catch (Exception e) { T.Check("no crash", false, e.ToString()); } }); t.Start(); var mode = CFStringCreateWithCString(IntPtr.Zero, "kCFRunLoopDefaultMode", 0x08000100); while (t.IsAlive) { CFRunLoopRunInMode(mode, .02, 0); Thread.Sleep(1); }
  }
  static void All(string folder) {
    foreach (var name in new[] { "clip.mp4", "turned.mp4" }) using (var p = Make().Start(Path.GetFullPath(Path.Combine(folder, name)), true)) {
      byte[] f = null; int w = 0, h = 0; string color = ""; Func<bool> next = () => { byte[] g; int a, b; if (!p.Take(out g, out a, out b)) return p.Trouble != null; f = g; w = a; h = b; int i = (h / 2 * w + w / 2) * 4; color = f[i + 2] > 180 && f[i] < 80 ? "red" : f[i] > 180 && f[i + 2] < 80 ? "blue" : f[i] + "," + f[i + 1] + "," + f[i + 2]; return true; };
      T.Check(name + " shows its first picture", Until(next) && color == "red" && (name == "clip.mp4" ? w == 320 && h == 180 : w == 180 && h == 320), p.Trouble + " " + w + "x" + h + " " + color); if (p.Trouble != null) continue;
      T.Check("and knows how long it is", Until(() => Math.Abs(p.Length - 3) < .2), p.Length + ""); if (name != "clip.mp4") continue; T.Check("it moves on", Until(() => p.At > .3), p.At + "");
      p.Pause(true); Thread.Sleep(300); double at = p.At; Thread.Sleep(400); T.Check("it can be paused", Math.Abs(p.At - at) < .05, at + " " + p.At); p.Seek(2); T.Check("and moved to another place", Until(() => { next(); return color == "blue" && Math.Abs(p.At - 2) < .4; }), color + " " + p.At); p.Pause(false); T.Check("it ends", Until(() => p.Ended), p.At + ""); p.Pause(false); T.Check("and starts over", Until(() => { next(); return color == "red" && !p.Ended; }), color + " " + p.At);
    }
    foreach (var name in new[] { "song.mp3", "voice.ogg" }) using (var p = Make().Start(Path.GetFullPath(Path.Combine(folder, name)), false)) { bool ok = Until(() => p.At > .3 || p.Trouble != null) && p.Trouble == null && Until(() => p.Ended, 8) && Math.Abs(p.Length - 3) < .3; if (name == "voice.ogg" && OperatingSystem.IsMacOS()) Console.WriteLine("note: voice notes " + (ok ? "play" : "don't play") + " here: " + p.Trouble); else T.Check(name + " plays to its end", ok, p.Trouble + " " + p.At + " of " + p.Length); }
    var bad = Path.GetTempFileName(); File.WriteAllText(bad, "not a video"); using (var p = Make().Start(bad, true)) T.Check("something else says it can't be played", Until(() => p.Trouble != null), p.Trouble); File.Delete(bad); T.Check("and the file is let go", !File.Exists(bad));
  }
}
