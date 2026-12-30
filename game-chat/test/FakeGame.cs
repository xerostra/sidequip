// Fullscreen stand-in for a game: records what input reaches it while driving the overlay.
using System; using System.Collections.Generic; using System.Diagnostics; using System.Drawing; using System.Runtime.InteropServices; using System.Threading; using System.Windows.Forms;
class FakeGame : Form {
  [StructLayout(LayoutKind.Sequential)] struct RID { public ushort page, usage; public uint flags; public IntPtr h; }
  [StructLayout(LayoutKind.Sequential)] struct KI { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Sequential)] struct MI { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Explicit)] struct U { [FieldOffset(0)] public MI m; [FieldOffset(0)] public KI k; }
  [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public U u; }
  [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(RID[] r, uint n, uint s);
  [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] i, int s);
  [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h, uint cmd, byte[] d, ref uint size, uint hdr);
  [DllImport("user32.dll")] static extern uint MapVirtualKey(uint c, uint t);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  int key, keyUp, rawK, rawM, click, lost; IntPtr me; static bool active; static int fails; static uint overlayPid; static string shot;
  FakeGame() { FormBorderStyle = FormBorderStyle.None; Bounds = Screen.PrimaryScreen.Bounds; StartPosition = FormStartPosition.Manual; BackColor = Color.FromArgb(40, 70, 60); Text = "FakeGame"; Controls.Add(new Label { Text = "GameChat automatic test - closes by itself in about 10 seconds", ForeColor = Color.White, Font = new Font("Segoe UI", 22), AutoSize = true, Location = new Point(40, 40) }); }
  protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); me = Handle;
    RegisterRawInputDevices(new[] { new RID { page = 1, usage = 6, h = Handle }, new RID { page = 1, usage = 2, h = Handle } }, 2, (uint)Marshal.SizeOf(typeof(RID))); }
  protected override void OnShown(EventArgs e) { base.OnShown(e); var t = new Thread(Drive); t.IsBackground = true; t.Start(); }
  protected override void WndProc(ref Message m) { if (m.Msg == 0x100) key++; if (m.Msg == 0x101) keyUp++; if (m.Msg == 0x8) lost++; if (m.Msg == 0xFF) { uint n = 24; var b = new byte[24]; GetRawInputData(m.LParam, 0x10000005, b, ref n, 24); if (BitConverter.ToInt32(b, 0) == 1) rawK++; else rawM++; } if (m.Msg == 0x201) click++; base.WndProc(ref m); }
  static uint FgPid() { uint p; GetWindowThreadProcessId(GetForegroundWindow(), out p); return p; }
  static void Guard() { uint p = FgPid(); if (p != overlayPid && p != Process.GetCurrentProcess().Id) { Console.WriteLine("ABORT: another window took focus, stopped sending keys"); Environment.Exit(2); } }
  static void K(ushort vk, bool up) { Guard(); SendInput(1, new[] { new INPUT { type = 1, u = new U { k = new KI { vk = vk, scan = (ushort)MapVirtualKey(vk, 0), flags = up ? 2u : 0u } } } }, Marshal.SizeOf(typeof(INPUT))); Thread.Sleep(40); }
  static void Tap(ushort vk) { K(vk, false); K(vk, true); }
  static void ClickMouse() { Guard(); foreach (uint f in new uint[] { 2, 4 }) { SendInput(1, new[] { new INPUT { type = 0, u = new U { m = new MI { flags = f } } } }, Marshal.SizeOf(typeof(INPUT))); Thread.Sleep(40); } }
  void Check(string n, bool ok) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + n + "   [keys=" + key + " keyups=" + keyUp + " rawkeys=" + rawK + " rawmouse=" + rawM + " clicks=" + click + " focuslost=" + lost + "]"); if (!ok) fails++; }
  void Zero() { Thread.Sleep(250); key = keyUp = rawK = rawM = click = lost = 0; }
  static void Shot(string n) { var b = Screen.PrimaryScreen.Bounds; using (var i = new Bitmap(700, 480)) { using (var g = Graphics.FromImage(i)) g.CopyFromScreen(0, b.Height - 640, 0, 0, i.Size); i.Save(shot + n + ".png"); } }
  void Drive() {
    Thread.Sleep(500);
    SendInput(1, new[] { new INPUT { type = 1, u = new U { k = new KI { vk = 0xE8, flags = 2 } } } }, Marshal.SizeOf(typeof(INPUT)));
    Invoke(new Action(() => { SetForegroundWindow(me); Activate(); Cursor.Position = new Point(Width / 2, Height / 2); }));
    Thread.Sleep(900);
    if (GetForegroundWindow() != me) { Console.WriteLine("ABORT: could not bring the test window to front"); Environment.Exit(2); }
    Zero(); Tap(0x57); ClickMouse(); Thread.Sleep(150); Check("baseline: game receives keys, raw input and click", key == 1 && rawK == 2 && rawM > 0 && click == 1);
    Zero(); K(0x57, false); Tap(0xC0); Thread.Sleep(500);
    if (active) Check("chat opens, game stays active and never loses focus", GetForegroundWindow() == me && lost == 0); else Check("chat opens and takes focus", FgPid() == overlayPid);
    Check("  game got no keydown for the chat key", key == 1);
    int ups = keyUp; K(0x57, true); Thread.Sleep(100); if (active) Check("  W held before opening is released in the game", keyUp > ups);
    Zero(); foreach (char c in "HELLO WASD") Tap((ushort)c); ClickMouse(); Thread.Sleep(200);
    foreach (char c in " AFTER") Tap((ushort)c); Tap(8); K(0xA0, false); Tap(0x31); K(0xA0, true); Tap(0x25); Tap(0x58); Thread.Sleep(200);
    Check("typing and clicking: no keys or normal clicks reach game", key == 0 && keyUp == 0 && rawK == 0 && click == 0); Shot("open");
    K(0x44, false); Tap(0x0D); K(0x44, true); Thread.Sleep(400); Check("Enter sends, game in front, no leftover keys", GetForegroundWindow() == me && key == 0 && (!active || keyUp == 0 && rawK == 0)); Shot("sent");
    Zero(); Tap(0x57); ClickMouse(); Thread.Sleep(150); Check("game input works again", key == 1 && rawK == 2 && click == 1);
    Zero(); Tap(0xC0); Thread.Sleep(400); Tap(0x41); Tap(0x1B); Thread.Sleep(400); Check("Esc cancels, Esc not seen by game", GetForegroundWindow() == me && key == 0);
    Zero(); Tap(0xC0); Thread.Sleep(400); Tap(0x41); Tap(0xC0); Thread.Sleep(400); bool quiet = key == 0; Tap(0x57); Thread.Sleep(100); Check("chat key also closes", quiet && GetForegroundWindow() == me && key == 1);
    Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED"); Environment.Exit(fails == 0 ? 0 : 1);
  }
  [STAThread] static void Main(string[] a) { overlayPid = uint.Parse(a[0]); shot = a[1]; active = a[2] == "active"; Application.Run(new FakeGame()); }
}
