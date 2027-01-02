// A built version updates itself to the next one, by a click, on a screen nobody sees. check-update.ps1 builds both and starts this.
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.IO.Compression; using System.Linq; using System.Net; using System.Runtime.InteropServices; using System.Security.Cryptography; using System.Text; using System.Threading; using Avalonia; using GameChat; using GameChat.Linux;
static unsafe class UpdateLive {
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l); [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h); [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out R r); struct R { public int L, T, Right, B; }
  static readonly bool windows = OperatingSystem.IsWindows(); static IntPtr x; static bool Until(Func<bool> f, int seconds) { var end = DateTime.UtcNow.AddSeconds(seconds); while (DateTime.UtcNow < end) { if (f()) return true; Thread.Sleep(100); } return false; }
  static X.Attributes at; static IntPtr Window() { if (windows) return Startup.Win(); ulong r, q; ulong* c; uint n; var root = X.XDefaultRootWindow(x); X.XQueryTree(x, root, out r, out q, out c, out n); ulong found = 0; for (uint i = 0; i < n; i++) { X.Attributes a; if (X.XGetWindowAttributes(x, c[i], out a) != 0 && a.MapState == 2 && a.Width > 600) { found = c[i]; at = a; } } X.XFree((IntPtr)c); return (IntPtr)(long)found; }
  // The Update button, at the right end of the line at the top.
  static void Click() {
    var w = Window(); if (windows) { R r; GetClientRect(w, out r); double k = GetDpiForWindow(w) / 96.0; var l = (IntPtr)((int)(31 * k) << 16 | (int)(r.Right - 55 * k)); PostMessage(w, 0x200, IntPtr.Zero, l); Thread.Sleep(200); PostMessage(w, 0x201, (IntPtr)1, l); Thread.Sleep(60); PostMessage(w, 0x202, IntPtr.Zero, l); return; }
    foreach (var d in new[] { new PixelPoint(-9000, -9000), new PixelPoint(at.X + at.Width - 55, at.Y + 31) }) { X.XTestFakeRelativeMotionEvent(x, d.X, d.Y, 0); X.XSync(x, 0); Thread.Sleep(200); } X.XTestFakeButtonEvent(x, 1, 1, 0); X.XSync(x, 0); Thread.Sleep(60); X.XTestFakeButtonEvent(x, 1, 0, 0); X.XSync(x, 0);
  }
  static string Hash(string f) { using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant(); }
  static Process[] From(string exe) { return Process.GetProcessesByName("Timpa").Where(p => { try { return p.MainModule.FileName == exe; } catch (Exception) { return false; } }).ToArray(); }

  // old and next: folders made by release.ps1. key: what they are signed with.
  public static void Run(string old, string next, string key, string word, int port) {
    string file = windows ? "Timpa-windows.zip" : "Timpa-linux.tar.gz", program = Updates.Program, url = "http://127.0.0.1:" + port; var temp = Path.Combine(Path.GetTempPath(), "timpa-update-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(temp);
    string from = next; int lists = 0, packs = 0; var l = new HttpListener(); l.Prefixes.Add(url + "/"); l.Start();
    new Thread(() => { while (l.IsListening) try { var c = l.GetContext(); var n = Path.GetFileName(c.Request.Url.AbsolutePath); var b = n == "releases" ? Encoding.UTF8.GetBytes("[{\"tag_name\":\"v0.0.2\",\"draft\":false,\"prerelease\":true,\"assets\":[" + string.Join(",", new[] { file, Updater.List }.Select(f => "{\"name\":\"" + f + "\",\"browser_download_url\":\"" + url + "/get/" + f + "\"}")) + "]}]") : File.ReadAllBytes(Path.Combine(from, n)); c.Response.ContentLength64 = b.Length; c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close(); if (n == Updater.List) lists++; if (n == file) packs++; } catch (Exception) { } }) { IsBackground = true }.Start();
    if (windows) Startup.Open(); else { for (int i = 0; i < 100 && (x = X.XOpenDisplay(null)) == IntPtr.Zero; i++) Thread.Sleep(100); if (x == IntPtr.Zero) throw new Exception("no screen to test on"); }
    try {
      // One that stops as soon as it starts, properly signed.
      var bad = Path.Combine(temp, "bad"); var top = Path.Combine(temp, "pack", "Timpa"); Directory.CreateDirectory(bad); Directory.CreateDirectory(top); File.Copy(windows ? Path.Combine(Environment.SystemDirectory, "where.exe") : "/bin/false", Path.Combine(top, program)); var pack = Path.Combine(bad, file);
      if (windows) ZipFile.CreateFromDirectory(Path.GetDirectoryName(top), pack); else using (var z = new GZipStream(File.Create(pack), CompressionLevel.Fastest)) System.Formats.Tar.TarFile.CreateFromDirectory(Path.GetDirectoryName(top), z, false);
      using (var k = ECDsa.Create()) { k.ImportFromEncryptedPem(File.ReadAllText(key), word); File.WriteAllText(Path.Combine(bad, Updater.List), Updater.Sign("0.0.2\n" + file + " " + new FileInfo(pack).Length + " " + Hash(pack) + "\n", k)); }
      foreach (var broken in new[] { true, false }) {
        from = broken ? bad : next; lists = packs = 0; var app = Path.Combine(temp, broken ? "a" : "b"); Directory.CreateDirectory(app); if (windows) ZipFile.ExtractToDirectory(Path.Combine(old, file), app); else using (var z = new GZipStream(File.OpenRead(Path.Combine(old, file)), CompressionMode.Decompress)) System.Formats.Tar.TarFile.ExtractToDirectory(z, app, false);
        var exe = Path.Combine(app, "Timpa", program); var data = Path.Combine(app, "data"); Directory.CreateDirectory(data); File.WriteAllText(Path.Combine(data, "chat.ini"), "service=local\nkey=F8\nfadeSeconds=17\n"); File.WriteAllText(Path.Combine(app, "Timpa", "mine.txt"), "mine"); var was = Hash(exe); Process p = null;
        try {
          if (windows) p = Startup.Start(exe, data); else { var i = new ProcessStartInfo(exe); i.ArgumentList.Add("--data"); i.ArgumentList.Add(data); p = Process.Start(i); } var h = p.Handle;
          T.Check((broken ? "broken next version: " : "good next version: ") + "the old one starts and finds it", Until(() => Window() != IntPtr.Zero, 15) && Until(() => lists > 0, 25)); Thread.Sleep(1500); T.Check("nothing is fetched before you click", packs == 0 && !Directory.Exists(Path.Combine(app, "Timpa", Updater.Work))); Click(); T.Check("a click fetches it", Until(() => packs > 0, 10));
          if (broken) { T.Check("the old one is put back and keeps running", Until(() => Directory.Exists(Path.Combine(app, "Timpa", Updater.Work, "old")) && Directory.GetFiles(Path.Combine(app, "Timpa", Updater.Work, "old")).Length == 0 && Hash(exe) == was, 20) && !p.WaitForExit(1500)); continue; }
          T.Check("the old one closes by itself", p.WaitForExit(30000) && p.ExitCode == 0); T.Check("the new one is in its place and running", Hash(exe) != was && Until(() => From(exe).Length == 1, 10), From(exe).Length + ""); T.Check("with its window", Until(() => Window() != IntPtr.Zero, 15));
          T.Check("nothing is left behind", Until(() => !Directory.Exists(Path.Combine(app, "Timpa", Updater.Work)), 20)); T.Check("settings and files of yours are still there", File.ReadAllText(Path.Combine(data, "chat.ini")).Contains("17") && File.Exists(Path.Combine(app, "Timpa", "mine.txt"))); if (windows) T.Check("it knows its own number", FileVersionInfo.GetVersionInfo(exe).ProductVersion.StartsWith("0.0.2"), FileVersionInfo.GetVersionInfo(exe).ProductVersion);
        } finally { foreach (var q in From(exe)) { q.Kill(); q.WaitForExit(); } }
      }
    } finally { l.Stop(); Thread.Sleep(300); try { Directory.Delete(temp, true); } catch (Exception e) { Console.WriteLine("note: " + e.Message); } if (windows) Startup.Shut(); }
  }
}
