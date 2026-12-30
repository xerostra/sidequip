// Starts the real app on a hidden Windows desktop: nothing appears on yours. Usage: Startup.exe <GameChat.exe>
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Runtime.InteropServices; using System.Text; using System.Threading;
static class Startup {
  delegate bool Each(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct SI { public int cb; public string r, desktop, title; public int x, y, xs, ys, xc, yc, fill, flags; public short show, r2; public IntPtr r3, i, o, e; }
  [StructLayout(LayoutKind.Sequential)] struct PI { public IntPtr p, t; public int pid, tid; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktop(string n, IntPtr d, IntPtr m, int f, uint access, IntPtr s);
  [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr d);
  [DllImport("user32.dll")] static extern bool EnumDesktopWindows(IntPtr d, Each e, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcess(string a, StringBuilder c, IntPtr pa, IntPtr ta, bool inh, uint f, IntPtr env, string dir, ref SI si, out PI pi);
  static IntPtr desk; const string Name = "GameChatTest"; static int fails;
  static void Check(string n, bool ok, string got) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + n + (ok ? "" : "   got: " + got)); if (!ok) fails++; }
  static Process Run(string exe, string ini) { var si = new SI { desktop = Name }; si.cb = Marshal.SizeOf(typeof(SI)); PI pi; if (!CreateProcess(null, new StringBuilder("\"" + exe + "\" \"" + ini + "\""), IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, null, ref si, out pi)) throw new System.ComponentModel.Win32Exception(); return Process.GetProcessById(pi.pid); }
  static IntPtr Window(out string all) { IntPtr found = IntPtr.Zero; var s = new StringBuilder(); EnumDesktopWindows(desk, (h, l) => { if (IsWindowVisible(h)) { var t = new StringBuilder(200); GetWindowText(h, t, 200); s.Append("[" + t + "]"); if (t.ToString() == "Game chat") found = h; } return true; }, IntPtr.Zero); all = s.ToString(); return found; }
  static bool Until(Func<bool> f) { var end = DateTime.UtcNow.AddSeconds(10); while (DateTime.UtcNow < end) { if (f()) return true; Thread.Sleep(50); } return false; }
  static int Main(string[] a) {
    desk = CreateDesktop(Name, IntPtr.Zero, IntPtr.Zero, 0, 0x1FF, IntPtr.Zero); if (desk == IntPtr.Zero) { Console.WriteLine("FAIL  no hidden desktop"); return 1; }
    var ini = Path.Combine(Path.GetTempPath(), "gamechat-start-" + Guid.NewGuid().ToString("N") + ".ini"); File.WriteAllText(ini, "service=local\nkey=F8\n"); Process p = null; string all = "";
    try {
      p = Run(a[0], ini); Thread.Sleep(2500); Check("app starts and keeps running", !p.HasExited, "exited");
      var second = Run(a[0], ini); Check("starting it twice opens the running one", Until(() => Window(out all) != IntPtr.Zero) && second.WaitForExit(5000) && !p.HasExited, all);
      var w = Window(out all); PostMessage(w, 0x10, IntPtr.Zero, IntPtr.Zero); Check("closing the window keeps chat running", Until(() => Window(out all) == IntPtr.Zero) && !p.WaitForExit(700), all);
      Run(a[0], ini).WaitForExit(5000); Check("window opens again", Until(() => Window(out all) != IntPtr.Zero), all);
    } catch (Exception e) { Console.WriteLine("FAIL  " + e); fails++; } finally { if (p != null && !p.HasExited) { p.Kill(); p.WaitForExit(); } File.Delete(ini); CloseDesktop(desk); }
    Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED"); return fails;
  }
}
