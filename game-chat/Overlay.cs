using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Path = System.IO.Path;

// Without this, .NET runs in a 2010 compatibility mode that mangles some web addresses.
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

// The chat service plugs in here. Received may be raised from any thread.
public interface ITransport
{
    event Action<string, string, bool> Received;   // name (null = notice from the app), text, is old history
    void Send(string text);
    string Self { get; }   // your own display name
    string Hint { get; }   // shown in the empty text box
}

// For tests: shows your own messages only, nothing leaves the PC.
public class LocalEcho : ITransport
{
    public event Action<string, string, bool> Received;
    public void Send(string text) { if (Received != null) Received("Me", text, false); }
    public string Self { get { return "Me"; } }
    public string Hint { get { return "Type a message"; } }
}

public class Config
{
    public Key Key = Key.Oem3;
    public bool Local;
    public bool OnlyFullscreen = true;
    public int FadeSeconds = 8;
    public int TextSize = 18;
    public double X = 0, Y = 0.72;   // where the chat sits: 0 = left/top edge, 1 = right/bottom edge
    public string Theme = "Captions";
    public readonly Dictionary<string, string> GameTheme = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public string ThemeFor(string game) { string t; return GameTheme.TryGetValue(game, out t) ? t : Theme; }
    public bool Block;   // false = keep game active, true = full block
    public readonly Dictionary<string, bool> PerGame = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

    public bool FullBlock(string game) { bool b; return PerGame.TryGetValue(game, out b) ? b : Block; }

    public static Config Load(string path)
    {
        var c = new Config();
        if (!File.Exists(path)) return c;
        string section = "";
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.StartsWith("[") && line.EndsWith("]"))
            {
                section = line.Substring(1, line.Length - 2).Trim();
                if (section.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) section = section.Substring(0, section.Length - 4);
                continue;
            }
            int eq = line.IndexOf('=');
            if (line.StartsWith("#") || eq < 1) continue;
            var k = line.Substring(0, eq).Trim().ToLowerInvariant();
            var v = line.Substring(eq + 1).Trim();
            bool b; int n; double d; Key key;
            if (k == "mode")
            {
                var m = v.ToLowerInvariant();
                if (m != "active" && m != "block") throw new Exception("mode in chat.ini must be active or block, not: " + v);
                if (section == "") c.Block = m == "block"; else c.PerGame[section] = m == "block";
            }
            else if (k == "theme") { if (section == "") c.Theme = v; else c.GameTheme[section] = v; }
            else if (section != "") throw new Exception("Only mode and theme can be set per game in chat.ini, not: " + k);
            else if (k == "key") { if (v == "`") c.Key = Key.Oem3; else if (Enum.TryParse(v, true, out key)) c.Key = key; else throw new Exception("Unknown key in chat.ini: " + v); }
            else if (k == "service") c.Local = v.ToLowerInvariant() == "local";
            else if (k == "onlyfullscreen" && bool.TryParse(v, out b)) c.OnlyFullscreen = b;
            else if (k == "fadeseconds" && int.TryParse(v, out n) && n > 0) c.FadeSeconds = Math.Min(n, 30);
            else if (k == "textsize" && int.TryParse(v, out n)) c.TextSize = Math.Max(12, Math.Min(28, n));
            else if (k == "x" && Part(v, out d)) c.X = d;
            else if (k == "y" && Part(v, out d)) c.Y = d;
        }
        return c;
    }

    static bool Part(string v, out double d) { return double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) && d >= 0 && d <= 1; }

    public void Save(string path)
    {
        Func<double, string> num = d => d.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        var o = new List<string> { "# Written by Game chat. Change these in the app, or here while it is closed.",
            "key=" + Key, "theme=" + Theme, "textSize=" + TextSize, "fadeSeconds=" + FadeSeconds, "x=" + num(X), "y=" + num(Y), "onlyFullscreen=" + (OnlyFullscreen ? "true" : "false"),
            "# active = keep the game active, block = block everything", "mode=" + (Block ? "block" : "active") };
        if (Local) o.Add("service=local");
        var games = new SortedSet<string>(PerGame.Keys, StringComparer.OrdinalIgnoreCase); games.UnionWith(GameTheme.Keys);
        foreach (var g in games)
        {
            o.Add(""); o.Add("[" + g + ".exe]");
            bool b; if (PerGame.TryGetValue(g, out b)) o.Add("mode=" + (b ? "block" : "active"));
            string t; if (GameTheme.TryGetValue(g, out t)) o.Add("theme=" + t);
        }
        File.WriteAllLines(path + ".new", o);
        if (File.Exists(path)) File.Replace(path + ".new", path, null); else File.Move(path + ".new", path);
    }
}

static class Win
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint f);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);

    public static IntPtr Layout(IntPtr h) { uint pid; return GetKeyboardLayout(GetWindowThreadProcessId(h, out pid)); }
    public static string ProcessName(IntPtr h)
    {
        uint pid; GetWindowThreadProcessId(h, out pid);
        try { using (var p = System.Diagnostics.Process.GetProcessById((int)pid)) return p.ProcessName; } catch { return ""; }
    }
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    // Windows' own answer to "is a game holding the whole screen exclusively?"
    public static bool ExclusiveFullscreen() { int s; return SHQueryUserNotificationState(out s) == 0 && s == 3; }
    public static readonly IntPtr Topmost = new IntPtr(-1);
    public const int ExStyle = -20, Transparent = 0x20, ToolWindow = 0x80, NoActivate = 0x08000000;

    public static void Style(IntPtr h, int add, int remove)
    { SetWindowLong(h, ExStyle, (GetWindowLong(h, ExStyle) | add) & ~remove); }

    public static bool CoversMonitor(IntPtr h)
    {
        if (h == IntPtr.Zero || h == GetShellWindow()) return false;
        var s = new System.Text.StringBuilder(64); GetClassName(h, s, 64);
        if (s.ToString() == "WorkerW" || s.ToString() == "Progman") return false;
        RECT r; if (!GetWindowRect(h, out r)) return false;
        var m = Forms.Screen.FromHandle(h).Bounds;
        return r.L <= m.Left && r.T <= m.Top && r.R >= m.Right && r.B >= m.Bottom;
    }
}

// Edits a text box that does not have keyboard focus.
public static class Editor
{
    public static void Insert(TextBox t, string s)
    {
        int room = t.MaxLength - (t.Text.Length - t.SelectionLength);
        if (t.MaxLength > 0 && s.Length > room) s = s.Substring(0, Math.Max(0, room));
        if (s == "") return;
        int at = t.SelectionStart;
        t.SelectedText = s; t.Select(at + s.Length, 0);
    }

    public static void Apply(TextBox t, int vk, bool shift, bool ctrl)
    {
        RoutedUICommand c = null;
        switch (vk)
        {
            case 0x08: c = ctrl ? EditingCommands.DeletePreviousWord : EditingCommands.Backspace; break;
            case 0x2E: c = ctrl ? EditingCommands.DeleteNextWord : EditingCommands.Delete; break;
            case 0x25: c = ctrl ? (shift ? EditingCommands.SelectLeftByWord : EditingCommands.MoveLeftByWord) : (shift ? EditingCommands.SelectLeftByCharacter : EditingCommands.MoveLeftByCharacter); break;
            case 0x27: c = ctrl ? (shift ? EditingCommands.SelectRightByWord : EditingCommands.MoveRightByWord) : (shift ? EditingCommands.SelectRightByCharacter : EditingCommands.MoveRightByCharacter); break;
            case 0x24: t.Select(0, shift ? t.SelectionStart + t.SelectionLength : 0); return;
            case 0x23: int from = shift ? t.SelectionStart : t.Text.Length; t.Select(from, t.Text.Length - from); return;
            case 0x41: if (ctrl) t.SelectAll(); return;
            case 0x43: c = ApplicationCommands.Copy; break;
            case 0x58: c = ApplicationCommands.Cut; break;
            case 0x5A: c = ApplicationCommands.Undo; break;
            case 0x56:
                try { if (Clipboard.ContainsText()) Insert(t, Clipboard.GetText().Replace("\r", "").Replace("\n", " ")); }
                catch (COMException) { }   // clipboard busy in another program
                return;
        }
        if (c != null) c.Execute(null, t);
    }
}

public class Overlay
{
    const int HotkeyId = 1;
    readonly Config cfg;
    readonly ITransport transport;
    readonly Window chat = Bare(), shield = Bare();
    readonly ThemeStore themes;
    readonly ChatView view = new ChatView();
    readonly TextBox input;
    readonly KeyGrab grab = new KeyGrab();
    readonly HashSet<string> warnedGames = new HashSet<string>();
    readonly List<string> typed = new List<string>();
    int recall; Key registeredKey;
    readonly DispatcherTimer watch = new DispatcherTimer();
    IntPtr hChat, hShield, game;
    bool open, closing, registered, warned, fullBlock;
    public event Action<string> Problem, GameSeen;

    static Window Bare()
    {
        return new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ShowInTaskbar = false, Topmost = true, ResizeMode = ResizeMode.NoResize, ShowActivated = false };
    }

    public Overlay(Config cfg, ITransport transport, ThemeStore themes)
    {
        this.cfg = cfg; this.transport = transport; this.themes = themes; input = view.Input;

        // Nearly invisible, but solid to the mouse: keeps clicks away from the game while typing.
        shield.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));

        input.PreviewKeyDown += OnKeyDown;
        input.PreviewKeyUp += OnKeyUp;

        chat.Content = view; chat.SizeToContent = SizeToContent.WidthAndHeight;

        hChat = new WindowInteropHelper(chat).EnsureHandle();
        hShield = new WindowInteropHelper(shield).EnsureHandle();
        Win.Style(hChat, Win.Transparent | Win.ToolWindow | Win.NoActivate, 0);
        Win.Style(hShield, Win.ToolWindow | Win.NoActivate, 0);
        HwndSource.FromHwnd(hChat).AddHook(WndProc);
        HwndSource.FromHwnd(hShield).AddHook(ShieldProc);

        chat.Deactivated += delegate { if (open && fullBlock) Close(false); };   // e.g. Alt+Tab
        grab.Text += s => OnUi(() => { Editor.Insert(input, s); view.MoveCaret(); });
        grab.Command += (vk, shift, ctrl) => OnUi(() => { if (!Navigate(vk)) Editor.Apply(input, vk, shift, ctrl); view.MoveCaret(); });
        grab.Finish += send => OnUi(() => { if (send) SendInput(); });
        grab.Released += () => OnUi(() => { input.Clear(); Close(false); });
        transport.Received += (n, t, old) => chat.Dispatcher.BeginInvoke(new Action(() => AddLine(n, t, old)));
        view.Idle += delegate { if (!open) chat.Hide(); };
        watch.Interval = TimeSpan.FromMilliseconds(250);
        watch.Tick += delegate
        {
            if (open && !fullBlock && Win.GetForegroundWindow() != game) Close(false);
            UpdateHotkey();
            WarnIfExclusive();
        };
        Apply(); watch.Start(); UpdateHotkey();
    }

    // Settings changed while running.
    public void Apply() { Wear(Win.ProcessName(Win.GetForegroundWindow())); view.TextSize = cfg.TextSize; view.FadeSeconds = cfg.FadeSeconds; if (registered && registeredKey != cfg.Key) Unregister(); warned = false; }

    void Wear(string game) { var t = themes.Get(cfg.ThemeFor(game)); if (view.Theme != t) view.Theme = t; }

    // Said once per game: otherwise chat just seems broken there.
    void WarnIfExclusive()
    {
        if (!Win.ExclusiveFullscreen()) return;
        var name = Win.ProcessName(Win.GetForegroundWindow());
        if (name != "" && warnedGames.Add(name) && Problem != null)
            Problem(name + " is in exclusive fullscreen, so chat may not show over it. In the game's video settings, choose borderless or windowed fullscreen.");
    }

    void Unregister() { Win.UnregisterHotKey(hChat, HotkeyId); registered = false; }

    // Page Up/Down scroll the history; Up/Down bring back what you sent before.
    bool Navigate(int vk)
    {
        if (vk == 0x21 || vk == 0x22) { view.Page(vk == 0x21 ? -1 : 1); return true; }
        if (vk != 0x26 && vk != 0x28) return false;
        recall = Math.Max(0, Math.Min(typed.Count, recall + (vk == 0x26 ? -1 : 1)));
        input.Text = recall < typed.Count ? typed[recall] : ""; input.Select(input.Text.Length, 0);
        return true;
    }

    // The key is only claimed while a fullscreen window is in front, so it types normally elsewhere.
    void UpdateHotkey()
    {
        bool want = open || !cfg.OnlyFullscreen || Win.CoversMonitor(Win.GetForegroundWindow());
        if (want == registered) return;
        if (!want) { Unregister(); return; }
        registered = Win.RegisterHotKey(hChat, HotkeyId, 0x4000 /* no repeat */, (uint)KeyInterop.VirtualKeyFromKey(cfg.Key));
        registeredKey = cfg.Key;
        if (!registered && !warned) { warned = true; if (Problem != null) Problem("Another program is already using " + MainWindow.KeyName(cfg.Key) + ". Pick a different chat key."); }
    }

    IntPtr WndProc(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == 0x0312 && w.ToInt32() == HotkeyId) { handled = true; if (open) Close(true); else Open(); }
        return IntPtr.Zero;
    }

    // Runs on the UI thread, and only if the chat is still open by then.
    void OnUi(Action a) { chat.Dispatcher.BeginInvoke(new Action(() => { if (open && !fullBlock) a(); })); }

    void SendInput()
    {
        var text = input.Text.Trim();
        input.Clear();
        if (text == "") return;
        typed.Remove(text); typed.Add(text); if (typed.Count > 30) typed.RemoveAt(0);
        transport.Send(text);
    }

    // Clicks on the shield are swallowed without taking focus from the chat box.
    static IntPtr ShieldProc(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg != 0x21 /* WM_MOUSEACTIVATE */) return IntPtr.Zero;
        handled = true; return new IntPtr(4 /* no activate, eat click */);
    }

    void Open()
    {
        game = Win.GetForegroundWindow();
        var name = Win.ProcessName(game);
        fullBlock = cfg.FullBlock(name); if (GameSeen != null) GameSeen(name);
        Wear(name);
        // If the keys cannot be caught, taking focus still keeps typing out of the game.
        if (!fullBlock && !grab.Start(KeyInterop.VirtualKeyFromKey(cfg.Key), Win.Layout(game))) fullBlock = true;
        open = true; closing = false; recall = typed.Count;
        shield.Cursor = fullBlock ? null : Cursors.None;
        var m = Forms.Screen.FromHandle(game).Bounds;
        shield.Show();
        Win.SetWindowPos(hShield, Win.Topmost, m.Left, m.Top, m.Width, m.Height, 0x10);
        view.Hint = transport.Hint; view.SetOpen(true);
        Place(m);
        if (!fullBlock) { view.ShowOwnCaret = true; return; }
        Win.Style(hChat, 0, Win.Transparent | Win.NoActivate);
        Win.SetForegroundWindow(hChat);
        chat.Activate(); input.Focus(); Keyboard.Focus(input);
    }

    void Close(bool returnToGame)
    {
        open = false; closing = false;
        if (!fullBlock) grab.Stop();
        view.SetOpen(false);
        shield.Hide();
        Win.Style(hChat, Win.Transparent | Win.NoActivate, 0);
        if (returnToGame && fullBlock) Win.SetForegroundWindow(game);
    }

    void OnKeyDown(object s, KeyEventArgs e)
    {
        if (closing) { e.Handled = true; return; }
        if (e.Key == Key.Enter)
        {
            SendInput(); closing = true; e.Handled = true;
        }
        else if (e.Key == Key.Escape) { closing = true; e.Handled = true; }
        else if (Navigate(KeyInterop.VirtualKeyFromKey(e.Key))) e.Handled = true;
    }

    // Hand control back on release, so the game never sees the Enter/Esc that closed the chat.
    void OnKeyUp(object s, KeyEventArgs e)
    {
        if (closing && (e.Key == Key.Enter || e.Key == Key.Escape)) { e.Handled = true; input.Clear(); Close(true); }
    }

    void Place(System.Drawing.Rectangle m)
    {
        chat.Show(); chat.UpdateLayout();
        Win.RECT r; Win.GetWindowRect(hChat, out r);
        int w = r.R - r.L, h = r.B - r.T, edge = 16;
        Win.SetWindowPos(hChat, Win.Topmost, m.Left + edge + (int)(cfg.X * (m.Width - w - 2 * edge)), m.Top + edge + (int)(cfg.Y * (m.Height - h - 2 * edge)), 0, 0, 0x11);
    }

    void AddLine(string name, string text, bool old)
    {
        if (!open) Wear(Win.ProcessName(Win.GetForegroundWindow()));
        view.Add(name, text, old, name != null && name == transport.Self);
        if (!old && !open) Place(Forms.Screen.FromHandle(Win.GetForegroundWindow()).Bounds);   // history waits until the chat is opened
    }
}

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // A different settings file means a separate copy with its own window.
        var id = "GameChatOverlay" + (args.Length > 0 ? "." + Path.GetFullPath(args[0]).ToLowerInvariant().Replace('\\', '/') : "");
        bool first;
        using (var mutex = new Mutex(true, id, out first))
        {
            // Starting it again just brings up the window of the running one.
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, id + ".Show"))
            {
                if (!first) { show.Set(); return; }
                try
                {
                    var path = args.Length > 0 ? args[0] : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "chat.ini");
                    var cfg = Config.Load(path);
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    var matrix = cfg.Local ? null : new Matrix(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GameChat", "login.dat"), url => System.Diagnostics.Process.Start(url));
                    var themes = new ThemeStore(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "themes"));
                    var main = new MainWindow(cfg, matrix, path, themes);
                    var overlay = new Overlay(cfg, matrix == null ? (ITransport)new LocalEcho() : matrix, themes);
                    overlay.Problem += m => { main.Tell(m); main.Notify(m); };
                    overlay.GameSeen += main.SawGame;
                    main.Changed += overlay.Apply;
                    main.QuitAsked += () => app.Shutdown();
                    main.StartTray();
                    if (matrix != null) { matrix.Resume(); main.Open(); }
                    ThreadPool.RegisterWaitForSingleObject(show, delegate { app.Dispatcher.BeginInvoke(new Action(main.Open)); }, null, -1, false);
                    app.Run();
                    main.RemoveTray();
                }
                catch (Exception ex) { MessageBox.Show(ex.Message, "Game chat"); }
            }
        }
    }
}
