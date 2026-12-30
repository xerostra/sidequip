// App checks that never touch your screen or keyboard. Usage: keys | look <folder> | startup <GameChat.exe>
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Reflection; using System.Runtime.InteropServices; using System.Text; using System.Threading;
using Avalonia; using Avalonia.Controls; using Avalonia.Headless; using Avalonia.Layout; using Avalonia.Media; using Avalonia.Threading; using GameChat; using GameChat.Windows;
static class T {
  public static int Fails; public static void Check(string n, bool ok, string got = "") { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + n + (ok ? "" : "   got: " + got)); if (!ok) Fails++; }
  static int Main(string[] a) { Console.OutputEncoding = Encoding.UTF8; try { if (a[0] == "keys") Keys.Run(); else if (a[0] == "look") Look.Run(a[1]); else if (a[0] == "startup") Startup.Run(a[1]); else if (a[0] == "overlay") Live.Launch(); else Live.Run(a[0] == "overlay-screen"); } catch (Exception e) { Console.WriteLine("FAIL  crashed: " + e); Fails++; } Console.WriteLine(Fails == 0 ? "ALL PASSED" : Fails + " FAILED"); return Fails; }
}
static class Keys {
  [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")] static extern uint Map(uint c, uint t); [DllImport("user32.dll")] static extern int GetKeyboardLayoutList(int n, IntPtr[] l);
  static KeyCatcher g; static TextEdit box = new TextEdit { Max = 40 }; static readonly List<string> log = new List<string>(); const BindingFlags P = BindingFlags.NonPublic | BindingFlags.Instance;
  static FieldInfo F(string n) { return typeof(KeyCatcher).GetField(n, P); } static HashSet<int> S(string n) { return (HashSet<int>)F(n).GetValue(g); }
  static bool K(int vk, bool down) { return (bool)typeof(KeyCatcher).GetMethod("OnKey", P).Invoke(g, new object[] { vk, Map((uint)vk, 0), down }); }
  static bool Tap(int vk) { return K(vk, true) & K(vk, false); } static void Type(string s) { foreach (char c in s) Tap(c); }
  static void Reset() { foreach (var f in new[] { "held", "swallowed", "mods" }) S(f).Clear(); F("ending").SetValue(g, 0); F("draining").SetValue(g, false); box.Set(""); log.Clear(); }
  public static void Run() {
    g = new KeyCatcher(a => { }); var l = new IntPtr[1]; GetKeyboardLayoutList(1, l); F("layout").SetValue(g, l[0]); F("chatKey").SetValue(g, 0xC0);
    g.Typed += s => box.Insert(s); g.Edited += (k, s, c) => box.Apply(k, s, c); g.Finishing += s => log.Add("finish " + s); g.Finished += () => log.Add("released");
    Type("HELLO W"); K(0xA0, true); Tap('A'); K(0xA0, false); Type("SD"); T.Check("typing and Shift", box.Text == "hello wAsd", box.Text);
    Tap(8); Tap(0x25); Type("X"); T.Check("Backspace, arrow, insert", box.Text == "hello wAxs", box.Text);
    Tap(0x24); Type("Z"); Tap(0x23); Type("Q"); T.Check("Home and End", box.Text == "zhello wAxsq", box.Text);
    K(0xA0, true); Tap(0x25); Tap(0x25); K(0xA0, false); Type("P"); T.Check("Shift+arrows replace selection", box.Text == "zhello wAxp", box.Text);
    K(0xA2, true); Tap(8); K(0xA2, false); T.Check("Ctrl+Backspace deletes a word", box.Text == "zhello ", box.Text);
    K(0xA2, true); Tap('A'); K(0xA2, false); Type("NEW"); T.Check("Ctrl+A then type", box.Text == "new", box.Text);
    K(0xA2, true); Tap('Z'); K(0xA2, false); T.Check("undo", box.Text == "ne", box.Text);
    Type(new string('A', 60)); T.Check("length limit", box.Text.Length == 40, box.Text.Length.ToString());
    box.Set("ok \U0001F468\u200D\U0001F469\u200D\U0001F467"); box.Apply(EditKey.Back, false, false); T.Check("Backspace removes a whole family emoji", box.Text == "ok ", box.Text);
    Reset(); S("held").Add('W'); T.Check("held W: repeats hidden, release reaches game", K('W', true) && !K('W', false) && box.Text == "", box.Text);
    T.Check("Alt+Tab passes through, Alt+F4 does not", !K(0xA4, true) && !K(9, true) && K(0x73, true) && !K(0xA4, false));
    Reset(); K('D', true); T.Check("Enter hidden and finishes", K(0x0D, true) && string.Join(",", log) == "finish True", string.Join(",", log));
    Reset(); K('D', true); Tap(0x1B); T.Check("Esc cancels, closes on release", string.Join(",", log) == "finish False,released", string.Join(",", log));
    Reset(); Tap(0xC0); T.Check("chat key closes and types nothing", string.Join(",", log) == "finish False,released" && box.Text == "", string.Join(",", log));
    Reset(); F("draining").SetValue(g, true); S("swallowed").Add('D'); T.Check("after closing: leftover key hidden, new key reaches game", K('D', true) && !K('E', true) && K('D', false));
  }
}
static class Look {
  static string dir;
  static void Pump(int ms = 60) { var end = DateTime.UtcNow.AddMilliseconds(ms); do { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(5); } while (DateTime.UtcNow < end); }
  static Window Host(Control c, double w, double h) { var x = new Window { Width = w, Height = h, Content = c, WindowDecorations = WindowDecorations.None }; x.Show(); Pump(); return x; }
  static void Shot(Window w, string name) { Pump(); using (var f = w.CaptureRenderedFrame()) f.Save(Path.Combine(dir, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions()); Console.WriteLine("drew " + name); }
  static ChatView Chat() { var v = new ChatView { TextSize = 15 }; v.Add(new Message { Name = "Rin", Text = "earlier message from history", Old = true }, false); v.Add(new Message { Name = "Rin", Text = "who's up for one more race? \U0001F3CE\uFE0F\U0001F525", Old = false }, false); v.Add(new Message { Name = "Hosty", Text = "I am, but let me finish this delivery run first because it pays double and I really need the new tires", Old = false }, true); v.Add(new Message { Name = "Mika", Text = "ok \U0001F44D", Old = false }, false); v.Add(new Message { Name = null, Text = "Not sent (can't reach the server): brb", Old = false }, false); return v; }
  static IBrush Scene() { return new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative), GradientStops = { new GradientStop(Color.FromRgb(250, 246, 230), 0), new GradientStop(Color.FromRgb(60, 90, 80), 1) } }; }
  static void Only(MainWindow m, string panel) { foreach (var n in new[] { "SignedOut", "Waiting", "NoRoom", "InRoom" }) m.Get<Control>(n).IsVisible = n == panel; m.Get<Control>("SignOut").IsVisible = panel == "NoRoom" || panel == "InRoom"; }
  public static void Run(string folder) {
    dir = folder; Directory.CreateDirectory(dir);
    AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
    var v = new ChatView { FadeSeconds = 5 }; bool idle = false; v.Idle += () => idle = true; v.Add(new Message { Name = "a", Text = "old", Old = true }, false); T.Check("history stays hidden while playing", v.ShownLines == 0);
    for (int i = 0; i < 9; i++) v.Add(new Message { Name = "a", Text = "m" + i, Old = false }, false); T.Check("at most six messages while playing", v.ShownLines == 6, v.ShownLines.ToString());
    v.SetOpen(true); T.Check("opening shows everything", v.ShownLines == 10); v.SetOpen(false); T.Check("closing goes back to six", v.ShownLines == 6);
    v.Expire(DateTime.UtcNow.AddSeconds(2)); T.Check("messages that are not due yet stay", v.ShownLines == 6 && !idle); v.Expire(DateTime.UtcNow.AddSeconds(6)); v.Expire(DateTime.UtcNow.AddSeconds(8)); v.Expire(DateTime.UtcNow.AddSeconds(8)); T.Check("due messages fade out, then chat rests", v.ShownLines == 0 && idle, v.ShownLines.ToString());

    var store = new ThemeStore(Path.Combine(AppContext.BaseDirectory, "themes")); var wall = new Grid { Background = Scene(), ColumnDefinitions = new ColumnDefinitions("*,*") }; int row = 0;
    foreach (var t in store.All) { wall.RowDefinitions.Add(new RowDefinition()); for (int i = 0; i < 2; i++) { var c = Chat(); c.Look = t; c.Hint = "Message Car club"; c.SetOpen(i == 1); c.HorizontalAlignment = HorizontalAlignment.Center; c.VerticalAlignment = VerticalAlignment.Center; Grid.SetRow(c, row); Grid.SetColumn(c, i); wall.Children.Add(c); } row++; }
    Shot(Host(wall, 960, row * 300), "themes");
    var typing = Chat(); typing.TextSize = 18; typing.HorizontalAlignment = HorizontalAlignment.Center; typing.VerticalAlignment = VerticalAlignment.Center; typing.SetOpen(true); var w = Host(new Grid { Background = Scene(), Children = { typing } }, 640, 380);
    var e = new TextEdit(); e.Set("on my way :fi"); typing.Show(e); typing.Suggest(Emoji.Search("fi", 7).ToList()); Shot(w, "typing-emoji");
    e.Set("a long message that keeps going past the edge of the box so it has to scroll to the end \U0001F525 here"); e.Apply(EditKey.Left, true, true); typing.Suggest(null); typing.Show(e); Shot(w, "typing-long");
    // Pictures and pins
    var art = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1200, 675)); using (var dc = art.CreateDrawingContext()) { dc.FillRectangle(new SolidColorBrush(Color.Parse("#3C5B52")), new Rect(0, 0, 1200, 675)); dc.DrawLine(new Pen(Brushes.Wheat, 40), new Point(0, 600), new Point(700, 250)); dc.DrawLine(new Pen(Brushes.Wheat, 40), new Point(700, 250), new Point(1200, 120)); dc.DrawEllipse(Brushes.Tomato, null, new Point(700, 250), 45, 45); }
    var ms = new MemoryStream(); art.Save(ms, new Avalonia.Media.Imaging.PngBitmapEncoderOptions()); var png = ms.ToArray(); T.Check("pictures are shrunk when unpacked", Pictures.Decode(png).PixelSize.Width == 900);
    Func<byte[], bool> bad = b => { try { Pictures.Decode(b); return false; } catch (Exception) { return true; } }; var bomb = (byte[])png.Clone(); bomb[16] = 0; bomb[17] = 1; bomb[18] = 0x86; bomb[19] = 0xA0; bomb[20] = 0; bomb[21] = 1; bomb[22] = 0x86; bomb[23] = 0xA0; T.Check("broken and absurdly large pictures are refused", bad(new byte[] { 1, 2, 3 }) && bad(new byte[0]) && bad(bomb));
    var pic = new Message { Id = "1", Name = "Rin", Text = "meet at the red dot", Picture = new Picture { Name = "map.png", W = 1200, H = 675 } }; var gone = new Message { Id = "2", Name = "Mika", Picture = new Picture { Name = "tires.jpg", W = 400, H = 100 } };
    Func<Picture, System.Threading.Tasks.Task<Avalonia.Media.Imaging.Bitmap>> from = q => q.Name == "map.png" ? System.Threading.Tasks.Task.Run(() => Pictures.Decode(png)) : System.Threading.Tasks.Task.FromException<Avalonia.Media.Imaging.Bitmap>(new Exception("gone"));
    var duo = new Grid { Background = Scene(), ColumnDefinitions = new ColumnDefinitions("*,*") }; var views = new List<ChatView>();
    for (int i = 0; i < 2; i++) { var c = new ChatView { TextSize = 18, Loader = from, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; c.Fill(18, new Box { W = 520, H = 460 }); var words = new Message { Id = "3", Name = "Hosty", Text = "race starts at 21:00, bring the good car" }; c.Add(words, true); if (i == 1) c.Add(gone, false); c.Add(pic, false); c.SetPins(i == 0 ? new[] { words } : new[] { pic, words }, x => x == words); c.PinsUp = true; c.SetOpen(i == 1); Grid.SetColumn(c, i); duo.Children.Add(c); views.Add(c); }
    var dw = Host(duo, 1120, 520); Pump(400); Shot(dw, "pictures-pins"); T.Check("one pin while playing, all while open", views[0].ShownPins == 1 && views[1].ShownPins == 2);
    views[1].Step(0); T.Check("Ctrl+P starts at the newest message", views[1].Chosen == pic); views[1].Step(-1); T.Check("Up goes to older ones", views[1].Chosen == gone); Shot(dw, "choosing"); views[1].Step(1); views[1].Step(1); T.Check("Down past the newest reaches the pins", views[1].Chosen == pic); views[1].SetOpen(false); T.Check("closing forgets the choice", views[1].Chosen == null);
    bool rest = false; views[0].Idle += () => rest = true; views[0].Expire(DateTime.UtcNow.AddSeconds(60)); views[0].Expire(DateTime.UtcNow.AddSeconds(62)); T.Check("a pin stays when messages fade", !rest && views[0].ShownLines == 0 && views[0].ShownPins == 1); views[0].SetPins(new Message[0], x => false); T.Check("unpinning removes it", views[0].ShownPins == 0);
    var platform = App.MakePlatform(); var cfg = new Config(); cfg.PerGame["SomeShooter"] = true; var ini = Path.Combine(dir, "x.ini"); var m = new MainWindow(cfg, new GameChat.Matrix(platform.Secrets(Path.Combine(dir, "none")), delegate { }), ini, store, platform);
    var win = Host(m.Root, 924, 721); Shot(win, "window-signin");
    Only(m, "NoRoom"); m.Tell("That is not a room invite link."); Shot(win, "window-join"); m.Tell("");
    m.SawGame("NeedForSpeedHeat"); Only(m, "InRoom"); m.Get<TextBlock>("RoomName").Text = "Car club"; m.Get<TextBlock>("RoomStatus").Text = "Connected as @someone:matrix.org"; m.Get<CheckBox>("LetIn").IsChecked = true; win.Height = 1060; Shot(win, "window-room");
    m.Get<Slider>("SizeSlider").Value = 24; T.Check("slider changes the setting", cfg.Everywhere.TextSize == 24); m.Get<RadioButton>("ModeBlock").IsChecked = true; T.Check("mode choice changes the setting", cfg.Block); m.Flush(); T.Check("settings are saved", Config.Load(ini).Everywhere.TextSize == 24 && Config.Load(ini).Block);
    var pc = new Config(); var pv = new PlaceView(pc, "NeedForSpeedHeat", store.Get("Captions"), 1280, 720, true); bool? fin = null; pv.Finished += x => fin = x; var pw = Host(new Grid { Background = Scene(), Children = { pv } }, 1280, 720); Shot(pw, "place");
    var at = pv.Chat; Avalonia.Input.MouseButton lb = Avalonia.Input.MouseButton.Left; Action<double, double, double, double> drag = (x1, y1, x2, y2) => { pw.MouseMove(new Point(x1, y1)); pw.MouseDown(new Point(x1, y1), lb); pw.MouseMove(new Point((x1 + x2) / 2, (y1 + y2) / 2)); pw.MouseMove(new Point(x2, y2)); pw.MouseUp(new Point(x2, y2), lb); Pump(); };
    drag(at.X + 100, at.Y + 100, at.X + 400, at.Y); T.Check("dragging moves the chat by exactly that much", Math.Abs(pv.Chat.X - at.X - 300) < 1 && Math.Abs(pv.Chat.Y - at.Y + 100) < 1 && pv.Chat.W == at.W, pv.Chat.X + "," + pv.Chat.Y);
    at = pv.Chat; drag(at.X + at.W, at.Y, at.X + at.W - 120, at.Y - 60); T.Check("dragging a corner resizes from there", Math.Abs(pv.Chat.W - at.W + 120) < 1 && Math.Abs(pv.Chat.H - at.H - 60) < 1 && Math.Abs(pv.Chat.X - at.X) < 1 && Math.Abs(pv.Chat.Y + pv.Chat.H - at.Y - at.H) < 1, pv.Chat.W + "x" + pv.Chat.H);
    Func<bool> clear = () => !pv.BarArea.Intersects(new Rect(pv.Chat.X, pv.Chat.Y, pv.Chat.W, pv.Chat.H)); T.Check("the bar stays off a chat in the middle of the screen", clear(), pv.BarArea.ToString());
    pv.Typing(false); Shot(pw, "place-playing"); at = pv.Chat; drag(at.X + 60, at.Y + 60, at.X + 60, -200); T.Check("the bar moves out of the way", clear()); pv.Typing(true); Shot(pw, "place-top");
    pw.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None); T.Check("Esc leaves everything as it was", fin == false && pc.GameSpot.Count == 0);
    win.Width = 844; win.Height = 441; Shot(win, "window-small");
  }
}
static class Startup {
  delegate bool Each(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct SI { public int cb; public string r, desktop, title; public int x, y, xs, ys, xc, yc, fill, flags; public short show, r2; public IntPtr r3, i, o, e; }
  [StructLayout(LayoutKind.Sequential)] struct PI { public IntPtr p, t; public int pid, tid; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktop(string n, IntPtr d, IntPtr m, int f, uint access, IntPtr s);
  [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr d); [DllImport("user32.dll")] static extern bool EnumDesktopWindows(IntPtr d, Each e, IntPtr l); [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n); [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcess(string a, StringBuilder c, IntPtr pa, IntPtr ta, bool inh, uint f, IntPtr env, string dir, ref SI si, out PI pi);
  public static int Hidden(string command) { var d = CreateDesktop(Name + "2", IntPtr.Zero, IntPtr.Zero, 0, 0x1FF, IntPtr.Zero); try { var si = new SI { desktop = Name + "2", flags = 0x100, i = GetStdHandle(-10), o = GetStdHandle(-11), e = GetStdHandle(-12) }; si.cb = Marshal.SizeOf<SI>(); PI pi; if (!CreateProcess(null, new StringBuilder(command), IntPtr.Zero, IntPtr.Zero, true, 0, IntPtr.Zero, null, ref si, out pi)) throw new System.ComponentModel.Win32Exception(); using (var p = Process.GetProcessById(pi.pid)) { var h = p.Handle; if (!p.WaitForExit(30000)) { p.Kill(); return -1; } return p.ExitCode; } } finally { CloseDesktop(d); } }
  [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int n);
  static IntPtr desk; const string Name = "GameChatTestNew";
  static Process Start(string exe, string data) { var si = new SI { desktop = Name }; si.cb = Marshal.SizeOf<SI>(); PI pi; if (!CreateProcess(null, new StringBuilder("\"" + exe + "\" --data \"" + data + "\""), IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, null, ref si, out pi)) throw new System.ComponentModel.Win32Exception(); return Process.GetProcessById(pi.pid); }
  static string all = ""; static IntPtr Win() { IntPtr found = IntPtr.Zero; var s = new StringBuilder(); EnumDesktopWindows(desk, (h, l) => { if (IsWindowVisible(h)) { var t = new StringBuilder(200); GetWindowText(h, t, 200); s.Append("[" + t + "]"); if (t.ToString() == "Game chat") found = h; } return true; }, IntPtr.Zero); all = s.ToString(); return found; }
  static bool Until(Func<bool> f) { var end = DateTime.UtcNow.AddSeconds(12); while (DateTime.UtcNow < end) { if (f()) return true; Thread.Sleep(50); } return false; }
  public static void Run(string exe) {
    desk = CreateDesktop(Name, IntPtr.Zero, IntPtr.Zero, 0, 0x1FF, IntPtr.Zero); if (desk == IntPtr.Zero) throw new Exception("no hidden desktop");
    var data = Path.Combine(Path.GetTempPath(), "gamechat-start-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(data); File.WriteAllText(Path.Combine(data, "chat.ini"), "service=local\nkey=F8\n"); Process p = null;
    try {
      p = Start(exe, data); T.Check("app starts and shows its window", Until(() => Win() != IntPtr.Zero) && !p.HasExited, p.HasExited ? "exited " + p.ExitCode : all);
      PostMessage(Win(), 0x10, IntPtr.Zero, IntPtr.Zero); T.Check("closing the window keeps chat running", Until(() => Win() == IntPtr.Zero) && !p.WaitForExit(700), all);
      var again = Start(exe, data); T.Check("starting it again opens the running one", again.WaitForExit(8000) && Until(() => Win() != IntPtr.Zero) && !p.HasExited, all);
    } finally { if (p != null && !p.HasExited) { p.Kill(); p.WaitForExit(); } Directory.Delete(data, true); CloseDesktop(desk); }
  }
}
