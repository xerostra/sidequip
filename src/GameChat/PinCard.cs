using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameChat
{
    // A see-through window that never takes part in anything by itself; the overlay moves it and handles the mouse.
    public class Glass : Window
    {
        public Glass(string title)
        {
            Title = title; WindowDecorations = WindowDecorations.None; Background = Brushes.Transparent; TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
            ShowInTaskbar = false; ShowActivated = false; Topmost = true; CanResize = false; SizeToContent = SizeToContent.WidthAndHeight; WindowStartupLocation = WindowStartupLocation.Manual;
        }

        public PixelRect Area { get { return PixelRect.FromRect(new Rect(Position.X, Position.Y, Math.Round(Width0 * Scale), Math.Round(Height0 * Scale)), 1); } }
        public double Scale = 1; protected double Width0, Height0;

        protected void Measured(Control c) { foreach (var x in Avalonia.VisualTree.VisualExtensions.GetSelfAndVisualDescendants(c)) { var l = x as Layoutable; if (l != null) l.InvalidateMeasure(); } c.Measure(Size.Infinity); Width0 = c.DesiredSize.Width; Height0 = c.DesiredSize.Height; }
        public void Present(IPlatform platform) { if (!IsVisible) { platform.Ready(this); Show(); } platform.Dress(this, false); platform.Raise(this); }
    }

    // One pinned message, picture or widget on the screen.
    public class PinCard : Glass
    {
        public readonly Pin Pin; public readonly Theme Look; readonly Border root = new Border(); readonly Border close; readonly PixelRect screen; bool open, near, chat, quick; PixelPoint? kept; public PixelRect On { get { return screen; } }
        readonly Image image; readonly TextBlock text = new TextBlock { TextWrapping = TextWrapping.Wrap }; readonly StackPanel body = new StackPanel();
        readonly LayoutTransformControl zoom; TextBlock big; FillLine fill; string shown; Border lit; TextBlock under; Sound[] sounds; readonly List<Row> rows = new List<Row>();   // widgets only
        const double Edge = 16, Bar = 168;
        public event Action<IEnumerable<Step>> Stepped;   // a button of a widget someone put together
        public event Action<string, Item> Did;   // a widget's button: plus, minus, toggle, reset, edit, add, tick, line, clear

        public PinCard(Pin pin, Theme theme, PixelRect screen, double scale, Func<Pin, Task<Bitmap>> loader) : base("Timpa pin")
        {
            bool soft = Style.Soft(theme); Pin = pin; this.screen = screen; Look = theme; Scale = scale; var m = pin.Message;
            Ground(theme.Plate); root.BorderThickness = new Thickness(soft ? 0 : 3, 0, 0, 0); root.CornerRadius = new CornerRadius(theme.Corner);
            TextElement.SetFontFamily(root, Style.Font(theme.Font)); text.Foreground = ChatView.Paint(theme.Text);
            close = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = ChatView.Paint(theme.Accent), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsVisible = false,
                Child = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0,0 L9,9 M9,0 L0,9"), Stroke = Style.On(theme.Accent), StrokeThickness = 2, StrokeLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            if (pin.Kind == null)
            {
                if (m.Name != null) text.Inlines.Add(new Run(m.Name + theme.Separator) { Foreground = ChatView.Paint(theme.Accent), FontWeight = FontWeight.Bold });
                text.Inlines.Add(new Run(m.Text)); text.IsVisible = m.Text != "" || m.Picture == null; body.Children.Add(text);
                if (m.Picture != null) { image = new Smooth { Stretch = Stretch.Uniform }; body.Children.Add(frame = new Border { Child = image, ClipToBounds = true }); }
                root.Child = body;
                whole = new Panel { Children = { root } }; Content = whole; FadeTo(pin.Fade); Fit(); if (image != null) Load(loader); return;
            }
            zoom = new LayoutTransformControl { Child = root }; root.Child = new Panel { Children = { body, close } }; Content = zoom; Draw();
        }

        public void NextShow() { Pin.Hide = !Pin.Hide; Settle(); }   // on the screen all the time, or only with the chat open

        // ---- See-through, for a map or guide you play behind

        Panel whole; Border frame;
        public void FadeTo(double f) { Pin.Fade = Math.Max(.15, Math.Min(1, Math.Round(f, 2))); root.Opacity = Pin.Kind != null && open ? Math.Max(.9, Pin.Fade) : Pin.Fade; }   // never hard to see while you use it
        // Each click makes it fainter, and after the faintest it is solid again.
        public void NextFade() { FadeTo(Pin.Fade > .7 ? .7 : Pin.Fade > .45 ? .45 : Pin.Fade > .25 ? .25 : 1); }

        // ---- With less of a background, or none: only the words and what moves

        public bool Backed { get { return Pin.Kind != "shape"; } }
        // From the one at the very back to the one in front.
        public static PinCard[] InOrder(IEnumerable<PinCard> all) { return all.OrderBy(c => c.Pin.Layer).ThenBy(c => c.Pin.Below ? 0 : 1).ToArray(); }
        bool Clear { get { return Pin.Back < .5; } }
        public void BackTo(double f) { Pin.Back = Math.Max(0, Math.Min(1, Math.Round(f, 2))); if (Pin.Kind != null) { Draw(); return; } Ground(Look.Plate); Fit(); }
        public void NextBack() { BackTo(Pin.Back > .6 ? .6 : Pin.Back > .3 ? .3 : Pin.Back > 0 ? 0 : 1); }
        static IBrush Less(string color, double of) { var c = Color.Parse(color); return new SolidColorBrush(new Color((byte)Math.Round(c.A * of), c.R, c.G, c.B)).ToImmutable(); }
        void Ground(string color) { root.Background = Less(color, Pin.Back); root.BorderBrush = Less(Look.Accent, Pin.Back); }
        IBrush Chip(IBrush usual) { return Clear ? ChatView.Paint(Look.Plate) : usual; }   // buttons keep something behind them

        // Everything on it gets an edge of its own, so it can be read on anything.
        void Lift()
        {
            if (!Clear) { text.Effect = null; return; } Func<IBrush, Color> of = b => b is ISolidColorBrush ? ((ISolidColorBrush)b).Color : Colors.White; var t = Color.Parse(Look.Text); bool light = .299 * t.R + .587 * t.G + .114 * t.B > 140; var shade = light ? Color.FromArgb(115, 0, 0, 0) : Color.FromArgb(115, 255, 255, 255); var edge = new SolidColorBrush(shade).ToImmutable();
            foreach (var v in body.GetVisualDescendants())
            {
                if (v is TextBlock) v.Effect = ChatView.Around(of(((TextBlock)v).Foreground)); else if (v is Avalonia.Controls.Shapes.Path) v.Effect = ChatView.Around(of(((Avalonia.Controls.Shapes.Path)v).Stroke)); else if (v is FillLine) ((FillLine)v).Edge = edge; else if (v is Visual0) ((Visual0)v).Edge = edge;
                else if (v is Border && v != frame && of(((Border)v).Background ?? Brushes.Transparent).A > 0) ((Border)v).BoxShadow = new BoxShadows(new BoxShadow { Spread = 1, Color = shade, Blur = 1 });
            }
        }

        async void Load(Func<Pin, Task<Bitmap>> loader)
        {
            try { image.Source = await loader(Pin); } catch (Exception) { image.IsVisible = false; text.IsVisible = true; text.Inlines.Add(new Run(" Couldn't load " + Pin.Message.Picture.Name)); }
            Fit();
        }

        // ---- Widgets

        TextBlock Words(string s, double size, bool faint, IBrush ink = null) { return new TextBlock { Text = s, FontSize = size, Foreground = ink ?? ChatView.Paint(faint && !Clear ? Look.Notice : Look.Text), TextWrapping = TextWrapping.Wrap, MaxWidth = 250, VerticalAlignment = VerticalAlignment.Center }; }

        Border Key(string words, string icon, string act, IBrush ink = null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, HorizontalAlignment = HorizontalAlignment.Center }; ink = ink ?? ChatView.Paint(Look.Text); if (icon != null) row.Children.Add(Style.Icon(icon, ink, 14)); if (words != null) { var t = Words(words, 13, false, ink); t.FontWeight = FontWeight.SemiBold; row.Children.Add(t); }
            var c = ((ISolidColorBrush)ink).Color; return new Border { Child = row, MinWidth = 32, Height = 28, Padding = new Thickness(9, 0), CornerRadius = Style.Round(Look, 10), Background = Chip(new SolidColorBrush(new Color(36, c.R, c.G, c.B)).ToImmutable()), Tag = (Action)(() => { if (Did != null) Did(act, null); }) };
        }

        // Digits that are all equally wide, so a running clock stands still.
        void Number(TextBlock t) { t.FontFamily = Style.Title(Look); t.FontWeight = FontWeight.Bold; t.FontFeatures = FontFeatureCollection.Parse("+tnum"); }

        // As wide as the card, whatever else is on it.
        FillLine Filling(double tall, Thickness around) { return new FillLine { MinWidth = Bar, Height = tall, Margin = around, Back = Style.Tint(Look, .16), Front = ChatView.Paint(Look.Accent) }; }

        // Draws it from what the pin says now.
        public void Draw()
        {
            if (Pin.Kind == null) return;
            body.Children.Clear(); rows.Clear(); big = under = null; fill = null; shown = null; lit = null; var now = DateTime.UtcNow; bool note = Pin.Kind == "note", soft = Style.Soft(Look); root.Padding = new Thickness(14, 10, 14, 11); Ground(Look.Plate); FadeTo(Pin.Fade);
            if (Pin.Kind == "shape") { root.Padding = root.BorderThickness = default(Thickness); root.Background = null; body.Children.Add(new Figure { Form = Pin.Form, Hollow = Pin.Hollow, Thick = Pin.Thick, Turn = Pin.Turn, Width = Pin.Wide, Height = Pin.Tall, Ink = ChatView.Paint(Pin.Ink ?? Look.Accent) }); Fit(); return; }
            if (note) { DrawNote(soft); Fit(); return; } if (Pin.Kind == "own") { DrawOwn(); Fit(); return; } if (Pin.Kind == "volume") { DrawVolume(); Fit(); return; } if (Pin.Kind == "microphone") { DrawMic(); Fit(); return; } if (Pin.Kind == "music") { DrawMusic(); Fit(); return; } if (Pin.Kind == "performance") { DrawLoad(); Fit(); return; }
            bool clock = Pin.Kind == "clock", plan = Pin.Kind == "plan", rest = Pin.Kind == "break", told = clock || plan || Pin.Kind == "reset";
            var name = Words(Pin.Message.Text, 14, true); name.IsVisible = Pin.Message.Text != ""; name.Margin = new Thickness(0, 0, open && plan ? 30 : 0, 2); if (rest && !name.IsVisible) { name.Text = Heading; name.IsVisible = true; } body.Children.Add(name);
            big = Words("", 34, false); Number(big); big.TextWrapping = TextWrapping.NoWrap; body.Children.Add(big);
            if (told) { under = Words("", 13, true); under.HorizontalAlignment = HorizontalAlignment.Left; under.Margin = new Thickness(1, 0, 0, 1); body.Children.Add(under); }
            if (Pin.Kind == "goal" || Pin.Kind == "countdown" || rest) { body.Children.Add(fill = Filling(7, new Thickness(0, 4, 0, 3))); }
            if (open)
            {
                var keys = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(0, 7, 0, 0) };
                if (Widget.Timed(Pin)) { bool on = Widget.Running(Pin); keys.Children.Add(Key(on ? "Pause" : "Start", on ? "pause" : "play", "toggle")); keys.Children.Add(Key("Reset", null, "reset")); }
                else if (rest) keys.Children.Add(Key("Took one", "check", "reset")); else if (!told) { keys.Children.Add(Key(null, "minus", "minus")); keys.Children.Add(Key(null, "plus", "plus")); }
                if (keys.Children.Count > 0) body.Children.Add(keys);
                var tip = plan ? "From " + (Pin.Message.Name ?? "a friend") + ". The cross takes it off your screen only." : clock ? "Shows everywhere" : rest ? "Counts while you're at the PC. Five minutes away starts it over." : told ? "" : Widget.Timed(Pin) ? Pin.Up != null ? Hotkey.Label(Pin.Up) + " starts and pauses it" : quick ? "Alt and the chat key starts and pauses it" : "" : Pin.Up != null && Pin.Down != null ? Hotkey.Label(Pin.Up) + " adds one, " + Hotkey.Label(Pin.Down) + " takes one away" : Pin.Up != null ? Hotkey.Label(Pin.Up) + " adds one" : Pin.Down != null ? Hotkey.Label(Pin.Down) + " takes one away" : quick ? "Alt and the chat key adds one" : "";
                if (tip != "") { var q = Words(tip, 12, true); q.Margin = new Thickness(1, 7, 0, 0); q.MaxWidth = 190; q.HorizontalAlignment = HorizontalAlignment.Left; body.Children.Add(q); }
            }
            Tick(now); Fit();
        }

        // ---- One that someone put together

        const double Wide = 200;
        Border Press(string words, string icon, Func<IEnumerable<Step>> steps) { var b = Key(words, icon, null); b.Tag = (Action)(() => { if (Stepped != null) Stepped(steps()); }); return b; }
        void DrawOwn()
        {
            if (Pin.Message.Text != "") { var t = Words(Pin.Message.Text, 16, false); t.FontWeight = FontWeight.Bold; t.MaxWidth = Wide; t.HorizontalAlignment = HorizontalAlignment.Left; t.Margin = new Thickness(0, 0, 0, 2); body.Children.Add(t); } WrapPanel beside = null; var tips = new List<string>();
            foreach (var x in Pin.Parts)
            {
                var p = x; if (p.Type != "button") beside = null;
                if (p.Type == "text") { if (p.Text == "") continue; var t = Words(p.Text, p.Big ? 22 : 14, !p.Big); if (p.Big) { t.FontWeight = FontWeight.Bold; t.FontFamily = Style.Title(Look); } t.MaxWidth = Wide; t.HorizontalAlignment = HorizontalAlignment.Left; t.Margin = new Thickness(0, 2); body.Children.Add(t); }
                else if (p.Type == "number")
                {
                    var s = Own.Value(p); var v = Words(s, s.Length > 15 ? 13 : s.Length > 9 ? 16 : 22, false, p.Most > 0 && p.Count >= p.Most ? ChatView.Paint(Look.Accent) : null); v.FontWeight = FontWeight.Bold; v.TextWrapping = TextWrapping.NoWrap; v.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(v, Dock.Right); var n = Words(p.Text, 14, true); n.TextWrapping = TextWrapping.NoWrap; n.TextTrimming = TextTrimming.CharacterEllipsis;
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, MinHeight = 32, Children = { new DockPanel { Width = Wide, Children = { v, n } } } }; if (open) { var less = Press(null, "minus", () => new[] { new Step { Of = p.Id, By = -1 } }); less.Margin = new Thickness(7, 0, 0, 0); row.Children.Add(less); row.Children.Add(Press(null, "plus", () => Own.Press(p))); if (p.Key != null) tips.Add(Hotkey.Label(p.Key) + " adds one to " + Own.Name(Pin, p.Id)); } body.Children.Add(row);
                }
                else if (p.Type == "bar") { var n = Own.Number(Pin, p.Of); if (n != null) body.Children.Add(new Border { Width = Wide, Height = 7, CornerRadius = new CornerRadius(3.5), Background = Style.Tint(Look, .16), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4), Child = new Border { Height = 7, CornerRadius = new CornerRadius(3.5), Background = ChatView.Paint(Look.Accent), HorizontalAlignment = HorizontalAlignment.Left, Width = Wide * Math.Max(0, Math.Min(1, (double)n.Count / Math.Max(1, n.Most))) } }); }
                else if (open) { if (beside == null) body.Children.Add(beside = new WrapPanel { MaxWidth = Wide + 76, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 3, 0, 0) }); var b = Press(p.Text == "" ? Own.Say(Pin, p) : p.Text, null, () => Own.Press(p)); b.Margin = new Thickness(0, 2, 5, 2); beside.Children.Add(b); if (p.Key != null) tips.Add(Hotkey.Label(p.Key) + " does " + (p.Text == "" ? Own.Say(Pin, p) : p.Text)); }
            }
            if (body.Children.Count == 0) body.Children.Add(Words("Your own widget", 14, true));
            if (tips.Count > 0) { var q = Words(string.Join("\n", tips), 12, true); q.Margin = new Thickness(1, 6, 0, 0); q.HorizontalAlignment = HorizontalAlignment.Left; body.Children.Add(q); }
        }

        string Heading { get { return char.ToUpperInvariant(Pin.Kind[0]) + Pin.Kind.Substring(1); } }

        // ---- Volume: a slider for the game and for whatever else is playing

        class Row { public Sound Sound; public Border Whole, Track, Fill, Knob, Mute; public Panel Bar; public TextBlock Percent; public string Icon; }
        const double Slide = 176, Dot = 14;
        // While playing, only the game's own slider shows.
        Sound[] Seen { get { return sounds == null ? new Sound[0] : open ? sounds : sounds.Where(s => s.Game).ToArray(); } }

        public Sound[] Sounds
        {
            get { return sounds; }
            set
            {
                var old = Seen.Select(s => s.Id + "/" + s.Name).ToArray(); bool first = sounds == null; var was = first ? new List<string>() : sounds.Select(s => s.Id).ToList();
                sounds = value.OrderBy(s => { int i = was.IndexOf(s.Id); return i < 0 ? 999 : i; }).ToArray();   // rows don't trade places under the pointer
                if (first || !Seen.Select(s => s.Id + "/" + s.Name).SequenceEqual(old)) { Draw(); return; }
                foreach (var r in rows) { r.Sound = sounds.First(s => s.Id == r.Sound.Id); Show(r); }
            }
        }

        void DrawVolume()
        {
            foreach (var s in Seen)
            {
                var r = new Row { Sound = s }; rows.Add(r); var n = Words(s.Name, 13, false); n.FontWeight = FontWeight.SemiBold; n.MaxWidth = Slide - 44; n.TextWrapping = TextWrapping.NoWrap; n.TextTrimming = TextTrimming.CharacterEllipsis; n.HorizontalAlignment = HorizontalAlignment.Left;
                r.Percent = Words("", 13, true); r.Percent.HorizontalAlignment = HorizontalAlignment.Right;
                r.Track = new Border { Width = Slide, Height = 7, CornerRadius = new CornerRadius(3.5), Background = Style.Tint(Look, .16), VerticalAlignment = VerticalAlignment.Center }; r.Fill = new Border { Height = 7, CornerRadius = new CornerRadius(3.5), Background = ChatView.Paint(Look.Accent), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
                r.Knob = new Border { Width = Dot, Height = Dot, CornerRadius = new CornerRadius(Dot / 2), Background = ChatView.Paint(Look.Accent), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsVisible = open };
                r.Bar = new Panel { Width = Slide, Height = 20, Children = { r.Track, r.Fill, r.Knob } }; r.Mute = new Border { Width = 32, Height = 32, CornerRadius = Style.Round(Look, 10), Background = Chip(Style.Tint(Look, .14)), VerticalAlignment = VerticalAlignment.Center, Tag = (Action)(() => { r.Sound.Muted = !r.Sound.Muted; Show(r); if (Turned != null) Turned(r.Sound); }) };
                r.Whole = new Border { Margin = new Thickness(0, 2, 0, 2), Background = Brushes.Transparent, Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { r.Mute, new StackPanel { Children = { new Panel { Width = Slide, Children = { n, r.Percent } }, r.Bar } } } } }; Show(r); body.Children.Add(r.Whole);
            }
            if (rows.Count == 0) body.Children.Add(Words(sounds == null ? "Looking for sound" : sounds.Length == 0 ? "No speakers or headphones found" : "Nothing is making any sound", 14, false));
            if (open) Foot("{0} and {1} turn this program up and down", "turns this program up", "turns this program down");
        }

        void Show(Row r)
        {
            var s = r.Sound; double x = Math.Max(0, Math.Min(1, s.Level)) * (Slide - Dot); r.Fill.Width = open ? x + Dot / 2 : s.Level * Slide; r.Knob.Margin = new Thickness(x, 0, 0, 0); r.Bar.Opacity = s.Muted ? .4 : 1; r.Percent.Text = s.Muted ? "Muted" : Math.Round(s.Level * 100) + "%";
            var icon = s.Muted ? "muted" : "speaker"; if (icon != r.Icon) { r.Icon = icon; var i = Style.Icon(icon, ChatView.Paint(s.Muted ? Look.Accent : Look.Text), 17); i.HorizontalAlignment = HorizontalAlignment.Center; r.Mute.Child = i; Lift(); }
        }

        public event Action<Sound> Turned;   // a slider was moved or muted
        Row holding; public bool Sliding { get { return holding != null; } }
        Row RowAt(PixelPoint p, bool bar) { return open ? rows.FirstOrDefault(r => Holds(bar ? r.Bar : (Control)r.Whole, p)) : null; }
        void Turn(Row r, double level) { r.Sound.Level = Math.Max(0, Math.Min(1, Math.Round(level, 2))); r.Sound.Muted = false; Show(r); if (Turned != null) Turned(r.Sound); }
        public bool TakeSlider(PixelPoint p) { holding = RowAt(p, true); if (holding != null) SlideTo(p); return holding != null; }
        public void SlideTo(PixelPoint p) { var o = holding.Bar.TranslatePoint(default(Point), zoom); var e = holding.Bar.TranslatePoint(new Point(Slide, 0), zoom); if (o == null || e == null) return; double by = (e.Value.X - o.Value.X) / Slide; Turn(holding, ((p.X - Position.X) / Scale - o.Value.X - Dot / 2 * by) / ((Slide - Dot) * by)); }
        public void LetGo() { holding = null; }
        public bool WheelSlider(PixelPoint p, int notches) { var r = RowAt(p, false); if (r != null) Turn(r, r.Sound.Level + notches * .05); return r != null; }

        void DrawNote(bool soft)
        {
            var c = Style.ColorOf(Look, Pin.Items.Count == 0 ? "note" : Pin.Items[0].Text); if (Pin.Paper != null) c = Pin.Paper; bool paper = soft || Pin.Paper != null; var ink = Pin.Ink != null ? ChatView.Paint(Pin.Ink) : paper && !Clear ? Style.On(c) : ChatView.Paint(Look.Text); Ground(paper ? c : Look.Plate);
            foreach (var x in Pin.Items)
            {
                var i = x; var t = Words(i.Text, 15, false, ink); t.FontWeight = FontWeight.SemiBold; if (i.Done) { t.TextDecorations = TextDecorations.Strikethrough; t.Opacity = .55; }
                body.Children.Add(new Border { Child = t, Padding = new Thickness(5, 2), Margin = new Thickness(-5, 0, -5, 0), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, Tag = (Action)(() => { if (Did != null) Did("tick", i); }) });
            }
            if (Pin.Items.Count == 0) body.Children.Add(Words("Empty note", 14, false, ink));
            if (open && Pin.Items.Any(i => i.Done)) { var clear = Key("Clear ticked", null, "clear", Clear ? null : ink); clear.HorizontalAlignment = HorizontalAlignment.Left; clear.Margin = new Thickness(0, 8, 0, 0); body.Children.Add(clear); }
        }

        // Keeps numbers and time current. Nothing is redrawn while they look the same.
        public void Tick(DateTime now)
        {
            if (Pin.Kind == "music") { Progress(now); return; } if (big == null || Pin.Kind == "performance") return;
            if (Pin.Kind == "clock") { TickClock(now.ToLocalTime()); return; }
            if (Pin.Kind == "plan") { var to = Pin.Started.Value - now; Say(Pin.Started.Value.ToLocalTime().ToString("t"), to <= TimeSpan.Zero ? "With friends, now" : "With friends " + Widget.When(Pin.Started.Value).Split(new[] { " at " }, StringSplitOptions.None)[0] + ", " + Widget.LeftText(to), to.TotalMinutes <= 10); return; }
            if (Pin.Kind == "reset") { var to = Widget.NextReset(Pin, now) - now; Say(Widget.Long((int)Math.Ceiling(to.TotalMinutes)), Widget.ResetText(Pin, now), to.TotalMinutes <= 60); return; }
            if (Pin.Kind == "break") { double gone = Widget.Elapsed(Pin, now), left0 = Math.Max(0, Pin.Length - gone); fill.Part = Math.Min(1, gone / Math.Max(1, Pin.Length)); Say(Widget.LeftText(TimeSpan.FromSeconds(Math.Max(1, left0))), "", left0 <= 60); return; } bool down = Pin.Kind == "countdown"; double left = Widget.Timed(Pin) ? Widget.Shown(Pin, now) : 0; bool over = down && left <= 0, met = Pin.Kind == "goal" && Pin.Count >= Pin.Goal;
            var s = Pin.Kind == "counter" ? Pin.Count.ToString("N0") : Pin.Kind == "goal" ? Pin.Count.ToString("N0") + " / " + Pin.Goal.ToString("N0") : over ? "Time's up" : Widget.Clock(left, down);
            if (s == shown) return; int before = shown == null ? 0 : shown.Length; shown = s; big.Text = s; big.Foreground = ChatView.Paint(over || met ? Look.Accent : Look.Text);
            if (fill != null) fill.Part = Math.Max(0, Math.Min(1, down ? Pin.Length <= 0 ? 0 : left / Pin.Length : (double)Pin.Count / Math.Max(1, Pin.Goal)));
            if (before != s.Length && before != 0) Fit();
        }

        // Since when you have been playing this game, for the clock.
        public DateTime? Since;
        void TickClock(DateTime local)
        {
            var lines = new List<string>(); if (Pin.At >= 0) lines.Add("Reminder at " + Widget.TimeText(Pin.At) + (Widget.JustPassed(Pin, local) ? ", that's now" : ", " + Widget.LeftText(Widget.Left(Pin, local)))); if (Since != null && !Pin.Plain) { int m = (int)(local.ToUniversalTime() - Since.Value).TotalMinutes; if (m > 0) lines.Add("Playing for " + Widget.Long(m)); }
            Say(local.ToString("t"), string.Join("\n", lines), Pin.At >= 0 && (Widget.JustPassed(Pin, local) || Widget.Left(Pin, local).TotalMinutes <= 10));
        }

        void Say(string t, string u, bool soon)
        {
            if (t + u + soon == shown) return; bool first = shown == null; shown = t + u + soon; big.Text = t; if (under != null) { under.Text = u; under.IsVisible = u != ""; } big.Foreground = ChatView.Paint(soon ? Look.Accent : Look.Text); if (!first) Fit();
        }

        // ---- Microphone, music and how busy the PC is

        string mic;   // on, muted or none; null until it is known
        public string Mic { get { return mic; } set { if (mic == value) return; mic = value; Draw(); } }

        // What its keys do, when it has any.
        void Foot(string both, string onlyUp, string onlyDown)
        {
            if (Pin.Up == null && Pin.Down == null) return; var up = Hotkey.Label(Pin.Up ?? ""); var down = Hotkey.Label(Pin.Down ?? "");
            var tip = Words(Pin.Up != null && Pin.Down != null ? string.Format(both, up, down) : Pin.Up != null ? up + " " + onlyUp : down + " " + onlyDown, 12, true); tip.Margin = new Thickness(1, 7, 0, 0); tip.MaxWidth = 215; tip.HorizontalAlignment = HorizontalAlignment.Left; body.Children.Add(tip);
        }

        void DrawMic()
        {
            bool off = mic == "muted"; var ink = ChatView.Paint(off ? Look.Accent : Look.Text); var i = Style.Icon(off ? "micoff" : "mic", ink, 18); i.HorizontalAlignment = HorizontalAlignment.Center; var b = new Border { Child = i, Width = 32, Height = 32, CornerRadius = Style.Round(Look, 10), Background = Chip(Style.Tint(Look, .14)) }; if (mic == "on" || off) b.Tag = (Action)(() => { if (Did != null) Did("mute", null); });
            var w = Words(mic == null ? "Looking for it" : mic == "none" ? "No microphone found" : off ? "Muted" : "On", 15, false, ink); w.FontWeight = FontWeight.SemiBold; body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { b, w } });
            if (open) Foot("", "mutes and unmutes it", "");
        }

        Song song; bool songKnown; int players;
        public int Players { set { if (players == value) return; players = value; if (open) Draw(); } }
        public Song Song0 { set { bool same = songKnown && (song == null) == (value == null) && (song == null || song.Id == value.Id && song.Title == value.Title && song.Artist == value.Artist && song.Playing == value.Playing && song.Length > 0 == value.Length > 0); if (value != null) value.Follow(song, DateTime.UtcNow); song = value; songKnown = true; if (!same) Draw(); else Progress(DateTime.UtcNow); } }

        // How far the song is.
        // Moves along with the music. Its place stays when the song is paused.
        Visual0 visual; bool hears; Spectrum spectrum; public bool Hears { set { if (hears == value) return; hears = value; Draw(); } }
        public bool Moving { get { return visual != null; } }
        public Spectrum Heard { set { spectrum = value; if (visual == null) return; visual.From = value; visual.InvalidateVisual(); } }

        FillLine through; TextBlock gone, whole0; string times;
        void Progress(DateTime now)
        {
            if (through == null || song == null || song.Length <= 0) return; double at = song.At(now); var t = Widget.Clock(at) + "/" + Widget.Clock(song.Length); if (t == times) return; times = t; through.Part = at / song.Length; gone.Text = Widget.Clock(at); whole0.Text = Widget.Clock(song.Length);
        }

        void DrawMusic()
        {
            bool titled = song != null && song.Title != "";
            var t = Words(titled ? song.Title : songKnown ? "Nothing is playing" : "Looking for the song", titled ? 15 : 13, !titled); t.MaxWidth = 210; t.HorizontalAlignment = HorizontalAlignment.Left; t.MaxLines = 2; t.TextTrimming = TextTrimming.CharacterEllipsis; if (titled) t.FontWeight = FontWeight.SemiBold; body.Children.Add(t);
            if (titled && (song.Artist != "" || !song.Playing)) { var a = Words(song.Artist + (song.Playing ? "" : song.Artist == "" ? "Paused" : ", paused"), 13, true); a.MaxWidth = 210; a.TextWrapping = TextWrapping.NoWrap; a.TextTrimming = TextTrimming.CharacterEllipsis; a.HorizontalAlignment = HorizontalAlignment.Left; body.Children.Add(a); }
            through = null; times = null; visual = null;
            if (titled && hears && Pin.Visual != "off") body.Children.Add(visual = new Visual0 { MinWidth = Bar, Height = 30, Margin = new Thickness(0, 7, 0, 1), From = spectrum, Style0 = Pin.Visual ?? "bars", Ink = Style.Tint(Look, .5), Top = ChatView.Paint(Look.Accent) });
            if (titled && song.Length > 0)
            {
                gone = Words("", 12, true); gone.HorizontalAlignment = HorizontalAlignment.Left; whole0 = Words("", 12, true); whole0.HorizontalAlignment = HorizontalAlignment.Right;
                body.Children.Add(through = Filling(5, new Thickness(0, 7, 0, 2))); body.Children.Add(new Panel { Children = { gone, whole0 } }); Progress(DateTime.UtcNow);
            }
            if (open && song != null && song.Player != "")
            {
                if (players > 1) { var from = Key("On " + song.Player + ". Switch", null, "player"); from.HorizontalAlignment = HorizontalAlignment.Left; from.Margin = new Thickness(0, 6, 0, 0); body.Children.Add(from); }
                else { var from = Words("On " + song.Player, 12, true); from.HorizontalAlignment = HorizontalAlignment.Left; body.Children.Add(from); }
            }
            if (open) { var keys = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(0, 6, 0, 0), Children = { Key(null, "previous", "previous"), Key(null, song != null && song.Playing ? "pause" : "play", "playpause"), Key(null, "next", "next") } }; if (titled && hears) keys.Children.Add(Key(Pin.Visual == "wave" ? "Wave" : Pin.Visual == "off" ? "Off" : "Bars", "bars", "visual")); body.Children.Add(keys); }
            if (open) Foot("{0} plays and pauses, {1} goes to the next song", "plays and pauses", "goes to the next song");
        }

        Load load; readonly List<TextBlock> values = new List<TextBlock>();
        static string Part(double? v) { return v == null ? "?" : Math.Round(v.Value * 100) + "%"; }
        string[] Values { get { return new[] { Part(load.Graphics), Part(load.Processor), load.Memory.ToString("0.0") + " of " + Math.Round(load.MemoryAll) + " GB" }; } }
        public Load Load0
        {
            set
            {
                bool same = load != null && (load.Frames == null) == (value.Frames == null) && load.FramesRefused == value.FramesRefused; load = value; if (!same) { Draw(); return; }
                var v = Values; for (int i = 0; i < values.Count; i++) if (values[i].Text != v[i]) { values[i].Text = v[i]; values[i].Foreground = Hot(i); }
                if (load.Frames != null) { var f = Math.Round(load.Frames.Value).ToString(); int n = big.Text.Length; if (big.Text != f) big.Text = f; if (n != f.Length) Fit(); }
            }
        }
        IBrush Hot(int i) { return ChatView.Paint((i == 0 ? load.Graphics : i == 1 ? load.Processor : load.Memory / Math.Max(1, load.MemoryAll)) > .95 ? Look.Accent : Look.Text); }

        void DrawLoad()
        {
            values.Clear(); if (load == null) { body.Children.Add(Words("Measuring", 14, false)); return; }
            if (load.Frames != null) { big = Words(Math.Round(load.Frames.Value).ToString(), 34, false); Number(big); var u = Words("frames per second", 12, true); u.VerticalAlignment = VerticalAlignment.Bottom; u.Margin = new Thickness(0, 0, 0, 7); body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { big, u } }); }
            var names = new[] { "Graphics", "Processor", "Memory" }; var v = Values;
            for (int i = 0; i < 3; i++) { var n = Words(names[i], 13, true); n.HorizontalAlignment = HorizontalAlignment.Left; var t = Words(v[i], 13, false, Hot(i)); t.FontWeight = FontWeight.SemiBold; t.HorizontalAlignment = HorizontalAlignment.Right; values.Add(t); body.Children.Add(new Panel { Width = 176, Margin = new Thickness(0, 1), Children = { n, t } }); }
            if (!open || load.Frames != null || load.NoFrames) return; var tip = Words(load.FramesRefused ? "To see frames per second, add your Windows account to the group \"Performance Log Users\", then sign in to Windows again." : "Frames per second show while a DirectX game is drawing.", 12, true); tip.MaxWidth = 176; tip.HorizontalAlignment = HorizontalAlignment.Left; tip.Margin = new Thickness(0, 6, 0, 0); body.Children.Add(tip);
        }

        public bool Quick { set { if (quick == value) return; quick = value; if (open) Draw(); } }

        bool Holds(Control b, PixelPoint p) { var on = (Visual)Content; var a = b.TranslatePoint(default(Point), on); var z = b.TranslatePoint(new Point(b.Bounds.Width, b.Bounds.Height), on); return a != null && z != null && new Rect(a.Value, z.Value).Contains(new Point((p.X - Position.X) / Scale, (p.Y - Position.Y) / Scale)); }
        Border Under(PixelPoint p)
        {
            if (zoom == null || !open) return null;
            foreach (var b in body.GetVisualDescendants().OfType<Border>().Where(b => b.Tag is Action)) if (Holds(b, p)) return b;
            return null;
        }
        public bool Click(PixelPoint p) { var b = Under(p); if (b == null) return false; ((Action)b.Tag)(); return true; }
        public void Hover(PixelPoint? p) { var b = p == null ? null : Under(p.Value); if (b == lit) return; if (lit != null) lit.Opacity = 1; lit = b; if (b != null) b.Opacity = .7; }
        public Item ItemAt(PixelPoint p) { for (int i = 0; i < Pin.Items.Count && i < body.Children.Count; i++) if (Holds(body.Children[i], p)) return Pin.Items[i]; return null; }

        // ---- Size and place

        void Fit()
        {
            double s = Pin.Scale; Lift();
            if (zoom != null)
            {
                s = Math.Min(s, 2.5); zoom.LayoutTransform = new ScaleTransform(s, s); Measured(zoom);
                double most = Math.Min((screen.Width / Scale - 2 * Edge) / Math.Max(1, Width0), (screen.Height / Scale - 2 * Edge) / Math.Max(1, Height0)); if (most < 1) { zoom.LayoutTransform = new ScaleTransform(s * most, s * most); Measured(zoom); }
                Put(); return;
            }
            double wide = 320 * s; text.FontSize = Math.Max(10, 16 * s);
            if (image != null && image.IsVisible)
            {
                double w = Pin.Message.Picture.W, h = Pin.Message.Picture.H; if (image.Source != null && !(w >= 1 && h >= 1)) { w = image.Source.Size.Width; h = image.Source.Size.Height; } if (!(w >= 1 && h >= 1)) { w = 400; h = 300; }
                double by = Math.Min(s * Math.Min(1, 380 / Math.Max(w, h)), Math.Min((screen.Width / Scale - 2 * Edge - 20) / w, (screen.Height / Scale - 2 * Edge - 40) / h));
                image.Width = w * by; image.Height = h * by; wide = Math.Max(120, image.Width); text.FontSize = Math.Max(10, Math.Min(18, 13 * s));
            }
            text.MaxWidth = Math.Min(wide, screen.Width / Scale - 60); bool round = Style.Soft(Look); root.Padding = image == null ? round ? new Thickness(13, 8, 13, 9) : new Thickness(9, 4, 9, 6) : new Thickness(Pin.Back == 0 ? 0 : round ? 6 : 4); if (frame != null) frame.CornerRadius = new CornerRadius(round && Pin.Back > 0 ? Look.Corner - 4 : 0); if (round && image != null) text.Margin = new Thickness(5, 1, 5, 5);
            Measured(whole); Put();
        }

        double FreeX { get { return Math.Max(0, screen.Width - (Width0 + 2 * Edge) * Scale); } }
        double FreeY { get { return Math.Max(0, screen.Height - (Height0 + 2 * Edge) * Scale); } }
        void Put()
        {
            double x = Pin.X * FreeX, y = Pin.Y * FreeY;
            if (Pin.Group != null && Pin.GroupW > 0 && !loose) { x = Within(Pin.GroupX, Pin.GroupW, Pin.InX, Width0, screen.Width, FreeX); y = Within(Pin.GroupY, Pin.GroupH, Pin.InY, Height0, screen.Height, FreeY); }
            Position = new PixelPoint((int)Math.Round(screen.X + Edge * Scale + x), (int)Math.Round(screen.Y + Edge * Scale + y)); if (kept != null) Position = new PixelPoint((int)Math.Min(kept.Value.X, screen.X + Edge * Scale + FreeX), (int)Math.Min(kept.Value.Y, screen.Y + Edge * Scale + FreeY));
        }

        // In a group it keeps its place in the group, also when it gets longer or the screen is another size. While you arrange them each is on its own.
        bool loose;
        double Within(double at, double group, double part, double own, double all, double free) { return Math.Max(0, Math.Min(free, at * Math.Max(0, all - (group + 2 * Edge) * Scale) + part * (group - own) * Scale)); }
        static double Share(double at, double free) { return free < 1 ? 0 : Math.Max(0, Math.Min(1, at / free)); }
        public void Free() { var at = Position; loose = true; MoveTo(at.X, at.Y); }
        public void Tie(PixelRect g)
        {
            loose = false; Pin.GroupW = g.Width / Scale; Pin.GroupH = g.Height / Scale; Pin.GroupX = Share(g.X - screen.X - Edge * Scale, screen.Width - g.Width - 2 * Edge * Scale); Pin.GroupY = Share(g.Y - screen.Y - Edge * Scale, screen.Height - g.Height - 2 * Edge * Scale);
            Pin.InX = Share(Position.X - g.X, g.Width - Area.Width); Pin.InY = Share(Position.Y - g.Y, g.Height - Area.Height);
        }

        // Sizes itself around its middle, so it doesn't run away from the pointer.
        public void Resize(int notches)
        {
            SizeTo(Pin.Scale * Math.Pow(1.12, notches), Area, .5, .5);
        }
        // The part that stays where it was: 0 is the left or top of it, 1 the right or bottom.
        public double Largest { get { return zoom == null ? 5 : 2.5; } }
        public void SizeTo(double size, PixelRect a, double stayX, double stayY)
        {
            Pin.Scale = Math.Max(.4, Math.Min(Largest, size)); Fit(); Stay(a, stayX, stayY);
        }
        // A shape can be any size, in both directions.
        public void StretchTo(double wide, double tall, PixelRect a, double stayX, double stayY)
        {
            double by = Scale * Math.Min(2.5, Pin.Scale); Pin.Wide = Math.Round(Math.Max(6, Math.Min(screen.Width / by, wide / by)), 1); Pin.Tall = Math.Round(Math.Max(6, Math.Min(screen.Height / by, tall / by)), 1); Draw(); Stay(a, stayX, stayY);
        }
        void Stay(PixelRect a, double stayX, double stayY)
        {
            MoveTo(a.X + (int)Math.Round((a.Width - Area.Width) * stayX), a.Y + (int)Math.Round((a.Height - Area.Height) * stayY));
        }

        public void MoveTo(int x, int y)
        {
            kept = null; Pin.X = FreeX < 1 ? 0 : Math.Max(0, Math.Min(1, (x - screen.X - Edge * Scale) / FreeX)); Pin.Y = FreeY < 1 ? 0 : Math.Max(0, Math.Min(1, (y - screen.Y - Edge * Scale) / FreeY)); Put();
        }

        // Its buttons are there while it's pointed at with the chat open. It grows down and to the right then, so nothing moves away from the pointer.
        public bool Open { get { return near; } set { if (near == value) return; near = value; kept = value && zoom != null ? Position : (PixelPoint?)null; Settle(); } }
        // Volume and music that only show with the chat are there to be used, so they come with their buttons.
        public bool Chat { get { return chat; } set { if (chat == value) return; chat = value; Settle(); } }
        public void Settle() { bool now = near || chat && Pin.Hide && (Pin.Kind == "volume" || Pin.Kind == "music" || Pin.Kind == "own"); if (zoom == null) return; if (now == open) { if (!near) Put(); return; } open = now; close.IsVisible = open && Pin.Kind == "plan"; Draw(); if (IsVisible) zoom.UpdateLayout(); }
        public bool OnClose(PixelPoint p) { var a = Area; double r = 34 * Scale * (zoom == null ? 1 : Pin.Scale); return close.IsVisible && p.X >= a.Right - r && p.Y <= a.Y + r; }
    }

    // A picture from the chat, big, until the next click.
    public class Viewer : Glass
    {
        protected Viewer(string title) : base(title) { }
        public Viewer(Picture p, PixelRect screen, double scale, Task<Bitmap> small, Func<Task<Bitmap>> full) : base("Timpa picture")
        {
            Scale = scale; var image = new Smooth { Stretch = Stretch.Uniform }; var root = new Border { Child = image, Background = Brushes.Black, Padding = new Thickness(2) }; Content = root;
            Action<Bitmap> show = b =>
            {
                image.Source = b; double w = p.W >= 1 && p.H >= 1 ? p.W : b.Size.Width, h = w * b.Size.Height / b.Size.Width, by = Math.Min(2 / scale, Math.Min(.75 * screen.Width / scale / w, .75 * screen.Height / scale / h));
                image.Width = w * by; image.Height = h * by; Measured(root); Position = new PixelPoint(screen.X + (screen.Width - Area.Width) / 2, screen.Y + (screen.Height - Area.Height) / 2);
            };
            Load(show, small, full);
        }

        static async void Load(Action<Bitmap> show, Task<Bitmap> small, Func<Task<Bitmap>> full) { try { show(await small); show(await full()); } catch (Exception) { } }   // the small one is good enough
    }

    // A video over the game, with a bar to pause it and move through it.
    public class Film : Viewer
    {
        public enum Act { None, Toggle, Seek, Close }
        const double High = 46; readonly PixelRect screen; readonly Smooth image = new Smooth { Stretch = Stretch.Uniform }; readonly TextBlock note, time; readonly Border toggle, close, track, played, root; readonly Theme look; string sign; WriteableBitmap paper; double shape;

        public Film(Theme t, PixelRect screen, double scale, double w, double h, Task<Bitmap> still) : base("Timpa video")
        {
            this.screen = screen; Scale = scale; look = t; Func<double, TextBlock> words = s => new TextBlock { FontSize = s, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap }; note = words(15); note.HorizontalAlignment = HorizontalAlignment.Center; note.TextAlignment = TextAlignment.Center; note.Margin = new Thickness(20); time = words(13); time.TextWrapping = TextWrapping.NoWrap; time.Margin = new Thickness(12, 0, 6, 0);
            Func<Border> button = () => new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = ChatView.Paint(t.Accent), VerticalAlignment = VerticalAlignment.Center }; toggle = button(); close = button(); var x = Style.Icon("close", Style.On(t.Accent), 15); x.HorizontalAlignment = HorizontalAlignment.Center; close.Child = x;
            played = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = ChatView.Paint(t.Accent), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 }; track = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.Parse("#50FFFFFF")), Child = played, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var bar = new DockPanel { Height = High, Margin = new Thickness(8, 0) }; DockPanel.SetDock(toggle, Dock.Left); DockPanel.SetDock(close, Dock.Right); DockPanel.SetDock(time, Dock.Right); foreach (var c in new Control[] { toggle, close, time, track }) bar.Children.Add(c);
            var whole = new StackPanel { Children = { new Panel { Children = { image, new Border { Child = note, Background = new SolidColorBrush(Color.Parse("#90000000")), CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } } }, bar } }; TextElement.SetFontFamily(whole, Style.Font(t.Font));
            root = new Border { Child = whole, Background = Brushes.Black, CornerRadius = new CornerRadius(Math.Min(t.Corner, 12)), ClipToBounds = true }; Content = root; Fit(w >= 1 && h >= 1 ? w / h : 16 / 9.0); Tell(0, 0, true, "Loading video"); First(still);
        }
        async void First(Task<Bitmap> still) { try { if (still != null) { var b = await still; if (paper == null) image.Source = b; } } catch (Exception) { } }

        void Fit(double wide)
        {
            shape = Math.Max(.2, Math.Min(5, wide)); double w = .7 * screen.Width / Scale, h = w / shape, most = .72 * screen.Height / Scale; if (h > most) { h = most; w = h * shape; } image.Width = Math.Max(w, 1); image.Height = h; root.Width = Math.Max(w, 320);
            Measured(root); Position = new PixelPoint(screen.X + (screen.Width - Area.Width) / 2, screen.Y + (screen.Height - Area.Height) / 2);
        }
        public void Frame(byte[] f, int w, int h)
        {
            if (paper == null || paper.PixelSize.Width != w || paper.PixelSize.Height != h) { paper = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Opaque); image.Source = paper; if (Math.Abs((double)w / h - shape) > .02) Fit((double)w / h); }
            using (var l = paper.Lock()) for (int y = 0; y < h; y++) System.Runtime.InteropServices.Marshal.Copy(f, y * w * 4, l.Address + y * l.RowBytes, w * 4); image.InvalidateVisual();
        }
        public void Tell(double at, double length, bool on, string said)
        {
            note.Text = said ?? ""; ((Control)note.Parent).IsVisible = said != null; time.Text = Widget.Clock(at) + (length > 0 ? " / " + Widget.Clock(length) : ""); played.Width = length > 0 ? track.Bounds.Width * Math.Min(1, at / length) : 0;
            var s = on ? "pause" : "play"; if (s == sign) return; sign = s; var i = Style.Icon(s, Style.On(look.Accent), 16); i.HorizontalAlignment = HorizontalAlignment.Center; if (!on) i.Fill = i.Stroke; toggle.Child = i;
        }

        public Act Press(PixelPoint p, out double part)
        {
            part = 0; var q = new Point((p.X - Position.X) / Scale, (p.Y - Position.Y) / Scale); Func<Control, double, bool> on = (c, more) => { var o = c.TranslatePoint(default(Point), this); return o != null && new Rect(o.Value, c.Bounds.Size).Inflate(more).Contains(q); };
            if (on(close, 3)) return Act.Close; if (on(track, 10)) { part = Math.Max(0, Math.Min(1, (q.X - track.TranslatePoint(default(Point), this).Value.X) / Math.Max(1, track.Bounds.Width))); return Act.Seek; } return on(toggle, 3) || q.Y < image.Height ? Act.Toggle : Act.None;
        }
    }

    // Our own mouse pointer: the game may hide, lock or recenter the real one.
    public class Pointer : Glass
    {
        public Pointer() : base("Timpa pointer")
        {
            Content = new Canvas { Width = 22, Height = 28, Children = { new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M1,1 L1,20 L6,15.5 L9.5,23.5 L13,22 L9.5,14 L16,14 Z"), Fill = Brushes.White, Stroke = ChatView.Paint(Style.Ink), StrokeThickness = 1.6, StrokeJoin = PenLineJoin.Round } } };
        }
    }

    // The frozen screen to cut a piece from. Both versions are the same moment, so switching doesn't lose it.
    public class SnipView : Control
    {
        readonly Bitmap clean, full; readonly double scale; PixelPoint? from; PixelPoint at; Rect whole, mode, mark, forget;
        static readonly IBrush veil = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)).ToImmutable(), accent = ChatView.Paint(Style.Paper), plate = ChatView.Paint("#F517181B");
        public bool Ours;   // our own chat and pins are in the picture
        public SnipView(Bitmap clean, Bitmap full, double scale) { this.clean = clean; this.full = full; this.scale = scale; Width = clean.PixelSize.Width / scale; Height = clean.PixelSize.Height / scale; }

        // The place where the game shows its coordinates, which goes along with every snip.
        public PixelRect? Marked; public bool Marking; public string Told;
        static readonly IBrush faint = ChatView.Paint(Style.Faint); static readonly Pen dashed = new Pen(accent, 1.5, new DashStyle(new double[] { 4, 3 }, 0));

        public bool Dragging { get { return from != null; } }
        public PixelRect Selection { get { if (from == null) return default(PixelRect); var f = from.Value; return new PixelRect(Math.Min(f.X, at.X), Math.Min(f.Y, at.Y), Math.Abs(f.X - at.X), Math.Abs(f.Y - at.Y)); } }
        public void Move(PixelPoint p) { at = p; InvalidateVisual(); }
        public void Press(PixelPoint p) { from = at = p; InvalidateVisual(); }
        public void Clear() { from = null; InvalidateVisual(); }
        public EditKey ButtonAt(PixelPoint p) { var q = new Point(p.X / scale, p.Y / scale); return from != null ? EditKey.None : whole.Contains(q) ? EditKey.Enter : mode.Contains(q) ? EditKey.Tab : mark.Contains(q) ? EditKey.Place : forget.Contains(q) ? EditKey.Delete : EditKey.None; }

        static FormattedText Say(string s, IBrush b) { return new FormattedText(s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Style.Font("Hanken Grotesk, Segoe UI, Inter, Noto Sans")), 16, b); }

        public override void Render(DrawingContext c)
        {
            var all = new Rect(0, 0, Width, Height); var shot = Ours && full != null ? full : clean; c.DrawImage(shot, new Rect(0, 0, shot.PixelSize.Width, shot.PixelSize.Height), all);
            var s = Selection; var r = new Rect(s.X / scale, s.Y / scale, s.Width / scale, s.Height / scale); double x = at.X / scale, y = at.Y / scale;
            if (from != null)
            {
                c.FillRectangle(veil, new Rect(0, 0, Width, r.Y)); c.FillRectangle(veil, new Rect(0, r.Bottom, Width, Math.Max(0, Height - r.Bottom))); c.FillRectangle(veil, new Rect(0, r.Y, r.X, r.Height)); c.FillRectangle(veil, new Rect(r.Right, r.Y, Math.Max(0, Width - r.Right), r.Height));
                c.DrawRectangle(new Pen(accent, 2), r.Inflate(1));
                var t = Say(s.Width + " x " + s.Height, Brushes.White); var tp = new Point(Math.Min(r.X, Width - t.Width - 12), r.Y > 36 ? r.Y - 32 : Math.Min(r.Bottom + 8, Height - 32)); c.FillRectangle(plate, new Rect(tp.X - 8, tp.Y - 4, t.Width + 16, t.Height + 8), 9); c.DrawText(t, tp); return;
            }
            // Only lightly dimmed until you drag, so you can see which overlays are in it.
            c.FillRectangle(veil, all); var line = new Pen(accent, 1); c.DrawLine(line, new Point(x, 0), new Point(x, Height)); c.DrawLine(line, new Point(0, y), new Point(Width, y));
            if (Marked != null) { var m = Marked.Value; c.DrawRectangle(dashed, new Rect(m.X / scale, m.Y / scale, m.Width / scale, m.Height / scale), 4); }
            var parts = new System.Collections.Generic.List<FormattedText>(); var does = new System.Collections.Generic.List<EditKey>(); Action<string, EditKey> add = (t, k) => { parts.Add(Say(t, k == EditKey.Esc ? faint : Brushes.White)); does.Add(k); }; whole = mode = mark = forget = default(Rect);
            if (Marking) { add("Drag around the coordinates the game shows", EditKey.None); if (Marked != null) add("Don't add them (Del)", EditKey.Delete); }
            else { add("Drag around what you want", EditKey.None); add("Whole screen (Enter)", EditKey.Enter); if (full != null) add(Ours ? "Chat and pins: shown (Tab)" : "Chat and pins: hidden (Tab)", EditKey.Tab); add(Marked == null ? "Mark coordinates (F2)" : "Coordinates: added (F2)", EditKey.Place); }
            add("Esc goes back", EditKey.Esc);
            double total = 24; foreach (var p in parts) total += p.Width + 28; double by = Math.Min(1, (Width - 16) / total); double px = (Width - total) / 2; if (Told != null) { var t = Say(Told, Brushes.White); var tr = new Rect((Width - t.Width) / 2 - 18, 80, t.Width + 36, 40); c.FillRectangle(plate, tr, 14); c.DrawText(t, new Point(tr.X + 18, 80 + (40 - t.Height) / 2)); }
            // On a narrow screen the whole bar is drawn smaller instead of running off it.
            var fit = Avalonia.Matrix.CreateTranslation(-Width / 2, -20) * Avalonia.Matrix.CreateScale(by, by) * Avalonia.Matrix.CreateTranslation(Width / 2, 20); using (c.PushTransform(fit)) { c.FillRectangle(plate, new Rect(px, 20, total, 48), 16); px += 26;
            for (int i = 0; i < parts.Count; i++)
            {
                var b = new Rect(px - 10, 27, parts[i].Width + 20, 34); bool button = does[i] != EditKey.None && does[i] != EditKey.Esc; var real = b.TransformToAABB(fit); if (does[i] == EditKey.Enter) whole = real; else if (does[i] == EditKey.Tab) mode = real; else if (does[i] == EditKey.Place) mark = real; else if (does[i] == EditKey.Delete) forget = real;
                if (button) { bool on = real.Contains(new Point(x, y)); if (on) parts[i].SetForegroundBrush(ChatView.Paint(Style.Ink)); c.DrawRectangle(on ? accent : ChatView.Paint("#34373D"), null, b, 10, 10); } c.DrawText(parts[i], new Point(px, 27 + (34 - parts[i].Height) / 2)); px += parts[i].Width + 28;
            } }
        }
    }

    public class SnipWindow : Glass
    {
        public readonly SnipView View; readonly Shot clean, full; public Shot Clean { get { return clean; } }
        public Shot Shot { get { return View.Ours && full != null ? full : clean; } }
        public SnipWindow(Shot clean, Shot full, bool ours, double scale) : base("Timpa snip") { this.clean = clean; this.full = full; Scale = scale; Content = View = new SnipView(clean.ToBitmap(), full == null ? null : full.ToBitmap(), scale) { Ours = ours }; }
    }

    // Holds the gallery over the game.
    public class GalleryGlass : Glass { public GalleryGlass(GalleryView view, double scale) : base("Timpa gallery") { Scale = scale; Content = view; } }
}
