using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

// The one window (setup, room and settings) and the tray icon that opens it.
public class MainWindow
{
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);

    readonly Config cfg; readonly Matrix matrix; readonly string configPath; readonly ThemeStore themes;
    public readonly FrameworkElement Root;
    readonly ChatView preview = new ChatView();
    readonly DispatcherTimer refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) }, save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
    readonly SortedSet<string> seen = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
    Window window; Forms.NotifyIcon tray;
    CancellationTokenSource signingIn; bool busy, loading, picking, told; Point? grip;
    public event Action Changed;
    public event Action QuitAsked;

    T Get<T>(string name) where T : class { return (T)Root.FindName(name); }

    public MainWindow(Config cfg, Matrix matrix, string configPath, ThemeStore themes)
    {
        this.cfg = cfg; this.matrix = matrix; this.configPath = configPath; this.themes = themes;
        using (var s = typeof(MainWindow).Assembly.GetManifestResourceStream("Window.xaml")) Root = (FrameworkElement)XamlReader.Load(s);
        seen.UnionWith(cfg.PerGame.Keys); seen.UnionWith(cfg.GameTheme.Keys);

        var screen = Get<Canvas>("Screen");
        preview.FadeSeconds = 1000000;
        preview.Add("Rin", "who's up for one more race?", false, false);
        preview.Add("You", "give me two minutes", false, true);
        preview.IsHitTestVisible = true; preview.Cursor = Cursors.SizeAll; preview.Hint = "Type here"; preview.Input.IsHitTestVisible = false; preview.Input.Focusable = false;
        preview.SetOpen(true);
        screen.Children.Add(preview);
        preview.Focusable = true; System.Windows.Automation.AutomationProperties.SetName(preview, "Chat position. Use the arrow keys to move it.");
        preview.KeyDown += (o, e) =>
        {
            double dx = e.Key == Key.Left ? -.02 : e.Key == Key.Right ? .02 : 0, dy = e.Key == Key.Up ? -.02 : e.Key == Key.Down ? .02 : 0;
            if (dx == 0 && dy == 0) return;
            cfg.X = Fraction(cfg.X + dx, 1); cfg.Y = Fraction(cfg.Y + dy, 1); e.Handled = true; PlacePreview(); Edited();
        };
        preview.MouseLeftButtonDown += (o, e) => { preview.Focus(); grip = e.GetPosition(preview); preview.CaptureMouse(); };
        preview.MouseLeftButtonUp += delegate { grip = null; preview.ReleaseMouseCapture(); };
        preview.MouseMove += (o, e) =>
        {
            if (grip == null) return;
            var p = e.GetPosition(screen);
            cfg.X = Fraction(p.X - grip.Value.X, screen.Width - preview.Width); cfg.Y = Fraction(p.Y - grip.Value.Y, screen.Height - preview.Height);
            PlacePreview(); Edited();
        };

        var size = Get<Slider>("SizeSlider"); var fade = Get<Slider>("FadeSlider");
        size.ValueChanged += delegate { if (!loading) { cfg.TextSize = (int)size.Value; Edited(); ShowSettings(); } };
        fade.ValueChanged += delegate { if (!loading) { cfg.FadeSeconds = (int)fade.Value; Edited(); ShowSettings(); } };
        var full = Get<CheckBox>("Fullscreen"); full.Click += delegate { cfg.OnlyFullscreen = full.IsChecked == true; Edited(); };
        Get<RadioButton>("ModeActive").Checked += delegate { if (!loading) { cfg.Block = false; Edited(); ShowGames(); } };
        Get<RadioButton>("ModeBlock").Checked += delegate { if (!loading) { cfg.Block = true; Edited(); ShowGames(); } };

        var key = Get<Button>("KeyButton");
        key.Click += delegate { picking = true; key.Content = "Press a key"; };
        key.LostKeyboardFocus += delegate { if (picking) { picking = false; ShowSettings(); } };
        Root.PreviewKeyDown += (o, e) => { if (picking) { e.Handled = true; PickKey(e.Key == Key.System ? e.SystemKey : e.Key); } };

        On("SignIn", () => { signingIn = new CancellationTokenSource(); var c = signingIn.Token; var server = Get<TextBox>("Server").Text; Run(() => matrix.SignIn(server, c)); });
        On("CancelSignIn", () => { if (signingIn != null) signingIn.Cancel(); });
        On("Join", () => { var l = Get<TextBox>("Link"); if (l.Text.Trim() == "") Tell("Paste the invite link a friend sent you."); else { var t = l.Text; Run(() => matrix.JoinRoom(t), () => l.Clear()); } });
        On("Create", () => { var n = Get<TextBox>("NewName"); if (n.Text.Trim() == "") Tell("Give the room a name first."); else { var t = n.Text.Trim(); Run(() => matrix.CreateRoom(t), () => n.Clear()); } });
        On("Copy", CopyLink);
        var letIn = Get<CheckBox>("LetIn"); letIn.Click += delegate { bool on = letIn.IsChecked == true; Run(() => matrix.SetOpen(on)); };
        On("Leave", () => { if (Sure("Leave this room? You'll need an invite link to come back.", "Leave room")) Run(matrix.LeaveRoom); });
        On("SignOut", () => { if (Sure("Sign out of " + matrix.User + "?", "Sign out")) Run(matrix.SignOut); });
        On("Quit", () => { Flush(); if (QuitAsked != null) QuitAsked(); });
        Submit("Server", "SignIn"); Submit("Link", "Join"); Submit("NewName", "Create");

        On("ThemeFolder", () => { Directory.CreateDirectory(themes.Folder); System.Diagnostics.Process.Start(themes.Folder); });
        refresh.Tick += delegate { ShowRoom(); if (themes.Refresh()) { Tell(themes.Problem); ShowThemes(); ShowGames(); if (Changed != null) Changed(); } };
        save.Tick += delegate { Flush(); };
        ShowSettings(); ShowThemes(); ShowGames(); ShowRoom(); Tell(themes.Problem);
    }

    static double Fraction(double at, double room) { return room <= 0 ? 0 : Math.Max(0, Math.Min(1, at / room)); }
    void On(string button, Action a) { Get<Button>(button).Click += delegate { Tell(""); a(); }; }
    void Submit(string box, string button) { Get<TextBox>(box).KeyDown += (o, e) => { if (e.Key == Key.Enter) Get<Button>(button).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }; }
    public void Tell(string text) { Get<TextBlock>("Notice").Text = text; }

    // ---- Settings: applied at once, saved shortly after.

    void Edited() { save.Stop(); save.Start(); if (Changed != null) Changed(); }

    public void Flush()
    {
        if (!save.IsEnabled) return;
        save.Stop();
        try { cfg.Save(configPath); }
        catch (Exception e) { Tell("Your settings work now but couldn't be saved: " + e.Message); }
    }

    void PlacePreview()
    {
        var s = Get<Canvas>("Screen");
        Canvas.SetLeft(preview, cfg.X * (s.Width - preview.Width)); Canvas.SetTop(preview, cfg.Y * (s.Height - preview.Height));
    }

    void ShowSettings()
    {
        loading = true;
        Get<Button>("KeyButton").Content = KeyName(cfg.Key);
        Get<Slider>("SizeSlider").Value = cfg.TextSize; Get<TextBlock>("SizeLabel").Text = "Text size: " + cfg.TextSize;
        Get<Slider>("FadeSlider").Value = cfg.FadeSeconds; Get<TextBlock>("FadeLabel").Text = "Messages stay for " + cfg.FadeSeconds + " seconds";
        Get<CheckBox>("Fullscreen").IsChecked = cfg.OnlyFullscreen;
        Get<RadioButton>(cfg.Block ? "ModeBlock" : "ModeActive").IsChecked = true;
        preview.TextSize = cfg.TextSize; PlacePreview();
        loading = false;
    }

    // Each choice is a real message drawn in that look.
    void ShowThemes()
    {
        var list = Get<WrapPanel>("Themes"); list.Children.Clear();
        var current = themes.Get(cfg.Theme); preview.Theme = current;
        foreach (var theme in themes.All)
        {
            var t = theme;
            var sample = new TextBlock { FontFamily = t.Font, FontSize = 14, Foreground = t.Text, FontWeight = t.BoldText ? FontWeights.SemiBold : FontWeights.Normal };
            sample.Inlines.Add(new System.Windows.Documents.Run("Rin" + t.Separator) { Foreground = t.People[0], FontWeight = t.BoldNames ? FontWeights.Bold : FontWeights.Normal });
            sample.Inlines.Add(new System.Windows.Documents.Run("ready?"));
            if (t.Shadow) sample.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 1 };
            var plate = new Border { Child = sample, Background = t.Plate, BorderBrush = t.Edge, BorderThickness = new Thickness(t.Edge == null ? 0 : 1), CornerRadius = new CornerRadius(t.Corner), Padding = new Thickness(7, 2, 7, 3), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var scene = new Border { Child = plate, Height = 46, CornerRadius = new CornerRadius(3), Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x5E, 0x7F, 0x86)) };
            var all = new StackPanel(); all.Children.Add(scene); all.Children.Add(new TextBlock { Text = t.Name, Margin = new Thickness(2, 5, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            var r = new RadioButton { Content = all, Width = 132, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(6), GroupName = "theme", IsChecked = t == current, ToolTip = t.Author == "" ? null : "By " + t.Author };
            System.Windows.Automation.AutomationProperties.SetName(r, t.Name);
            r.Checked += delegate { cfg.Theme = t.Name; preview.Theme = t; Edited(); ShowGames(); };
            list.Children.Add(r);
        }
    }

    ContextMenu ThemeMenu(string game)
    {
        var menu = new ContextMenu();
        Action<string, string> add = (label, theme) =>
        {
            string now; cfg.GameTheme.TryGetValue(game, out now);
            var i = new MenuItem { Header = label, IsChecked = theme == null ? now == null : string.Equals(now, theme, StringComparison.OrdinalIgnoreCase) };
            i.Click += delegate { if (theme == null) cfg.GameTheme.Remove(game); else cfg.GameTheme[game] = theme; Edited(); ShowGames(); };
            menu.Items.Add(i);
        };
        add("Same as everywhere (" + themes.Get(cfg.Theme).Name + ")", null); menu.Items.Add(new Separator());
        foreach (var t in themes.All) add(t.Name, t.Name);
        return menu;
    }

    public void SawGame(string name) { if (name != "" && seen.Add(name)) ShowGames(); }

    void ShowGames()
    {
        var list = Get<StackPanel>("Games"); list.Children.Clear();
        Get<TextBlock>("GamesNote").Visibility = seen.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var name in seen)
        {
            var g = name; bool block = cfg.FullBlock(g);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var option in new[] { true, false })
            {
                bool value = option;
                var r = new RadioButton { Content = value ? "Block everything" : "Keep active", GroupName = "game " + g, IsChecked = block == value, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(6, 0, 0, 0) };
                r.Checked += delegate { if (value == cfg.Block) cfg.PerGame.Remove(g); else cfg.PerGame[g] = value; Edited(); };
                DockPanel.SetDock(r, Dock.Right); row.Children.Add(r);
            }
            var look = new Button { Content = themes.Get(cfg.ThemeFor(g)).Name, Padding = new Thickness(10, 5, 10, 5), MinWidth = 84, ToolTip = "Look for this game" };
            look.Click += delegate { var m = ThemeMenu(g); m.PlacementTarget = look; m.IsOpen = true; };
            DockPanel.SetDock(look, Dock.Right); row.Children.Add(look);
            row.Children.Add(new TextBlock { Text = g, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            list.Children.Add(row);
        }
    }

    // A chat key must be one you never need inside a message.
    public static bool Usable(Key k)
    {
        return k >= Key.F1 && k <= Key.F24 && k != Key.F12 || k == Key.Insert || k == Key.Pause || k == Key.Scroll || k == Key.Oem3 || k == Key.Oem5 || k == Key.Oem102 || k == Key.Oem8;
    }

    void PickKey(Key k)
    {
        if (k == Key.Escape) { picking = false; ShowSettings(); return; }
        if (!Usable(k)) { Tell("Pick a key you don't type with, such as ` or F8 or Insert. Press Esc to keep the current one."); return; }
        picking = false; cfg.Key = k; Tell(""); Edited(); ShowSettings();
    }

    public static string KeyName(Key k)
    {
        if (k >= Key.Oem1 && k <= Key.Oem102) { uint c = MapVirtualKey((uint)KeyInterop.VirtualKeyFromKey(k), 2) & 0xFFFF; if (c == '`') return "` (above Tab)"; if (c > 32) return ((char)c).ToString(); }
        return k == Key.Scroll ? "Scroll Lock" : k.ToString();
    }

    // ---- Room

    public void ShowRoom()
    {
        if (matrix == null) return;
        bool waiting = signingIn != null, signedIn = matrix.SignedIn, inRoom = matrix.InRoom;
        Show("Waiting", waiting); Show("SignedOut", !waiting && !signedIn); Show("NoRoom", !waiting && signedIn && !inRoom); Show("InRoom", !waiting && inRoom); Show("SignOut", !waiting && signedIn);
        foreach (var b in new[] { "SignIn", "Join", "Create", "Leave", "SignOut" }) Get<Button>(b).IsEnabled = !busy;
        if (!inRoom) return;
        Get<TextBlock>("RoomName").Text = matrix.RoomName ?? "Your room";
        Get<TextBlock>("RoomStatus").Text = matrix.Status.StartsWith("Connected") ? "Connected as " + matrix.User : matrix.Status;
        var letIn = Get<CheckBox>("LetIn"); letIn.IsEnabled = !busy; if (!busy) letIn.IsChecked = matrix.RoomOpen;
    }

    void Show(string name, bool on) { Get<FrameworkElement>(name).Visibility = on ? Visibility.Visible : Visibility.Collapsed; }

    async void CopyLink()
    {
        try { Clipboard.SetText(matrix.InviteLink()); } catch (COMException) { Tell("Another program is using the clipboard. Try again."); return; }
        var b = Get<Button>("Copy"); b.Content = "Invite link copied"; await Task.Delay(2000); b.Content = "Copy invite link";
    }

    async void Run(Action work, Action done = null)
    {
        busy = true; ShowRoom();
        try { await Task.Run(work); if (done != null) done(); }
        catch (OperationCanceledException) { if (signingIn == null) Tell("The server took too long to answer. Try again."); }
        catch (Exception e) { Tell(Matrix.Friendly(e)); }
        bool wasSigningIn = signingIn != null;
        busy = false; signingIn = null; ShowRoom();
        if (wasSigningIn && matrix.SignedIn) Open();
    }

    bool Sure(string question, string title) { return MessageBox.Show(window, question, title, MessageBoxButton.OKCancel) == MessageBoxResult.OK; }

    // ---- Window and tray icon

    static System.Drawing.Icon DrawIcon()
    {
        using (var b = new System.Drawing.Bitmap(32, 32)) using (var g = System.Drawing.Graphics.FromImage(b))
        using (var dark = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(23, 36, 48))) using (var yellow = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 200, 87)))
        {
            g.FillRectangle(yellow, 1, 4, 30, 24); g.FillRectangle(dark, 4, 7, 24, 18); g.FillRectangle(yellow, 7, 11, 8, 4); g.FillRectangle(System.Drawing.Brushes.White, 17, 11, 8, 4); g.FillRectangle(System.Drawing.Brushes.White, 7, 18, 14, 4);
            return System.Drawing.Icon.FromHandle(b.GetHicon());
        }
    }

    public void StartTray()
    {
        var icon = DrawIcon();
        tray = new Forms.NotifyIcon { Icon = icon, Text = "Game chat", Visible = true };
        tray.MouseClick += (o, e) => { if (e.Button == Forms.MouseButtons.Left) Open(); };
        tray.ContextMenu = new Forms.ContextMenu(new[] { new Forms.MenuItem("Open Game chat", delegate { Open(); }) { DefaultItem = true }, new Forms.MenuItem("Quit", delegate { Flush(); if (QuitAsked != null) QuitAsked(); }) });
        var area = SystemParameters.WorkArea;
        window = new Window { Title = "Game chat", Content = Root, Width = Math.Min(940, area.Width), Height = Math.Min(760, area.Height), MinWidth = 860, MinHeight = 480, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Icon = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()) };
        window.Closing += (o, e) => { e.Cancel = true; Flush(); refresh.Stop(); window.Hide(); if (!told) { told = true; Notify("Chat is still running. Click this icon to open it again."); } };
    }

    public void Open() { ShowRoom(); refresh.Start(); window.Show(); if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal; window.Activate(); }
    public void Notify(string text) { if (tray != null) tray.ShowBalloonTip(8000, "Game chat", text, Forms.ToolTipIcon.None); }
    public void RemoveTray() { if (tray != null) tray.Dispose(); }
}
