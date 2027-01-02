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
using Avalonia.Controls.Primitives;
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
    readonly ProgramIcons icons; Window window; public event Action<Window> Made; string asked;
    CancellationTokenSource signingIn; bool busy, loading, picking;
    public event Action Changed;
    public event Action QuitAsked, GalleryAsked; public event Action<bool> PauseAsked; public Func<IEnumerable<string>> Recent = () => new string[0]; bool stopped;
    public Func<string, int> OnlyIn; public Action<string, string> Lay;   // how many widgets are only in the layout of a program, and what to do with that layout
    public event Action<string> PlaceAsked;   // for one game, or "" for all

    public T Get<T>(string name) where T : Control { return Root.FindControl<T>(name); }

    public MainWindow(Config cfg, Matrix matrix, string configPath, ThemeStore themes, IPlatform platform)
    {
        this.cfg = cfg; this.matrix = matrix; this.configPath = configPath; this.themes = themes; this.platform = platform; icons = new ProgramIcons(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configPath)), "icons"), platform.Icon);
        seen.UnionWith(cfg.PerGame.Keys); seen.UnionWith(cfg.GameShow.Keys); seen.UnionWith(cfg.GameTheme.Keys); seen.UnionWith(cfg.GameSpot.Keys); seen.UnionWith(cfg.GameRoom.Keys);

        var mark = Get<Image>("Mark"); mark.Source = DrawMark(104, false); RenderOptions.SetBitmapInterpolationMode(mark, BitmapInterpolationMode.HighQuality);
        foreach (var p in pages) { var name = p; var b = Get<RadioButton>("Go" + name); Item(b, name == "Room" ? "us" : name == "Look" ? "fade" : name == "Chat" ? "whisper" : "window", name); b.IsCheckedChanged += delegate { if (b.IsChecked == true) Page(name); }; }
        Item(Get<Button>("OpenGallery"), "gallery", "Gallery"); Item(Get<Button>("Pause"), "pause", "Pause Timpa"); Item(Get<Button>("Quit"), "close", "Quit Timpa");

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
        var always = Get<CheckBox>("AlwaysShow"); always.Click += delegate { cfg.AlwaysShow = always.IsChecked == true; Edited(); ShowSettings(); };
        var latest = Get<Slider>("LatestSlider"); latest.ValueChanged += delegate { if (!loading) { cfg.Latest = (int)latest.Value; Edited(); ShowSettings(); } };
        var keep = Get<CheckBox>("KeepPins"); keep.Click += delegate { cfg.PinsWhilePlaying = keep.IsChecked == true; Edited(); };
        Get<RadioButton>("ModeActive").IsCheckedChanged += (o, e) => { if (!loading && ((RadioButton)o).IsChecked == true) { cfg.Block = false; Edited(); ShowGames(); } };
        Get<RadioButton>("ModeBlock").IsCheckedChanged += (o, e) => { if (!loading && ((RadioButton)o).IsChecked == true) { cfg.Block = true; Edited(); ShowGames(); } };

        var key = Get<Button>("KeyButton");
        key.Click += delegate { picking = true; key.Content = "Press a key"; };
        key.LostFocus += delegate { if (picking) { picking = false; ShowSettings(); } };
        Root.AddHandler(InputElement.KeyDownEvent, (o, e) => { if (picking) { e.Handled = true; PickKey(e.Key); } }, RoutingStrategies.Tunnel);

        On("SignIn", () => { signingIn = new CancellationTokenSource(); var c = signingIn.Token; var server = Get<TextBox>("Server").Text ?? ""; Run(() => matrix.SignIn(server, c)); });
        On("CancelSignIn", () => { if (signingIn != null) signingIn.Cancel(); });
        On("Join", () => { var l = Get<TextBox>("Link"); if ((l.Text ?? "").Trim() == "") Tell("Paste the invite link a friend sent you."); else { var t = l.Text; Run(() => matrix.JoinRoom(t), () => { l.Clear(); Added(); }); } });
        On("Create", () => { var n = Get<TextBox>("NewName"); if ((n.Text ?? "").Trim() == "") Tell("Give the room a name first."); else { var t = n.Text.Trim(); Run(() => matrix.CreateRoom(t), () => { n.Clear(); Added(); }); } });
        On("AddRoom", () => { adding = !adding; ShowRoom(); if (adding) Get<TextBox>("Link").Focus(); });
        On("Copy", () => CopyLink(matrix.Main));
        var letIn = Get<CheckBox>("LetIn"); letIn.Click += delegate { bool on = letIn.IsChecked == true; var id = matrix.Main; Run(() => matrix.SetOpen(on, id)); };
        On("SignOut", () => { if (Sure("SignOut", "Really sign out?")) Run(matrix.SignOut); });
        On("Quit", Quit); On("OpenGallery", () => { if (GalleryAsked != null) GalleryAsked(); });
        Submit("Server", "SignIn"); Submit("Link", "Join"); Submit("NewName", "Create");

        On("MakeTheme", MakeTheme);
        On("ThemeFolder", () => { Directory.CreateDirectory(themes.Folder); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(themes.Folder) { UseShellExecute = true }); });
        refresh.Tick += delegate { ShowRoom(); if (themes.Refresh()) { Tell(themes.Problem); ShowThemes(); ShowGames(); if (Changed != null) Changed(); } };
        save.Tick += delegate { Flush(); };
        ShowSettings(); ShowThemes(); ShowGames(); ShowRoom(); Tell(themes.Problem);
    }

    void On(string button, Action a) { Get<Button>(button).Click += delegate { Tell(""); a(); }; }
    void Submit(string box, string button) { Get<TextBox>(box).KeyDown += (o, e) => { if (e.Key == Key.Enter) Get<Button>(button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }; }
    public void Tell(string text) { Get<TextBlock>("Notice").Text = text; Show("NoticeBar", !string.IsNullOrEmpty(text)); }

    // ---- New versions

    public void Use(Updates u)
    {
        Show("UpdatePart", true); Get<TextBlock>("UpdateNote").Text = "Asks GitHub each time Timpa starts. You have version " + Updates.Now + "."; var look = Get<CheckBox>("Updates"); look.IsChecked = cfg.Updates; look.Click += delegate { cfg.Updates = look.IsChecked == true; Edited(); };
        u.Changed += () => ShowUpdate(u.Words, u.Button, u.Busy); On("UpdateGo", u.Start); On("UpdateNews", u.Page);
        var now = Get<Button>("LookNow"); now.Click += async delegate { now.IsEnabled = false; Tell(""); Tell(await u.Look()); now.IsEnabled = true; };
    }
    public void ShowUpdate(string words, string button, bool busy) { Get<TextBlock>("UpdateWords").Text = words; var go = Get<Button>("UpdateGo"); go.Content = button; go.IsEnabled = !busy; Show("UpdateBar", true); }

    // ---- The pages

    static readonly string[] pages = { "Room", "Look", "Chat", "Programs" };
    public void Page(string name) { Get<RadioButton>("Go" + name).IsChecked = true; foreach (var p in pages) Show("Page" + p, p == name); Get<ScrollViewer>("Pages").Offset = default(Vector); }

    // A picture and words, in the color of the button they are on.
    static void Item(ContentControl on, string icon, string words)
    {
        var i = Style.Icon(icon, null, icon == "pause" || icon == "play" || icon == "close" ? 12 : 16); i.StrokeThickness = 1.6; i.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, on.GetObservable(Avalonia.Controls.Primitives.TemplatedControl.ForegroundProperty));
        on.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, Children = { new Border { Width = 16, Child = i }, new TextBlock { Text = words, VerticalAlignment = VerticalAlignment.Center } } }; AutomationProperties.SetName(on, words);
    }

    void ShowShortcuts()
    {
        var list = Get<Grid>("Shortcuts"); list.Children.Clear(); list.RowDefinitions.Clear(); var key = platform.KeyLabel(cfg.Key); var brief = key.Split(new[] { " (" }, StringSplitOptions.None)[0];
        Action<string, string[]> row = (what, keys) =>
        {
            var caps = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(0, 0, 18, 6) };
            foreach (var k in keys) { var cap = new Border { Child = new TextBlock { Text = k } }; cap.Classes.Add("key"); caps.Children.Add(cap); }
            var t = new TextBlock { Text = what, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6), VerticalAlignment = VerticalAlignment.Center };
            int at = list.RowDefinitions.Count; list.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); Grid.SetRow(caps, at); Grid.SetRow(t, at); Grid.SetColumn(t, 1); list.Children.Add(caps); list.Children.Add(t);
        };
        row("Open and close the chat", new[] { key }); row("Snip a part of the screen", new[] { "Ctrl", brief }); row("Open your gallery", new[] { "Shift", brief }); row("With the chat open, add widgets and place everything", new[] { "F2" });
    }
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
        preview.Fill(cfg.Everywhere.TextSize, new Box { W = 390, H = 184 }); Canvas.SetLeft(preview, 12); Canvas.SetTop(preview, 12);   // the letters at their real size
    }

    void ShowSettings()
    {
        loading = true;
        Get<Button>("KeyButton").Content = platform.KeyLabel(cfg.Key);
        Get<Slider>("SizeSlider").Value = cfg.Everywhere.TextSize; Get<TextBlock>("SizeLabel").Text = "Text size: " + cfg.Everywhere.TextSize;
        Get<Slider>("FadeSlider").Value = cfg.FadeSeconds; Get<TextBlock>("FadeLabel").Text = "Messages stay for " + cfg.FadeSeconds + " seconds"; Show("FadePart", !cfg.AlwaysShow);
        Get<CheckBox>("AlwaysShow").IsChecked = cfg.AlwaysShow; Get<Slider>("LatestSlider").Value = cfg.Latest; Get<TextBlock>("LatestLabel").Text = cfg.Latest == 1 ? "Only the last message" : "The last " + cfg.Latest + " messages"; Show("LatestPart", cfg.AlwaysShow);
        preview.Latest = cfg.AlwaysShow ? cfg.Latest : 0; preview.SetOpen(!cfg.AlwaysShow);
        Get<CheckBox>("Everywhere").IsChecked = cfg.ShowEverywhere; Get<TextBlock>("EverywhereNote").Text = cfg.ShowEverywhere ? "Games, movies, your browser, anything. Switch it off below for a program where you don't want it." : "It only shows over the programs you switch on below."; Get<CheckBox>("Pictures").IsChecked = cfg.Pictures; Get<CheckBox>("KeepPins").IsChecked = cfg.PinsWhilePlaying;
        Get<RadioButton>(cfg.Block ? "ModeBlock" : "ModeActive").IsChecked = true;
        PlacePreview(); ShowShortcuts();
        loading = false;
    }

    // Each choice is a real message drawn in that look.
    // On Windows a .theme file would open the settings of Windows itself, so it goes to an editor by name.
    public Action<string> EditFile = f => { var i = OperatingSystem.IsWindows() ? new System.Diagnostics.ProcessStartInfo("notepad.exe") : OperatingSystem.IsMacOS() ? new System.Diagnostics.ProcessStartInfo("open") { ArgumentList = { "-t" } } : new System.Diagnostics.ProcessStartInfo("xdg-open"); i.ArgumentList.Add(f); System.Diagnostics.Process.Start(i); };
    void MakeTheme()
    {
        string file; try { file = themes.Make(); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Tell("Couldn't make the file: " + e.Message); return; }
        themes.Refresh(); cfg.Theme = ThemeStore.Mine; ShowThemes(); ShowGames(); Edited(); var said = themes.Problem != "" ? themes.Problem : "You're now using \"" + ThemeStore.Mine + "\". Change the file and save it, and it shows here right away.";
        try { EditFile(file); } catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is IOException) { said = "Open this file in a text editor to change your look: " + file; } Tell(said);
    }

    void ShowThemes()
    {
        var list = Get<UniformGrid>("Themes"); list.Children.Clear();
        var current = themes.Get(cfg.Theme); preview.Look = current;
        foreach (var theme in themes.All)
        {
            var t = theme;
            var sample = new TextBlock { FontFamily = Style.Font(t.Font), FontSize = 14, Foreground = ChatView.Paint(t.Text), FontWeight = t.BoldText ? FontWeight.SemiBold : FontWeight.Normal };
            sample.Inlines.Add(new Run("Rin" + t.Separator) { Foreground = ChatView.Paint(t.People[0]), FontWeight = t.BoldNames ? FontWeight.Bold : FontWeight.Normal });
            sample.Inlines.Add(new Run("ready?"));
            if (t.Shadow) sample.Effect = new DropShadowEffect { BlurRadius = 4, OffsetX = 1, OffsetY = 1, Color = Colors.Black };
            var plate = new Border { Child = sample, Background = ChatView.Paint(t.Plate), BorderBrush = ChatView.Paint(t.Edge), BorderThickness = new Thickness(t.Edge == null ? 0 : 1), CornerRadius = new CornerRadius(t.Corner), Padding = new Thickness(7, 2, 7, 3), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var scene = new Border { Child = plate, Height = 46, CornerRadius = new CornerRadius(7), Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new GradientStop(Color.Parse("#5E7598"), 0), new GradientStop(Color.Parse("#B9A9B4"), 1) } } };
            var all = new StackPanel(); all.Children.Add(scene); all.Children.Add(new TextBlock { Text = t.Name, Margin = new Thickness(3, 4, 0, 0), FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            var r = new RadioButton { Content = all, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(4), GroupName = "theme", IsChecked = t == current };
            if (t.Author != "") ToolTip.SetTip(r, "By " + t.Author);
            AutomationProperties.SetName(r, t.Name);
            r.IsCheckedChanged += delegate { if (r.IsChecked != true || cfg.Theme == t.Name) return; cfg.Theme = t.Name; preview.Look = t; Edited(); ShowGames(); };
            list.Children.Add(r);
        }
    }

    public ContextMenu LayoutMenu(string game)
    {
        var menu = new ContextMenu(); bool own = cfg.Layout(game) != ""; Action<string, bool?, Action> add = (label, on, act) => { var i = new MenuItem { Header = label }; if (on != null) { i.ToggleType = MenuItemToggleType.Radio; i.IsChecked = on.Value; } i.Click += delegate { act(); }; menu.Items.Add(i); };
        Action<string> lay = how => { if (Lay != null) Lay(game, how); Edited(); ShowGames(); }; int only = own && OnlyIn != null ? OnlyIn(game) : 0;
        if (only == 0) add("Same as everywhere", !own, () => { if (own) lay("shared"); });
        else { var i = new MenuItem { Header = "Same as everywhere", ToggleType = MenuItemToggleType.Radio }; var sure = new MenuItem { Header = only == 1 ? "Remove the widget that is only here" : "Remove the " + only + " widgets that are only here" }; sure.Click += delegate { lay("shared"); }; i.Items.Add(sure); menu.Items.Add(i); }
        add("A layout of its own", own, () => { if (!own) lay("own"); }); menu.Items.Add(new Separator());
        if (own) add("Use this layout everywhere", null, () => lay("everywhere")); add(own ? "Arrange it" : "Arrange the layout for every program", null, () => { if (PlaceAsked != null) PlaceAsked(game); }); return menu;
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

    public void Paused(bool on) { stopped = on; Item(Get<Button>("Pause"), on ? "play" : "pause", on ? "Start Timpa again" : "Pause Timpa"); Tell(on ? "Paused. The chat key types normally and nothing shows over your programs." : ""); }

    ContextMenu ProgramMenu()
    {
        var menu = new ContextMenu(); foreach (var n in Recent().Where(n => !seen.Contains(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)) { var name = n; var i = new MenuItem { Header = Named(name, 20) }; i.Click += delegate { cfg.Show(name, !cfg.ShowEverywhere); Edited(); SawGame(name); }; menu.Items.Add(i); }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "Switch to the program once, then come back here", IsEnabled = false }); return menu;
    }

    public void SawGame(string name) { if (name == "") return; bool icon = icons.Seen(name), first = seen.Add(name); if (first || icon) ShowGames(); }

    DockPanel Named(string program, double size)
    {
        var face = icons.Face(program, size); DockPanel.SetDock(face, Dock.Left);
        return new DockPanel { Children = { face, new TextBlock { Text = program, Margin = new Thickness(size * .4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis } } };
    }

    void ShowGames()
    {
        var list = Get<StackPanel>("Games"); list.Children.Clear();
        list.IsVisible = seen.Count > 0;
        foreach (var name in seen)
        {
            var g = name; Func<string> typing = () => cfg.FullBlock(g) ? "Block everything" : "Keep active";
            // All on one line: what it is, how the chat is over it, and whether it is there at all.
            var show = new CheckBox { IsChecked = cfg.Shows(g) }; AutomationProperties.SetName(show, "Show over " + g); ToolTip.SetTip(show, "Show over this program");
            var mode = new Button { Content = typing() }; ToolTip.SetTip(mode, "What happens to this program while you type");
            mode.Click += delegate
            {
                var menu = new ContextMenu(); foreach (var option in new[] { false, true })
                {
                    bool value = option; var i = new MenuItem { Header = value ? "Block everything" : "Keep active", ToggleType = MenuItemToggleType.Radio, IsChecked = cfg.FullBlock(g) == value };
                    i.Click += delegate { if (value == cfg.Block) cfg.PerGame.Remove(g); else cfg.PerGame[g] = value; mode.Content = typing(); Edited(); }; menu.Items.Add(i);
                }
                menu.Open(mode);
            };
            var look = new Button { Content = themes.Get(cfg.ThemeFor(g)).Name }; ToolTip.SetTip(look, "Look for this program"); look.Click += delegate { ThemeMenu(g).Open(look); };
            var place = new Button { Content = cfg.Layout(g) == "" ? "Layout" : "Own layout" }; ToolTip.SetTip(place, cfg.Layout(g) == "" ? "Uses the layout for every program" : "Has a layout of its own"); place.Click += delegate { LayoutMenu(g).Open(place); };
            var more = new StackPanel { Orientation = Orientation.Horizontal, IsVisible = cfg.Shows(g) }; foreach (var b in new[] { mode, look, place }) { b.Classes.Add("quiet"); more.Children.Add(b); }
            if (known.Length > 0 || matrix != null && matrix.SignedIn)
            {
                var own = cfg.RoomFor(g); var room = new Button { Content = new TextBlock { Text = own == null ? "Room" : Called(own), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 90 } }; room.Classes.Add("quiet"); AutomationProperties.SetName(room, "Room for " + g);
                ToolTip.SetTip(room, own == null ? "Chats in your main room. Click to give this program its own" : "Chats in " + Called(own)); room.Click += delegate { RoomMenu(g).Open(room); }; more.Children.Add(room);
            }
            show.Click += delegate { cfg.Show(g, show.IsChecked == true); more.IsVisible = cfg.Shows(g); Edited(); };
            var title = Named(g, 24); ((TextBlock)title.Children[1]).FontWeight = FontWeight.SemiBold; ToolTip.SetTip(title, g); Grid.SetColumn(more, 1); Grid.SetColumn(show, 2);
            list.Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), MinHeight = 32, Children = { title, more, show } });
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
        bool waiting = signingIn != null, signedIn = matrix.SignedIn, inRoom = matrix.Main != null;
        Show("Waiting", waiting); Show("SignedOut", !waiting && !signedIn); Show("NoRoom", !waiting && signedIn && !inRoom); Show("InRoom", !waiting && inRoom); Show("RoomNotes", !waiting && inRoom); foreach (var n in new[] { "RoomsPart", "Privacy", "EndLine", "SignOut" }) Show(n, !waiting && signedIn);
        Show("AddRoom", inRoom); Show("AddPart", !inRoom || adding); Get<Button>("AddRoom").Content = adding ? "Close" : "Add a room";
        foreach (var b in new[] { "SignIn", "Join", "Create", "SignOut" }) Get<Button>(b).IsEnabled = !busy; Get<StackPanel>("Rooms").IsEnabled = !busy;
        ShowRooms(signedIn ? matrix.Rooms : new RoomInfo[0], matrix.Main); ShowIgnored(inRoom ? matrix.Ignored : new string[0]); if (!inRoom) return;
        Say("RoomName", Called(matrix.Main));
        Say("RoomStatus", matrix.Status.StartsWith("Connected") ? "Connected as " + matrix.User : matrix.Status);
        var letIn = Get<CheckBox>("LetIn"); letIn.IsEnabled = !busy; if (!busy) letIn.IsChecked = matrix.Room == matrix.Main ? matrix.RoomOpen : matrix.Rooms.Any(r => r.Id == matrix.Main && r.Open);
    }

    // On one line whatever it says, so nothing below it moves. Pointing at it shows all of it.
    void Say(string name, string text) { var t = Get<TextBlock>(name); if (t.Text == text) return; t.Text = text; ToolTip.SetTip(t, text); }

    bool adding; string listed = null; DateTime asking; RoomInfo[] known = new RoomInfo[0];
    string Called(string id) { var r = known.FirstOrDefault(x => x.Id == id); return r != null && r.Name != null ? r.Name : matrix.Room == id && matrix.RoomName != null ? matrix.RoomName : id == matrix.Main ? "your room" : "a room you aren't in"; }

    const double RowHeight = 36;   // the same with or without a note, so picking another room moves nothing

    // All rooms of the account, also those made in other Matrix apps. Drawn again only when something about them changed.
    public void ShowRooms(RoomInfo[] rooms, string main)
    {
        known = rooms; var now = matrix.SignedIn + "|" + main + "|" + string.Join("|", rooms.Select(r => r.Id + r.Name + r.From + r.Open + r.Encrypted + r.Asked)) + "|" + string.Join("|", cfg.GameRoom.Select(g => g.Key + g.Value)); if (now == listed) return; listed = now; ShowGames();
        var list = Get<StackPanel>("Rooms"); list.Children.Clear(); var locked = rooms.Where(r => r.Encrypted).Select(r => r.Name).ToArray(); Show("ListPart", rooms.Length > 0); Show("LockedNote", locked.Length > 0);
        Get<TextBlock>("LockedNote").Text = "Encrypted, so Timpa can't show " + (locked.Length == 1 ? "it" : "them") + " yet: " + string.Join(", ", locked.Take(5)) + (locked.Length > 5 ? " and " + (locked.Length - 5) + " more" : "") + ".";
        Get<TextBlock>("NoRoomNote").Text = rooms.Any(r => r.Usable) ? "Pick one of your rooms, or add one." : "Paste the link a friend sent you, or start a room of your own.";
        // The name on the left, and what there is to say about it on the right of the same line.
        Func<string, string, Control> label = (name, note) =>
        {
            var t = new TextBlock { Text = name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }; var s = new TextBlock { Text = note, MaxWidth = 230, Margin = new Thickness(14, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis }; s.Classes.Add("note"); s.TextWrapping = TextWrapping.NoWrap; Grid.SetColumn(s, 1);
            return new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), VerticalAlignment = VerticalAlignment.Center, Children = { t, s } };
        };
        foreach (var room in rooms.Where(r => r.Asked && !r.Encrypted))
        {
            var r = room; var join = new Button { Content = "Join", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) }; AutomationProperties.SetName(join, "Join " + r.Name); ToolTip.SetTip(join, "Invited by " + r.From);
            join.Click += delegate { Tell(""); Run(() => matrix.JoinRoom(Uri.EscapeDataString(r.Id)), Added); }; DockPanel.SetDock(join, Dock.Right); list.Children.Add(new DockPanel { Margin = new Thickness(13, 0, 0, 0), Height = RowHeight, Children = { join, label(r.Name, "From " + r.From) } });
        }
        foreach (var room in rooms.Where(r => r.Usable))
        {
            var r = room; var name = r.Name ?? "Your room"; var used = cfg.GameRoom.Where(g => g.Value == r.Id).Select(g => g.Key).OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToArray(); var note = (r.Id == main ? "Everywhere" : "") + (used.Length == 0 ? "" : (r.Id == main ? ", and " : "") + string.Join(", ", used));
            var pick = new RadioButton { Content = label(name, note), Padding = new Thickness(11, 0), GroupName = "room", IsChecked = r.Id == main }; AutomationProperties.SetName(pick, name); if (note != "") ToolTip.SetTip(pick, "Used in: " + note);
            pick.Click += delegate { if (r.Id != matrix.Main) { Tell(""); Run(() => matrix.Choose(r.Id)); } };
            var more = new Button { Content = "\u22EF", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) }; more.Classes.Add("more"); AutomationProperties.SetName(more, "More for " + name); more.Click += delegate { OneRoomMenu(r).Open(more); };
            DockPanel.SetDock(more, Dock.Right); list.Children.Add(new DockPanel { Height = RowHeight, Children = { more, pick } });
        }
    }

    public ContextMenu OneRoomMenu(RoomInfo r)
    {
        var copy = new MenuItem { Header = "Copy invite link" }; copy.Click += delegate { CopyLink(r.Id); };
        var open = new MenuItem { Header = "Let new people join", ToggleType = MenuItemToggleType.CheckBox, IsChecked = r.Open }; open.Click += delegate { bool on = !r.Open; Run(() => matrix.SetOpen(on, r.Id)); };
        var sure = new MenuItem { Header = "Leave. I'll need an invite to return" }; sure.Click += delegate { Run(() => matrix.LeaveRoom(r.Id), () => { foreach (var g in cfg.GameRoom.Where(x => x.Value == r.Id).Select(x => x.Key).ToArray()) cfg.GameRoom.Remove(g); Edited(); }); };
        // Programs by the name of their process, as everywhere else in the settings.
        var use = new MenuItem { Header = "Use in a program" }; foreach (var name in seen.Union(Recent(), StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            var g = name; var i = new MenuItem { Header = Named(g, 18), ToggleType = MenuItemToggleType.CheckBox, IsChecked = cfg.RoomFor(g) == r.Id }; i.Click += delegate { if (cfg.RoomFor(g) == r.Id) cfg.GameRoom.Remove(g); else cfg.GameRoom[g] = r.Id; Edited(); SawGame(g); ShowRoom(); }; use.Items.Add(i);
        }
        if (use.Items.Count == 0) use.Items.Add(new MenuItem { Header = "Switch to the program once, then come back here", IsEnabled = false });
        return new ContextMenu { Items = { use, copy, open, new Separator(), new MenuItem { Header = "Leave room", Items = { sure } } } };
    }

    public ContextMenu RoomMenu(string game)
    {
        var menu = new ContextMenu(); var now = cfg.RoomFor(game); Action<string, string> set = (label, id) =>
        {
            var i = new MenuItem { Header = new TextBlock { Text = label, MaxWidth = 300, TextTrimming = TextTrimming.CharacterEllipsis }, ToggleType = MenuItemToggleType.Radio, IsChecked = now == id }; i.Click += delegate { if (id == null) cfg.GameRoom.Remove(game); else cfg.GameRoom[game] = id; Edited(); ShowRoom(); }; menu.Items.Add(i);
        };
        set("Your main room" + (matrix.Main == null ? "" : " (" + Called(matrix.Main) + ")"), null); menu.Items.Add(new Separator()); foreach (var r in known.Where(r => r.Usable)) set(r.Name ?? "Your room", r.Id); if (known.Any(r => r.Usable)) menu.Items.Add(new Separator());
        var fresh = new MenuItem { Header = new TextBlock { Text = "New room called " + game } }; fresh.Click += delegate { string id = null; Tell(""); Run(() => id = matrix.CreateRoom(game), () => { cfg.GameRoom[game] = id; Edited(); Tell("Made a room for " + game + ". To invite friends, click the three dots next to it and copy its link."); }); }; menu.Items.Add(fresh);
        return menu;
    }

    void Added() { adding = false; }

    // Asked for when you come back to this window, such as after making a room in another app.
    async void AskRooms()
    {
        if (matrix == null || !matrix.SignedIn || DateTime.UtcNow - asking < TimeSpan.FromSeconds(3)) return; asking = DateTime.UtcNow;
        try { await Task.Run(matrix.LoadRooms); } catch (Exception e) { if (matrix.Rooms.Length == 0) Tell("Your rooms couldn't be loaded: " + Matrix.Friendly(e)); }
        ShowRoom();
    }

    string[] ignored = new string[0];
    public void ShowIgnored(string[] names)
    {
        if (names.SequenceEqual(ignored)) return; ignored = names; Show("IgnoredPart", names.Length > 0); var list = Get<StackPanel>("Ignored"); list.Children.Clear();
        foreach (var name in names)
        {
            var n = name; var again = new Button { Content = "Stop ignoring", Padding = new Thickness(9, 4, 9, 4) }; AutomationProperties.SetName(again, "Stop ignoring " + n); again.Click += delegate { matrix.Ignore(n, false); ShowRoom(); }; DockPanel.SetDock(again, Dock.Right);
            var label = new TextBlock { Text = n, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 10, 0) }; ToolTip.SetTip(label, n); list.Children.Add(new DockPanel { Children = { again, label } });
        }
    }

    void Show(string name, bool on) { Get<Control>(name).IsVisible = on; }

    async void CopyLink(string id)
    {
        try { await window.Clipboard.SetTextAsync(matrix.InviteLink(id)); } catch (Exception) { Tell("Another program is using the clipboard. Try again."); return; }
        if (id != matrix.Main) { Tell("Invite link for " + Called(id) + " copied."); return; } var b = Get<Button>("Copy"); b.Content = "Invite link copied"; await Task.Delay(2000); b.Content = "Copy invite link";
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

    // Two sheets, one laid over the other, and the color where they overlap.
    public static WindowIcon DrawIcon() { var s = new MemoryStream(); DrawMark(64).Save(s, new PngBitmapEncoderOptions()); s.Position = 0; return new WindowIcon(s); }
    public static RenderTargetBitmap DrawMark(int size, bool tile = true)
    {
        // Whole pixels, so the edges are sharp in a taskbar too.
        var b = new RenderTargetBitmap(new PixelSize(size, size)); double edge = Math.Round(size * (tile ? .1875 : .03)), side = Math.Round((size - edge * 2) * .65), far = size - edge - side, round = side * .25;
        Rect under = new Rect(edge, edge, side, side), over = new Rect(far, far, side, side);
        using (var c = b.CreateDrawingContext())
        {
            if (tile) c.DrawRectangle(ChatView.Paint("#111214"), null, new Rect(0, 0, size, size), size * .23, size * .23);
            c.DrawRectangle(Brushes.White, null, under, round, round); c.DrawRectangle(ChatView.Paint(Style.Warm), null, over, round, round);
            c.DrawRectangle(ChatView.Paint("#FFEE94"), null, new RoundedRect(under.Intersect(over), round, 0, round, 0));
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
            window = new Window { Title = "Timpa", Content = Root, Width = 780, Height = 600, MinWidth = 720, MinHeight = 420, WindowStartupLocation = WindowStartupLocation.CenterScreen, Icon = DrawIcon() }; if (Made != null) Made(window);
            window.Closing += (o, e) => { if (e.CloseReason == WindowCloseReason.WindowClosing) { e.Cancel = true; Flush(); refresh.Stop(); window.Hide(); } };
            window.Activated += delegate { AskRooms(); };
            var screen = window.Screens.Primary; if (screen != null) window.Height = Math.Max(420, Math.Min(600, screen.WorkingArea.Height / screen.Scaling - 40));
        }
        ShowRoom(); AskRooms(); refresh.Start(); window.Show(); if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal; window.Activate();
    }
}
}
