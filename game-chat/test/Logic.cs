// Checks key handling, editing and settings directly: installs no hook and opens no window.
using System; using System.Collections.Generic; using System.IO; using System.Reflection; using System.Windows; using System.Windows.Controls;
static class Logic {
  static int fails; static KeyGrab g; static TextBox box; static List<string> log = new List<string>();
  static void Check(string n, bool ok, string got) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + n + (ok ? "" : "   got: " + got)); if (!ok) fails++; }
  static object F(string n) { return typeof(KeyGrab).GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(g); }
  static bool K(int vk, bool down) { return (bool)typeof(KeyGrab).GetMethod("OnKey", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(g, new object[] { vk, Map((uint)vk, 0), down }); }
  [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")] static extern uint Map(uint c, uint t);
  [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetKeyboardLayoutList(int n, IntPtr[] l);
  static bool Tap(int vk) { return K(vk, true) & K(vk, false); }
  static void Type(string s) { foreach (char c in s) Tap(c); }
  static void Reset() { foreach (var f in new[] { "held", "swallowed", "mods" }) ((HashSet<int>)F(f)).Clear();
    typeof(KeyGrab).GetField("ending", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(g, 0); typeof(KeyGrab).GetField("draining", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(g, false); box.Clear(); log.Clear(); }
  static void Set(string f, object v) { typeof(KeyGrab).GetField(f, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(g, v); }
  [STAThread] static int Main() {
    g = new KeyGrab(); box = new TextBox { MaxLength = 40 }; box.Measure(new Size(400, 40)); box.Arrange(new Rect(0, 0, 400, 40));
    var l = new IntPtr[1]; GetKeyboardLayoutList(1, l); Set("layout", l[0]); Set("chatKey", 0xC0);
    g.Text += s => Editor.Insert(box, s); g.Command += (a, b, c) => Editor.Apply(box, a, b, c); g.Finish += s => log.Add("finish " + s); g.Released += () => log.Add("released");
    Type("HELLO W"); K(0xA0, true); Tap('A'); K(0xA0, false); Type("SD"); Check("typing and Shift", box.Text == "hello wAsd", box.Text);
    Tap(8); Tap(0x25); Type("X"); Check("Backspace, arrow, insert", box.Text == "hello wAxs", box.Text);
    Tap(0x24); Type("Z"); Tap(0x23); Type("Q"); Check("Home and End", box.Text == "zhello wAxsq", box.Text);
    K(0xA0, true); Tap(0x25); Tap(0x25); K(0xA0, false); Type("P"); Check("Shift+arrows replace selection", box.Text == "zhello wAxp", box.Text);
    K(0xA2, true); Tap(8); K(0xA2, false); Check("Ctrl+Backspace deletes a word", box.Text.TrimEnd() == "zhello", box.Text);
    K(0xA2, true); Tap('A'); K(0xA2, false); Type("NEW"); Check("Ctrl+A then type", box.Text == "new", box.Text);
    Type(new string('A', 60)); Check("length limit", box.Text.Length == 40, box.Text.Length.ToString());
    Reset(); ((HashSet<int>)F("held")).Add('W'); Check("held W: repeats hidden, release reaches game", K('W', true) && !K('W', false) && box.Text == "", box.Text);
    Check("Alt+Tab passes through, Alt+F4 does not", !K(0xA4, true) && !K(9, true) && K(0x73, true) && !K(0xA4, false), "");
    Reset(); K('D', true); Check("Enter hidden and finishes", K(0x0D, true) && string.Join(",", log) == "finish True", string.Join(",", log));
    Reset(); K('D', true); Tap(0x1B); Check("Esc cancels, closes on release", string.Join(",", log) == "finish False,released", string.Join(",", log));
    Reset(); Tap(0xC0); Check("chat key closes and types nothing", string.Join(",", log) == "finish False,released" && box.Text == "", string.Join(",", log));
    Reset(); Set("draining", true); ((HashSet<int>)F("swallowed")).Add('D'); Check("after closing: leftover key hidden, new key reaches game", K('D', true) && !K('E', true) && K('D', false), "");
    var p = Path.GetTempFileName(); File.WriteAllText(p, "mode=active\n[Shooter.exe]\nmode=block\n"); var c1 = Config.Load(p); Check("per-game mode", !c1.FullBlock("Other") && c1.FullBlock("shooter"), "");
    File.WriteAllText(p, "mode=nope"); bool threw = false; try { Config.Load(p); } catch { threw = true; } File.Delete(p); Check("bad mode is reported", threw, "");
    var shipped = Config.Load(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "chat.ini")); Check("shipped chat.ini loads, active by default", !shipped.FullBlock("NeedForSpeedHeat"), "");
    var q = Path.GetTempFileName(); var w = new Config { Key = System.Windows.Input.Key.F8, TextSize = 22, X = 0.25, Y = 1, FadeSeconds = 12, OnlyFullscreen = false, Block = true }; w.PerGame["My Game"] = false; w.Theme = "Radio"; w.GameTheme["Other"] = "Tavern"; w.Save(q); var r = Config.Load(q); File.Delete(q);
    Check("settings survive saving", r.Key == w.Key && r.TextSize == 22 && r.X == 0.25 && r.Y == 1 && r.FadeSeconds == 12 && !r.OnlyFullscreen && r.Block && !r.FullBlock("my game") && r.FullBlock("x") && r.ThemeFor("x") == "Radio" && r.ThemeFor("other") == "Tavern", "");
    Check("only sensible chat keys allowed", MainWindow.Usable(System.Windows.Input.Key.Oem3) && MainWindow.Usable(System.Windows.Input.Key.F8) && !MainWindow.Usable(System.Windows.Input.Key.A) && !MainWindow.Usable(System.Windows.Input.Key.Enter) && !MainWindow.Usable(System.Windows.Input.Key.Space), "");
    var v = new ChatView { FadeSeconds = 5 }; v.Add("a", "old", true, false); Check("history stays hidden while playing", v.ShownLines == 0, v.ShownLines.ToString());
    for (int i = 0; i < 9; i++) v.Add("a", "m" + i, false, false); Check("at most six messages while playing", v.ShownLines == 6, v.ShownLines.ToString());
    v.SetOpen(true); Check("opening shows everything", v.ShownLines == 10, v.ShownLines.ToString()); v.SetOpen(false); Check("closing goes back to six", v.ShownLines == 6, v.ShownLines.ToString());
    bool idle = false; v.Idle += () => idle = true; v.Expire(DateTime.UtcNow.AddSeconds(6)); var until = DateTime.UtcNow.AddSeconds(2);
    while (DateTime.UtcNow < until && !idle) { v.Dispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.Background); System.Threading.Thread.Sleep(20); }
    Check("messages that are not due yet stay up", !idle && v.ShownLines == 6, v.ShownLines.ToString());
    var shippedThemes = new ThemeStore(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "themes")); int count = 0; foreach (var t in shippedThemes.All) count++;
    Check("all shipped themes load", count == 5 && shippedThemes.Problem == "", count + " " + shippedThemes.Problem);
    var td = Path.Combine(Path.GetTempPath(), "gamechat-themes-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(td); try {
      var tf = Path.Combine(td, "Mine.theme"); File.WriteAllText(tf, "own=#112233\nfuture=thing"); var st = new ThemeStore(td); Check("own theme loads, unknown settings ignored", st.Has("mine") && st.Problem == "", st.Problem);
      File.WriteAllText(tf, "own=oops!"); Check("broken edit is explained and the last good version kept", st.Refresh() && st.Problem.Contains("Mine.theme: own must be a color") && st.Has("Mine") && !st.Refresh(), st.Problem);
      foreach (var bad in new[] { "file:///c:/x/#Evil", "http://example.com/#Evil", "\\\\server\\share\\#Evil", "./#Evil" }) { File.WriteAllText(tf, "font=" + bad); threw = false; try { Theme.Load(tf); } catch { threw = true; } if (!threw) break; }
      Check("themes can't load fonts from files or the internet", threw, ""); Check("missing theme falls back to Captions", st.Get("gone").Name == "Captions", "");
    } finally { Directory.Delete(td, true); }
    Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED"); return fails;
  }
}
