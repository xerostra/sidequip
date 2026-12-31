using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace GameChat
{
public partial class MainView : UserControl { public MainView() { AvaloniaXamlLoader.Load(this); } }

// The one window: setup, room and settings.
public class MainWindow
{
    readonly Config cfg; readonly Matrix matrix; readonly string configPath; readonly ThemeStore themes; readonly IPlatform platform;
    public readonly MainView Root = new MainView();
    readonly ChatView preview = new ChatView();
    readonly DispatcherTimer refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) }, save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
    readonly SortedSet<string> seen = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
    Window window; string asked;
    CancellationTokenSource signingIn; bool busy, loading, picking;
    public event Action Changed;
    public event Action QuitAsked, GalleryAsked; public event Action<bool> PauseAsked; public Func<IEnumerable<string>> Recent = () => new string[0]; bool stopped;
    public event Action<string> PlaceAsked;   // for one game, or "" for all

    public T Get<T>(string name) where T : Control { return Root.FindControl<T>(name); }

    public MainWindow(Config cfg, Matrix matrix, string configPath, ThemeStore themes, IPlatform platform)
    {
        this.cfg = cfg; this.matrix = matrix; this.configPath = configPath; this.themes = themes; this.platform = platform;
        seen.UnionWith(cfg.PerGame.Keys); seen.UnionWith(cfg.GameShow.Keys); seen.UnionWith(cfg.GameTheme.Keys); seen.UnionWith(cfg.GameSpot.Keys);

        var screen = Get<Canvas>("Screen");
        preview.FadeSeconds = 1000000;
        preview.Add(new Message { Name = "Rin", Text = "who's up for one more race?", Old = false }, false);
        preview.Add(new Message { Name = "You", Text = "give me two minutes", Old = false }, true);
        preview.IsHitTestVisible = false; preview.Hint = "Type here"; preview.Input.Focusable = false;
        preview.SetOpen(true); screen.Children.Add(preview);
        On("Place", () => { if (PlaceAsked != null) PlaceAsked(""); });

        var size = Get<Slider>("SizeSlider"); var fade = Get<Slider>("FadeSlider");
        size.ValueChanged += delegate { if (!loading) { cfg.Everywhere.TextSize = (int)size.Value; Edited(); ShowSettings(); } };
        fade.ValueChanged += delegate { if (!loading) { cfg.FadeSeconds = (int)fade.Value; Edited(); ShowSettings(); } };
        var every = Get<CheckBox>("Everywhere"); every.Click += delegate { cfg.ShowEverywhere = every.IsChecked == true; foreach (var g in cfg.GameShow.Where(x => x.Value == cfg.ShowEverywhere).Select(x => x.Key).ToArray()) cfg.GameShow.Remove(g); Edited(); ShowSettings(); ShowGames(); };
        On("AddProgram", () => ProgramMenu().Open(Get<Button>("AddProgram"))); On("Pause", () => { if (PauseAsked != null) PauseAsked(!stopped); });
        var pics = Get<CheckBox>("Pictures"); pics.Click += delegate { cfg.Pictures = pics.IsChecked == true; Edited(); };
        var keep = Get<CheckBox>("KeepPins"); keep.Click += delegate { cfg.PinsWhilePlaying = keep.IsChecked == true; Edited(); };
        Get<RadioButton>("ModeActive").IsCheckedChanged += (o, e) => { if (!loading && ((RadioButton)o).IsChecked == true) { cfg.Block = false; Edited(); ShowGames(); } };
        Get<RadioButton>("ModeBlock").IsCheckedChanged += (o, e) => { if (!loading && ((RadioButton)o).IsChecked == true) { cfg.Block = true; Edited(); ShowGames(); } };

        var key = Get<Button>("KeyButton");
        key.Click += delegate { picking = true; key.Content = "Press a key"; };
        key.LostFocus += delegate { if (picking) { picking = false; ShowSettings(); } };
        Root.AddHandler(InputElement.KeyDownEvent, (o, e) => { if (picking) { e.Handled = true; PickKey(e.Key); } }, RoutingStrategies.Tunnel);

        On("SignIn", () => { signingIn = new CancellationTokenSource(); var c = signingIn.Token; var server = Get<TextBox>("Server").Text ?? ""; Run(() => matrix.SignIn(server, c)); });
        On("CancelSignIn", () => { if (signingIn != null) signingIn.Cancel(); });
        On("Join", () => { var l = Get<TextBox>("Link"); if ((l.Text ?? "").Trim() == "") Tell("Paste the invite link a friend sent you."); else { var t = l.Text; Run(() => matrix.JoinRoom(t), () => l.Clear()); } });
        On("Create", () => { var n = Get<TextBox>("NewName"); if ((n.Text ?? "").Trim() == "") Tell("Give the room a name first."); else { var t = n.Text.Trim(); Run(() => matrix.CreateRoom(t), () => n.Clear()); } });
        On("Copy", CopyLink);
        var letIn = Get<CheckBox>("LetIn"); letIn.Click += delegate { bool on = letIn.IsChecked == true; Run(() => matrix.SetOpen(on)); };
        On("Leave", () => { if (Sure("Leave", "Leave room? You'll need a link to return")) Run(matrix.LeaveRoom); });
        On("SignOut", () => { if (Sure("SignOut", "Really sign out?")) Run(matrix.SignOut); });
        On("Quit", Quit); On("OpenGallery", () => { if (GalleryAsked != null) GalleryAsked(); });
        Submit("Server", "SignIn"); Submit("Link", "Join"); Submit("NewName", "Create");

        On("ThemeFolder", () => { Directory.CreateDirectory(themes.Folder); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(themes.Folder) { UseShellExecute = true }); });
        refresh.Tick += delegate { ShowRoom(); if (themes.Refresh()) { Tell(themes.Problem); ShowThemes(); ShowGames(); if (Changed != null) Changed(); } };
        save.Tick += delegate { Flush(); };
        ShowSettings(); ShowThemes(); ShowGames(); ShowRoom(); Tell(themes.Problem);
    }

    void On(string button, Action a) { Get<Button>(button).Click += delegate { Tell(""); a(); }; }
    void Submit(string box, string button) { Get<TextBox>(box).KeyDown += (o, e) => { if (e.Key == Key.Enter) Get<Button>(button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }; }
    public void Tell(string text) { Get<TextBlock>("Notice").Text = text; }
    public void Quit() { Flush(); if (QuitAsked != null) QuitAsked(); }

    // The first click turns the button into the question; a second one within a few seconds confirms it.
    bool Sure(string button, string question)
    {
        if (asked == button) { asked = null; return true; }
        var b = Get<Button>(button); var was = b.Content; asked = button; b.Content = question;
        DispatcherTimer.RunOnce(() => { if (asked == button) asked = null; b.Content = was; }, TimeSpan.FromSeconds(4));
        return false;
    }

    // ---- Settings: applied at once, saved shortly after.

    public void Edited() { save.Stop(); save.Start(); if (Changed != null) Changed(); }

    public void Flush()
    {
        if (!save.IsEnabled) return;
        save.Stop();
        try { cfg.Save(configPath); }
        catch (Exception e) { Tell("Your settings work now but couldn't be saved: " + e.Message); }
    }

    void PlacePreview()
    {
        var s = Get<Canvas>("Screen"); var b = cfg.Everywhere.On(s.Width, s.Height);
        preview.Fill(cfg.Everywhere.TextSize, b); Canvas.SetLeft(preview, b.X); Canvas.SetTop(preview, b.Y);
    }

    void ShowSettings()
    {
        loading = true;
        Get<Button>("KeyButton").Content = platform.KeyLabel(cfg.Key);
        Get<Slider>("SizeSlider").Value = cfg.Everywhere.TextSize; Get<TextBlock>("SizeLabel").Text = "Text size: " + cfg.Everywhere.TextSize;
        Get<Slider>("FadeSlider").Value = cfg.FadeSeconds; Get<TextBlock>("FadeLabel").Text = "Messages stay for " + cfg.FadeSeconds + " seconds";
        Get<CheckBox>("Everywhere").IsChecked = cfg.ShowEverywhere; Get<TextBlock>("EverywhereNote").Text = cfg.ShowEverywhere ? "Games, movies, your browser, anything. Switch it off below for a program where you don't want it." : "It only shows over the programs you switch on below."; Get<CheckBox>("Pictures").IsChecked = cfg.Pictures; Get<CheckBox>("KeepPins").IsChecked = cfg.PinsWhilePlaying;
        Get<RadioButton>(cfg.Block ? "ModeBlock" : "ModeActive").IsChecked = true;
        PlacePreview();
        loading = false;
    }

    // Each choice is a real message drawn in that look.
    void ShowThemes()
    {
        var list = Get<WrapPanel>("Themes"); list.Children.Clear();
        var current = themes.Get(cfg.Theme); preview.Look = current;
        foreach (var theme in themes.All)
        {
            var t = theme;
            var sample = new TextBlock { FontFamily = new FontFamily(t.Font), FontSize = 14, Foreground = ChatView.Paint(t.Text), FontWeight = t.BoldText ? FontWeight.SemiBold : FontWeight.Normal };
            sample.Inlines.Add(new Run("Rin" + t.Separator) { Foreground = ChatView.Paint(t.People[0]), FontWeight = t.BoldNames ? FontWeight.Bold : FontWeight.Normal });
            sample.Inlines.Add(new Run("ready?"));
            if (t.Shadow) sample.Effect = new DropShadowEffect { BlurRadius = 4, OffsetX = 1, OffsetY = 1, Color = Colors.Black };
            var plate = new Border { Child = sample, Background = ChatView.Paint(t.Plate), BorderBrush = ChatView.Paint(t.Edge), BorderThickness = new Thickness(t.Edge == null ? 0 : 1), CornerRadius = new CornerRadius(t.Corner), Padding = new Thickness(7, 2, 7, 3), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var scene = new Border { Child = plate, Height = 50, CornerRadius = new CornerRadius(9), Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new GradientStop(Color.Parse("#9A84BC"), 0), new GradientStop(Color.Parse("#E79CB4"), 1) } } };
            var all = new StackPanel(); all.Children.Add(scene); all.Children.Add(new TextBlock { Text = t.Name, Margin = new Thickness(2, 5, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            var r = new RadioButton { Content = all, Width = 132, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(6), GroupName = "theme", IsChecked = t == current };
            if (t.Author != "") ToolTip.SetTip(r, "By " + t.Author);
            AutomationProperties.SetName(r, t.Name);
            r.IsCheckedChanged += delegate { if (r.IsChecked != true || cfg.Theme == t.Name) return; cfg.Theme = t.Name; preview.Look = t; Edited(); ShowGames(); };
            list.Children.Add(r);
        }
    }

    ContextMenu ThemeMenu(string game)
    {
        var menu = new ContextMenu();
        Action<string, string> add = (label, theme) =>
        {
            string now; cfg.GameTheme.TryGetValue(game, out now);
            var i = new MenuItem { Header = label, ToggleType = MenuItemToggleType.Radio, IsChecked = theme == null ? now == null : string.Equals(now, theme, StringComparison.OrdinalIgnoreCase) };
            i.Click += delegate { if (theme == null) cfg.GameTheme.Remove(game); else cfg.GameTheme[game] = theme; Edited(); ShowGames(); };
            menu.Items.Add(i);
        };
        add("Same as everywhere (" + themes.Get(cfg.Theme).Name + ")", null); menu.Items.Add(new Separator());
        foreach (var t in themes.All) add(t.Name, t.Name);
        return menu;
    }

    public void Paused(bool on) { stopped = on; Get<Button>("Pause").Content = on ? "Start Sidequip again" : "Pause Sidequip"; Tell(on ? "Paused. The chat key types normally and nothing shows over your programs." : ""); }

    ContextMenu ProgramMenu()
    {
        var menu = new ContextMenu(); foreach (var n in Recent().Where(n => !seen.Contains(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)) { var name = n; var i = new MenuItem { Header = new TextBlock { Text = name } }; i.Click += delegate { cfg.Show(name, !cfg.ShowEverywhere); Edited(); SawGame(name); }; menu.Items.Add(i); }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "Switch to the program once, then come back here", IsEnabled = false }); return menu;
    }

    public void SawGame(string name) { if (name != "" && seen.Add(name)) ShowGames(); }

    void ShowGames()
    {
        var list = Get<StackPanel>("Games"); list.Children.Clear();
        list.IsVisible = seen.Count > 0;
        foreach (var name in seen)
        {
            var g = name; bool block = cfg.FullBlock(g);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 6, 0, 0), IsVisible = cfg.Shows(g) };
            var show = new CheckBox { IsChecked = cfg.Shows(g), Content = new TextBlock { Text = g, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis } }; AutomationProperties.SetName(show, "Show over " + g); ToolTip.SetTip(show, "Show over this program");
            show.Click += delegate { cfg.Show(g, show.IsChecked == true); row.IsVisible = cfg.Shows(g); Edited(); };
            var modes = new List<Control>(); foreach (var option in new[] { false, true })
            {
                bool value = option;
                var r = new RadioButton { Content = value ? "Block everything" : "Keep active", GroupName = "game " + g, IsChecked = block == value, Padding = new Thickness(10, 5, 10, 5) };
                r.IsCheckedChanged += delegate { if (r.IsChecked != true) return; if (value == cfg.Block) cfg.PerGame.Remove(g); else cfg.PerGame[g] = value; Edited(); };
                modes.Add(r);
            }
            var look = new Button { Content = themes.Get(cfg.ThemeFor(g)).Name, Padding = new Thickness(10, 5, 10, 5), MinWidth = 84 };
            ToolTip.SetTip(look, "Look for this program");
            look.Click += delegate { ThemeMenu(g).Open(look); };
            var place = new Button { Content = cfg.GameSpot.ContainsKey(g) ? "Own position" : "Position", Padding = new Thickness(10, 5, 10, 5) };
            ToolTip.SetTip(place, "Place chat for this program");
            place.Click += delegate { if (PlaceAsked != null) PlaceAsked(g); };
            row.Children.Add(place); row.Children.Add(look); row.Children.AddRange(modes);
            list.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 0, 14), Children = { show, row } });
        }
    }

    // A chat key must be one you never need inside a message.
    public static string Usable(Key k)
    {
        if (k >= Key.F1 && k <= Key.F24 && k != Key.F12 && k != Key.F4) return "F" + (k - Key.F1 + 1);
        switch (k) { case Key.Insert: return "Insert"; case Key.Pause: return "Pause"; case Key.Scroll: return "Scroll"; case Key.Oem3: return "Oem3"; case Key.Oem5: return "Oem5"; case Key.Oem8: return "Oem8"; case Key.Oem102: return "Oem102"; }
        return null;
    }

    void PickKey(Key k)
    {
        if (k == Key.Escape) { picking = false; ShowSettings(); return; }
        var name = Usable(k); if (name == null) { Tell("Pick a key you don't type with, such as ` or F8 or Insert. Press Esc to keep the current one."); return; }
        picking = false; cfg.Key = name; Tell(""); Edited(); ShowSettings();
    }

    // ---- Room

    public void ShowRoom()
    {
        if (matrix == null) return;
        bool waiting = signingIn != null, signedIn = matrix.SignedIn, inRoom = matrix.InRoom;
        Show("Waiting", waiting); Show("SignedOut", !waiting && !signedIn); Show("NoRoom", !waiting && signedIn && !inRoom); Show("InRoom", !waiting && inRoom); Show("SignOut", !waiting && signedIn);
        foreach (var b in new[] { "SignIn", "Join", "Create", "Leave", "SignOut" }) Get<Button>(b).IsEnabled = !busy;
        ShowIgnored(inRoom ? matrix.Ignored : new string[0]); if (!inRoom) return;
        Get<TextBlock>("RoomName").Text = matrix.RoomName ?? "Your room";
        Get<TextBlock>("RoomStatus").Text = matrix.Status.StartsWith("Connected") ? "Connected as " + matrix.User : matrix.Status;
        var letIn = Get<CheckBox>("LetIn"); letIn.IsEnabled = !busy; if (!busy) letIn.IsChecked = matrix.RoomOpen;
    }

    string[] ignored = new string[0];
    public void ShowIgnored(string[] names)
    {
        if (names.SequenceEqual(ignored)) return; ignored = names; Show("IgnoredPart", names.Length > 0); var list = Get<StackPanel>("Ignored"); list.Children.Clear();
        foreach (var name in names)
        {
            var n = name; var again = new Button { Content = "Stop ignoring", Padding = new Thickness(10, 5, 10, 5) }; AutomationProperties.SetName(again, "Stop ignoring " + n); again.Click += delegate { matrix.Ignore(n, false); ShowRoom(); }; DockPanel.SetDock(again, Dock.Right);
            var label = new TextBlock { Text = n, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 10, 0) }; ToolTip.SetTip(label, n); list.Children.Add(new DockPanel { Children = { again, label } });
        }
    }

    void Show(string name, bool on) { Get<Control>(name).IsVisible = on; }

    async void CopyLink()
    {
        try { await window.Clipboard.SetTextAsync(matrix.InviteLink()); } catch (Exception) { Tell("Another program is using the clipboard. Try again."); return; }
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

    // ---- Window

    // A speech bubble that is happy to see you.
    public static WindowIcon DrawIcon() { var s = new MemoryStream(); DrawFace().Save(s, new PngBitmapEncoderOptions()); s.Position = 0; return new WindowIcon(s); }
    public static RenderTargetBitmap DrawFace()
    {
        var b = new RenderTargetBitmap(new PixelSize(64, 64));
        using (var c = b.CreateDrawingContext())
        {
            var melon = new SolidColorBrush(Color.Parse("#FF8FA0")); var ink = new SolidColorBrush(Color.Parse("#281C27"));
            c.DrawGeometry(melon, new Pen(melon, 4, lineJoin: PenLineJoin.Round), Geometry.Parse("M14,44 L12,59 L30,48 Z")); c.DrawRectangle(melon, null, new Rect(2, 5, 60, 46), 19, 19);
            c.DrawEllipse(ink, null, new Point(22, 25), 4.5, 5.5); c.DrawEllipse(ink, null, new Point(42, 25), 4.5, 5.5); c.DrawGeometry(null, new Pen(ink, 4, lineCap: PenLineCap.Round), Geometry.Parse("M25,36 Q32,43 39,36"));
        }
        return b;
    }

    public PixelRect? ScreenArea { get { var s = window == null ? null : window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary; return s == null ? (PixelRect?)null : s.Bounds; } }
    public void Hide() { refresh.Stop(); if (window != null) window.Hide(); }
    public void Placed() { ShowSettings(); ShowGames(); Edited(); }

    public void Open()
    {
        if (window == null)
        {
            window = new Window { Title = "Sidequip", Content = Root, Width = 940, Height = 760, MinWidth = 860, MinHeight = 480, WindowStartupLocation = WindowStartupLocation.CenterScreen, Icon = DrawIcon() };
            window.Closing += (o, e) => { if (e.CloseReason == WindowCloseReason.WindowClosing) { e.Cancel = true; Flush(); refresh.Stop(); window.Hide(); } };
            var screen = window.Screens.Primary; if (screen != null) window.Height = Math.Max(480, Math.Min(760, screen.WorkingArea.Height / screen.Scaling - 40));
        }
        ShowRoom(); refresh.Start(); window.Show(); if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal; window.Activate();
    }
}
}
