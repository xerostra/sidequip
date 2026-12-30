// The real overlay window. "overlay" runs on a hidden desktop. "overlay-screen" shows one message for a moment on yours, to check transparency.
using System; using System.IO; using System.Linq; using System.Reflection; using System.Runtime.InteropServices; using System.Threading;
using Avalonia; using Avalonia.Controls; using Avalonia.Threading; using GameChat; using GameChat.Windows;
static class Live {
  [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i); [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h); [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r); struct R { public int L, T, Rt, B; }
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow(); [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h); [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr d); [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr d, int x, int y);
  [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")] static extern uint Map(uint c, uint t);
  static readonly string Pins = Path.Combine(Path.GetTempPath(), "gamechat-pins-" + Guid.NewGuid().ToString("N"));
  struct PT { public int X, Y; } [DllImport("user32.dll")] static extern bool GetCursorPos(out PT p);
  const BindingFlags P = BindingFlags.NonPublic | BindingFlags.Instance;
  static T Get<T>(object o, string f) { return (T)o.GetType().GetField(f, P).GetValue(o); }
  static bool Until(Func<bool> f) { var end = DateTime.UtcNow.AddSeconds(6); while (DateTime.UtcNow < end) { if (Dispatcher.UIThread.Invoke(f)) return true; Thread.Sleep(30); } return false; }
  public static void Launch() { T.Check("overlay part finished", Startup.Hidden("\"" + Environment.ProcessPath + "\" overlay-hidden") == 0); }

  public static void Run(bool onScreen) {
    var platform = new WindowsPlatform(); if (onScreen && platform.Front().Fullscreen) { Console.WriteLine("SKIPPED  something fullscreen is in front"); return; }
    AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting(); ChatView.Still = true;
    var cfg = new Config { Key = "F24", Everywhere = new Spot { X = 0, Y = 0 }, FadeSeconds = 2 }; var chat = new LocalEcho(); string said = ""; var o = new Overlay(cfg, chat, new ThemeStore(Path.Combine(AppContext.BaseDirectory, "themes")), platform, new PinStore(Pins)); o.Problem += s => said += s;
    var stop = new CancellationTokenSource();
    new Thread(() => { try { if (onScreen) Screen(o, chat, platform); else Hidden(o, chat, platform, cfg); } catch (Exception e) { T.Check("no crash", false, e.ToString()); } finally { if (Directory.Exists(Pins)) Directory.Delete(Pins, true); stop.Cancel(); } }) { IsBackground = true }.Start();
    Dispatcher.UIThread.MainLoop(stop.Token); if (said != "") Console.WriteLine("note: " + said);
  }
  static IntPtr H(Overlay o) { return Dispatcher.UIThread.Invoke(() => { var h = Get<Window>(o, "window").TryGetPlatformHandle(); return h == null ? IntPtr.Zero : h.Handle; }); }
  static int Ex(IntPtr h) { return GetWindowLong(h, -20); }

  static void Hidden(Overlay o, LocalEcho chat, WindowsPlatform p, Config cfg) {
    var view = Get<ChatView>(o, "view"); var shield = Get<IntPtr>(p, "shield"); var catcher = Get<KeyCatcher>(p, "catcher"); var on = typeof(KeyCatcher).GetMethod("OnKey", P); var post = typeof(WindowsPlatform).GetMethod("Post", P);
    Action press = () => Get<Action>(p, "KeyPressed")(); Action<int> tap = vk => post.Invoke(p, new object[] { (Action)(() => { on.Invoke(catcher, new object[] { vk, Map((uint)vk, 0), true }); on.Invoke(catcher, new object[] { vk, Map((uint)vk, 0), false }); }) });
    chat.Send("hello :fire:"); T.Check("a message shows the chat", Until(() => Get<Window>(o, "window").IsVisible && view.ShownLines == 1)); var h = H(o);
    T.Check("while playing: clicks pass through, never takes focus, on top", (Ex(h) & 0x20) != 0 && (Ex(h) & 0x08000000) != 0 && (Ex(h) & 8) != 0 && (Ex(h) & 0x80000) != 0, Ex(h).ToString("X"));
    press(); T.Check("chat key opens chat with its own pointer", Until(() => Get<bool>(o, "open") && Get<GameChat.Pointer>(o, "pointer").IsVisible && Get<bool>(o, "mouse"))); T.Check("game stays active: overlay still takes no focus", !Get<bool>(o, "fullBlock") && (Ex(h) & 0x08000000) != 0, Ex(h).ToString("X"));
    R r, s; GetWindowRect(h, out r); var ar = p.Front().Screen; s = new R { L = ar.X, T = ar.Y, Rt = ar.Right, B = ar.Bottom }; T.Check("chat sits where it was placed", r.L == s.L + 16 && r.T == s.T + 16 && s.Rt - s.L > 600 && s.B - s.T > 400, r.L + "," + r.T + " shield " + s.L + "," + s.T + "," + s.Rt + "," + s.B);
    foreach (var c in "HI") tap(c); T.Check("typing appears", Until(() => view.Input.Text == "hi"), Dispatcher.UIThread.Invoke(() => view.Input.Text));
    tap(0x0D); T.Check("Enter sends, closes and gives the mouse back", Until(() => !Get<bool>(o, "open") && !Get<GameChat.Pointer>(o, "pointer").IsVisible && view.ShownLines == 2));
    press(); Until(() => Get<bool>(o, "open")); tap(0x26); T.Check("Up brings back the last message", Until(() => view.Input.Text == "hi")); tap(0x1B); T.Check("Esc closes", Until(() => !Get<bool>(o, "open") && !IsWindowVisible(shield)));
    Action<int> ctrl = vk => post.Invoke(p, new object[] { (Action)(() => { foreach (var k in new[] { 0xA2, vk }) on.Invoke(catcher, new object[] { k, Map((uint)k, 0), true }); foreach (var k in new[] { vk, 0xA2 }) on.Invoke(catcher, new object[] { k, Map((uint)k, 0), false }); }) });
    var mc = Get<MouseCatcher>(p, "mouse"); var om = typeof(MouseCatcher).GetMethod("OnMouse", P); bool hid = false; Action<int, int, int> mouse = (m, dx, dy) => { var done = new ManualResetEventSlim(); post.Invoke(p, new object[] { (Action)(() => { PT c; GetCursorPos(out c); hid = (bool)om.Invoke(mc, new object[] { m, c.X + dx, c.Y + dy, 120 << 16 }); done.Set(); }) }); done.Wait(3000); Thread.Sleep(60); };
    Action<int, int> to = (x, y) => { double cx = 0, cy = 0; Dispatcher.UIThread.Invoke(() => { cx = Get<double>(o, "px"); cy = Get<double>(o, "py"); }); mouse(0x200, x - (int)cx, y - (int)cy); }; Action click = () => { mouse(0x201, 0, 0); mouse(0x202, 0, 0); }; Func<int> cards = () => Dispatcher.UIThread.Invoke(() => Get<System.Collections.Generic.List<PinCard>>(o, "cards").Count);
    Func<string, PixelPoint> find = text => Dispatcher.UIThread.Invoke(() => { var tb = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(view).OfType<TextBlock>().First(x => x.Text == text && x.IsEffectivelyVisible); var w0 = Get<Window>(o, "window"); var q = Avalonia.VisualExtensions.TranslatePoint(tb, new Point(4, 4), view).Value; return new PixelPoint(w0.Position.X + (int)(q.X * w0.RenderScaling), w0.Position.Y + (int)(q.Y * w0.RenderScaling)); });
    press(); Until(() => Get<bool>(o, "open")); ctrl('P'); Until(() => view.Chosen != null); ctrl('P'); T.Check("Ctrl+P twice pins the newest message", Until(() => view.Chosen == null) && cards() == 1 && hid == false);
    PixelRect ca = Dispatcher.UIThread.Invoke(() => Get<System.Collections.Generic.List<PinCard>>(o, "cards")[0].Area); to(ca.X + 6, ca.Bottom - 6); mouse(0x201, 0, 0); mouse(0x200, -200, 90); mouse(0x202, 0, 0); var cb = Dispatcher.UIThread.Invoke(() => Get<System.Collections.Generic.List<PinCard>>(o, "cards")[0].Area);
    T.Check("the mouse drags a pin, hidden from the game", hid && Math.Abs(cb.X - ca.X + 200) <= 1 && Math.Abs(cb.Y - ca.Y - 90) <= 1, ca + " to " + cb); T.Check("and its new place is saved", new PinStore(Pins).For("local", p.Front().Name)[0].X < 1);
    to(cb.Right - 8, cb.Y + 8); click(); T.Check("its cross unpins it", cards() == 0 && new PinStore(Pins).For("local", p.Front().Name).Length == 0);
    foreach (var c in "OK") tap(c); Until(() => view.Input.Text == "ok"); var sn = find("Snip"); to(sn.X, sn.Y); click(); bool blank = !Until(() => Get<SnipWindow>(o, "snip") != null);
    if (blank) Dispatcher.UIThread.Invoke(() => { var a0 = p.Front().Screen; var px = new byte[a0.Width * a0.Height * 4]; for (int i = 0; i < px.Length; i++) px[i] = (byte)(i % 251); var win = new SnipWindow(new Shot { Pixels = px, W = a0.Width, H = a0.Height }, Get<Window>(o, "window").RenderScaling) { Position = a0.Position }; typeof(Overlay).GetField("snip", P).SetValue(o, win); win.Present(p); });   // a hidden desktop has nothing to capture
    to(ar.X + 200, ar.Y + 150); mouse(0x201, 0, 0); mouse(0x200, 160, 100); mouse(0x202, 0, 0); T.Check("dragging a snip attaches it at its exact size", Until(() => Get<Picture>(o, "attachment") != null && Get<Picture>(o, "attachment").W == 160 && Get<Picture>(o, "attachment").H == 100 && Get<SnipWindow>(o, "snip") == null));
    tap(0x0D); T.Check("Enter sends it with the words, once", Until(() => !Get<bool>(o, "open") && view.ShownLines >= 1) && Dispatcher.UIThread.Invoke(() => Get<Picture>(o, "attachment") == null && view.Last.Picture != null && view.Last.Text == "ok"));
    T.Check("after closing, the mouse belongs to the game again", Until(() => Get<IntPtr>(mc, "hook") == IntPtr.Zero));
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
    var shot = p.Capture(new PixelRect(r.L, r.T, r.Rt - r.L, r.B - r.T), new[] { H(o) }); Thread.Sleep(150); var with = p.Capture(new PixelRect(r.L, r.T, r.Rt - r.L, r.B - r.T), new IntPtr[0]);   // compared in memory, never saved
    T.Check("the window in front keeps focus", GetForegroundWindow() == front); T.Check("chat hides again", Until(() => !Get<Window>(o, "window").IsVisible)); Thread.Sleep(300); var after = Sample(r);
    var bare = p.Capture(new PixelRect(r.L, r.T, r.Rt - r.L, r.B - r.T), new IntPtr[0]); Func<Shot, Shot, double> differ = (x, y) => { int n = 0; for (int i = 0; i < x.Pixels.Length; i += 4) if (Math.Abs(x.Pixels[i] - y.Pixels[i]) > 24) n++; return 400.0 * n / x.Pixels.Length; };
    T.Check("a snip leaves our own chat out", differ(shot, bare) < .3 && differ(with, bare) > .3, differ(shot, bare).ToString("0.00") + "% vs " + differ(with, bare).ToString("0.00") + "%");
    int same = during.Zip(after, (a, b) => a == b ? 1 : 0).Sum(); T.Check("empty parts of the chat are see-through", same >= 9, same + " of 12 points; first " + during[0].ToString("X") + " vs " + after[0].ToString("X"));
  }
}
