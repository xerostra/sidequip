// The real overlay over a pretend game on a real GNOME desktop with Wayland. tests/gnome.py presses the keys. Run by check-gnome.sh.
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Reflection; using System.Threading;
using Avalonia; using Avalonia.Controls; using Avalonia.Threading; using GameChat; using GameChat.Linux;
static class GnomeLive {
  const BindingFlags P = BindingFlags.NonPublic | BindingFlags.Instance; static T Get<T>(object o, string f) { return (T)o.GetType().GetField(f, P).GetValue(o); }
  static bool Until(Func<bool> f, double seconds = 5) { var end = DateTime.UtcNow.AddSeconds(seconds); while (DateTime.UtcNow < end) { if (Dispatcher.UIThread.Invoke(f)) return true; Thread.Sleep(20); } return false; }
  static readonly string temp = Path.Combine(Path.GetTempPath(), "gamechat-" + Guid.NewGuid().ToString("N")); static readonly List<string> seen = new List<string>(); static Process hands; static readonly Stopwatch clock = Stopwatch.StartNew();
  static string Heard() { Thread.Sleep(250); lock (seen) { var t = string.Join(" ", seen.Where(x => x != "move")); seen.Clear(); return t; } }
  static void Do(string what) { hands.StandardInput.WriteLine(what); hands.StandardInput.Flush(); var r = hands.StandardOutput.ReadLine(); if (r != "ok") Console.WriteLine("hands: " + what + ": " + r); Thread.Sleep(15); }
  static void Key(int c, bool down) { Do("key " + c + (down ? " 1" : " 0")); } static void Tap(int c) { Key(c, true); Thread.Sleep(60); Key(c, false); }
  [System.Runtime.InteropServices.DllImport("libX11.so.6")] static extern int XGrabPointer(IntPtr d, ulong w, int owner, uint mask, int m1, int m2, ulong confine, ulong cursor, ulong time); [System.Runtime.InteropServices.DllImport("libX11.so.6")] static extern int XUngrabPointer(IntPtr d, ulong time);
  static void Shot(string name) { var d = Environment.GetEnvironmentVariable("GAMECHAT_PICTURES"); if (d != null) Do("shot " + Path.Combine(d, name + ".png")); }

  // Looks at a picture of the screen itself, because X says there is a pointer even when the desktop shows none. Below and right of the chat nothing else is black or white.
  static bool Shown(X11Platform p, string name) {
    Thread.Sleep(400); var file = Path.Combine(Environment.GetEnvironmentVariable("GAMECHAT_PICTURES") ?? Path.GetTempPath(), name + ".png"); Do("shot " + file);
    using (var f = File.OpenRead(file)) using (var b = Avalonia.Media.Imaging.WriteableBitmap.Decode(f)) using (var l = b.Lock()) { int n = 0; for (int y = 280; y < l.Size.Height; y++) for (int x = 300; x < l.Size.Width; x++) { int c = System.Runtime.InteropServices.Marshal.ReadInt32(l.Address, y * l.RowBytes + x * 4), r = c & 255, g = c >> 8 & 255, a = c >> 16 & 255; if (Math.Max(r, Math.Max(g, a)) < 50 || Math.Min(r, Math.Min(g, a)) > 220) n++; } return n > 25; }
  }

  public static void Run() {
    hands = Process.Start(new ProcessStartInfo("python3", Environment.GetEnvironmentVariable("GAMECHAT_HANDS")) { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false }); Console.WriteLine("hands: " + hands.StandardOutput.ReadLine());
    Tap(1); Thread.Sleep(1500);   // GNOME starts with its overview open
    // Before any other X program: GNOME only starts its X part for the first one, and its keyboard and mouse come a little later
    var p = new X11Platform(); T.Check("started first, it knows this is Wayland", Get<bool>(p, "wayland"));
    var game = Process.Start(new ProcessStartInfo(Environment.ProcessPath, "gnome-game") { RedirectStandardOutput = true, RedirectStandardInput = true, UseShellExecute = false }); game.OutputDataReceived += (o, e) => { if (e.Data != null) lock (seen) seen.Add(e.Data); }; game.BeginOutputReadLine();
    AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting(); ChatView.Still = true; Quiet mixer; string said = "";
    var cfg = new Config { Key = "Oem3", Everywhere = new Spot { X = 0, Y = 0 }, FadeSeconds = 30 }; var chat = new LocalEcho(); var stop = new CancellationTokenSource(); Overlay o = null;
    new Thread(() => { try { T.Check("the pretend game covers the screen", Until(() => p.Front().Fullscreen, 20), p.Front().Name + " " + p.Front().Handle); Shot("0-game"); Dispatcher.UIThread.Invoke(() => { o = new Overlay(cfg, chat, new ThemeStore(Path.Combine(AppContext.BaseDirectory, "themes")), Quiet.Over(p, out mixer), new PinStore(temp), new Gallery(temp + "-gallery")); o.Problem += t => said += t; }); Go(o, chat, p, cfg); }
      catch (Exception e) { T.Check("no crash", false, e.ToString()); } finally { try { game.Kill(); hands.Kill(); } catch (Exception) { } foreach (var f in new[] { temp, temp + "-gallery" }) if (Directory.Exists(f)) Directory.Delete(f, true); stop.Cancel(); } }) { IsBackground = true }.Start();
    Dispatcher.UIThread.MainLoop(stop.Token); if (said != "") Console.WriteLine("note: " + said);
  }

  static void Go(Overlay o, LocalEcho chat, X11Platform p, Config cfg) {
    var view = Get<ChatView>(o, "view"); var win = Get<Window>(o, "window"); Func<bool> open = () => Get<bool>(o, "open"); Func<string> box = () => Dispatcher.UIThread.Invoke(() => view.Input.Text ?? ""); string got; bool done = false;
    // Says everything that changes, to see what happened when something goes wrong
    new Thread(() => { string was = ""; while (!done) { bool showing; var f = p.Front(); var at = p.MouseAt(out showing); string now = "open " + open() + ", front " + f.Handle + " " + f.Name + (f.Fullscreen ? " full" : "") + ", pointer " + (showing ? "seen" : "unseen"); if (now != was) Console.WriteLine("  [" + clock.ElapsedMilliseconds + "] " + (was = now)); Thread.Sleep(15); } }) { IsBackground = true }.Start();
    foreach (var m in new[] { "-3000 -3000", "480 320", "20 10", "5 5" }) { Do("move " + m); Thread.Sleep(100); } T.Check("the game's pointer is on the screen", Shown(p, "0-pointer")); T.Check("the chat key is claimed", Until(() => Get<string>(o, "claimed") == "Oem3")); chat.Send("hello from GNOME"); T.Check("a message shows the chat", Until(() => win.IsVisible && view.ShownLines == 1)); Thread.Sleep(500); Shot("1-message");
    Heard(); Tap(17); got = Heard(); T.Check("while playing, the game hears its keys", got == "+W -W", got);
    Key(41, true); T.Check("the chat key opens the chat", Until(open)); Thread.Sleep(60); Key(41, false); Thread.Sleep(2500); Shot("2-open"); T.Check("and it stays open after the key is let go", open());
    if (!open()) { for (int i = 0; i < 3; i++) { Tap(41); Thread.Sleep(1200); Console.WriteLine("  again: open " + open()); } Shot("3-again"); }
    Heard(); Tap(35); Tap(23); T.Check("typing appears", Until(() => view.Input.Text == "hi"), box()); got = Heard(); T.Check("the game hears none of it and keeps its focus", got == "", got);
    Do("move 60 40"); T.Check("our pointer follows the mouse", Until(() => Get<GameChat.Pointer>(o, "pointer").IsVisible)); Shot("4-typing");
    Tap(28); T.Check("Enter sends and closes", Until(() => !open() && view.Last.Text == "hi")); got = Heard(); T.Check("without the game hearing Enter", got == "", got);
    T.Check("the mouse pointer is back", Shown(p, "5-closed")); Do("move 5 5"); T.Check("also after moving", Shown(p, "5-moved"));
    for (int i = 0; i < 5; i++) { Tap(41); Until(open); Do("move 30 20"); Thread.Sleep(150 + i * 200); Tap(i % 2 == 0 ? 41 : 1); Until(() => !open()); bool a = Shown(p, "c" + i + "a"); Do("move -7 4"); bool b = Shown(p, "c" + i + "b"); T.Check("the pointer is back, round " + i, a && b, a + " " + b); } Heard(); Tap(17); got = Heard(); T.Check("the game has its keys back", got == "+W -W", got); Do("button 272 1"); Do("button 272 0"); got = Heard(); T.Check("and its clicks", got.Contains("+mouse") && got.Contains("-mouse"), got);
    Key(17, true); Thread.Sleep(50); Tap(41); Until(open); Thread.Sleep(200); Heard(); Key(17, false); Thread.Sleep(1500); Shot("6-held"); got = Heard(); T.Check("a key held since before is let go for the game", got == "-W", got); T.Check("with the chat still open", open());
    Tap(1); T.Check("Esc closes", Until(() => !open())); got = Heard(); for (int i = 0; i < 6; i++) { Tap(41); bool a = Until(open, 2); Thread.Sleep(300); bool b = open(); Tap(1); bool c = Until(() => !open(), 2); if (!a || !b || !c) { T.Check("opening and closing many times", false, i + ": " + a + b + c); break; } if (i == 5) T.Check("opening and closing many times", true); Thread.Sleep(150); }
    Heard(); Tap(17); got = Heard(); T.Check("the game still has its keys", got == "+W -W", got);
    Until(() => !open()); Dispatcher.UIThread.Post(() => Thread.Sleep(500)); Tap(41); T.Check("a quick tap opens it, also on a slow PC", Until(open)); Tap(41); T.Check("and one more closes it", Until(() => !open()));
    Key(41, true); Until(open); Thread.Sleep(1300); T.Check("holding the chat key doesn't close it again", open()); Key(41, false); Thread.Sleep(100); Tap(41); T.Check("the next press does", Until(() => !open())); Heard();
    Do("button 272 1"); Heard(); Tap(41); Until(open); Do("button 272 0"); got = Heard(); T.Check("a mouse button held since before is let go too", got == "-mouse", got); Tap(41); T.Check("the chat key also closes it", Until(() => !open())); Do("button 272 1"); Do("button 272 0"); got = Heard(); T.Check("and clicks work again", got == "+mouse -mouse", got);
    Do("move 5 5"); T.Check("and the pointer is still there", Shown(p, "7-end")); 
    // As most games do it: no pointer to see, and the mouse held inside the window
    Tap(35); T.Check("a game can hide its pointer", !Shown(p, "8-hidden")); Heard(); var x = X.XOpenDisplay(null); int kept = XGrabPointer(x, (ulong)(long)p.Front().Handle, 1, 4 | 8 | 64, 1, 1, (ulong)(long)p.Front().Handle, 0, 0); X.XSync(x, 0); Thread.Sleep(200); Tap(41); T.Check("it opens while the game holds the mouse", kept == 0 && Until(() => open() && Get<bool>(o, "mouse")), kept + " " + open());
    Thread.Sleep(200); double x0 = Get<double>(o, "px"); Do("move 40 30"); T.Check("and our pointer moves", Until(() => Math.Abs(Get<double>(o, "px") - x0) > 10 && Get<GameChat.Pointer>(o, "pointer").IsVisible), x0 + " " + Get<double>(o, "px")); Tap(23); T.Check("typing too", Until(() => box() == "i"), box()); Tap(1); T.Check("it closes", Until(() => !open())); T.Check("the hidden pointer stays hidden", !Shown(p, "9-hidden")); XUngrabPointer(x, 0); X.XSync(x, 0); Heard(); Tap(17); got = Heard(); T.Check("and the game plays on", got == "+W -W", got); done = true;
  }
}
