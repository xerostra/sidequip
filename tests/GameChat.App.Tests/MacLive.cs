// The real overlay over a pretend fullscreen game on a Mac. It presses keys and moves the mouse, so only for a Mac nobody is using, such as GitHub's.
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Reflection; using System.Runtime.InteropServices; using System.Threading;
using Avalonia; using Avalonia.Controls; using Avalonia.Input; using Avalonia.Media; using Avalonia.Threading; using GameChat; using GameChat.Mac;
static class MacLive {
  const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
  [DllImport(CG)] static extern IntPtr CGEventCreateKeyboardEvent(IntPtr s, ushort code, byte down); [DllImport(CG)] static extern IntPtr CGEventCreateMouseEvent(IntPtr s, uint type, M.Point at, uint button); [DllImport(CG)] static extern void CGEventSetFlags(IntPtr e, ulong f); [DllImport(CG)] static extern void CGEventSetIntegerValueField(IntPtr e, uint field, long v); [DllImport(CG)] static extern void CGEventPost(uint where, IntPtr e);
  const BindingFlags P = BindingFlags.NonPublic | BindingFlags.Instance; static T Get<T>(object o, string f) { return (T)o.GetType().GetField(f, P).GetValue(o); }
  static bool Until(Func<bool> f, double seconds = 5) { var end = DateTime.UtcNow.AddSeconds(seconds); while (DateTime.UtcNow < end) { if (Dispatcher.UIThread.Invoke(f)) return true; Thread.Sleep(20); } return false; }
  static readonly string temp = Path.Combine(Path.GetTempPath(), "gamechat-" + Guid.NewGuid().ToString("N")); static readonly List<string> seen = new List<string>();
  static string Heard() { Thread.Sleep(150); lock (seen) { var t = string.Join(" ", seen); seen.Clear(); return t; } }

  // ---- The pretend game: a blue screen that says what it hears.
  public static void Game(bool hides = false) {
    AppBuilder.Configure<Application>().UsePlatformDetect().SetupWithoutStarting(); Action<string> say = s => { Console.WriteLine(s); Console.Out.Flush(); };
    var w = new Window { Title = "Pretend game", Background = new SolidColorBrush(Color.Parse("#336699")), Width = 800, Height = 600, Focusable = true, Content = new Border { Width = 200, Height = 100, Background = new SolidColorBrush(Color.Parse("#123456")), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom } }; w.AddHandler(InputElement.KeyDownEvent, (o, e) => say("+" + e.Key), Avalonia.Interactivity.RoutingStrategies.Tunnel); w.AddHandler(InputElement.KeyUpEvent, (o, e) => say("-" + e.Key), Avalonia.Interactivity.RoutingStrategies.Tunnel);
    if (hides) w.KeyDown += (o, e) => { if (e.Key == Avalonia.Input.Key.H) w.Cursor = new Cursor(StandardCursorType.None); }; w.PointerPressed += (o, e) => say("+mouse"); w.PointerReleased += (o, e) => say("-mouse"); w.PointerMoved += (o, e) => say("move"); w.Deactivated += (o, e) => say("unfocus"); w.Activated += (o, e) => say("focus"); w.Show(); w.WindowState = WindowState.FullScreen; w.Activate(); w.Focus(); say("ready");
    var stop = new CancellationTokenSource(); w.Closed += (o, e) => stop.Cancel(); new Thread(() => { Console.In.ReadToEnd(); stop.Cancel(); }) { IsBackground = true }.Start(); stop.CancelAfter(100000); Dispatcher.UIThread.MainLoop(stop.Token);
  }

  static ulong flags; static void Post(IntPtr e) { CGEventSetFlags(e, flags); CGEventPost(0, e); M.CFRelease(e); Thread.Sleep(8); }
  static void Key(int c, bool down) { Post(CGEventCreateKeyboardEvent(IntPtr.Zero, (ushort)c, down ? (byte)1 : (byte)0)); } static void Tap(int c) { Key(c, true); Key(c, false); }
  static void Mod(int c, ulong f, bool down) { if (down) flags |= f; else flags &= ~f; Key(c, down); }
  static void Type(string t) { const string a = "asdfhgzxcv\0bqweryt"; foreach (var c in t) Tap(a.IndexOf(c) >= 0 ? a.IndexOf(c) : c == 'o' ? 0x1F : c == 'u' ? 0x20 : c == 'i' ? 0x22 : c == 'p' ? 0x23 : c == 'l' ? 0x25 : c == 'j' ? 0x26 : c == 'k' ? 0x28 : c == 'n' ? 0x2D : c == 'm' ? 0x2E : 0x31); }
  static M.Point Where() { bool s; var p = plat.MouseAt(out s); return new M.Point(p.X, p.Y); } static MacPlatform plat;
  static void Move(int dx, int dy) { var p = Where(); var e = CGEventCreateMouseEvent(IntPtr.Zero, 5, new M.Point(p.X + dx, p.Y + dy), 0); CGEventSetIntegerValueField(e, 4, dx); CGEventSetIntegerValueField(e, 5, dy); Post(e); Thread.Sleep(40); }
  static void Click() { foreach (uint t in new uint[] { 1, 2 }) { Post(CGEventCreateMouseEvent(IntPtr.Zero, t, Where(), 0)); Thread.Sleep(40); } }

  public static void Run() {
    if (!OperatingSystem.IsMacOS()) { T.Check("this is a Mac", false); return; }
    var i = new ProcessStartInfo(Environment.ProcessPath, "mac-game") { RedirectStandardOutput = true, RedirectStandardInput = true, UseShellExecute = false }; var game = Process.Start(i); game.OutputDataReceived += (o, e) => { if (e.Data != null) lock (seen) seen.Add(e.Data); }; game.BeginOutputReadLine();
    AppBuilder.Configure<App>().UsePlatformDetect().With(new MacOSPlatformOptions { ShowInDock = false }).SetupWithoutStarting(); var p = plat = new MacPlatform(); ChatView.Still = true; Quiet mixer; string said = "";
    var cfg = new Config { Key = "Oem3", Everywhere = new Spot { X = 0, Y = 0 }, FadeSeconds = 30 }; var chat = new LocalEcho(); Overlay o = null; var stop = new CancellationTokenSource();
    new Thread(() => { try { T.Check("the pretend game covers the screen", Until(() => { var f = p.Front(); return f.Fullscreen; }, 25), Dispatcher.UIThread.Invoke(() => { var f = p.Front(); return f.Name + " " + f.Handle + " " + f.Screen + " " + f.Title; }));
        // Going fullscreen takes a Mac a moment. Only when the game hears keys by itself does it say anything about us if it stops.
        string first = ""; var ready = Stopwatch.StartNew(); while (!first.Contains("-W") && ready.Elapsed.TotalSeconds < 20) { Type("w"); first += " " + Heard(); } T.Check("the pretend game hears keys before our chat is there", first.Contains("-W"), first); Console.WriteLine("note: ready after " + ready.ElapsedMilliseconds + " ms"); Thread.Sleep(300); Heard();
        Dispatcher.UIThread.Invoke(() => { o = new Overlay(cfg, chat, new ThemeStore(Path.Combine(AppContext.BaseDirectory, "themes")), Quiet.Over(p, out mixer), new PinStore(temp), new Gallery(temp + "-gallery")); o.Problem += t => said += t; }); Go(o, chat, p, cfg); }
      catch (Exception e) { T.Check("no crash", false, e.ToString()); } finally { try { game.StandardInput.Close(); if (!game.WaitForExit(3000)) game.Kill(); } catch (Exception) { } foreach (var f in new[] { temp, temp + "-gallery" }) if (Directory.Exists(f)) Directory.Delete(f, true); stop.Cancel(); } }) { IsBackground = true }.Start();
    Dispatcher.UIThread.MainLoop(stop.Token); if (said != "") Console.WriteLine("note: " + said);
  }

  static void Picture(string name) { var d = Environment.GetEnvironmentVariable("GAMECHAT_PICTURES"); if (d != null) Tool.Run("screencapture", 5000, "-x", Path.Combine(d, name + ".png")); }

  static void Go(Overlay o, LocalEcho chat, MacPlatform p, Config cfg) {
    var view = Get<ChatView>(o, "view"); var win = Get<Window>(o, "window"); Func<bool> open = () => Get<bool>(o, "open"); Func<string> box = () => Dispatcher.UIThread.Invoke(() => view.Input.Text ?? ""); string got; var f = p.Front();
    T.Check("the chat key is claimed", Until(() => Get<string>(o, "claimed") == "Oem3")); chat.Send("hello from a mac"); T.Check("a message shows the chat", Until(() => win.IsVisible && view.ShownLines == 1)); 
    Func<Shot, int> other = s => { int n = 0; for (int y = 60; y < s.H - 120; y++) for (int x = 0; x < s.W; x++) { int k = (y * s.W + x) * 4; if (Math.Abs(s.Pixels[k] - s.Pixels[(s.W * (s.H / 2) + s.W / 2) * 4]) > 12) n++; } return n; };
    var since = Stopwatch.StartNew(); Shot with; do { with = p.Capture(f.Screen, new IntPtr[0]); } while (other(with) < 300 && since.Elapsed.TotalSeconds < 8);
    Console.WriteLine("note: seen after " + since.ElapsedMilliseconds + " ms; layer " + Dispatcher.UIThread.Invoke(() => (long)M.Call(win.TryGetPlatformHandle().Handle, "level")) + ", on this desktop " + Dispatcher.UIThread.Invoke(() => M.Yes(win.TryGetPlatformHandle().Handle, "isOnActiveSpace")) + ", at " + Dispatcher.UIThread.Invoke(() => win.Position + " " + win.Bounds.Size)); Picture("1-message"); var without = p.Capture(f.Screen, new[] { (IntPtr)1 });
    T.Check("it is really on the screen above a fullscreen game", other(with) > 300, other(with).ToString()); T.Check("a snip leaves our chat out", other(without) < other(with) / 4, other(without) + " of " + other(with));
    var earlier = Heard(); T.Check("a message doesn't take the keyboard from the game", !earlier.Contains("unfocus"), earlier); var late = Stopwatch.StartNew(); Type("w"); got = Heard(); while (!got.Contains("-W") && late.Elapsed.TotalSeconds < 5) got += " " + Heard(); Console.WriteLine("note: a key reached the game within " + late.ElapsedMilliseconds + " ms"); T.Check("while playing, the game hears its keys", string.Join(" ", got.Split(' ').Where(x => x != "move" && x != "")) == "+W -W", got); Click(); got = Heard(); T.Check("and clicks", got.Contains("+mouse") && got.Contains("-mouse"), got);

    Key(0x0D, true); Heard(); Tap(0x32); T.Check("the chat key opens the chat", Until(open)); Type("hi"); Mod(0x38, 0x20000, true); Type("you"); Mod(0x38, 0x20000, false); T.Check("typing appears", Until(() => view.Input.Text == "hiYOU"), box()); got = Heard(); T.Check("the game hears none of it and keeps its focus", got == "", got); Picture("2-typing");
    Key(0x0D, false); got = Heard(); T.Check("a key held since before is let go for the game", got == "-W", got);
    Mod(0x3A, 0x80000, true); Tap(0x0E); Mod(0x3A, 0x80000, false); Type("e"); T.Check("Option+E and E make an accent", Until(() => view.Input.Text == "hiYOU\u00E9"), box()); Mod(0x37, 0x100000, true); Tap(0); Mod(0x37, 0x100000, false); Type("ok"); T.Check("Command+A works", Until(() => view.Input.Text == "ok"), box()); Heard();
    Tap(0x24); T.Check("Enter sends and closes", Until(() => !open() && view.Last.Text == "ok"), Dispatcher.UIThread.Invoke(() => view.Last.Text)); got = Heard(); T.Check("without the game hearing Enter", got == "", got); Type("w"); got = Heard(); T.Check("afterwards the game has its keys back", got == "+W -W", got);
    Until(() => !open()); Dispatcher.UIThread.Post(() => Thread.Sleep(500)); Tap(0x32); T.Check("a quick tap opens it, also on a slow PC", Until(open)); Tap(0x32); T.Check("and one more closes it", Until(() => !open()));
    Key(0x32, true); Until(open); Thread.Sleep(1300); T.Check("holding the chat key doesn't close it again", open()); Key(0x32, false); Thread.Sleep(100); Tap(0x32); T.Check("the next press does", Until(() => !open())); Heard();
    Tap(0x32); Until(open); Tap(0x35); T.Check("Esc closes", Until(() => !open())); got = Heard(); T.Check("unheard by the game", got == "", got);

    var was = Where(); Tap(0x32); T.Check("the mouse is ours while the chat is open", Until(() => open() && Get<bool>(o, "mouse"))); double x0 = Get<double>(o, "px"), y0 = Get<double>(o, "py"); Heard(); Move(35, 20); T.Check("our pointer follows it", Until(() => Math.Abs(Get<double>(o, "px") - x0 - 35) < 2 && Math.Abs(Get<double>(o, "py") - y0 - 20) < 2 && Get<GameChat.Pointer>(o, "pointer").IsVisible), Get<double>(o, "px") + "," + Get<double>(o, "py") + " from " + x0 + "," + y0);
    Picture("3-pointer"); Click(); got = Heard(); var now = Where(); T.Check("the game hears no mouse", got == "", got); T.Check("the real pointer stays where it is", Math.Abs(now.X - was.X) < 2 && Math.Abs(now.Y - was.Y) < 2, now.X + "," + now.Y + " was " + was.X + "," + was.Y); Tap(0x35); if (!Until(() => !open(), 2)) { Tap(0x35); Until(() => !open()); } Heard(); Move(5, 0); got = Heard(); T.Check("closing gives the mouse back", got.Contains("move"), got);

    Mod(0x3B, 0x40000, true); Tap(0x32); Mod(0x3B, 0x40000, false); T.Check("Control and the chat key snips", Until(() => Get<SnipWindow>(o, "snip") != null, 10)); Picture("4-snip"); Tap(0x35); Tap(0x35); if (!Until(() => !open(), 2)) { Tap(0x35); Until(() => !open()); }
    cfg.Block = true; Tap(0x32); T.Check("block mode opens", Until(open)); Thread.Sleep(500); Heard(); Type("real"); T.Check("and types with the real focus", Until(() => view.Input.Text == "real"), box()); Tap(0x24); T.Check("then gives the focus back", Until(() => !open() && view.Last.Text == "real") && Until(() => p.Front().Fullscreen)); Heard(); Type("w"); got = Heard(); T.Check("and the game plays on", got.Contains("+W"), got);
    Func<long> level = () => Dispatcher.UIThread.Invoke(() => (long)M.Call(win.TryGetPlatformHandle().Handle, "level")); Window own = null; chat.Send("while in the settings"); Until(() => win.IsVisible && level() == 1000); Dispatcher.UIThread.Invoke(() => { own = new Window { Width = 500, Height = 400, Position = new PixelPoint(200, 100), Title = "Our own" }; o.Mine(own); own.Show(); own.Activate(); });
    T.Check("in our own window the chat stays, behind it", Until(() => Dispatcher.UIThread.Invoke(() => own.IsActive && win.IsVisible) && level() == 0, 10), p.Front().Name + ", active " + Dispatcher.UIThread.Invoke(() => own.IsActive) + ", shown " + Dispatcher.UIThread.Invoke(() => win.IsVisible) + ", layer " + level()); Thread.Sleep(600); Picture("5-own-window"); Dispatcher.UIThread.Invoke(() => { own.Close(); p.Focus(f.Handle); }); T.Check("and is over the game again after", Until(() => p.Front().Fullscreen && win.IsVisible && level() == 1000, 10), p.Front().Name + " " + level());
  }
}
