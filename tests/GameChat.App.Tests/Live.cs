// The real overlay window. "overlay" runs on a hidden desktop. "overlay-screen" shows one message for a moment on yours, to check transparency.
using System; using System.IO; using System.Linq; using System.Reflection; using System.Runtime.InteropServices; using System.Threading;
using Avalonia; using Avalonia.Controls; using Avalonia.Threading; using GameChat; using GameChat.Windows;
static class Live {
  [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i); [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h); [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r); struct R { public int L, T, Rt, B; }
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow(); [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h); [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr d); [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr d, int x, int y);
  [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")] static extern uint Map(uint c, uint t);
  const BindingFlags P = BindingFlags.NonPublic | BindingFlags.Instance;
  static T Get<T>(object o, string f) { return (T)o.GetType().GetField(f, P).GetValue(o); }
  static bool Until(Func<bool> f) { var end = DateTime.UtcNow.AddSeconds(6); while (DateTime.UtcNow < end) { if (Dispatcher.UIThread.Invoke(f)) return true; Thread.Sleep(30); } return false; }
  public static void Launch() { T.Check("overlay part finished", Startup.Hidden("\"" + Environment.ProcessPath + "\" overlay-hidden") == 0); }

  public static void Run(bool onScreen) {
    var platform = new WindowsPlatform(); if (onScreen && platform.Front().Fullscreen) { Console.WriteLine("SKIPPED  something fullscreen is in front"); return; }
    AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting(); ChatView.Still = true;
    var cfg = new Config { Key = "F24", Everywhere = new Spot { X = 0, Y = 0 }, FadeSeconds = 2 }; var chat = new LocalEcho(); string said = ""; var o = new Overlay(cfg, chat, new ThemeStore(Path.Combine(AppContext.BaseDirectory, "themes")), platform); o.Problem += s => said += s;
    var stop = new CancellationTokenSource();
    new Thread(() => { try { if (onScreen) Screen(o, chat, platform); else Hidden(o, chat, platform, cfg); } catch (Exception e) { T.Check("no crash", false, e.ToString()); } finally { stop.Cancel(); } }) { IsBackground = true }.Start();
    Dispatcher.UIThread.MainLoop(stop.Token); if (said != "") Console.WriteLine("note: " + said);
  }
  static IntPtr H(Overlay o) { return Dispatcher.UIThread.Invoke(() => { var h = Get<Window>(o, "window").TryGetPlatformHandle(); return h == null ? IntPtr.Zero : h.Handle; }); }
  static int Ex(IntPtr h) { return GetWindowLong(h, -20); }

  static void Hidden(Overlay o, LocalEcho chat, WindowsPlatform p, Config cfg) {
    var view = Get<ChatView>(o, "view"); var shield = Get<IntPtr>(p, "shield"); var catcher = Get<KeyCatcher>(p, "catcher"); var on = typeof(KeyCatcher).GetMethod("OnKey", P); var post = typeof(WindowsPlatform).GetMethod("Post", P);
    Action press = () => Get<Action>(p, "KeyPressed")(); Action<int> tap = vk => post.Invoke(p, new object[] { (Action)(() => { on.Invoke(catcher, new object[] { vk, Map((uint)vk, 0), true }); on.Invoke(catcher, new object[] { vk, Map((uint)vk, 0), false }); }) });
    chat.Send("hello :fire:"); T.Check("a message shows the chat", Until(() => Get<Window>(o, "window").IsVisible && view.ShownLines == 1)); var h = H(o);
    T.Check("while playing: clicks pass through, never takes focus, on top", (Ex(h) & 0x20) != 0 && (Ex(h) & 0x08000000) != 0 && (Ex(h) & 8) != 0 && (Ex(h) & 0x80000) != 0, Ex(h).ToString("X"));
    press(); T.Check("chat key opens chat and shields the mouse", Until(() => Get<bool>(o, "open") && IsWindowVisible(shield))); T.Check("game stays active: overlay still takes no focus", !Get<bool>(o, "fullBlock") && (Ex(h) & 0x08000000) != 0, Ex(h).ToString("X"));
    R r, s; GetWindowRect(h, out r); GetWindowRect(shield, out s); T.Check("chat sits where it was placed, shield covers the screen", r.L == s.L + 16 && r.T == s.T + 16 && s.Rt - s.L > 600 && s.B - s.T > 400, r.L + "," + r.T + " shield " + s.L + "," + s.T + "," + s.Rt + "," + s.B);
    foreach (var c in "HI") tap(c); T.Check("typing appears", Until(() => view.Input.Text == "hi"), Dispatcher.UIThread.Invoke(() => view.Input.Text));
    tap(0x0D); T.Check("Enter sends, closes and lifts the shield", Until(() => !Get<bool>(o, "open") && !IsWindowVisible(shield) && view.ShownLines == 2));
    press(); Until(() => Get<bool>(o, "open")); tap(0x26); T.Check("Up brings back the last message", Until(() => view.Input.Text == "hi")); tap(0x1B); T.Check("Esc closes", Until(() => !Get<bool>(o, "open") && !IsWindowVisible(shield)));
    Action<int> ctrl = vk => post.Invoke(p, new object[] { (Action)(() => { foreach (var k in new[] { 0xA2, vk }) on.Invoke(catcher, new object[] { k, Map((uint)k, 0), true }); foreach (var k in new[] { vk, 0xA2 }) on.Invoke(catcher, new object[] { k, Map((uint)k, 0), false }); }) });
    press(); Until(() => Get<bool>(o, "open")); ctrl('P'); Until(() => view.Chosen != null); ctrl('P'); T.Check("Ctrl+P twice pins the newest message", Until(() => view.ShownPins == 1 && view.Chosen == null)); ctrl('P'); Until(() => view.Chosen != null); ctrl('P'); T.Check("and again unpins it", Until(() => !view.HasPins)); tap(0x1B); Until(() => !Get<bool>(o, "open"));
    GameWindow asked = null; o.PlaceAsked += g => asked = g; press(); Until(() => Get<bool>(o, "open")); tap(0x71); T.Check("F2 closes chat and asks to place it", Until(() => asked != null && !Get<bool>(o, "open") && !IsWindowVisible(shield)));
    PlaceWindow w = null; bool? saved = null; var area = p.Front().Screen; Dispatcher.UIThread.Invoke(() => { o.Pause(true); w = new PlaceWindow(cfg, "SomeGame", new Theme(), area, true, p, ok => saved = ok); }); Until(() => w.IsVisible); Thread.Sleep(200);
    GetWindowRect(Dispatcher.UIThread.Invoke(() => w.TryGetPlatformHandle().Handle), out s); T.Check("placing covers the whole screen", s.L == area.X && s.T == area.Y && s.Rt == area.Right && s.B == area.Bottom, s.L + "," + s.T + "," + s.Rt + "," + s.B + " of " + area);
    Dispatcher.UIThread.Invoke(() => { w.View.Nudge(200, 150, false); w.View.Finish(true); }); T.Check("placing saves for that game only", saved == true && cfg.GameSpot.ContainsKey("somegame") && cfg.Everywhere.X == 0 && Until(() => !w.IsVisible));
    var want = cfg.SpotFor("SomeGame").On(area.Width, area.Height); var one = area.Width; Dispatcher.UIThread.Invoke(() => { o.Pause(false); typeof(Overlay).GetMethod("Place", P).Invoke(o, new object[] { new GameWindow { Name = "SomeGame", Screen = area }, false }); }); Thread.Sleep(150); GetWindowRect(h, out r); double sc = Dispatcher.UIThread.Invoke(() => Get<Window>(o, "window").RenderScaling); want = cfg.SpotFor("SomeGame").On(area.Width / sc, area.Height / sc);
    T.Check("chat then appears exactly where it was placed", Math.Abs(r.L - area.X - want.X * sc) <= 1 && Math.Abs(r.T - area.Y - want.Y * sc) <= 1 && Math.Abs(r.Rt - r.L - want.W * sc) <= 1 && Math.Abs(r.B - r.T - want.H * sc) <= 1, r.L + "," + r.T + "," + (r.Rt - r.L) + "x" + (r.B - r.T) + " want " + want.X + "," + want.Y + "," + want.W + "x" + want.H);
    chat.Send("bye"); Thread.Sleep(100);
    T.Check("chat hides again when messages expire", Until(() => !Get<Window>(o, "window").IsVisible));
    cfg.Block = true; press(); T.Check("block mode: chat can take focus and clicks", Until(() => Get<bool>(o, "open")) && (Ex(h) & 0x08000020) == 0, Ex(h).ToString("X")); press(); T.Check("chat key closes it again", Until(() => !Get<bool>(o, "open") && !IsWindowVisible(shield)));
  }

  static uint[] Sample(R r) { var d = GetDC(IntPtr.Zero); var v = Enumerable.Range(1, 12).Select(i => GetPixel(d, r.L + (r.Rt - r.L) * i / 13, r.T + (r.B - r.T) / 5)).ToArray(); ReleaseDC(IntPtr.Zero, d); return v; }
  static void Screen(Overlay o, LocalEcho chat, WindowsPlatform p) {
    var front = GetForegroundWindow(); chat.Send("Game chat test :wave:"); Until(() => Get<Window>(o, "window").IsVisible); Thread.Sleep(700); R r; GetWindowRect(H(o), out r); var during = Sample(r);
    T.Check("the window in front keeps focus", GetForegroundWindow() == front); T.Check("chat hides again", Until(() => !Get<Window>(o, "window").IsVisible)); Thread.Sleep(300); var after = Sample(r);
    int same = during.Zip(after, (a, b) => a == b ? 1 : 0).Sum(); T.Check("empty parts of the chat are see-through", same >= 9, same + " of 12 points; first " + during[0].ToString("X") + " vs " + after[0].ToString("X"));
  }
}
