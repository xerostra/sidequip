using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Path = Avalonia.Controls.Shapes.Path;

namespace GameChat
{
    // What the chat looks like. Used both over the game and in the settings preview.
    public class ChatView : Border
    {
        class Line { public Message Message; public Border Plate, Frame, Face, Strip, Disc, Track, Played; public TextBlock Time, Title; public string Sign; public bool Follows, Kept; public Image Image; public TextBlock Text, Wait; public Run Who, Gap; public bool Own, Asked, Failed; public DateTime Until, Fading = DateTime.MaxValue; }

        const int MaxLines = 100, MaxWhilePlaying = 6, FadeMs = 450;
        public static bool Still;   // the system asks for less motion

        public readonly TextBox Input = new TextBox { Name = "ChatInput" };
        public int FadeSeconds = 8;
        int latest;   // so many of the last messages never leave while playing, as words without anything behind them; 0 = every message comes and goes
        public int Latest { get { return latest; } set { if (latest == value) return; latest = value; if (open) Keep(); else SetOpen(false); } }
        bool Plain { get { return latest > 0 && !open; } }
        public Func<Picture, Task<Bitmap>> Loader;   // null = pictures are shown as text
        public event Action Idle;            // nothing left to show
        public event Action<string> Picked;  // an emoji suggestion was clicked
        public event Action<Message> CopyAsked, PinAsked, SaveAsked, ViewAsked, WhisperAsked, IgnoreAsked, PlayAsked; public event Action<Message, double> SeekAsked;   // to a part of it, from 0 to 1
        public event Action PasteAsked, SnipAsked, DetachAsked, PinAttachedAsked, GalleryAsked, WhoAsked;
        public event Action<string> CommandPicked;
        public event Action<string> SaveAttachedAsked;   // into this tab

        readonly TextBlock hint = new TextBlock { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly Rectangle caret = new Rectangle { Width = 2, IsVisible = false };
        readonly Grid box = new Grid { Margin = new Thickness(0, 6, 0, 0), RowDefinitions = new RowDefinitions("Auto,Auto") };
        readonly StackPanel suggestions = new StackPanel { Orientation = Orientation.Horizontal, IsVisible = false };
        readonly StackPanel stack = new StackPanel();
        readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalAlignment = VerticalAlignment.Bottom, Focusable = false };
        readonly StackPanel side = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 4 }; readonly DockPanel foot = new DockPanel { Margin = new Thickness(0, 6, 0, 0) }; readonly Border who;
        readonly StackPanel tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, IsVisible = false }, attached = new StackPanel { Spacing = 4, IsVisible = false, Margin = new Thickness(0, 6, 0, 0) };
        readonly Canvas over = new Canvas { IsHitTestVisible = false }; Line hovered; Border lit; readonly Border bar; readonly TextBlock does = new TextBlock { VerticalAlignment = VerticalAlignment.Center };   // what the one you point at does
        readonly List<Line> lines = new List<Line>();
        Line chosen;
        readonly DispatcherTimer clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        Theme theme = GameChat.Theme.Default(); double size = 18; bool open;

        static readonly Dictionary<string, IBrush> paints = new Dictionary<string, IBrush>();
        public static IBrush Paint(string color)
        {
            if (color == null) return null; IBrush b; if (paints.TryGetValue(color, out b)) return b;
            if (paints.Count > 500) paints.Clear(); return paints[color] = new SolidColorBrush(Color.Parse(color)).ToImmutable();
        }

        public ChatView()
        {
            BorderThickness = new Thickness(1); Padding = new Thickness(8);
            Input.Classes.Add("chat"); Input.MaxLength = 1000; Input.AcceptsReturn = false; Input.ContextFlyout = null; Input.ContextMenu = null;
            Input.TextChanged += delegate { hint.IsVisible = string.IsNullOrEmpty(Input.Text); };
            // The real caret only shows with focus, so "keep game active" draws its own.
            var canvas = new Canvas { IsHitTestVisible = false, ClipToBounds = true }; canvas.Children.Add(caret);
            box.Children.Add(Input); box.Children.Add(hint); box.Children.Add(canvas); Grid.SetRow(foot, 1); box.Children.Add(foot);
            who = Button("To friends", "us", () => { if (WhoAsked != null) WhoAsked(); }); DockPanel.SetDock(who, Dock.Left); foot.Children.Add(who); foot.Children.Add(side);
            side.Children.Add(Button("Paste", "paste", () => { if (PasteAsked != null) PasteAsked(); })); side.Children.Add(Button("Snip", "snip", () => { if (SnipAsked != null) SnipAsked(); })); side.Children.Add(Button("Gallery", "gallery", () => { if (GalleryAsked != null) GalleryAsked(); }));
            tools.Children.Add(Button("Copy", "copy", () => { if (hovered != null && CopyAsked != null) CopyAsked(hovered.Message); })); tools.Children.Add(Button("Pin", "pin", () => { if (hovered != null && PinAsked != null) PinAsked(hovered.Message); })); tools.Children.Add(Button("Save", "save", () => { if (hovered != null && SaveAsked != null) SaveAsked(hovered.Message); })); tools.Children.Add(Button("Whisper", "whisper", () => { if (hovered != null && WhisperAsked != null) WhisperAsked(hovered.Message); })); tools.Children.Add(Button("Ignore", "ignore", () => { if (hovered != null && IgnoreAsked != null) IgnoreAsked(hovered.Message); })); 
            bar = new Border { BorderThickness = new Thickness(1), Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { does, tools } } }; bar.Bind(IsVisibleProperty, tools.GetObservable(IsVisibleProperty)); Canvas.SetRight(bar, 2); over.Children.Add(bar);
            scroll.Content = stack; scroll.ScrollChanged += (o, e) => { LoadSeen(); if (open && chosen == null && (e.ExtentDelta.Y != 0 || e.ViewportDelta.Y != 0)) ToEnd(); };   // also when a hint takes some of the room
            var dock = new DockPanel();
            DockPanel.SetDock(box, Dock.Bottom); DockPanel.SetDock(suggestions, Dock.Bottom); DockPanel.SetDock(attached, Dock.Bottom);
            dock.Children.Add(box); dock.Children.Add(attached); dock.Children.Add(suggestions); dock.Children.Add(scroll);
            Child = new Panel { Children = { dock, over } };
            clock.Tick += delegate { Expire(DateTime.UtcNow); };
            SetOpen(false); TextSize = size; Look = theme;
        }

        public string Hint { set { hint.Text = value; } }
        public string Who { get { return Label(who).Text; } set { Label(who).Text = value; var i = (Path)((StackPanel)who.Child).Children[0]; i.Data = Style.Shape(value == "Only you" ? "me" : value.StartsWith("To ") ? "us" : "whisper", i.Width); } }

        public double TextSize
        {
            get { return size; }
            set
            {
                size = value; Width = size * 29; Height = size * 18;
                Input.FontSize = hint.FontSize = size; Input.Padding = new Thickness(size * .5, size * .35); hint.Margin = new Thickness(size * .5 + 1, 0, 8, 2);
                FitAll();
            }
        }

        // Text size first, because it also sets a default size.
        public void Fill(int textSize, Box b) { if (size != textSize) TextSize = textSize; if (Width == b.W && Height == b.H) return; Width = b.W; Height = b.H; FitAll(); ToEnd(); }
        void FitAll() { foreach (var l in lines) Fit(l); Buttons(); }

        void Fit(Line l)
        {
            bool soft = Style.Soft(theme); bool faces = theme.Faces && !Plain; double face = l.Face != null && faces ? size * 1.8 : 0; l.Text.FontSize = size; l.Plate.Padding = soft ? new Thickness(size * .35, size * .25, size * .6, size * .28) : new Thickness(size * .5, size * .14, size * .5, size * .2);
            if (l.Face != null) { l.Face.IsVisible = faces; l.Face.Width = l.Face.Height = size * 1.35; l.Face.CornerRadius = new CornerRadius(size * .675); l.Face.Margin = new Thickness(0, 0, size * .45, 0); ((TextBlock)l.Face.Child).FontSize = size * .76; }
            else if (soft) l.Plate.Padding = new Thickness(size * .6, size * .25, size * .6, size * .28);
            // Someone going on talking reads as one block. A picture without words needs no empty line above it.
            if (soft && open && l.Follows) l.Plate.Padding = new Thickness(l.Plate.Padding.Left, size * .02, size * .6, size * .06);
            l.Text.IsVisible = l.Frame == null && l.Strip == null || !Same(l) || Words(l.Message, l.Frame != null) != ""; if (l.Message.Clip != null) DressClip(l);
            if (l.Frame == null) return;
            l.Wait.FontSize = size * .8; l.Frame.Margin = new Thickness(0, size * .15, 0, size * .25);
            if (l.Failed) { l.Frame.Width = l.Frame.Height = double.NaN; l.Frame.Padding = new Thickness(size * .4, size * .15); return; }
            // Never bigger than sent, and at most a part of the chat. Making the chat bigger makes pictures bigger.
            double w = l.Message.Picture.W, h = l.Message.Picture.H; if (l.Image.Source != null) { w = l.Image.Source.Size.Width * Math.Max(1, l.Message.Picture.W / Math.Max(1, l.Image.Source.Size.Width)); h = w * l.Image.Source.Size.Height / l.Image.Source.Size.Width; }
            if (!(w >= 1 && h >= 1 && w < 1e5 && h < 1e5)) { w = 400; h = 300; }
            double by = Math.Min(1, Math.Min((Width - 24 - size * 1.2 - face) / w, Height * .42 / h));
            l.Frame.Width = Math.Max(24, w * by); l.Frame.Height = Math.Max(24, h * by);
        }

        public Theme Look
        {
            get { return theme; }
            set
            {
                theme = value;
                var font = Style.Font(theme.Font); TextElement.SetFontFamily(this, font); Input.FontFamily = font;
                Input.Background = Paint(theme.Field); Input.Foreground = Paint(theme.Text); hint.Foreground = Paint(theme.Notice);
                Input.BorderBrush = Input.CaretBrush = caret.Fill = Paint(theme.Accent);
                var c = Color.Parse(theme.Accent); Input.SelectionBrush = new SolidColorBrush(new Color(110, c.R, c.G, c.B)); Input.SelectionForegroundBrush = Input.Foreground;
                CornerRadius = new CornerRadius(theme.Corner == 0 ? 0 : theme.Corner + 3); bool soft = Style.Soft(theme); Padding = new Thickness(soft ? 10 : 8);
                Input.BorderThickness = new Thickness(0, 0, 0, soft ? 0 : 2); Input.CornerRadius = soft ? new CornerRadius(theme.Corner - 2) : default(CornerRadius);
                Frame(); foreach (var l in lines) Dress(l); Buttons();
            }
        }

        void Frame() { Background = open ? Paint(theme.Panel) : null; BorderBrush = !open ? null : theme.PanelEdge == null && Style.Soft(theme) ? Style.Tint(theme, .1) : Paint(theme.PanelEdge); }

        bool Same(Line l) { return open && theme.Faces && l.Follows; }   // the name is already above it

        // Words without a plate are over anything at all, so they get what they stand out from: dark around light letters, light around dark ones.
        IEffect Outline() { return Around(Color.Parse(theme.Text)); }
        // Keeps words of this color readable on anything.
        public static IEffect Around(Color c) { bool light = .299 * c.R + .587 * c.G + .114 * c.B > 140; return new DropShadowEffect { BlurRadius = 5, OffsetX = light ? 1 : 0, OffsetY = light ? 1 : 0, Color = light ? Colors.Black : Colors.White, Opacity = 1 }; }

        void Dress(Line l)
        {
            Fit(l);
            l.Text.Foreground = Paint(l.Message.Name == null ? theme.Notice : l.Message.Whisper != null ? theme.Accent : theme.Text);
            l.Text.FontWeight = theme.BoldText ? FontWeight.SemiBold : FontWeight.Normal;
            l.Text.Effect = Plain ? Outline() : theme.Shadow ? new DropShadowEffect { BlurRadius = 4, OffsetX = 1, OffsetY = 1, Color = Colors.Black, Opacity = 1 } : null;
            if (l.Who != null)
            {
                l.Who.Foreground = l.Gap.Foreground = Paint(ColorOf(l));
                l.Who.FontWeight = theme.BoldNames ? FontWeight.Bold : l.Text.FontWeight; bool same = Same(l); l.Who.Text = same ? "" : Said(l.Message); l.Gap.Text = same ? "" : theme.Separator;
                l.Face.Background = Paint(ColorOf(l)); ((TextBlock)l.Face.Child).Foreground = Style.On(ColorOf(l)); l.Face.Opacity = same ? 0 : 1; l.Face.Height = same ? 1 : size * 1.35;
            }
            l.Plate.Margin = new Thickness(0, Style.Soft(theme) ? open && !l.Follows ? size * .15 : open ? 0 : 2 : 1, 0, Style.Soft(theme) && open ? 0 : 1);
            l.Plate.CornerRadius = new CornerRadius(theme.Corner); l.Plate.BorderThickness = new Thickness(theme.Edge == null || Plain ? 0 : 1);
            l.Plate.Background = open || Plain ? null : Paint(theme.Plate); l.Plate.BorderBrush = open || Plain ? null : Paint(theme.Edge);
            if (l == chosen) { l.Plate.BorderThickness = new Thickness(1); l.Plate.BorderBrush = Paint(theme.Accent); l.Plate.Background = Paint(theme.Field); }
            if (l.Frame != null) { l.Frame.Background = l.Image.Source == null ? Paint(theme.Field) : null; l.Wait.Foreground = Paint(theme.Notice); }
        }

        // Which way a whisper went, so it can't be mistaken for something everyone read.
        static string Said(Message m) { return m.Whisper == null ? m.Name : m.Own ? "You to " + m.Whisper : m.Name + " to you"; }

        string ColorOf(Line l) { return l.Own ? theme.Own : Style.ColorOf(theme, l.Message.Name); }

        Line Make(Message m, bool own)
        {
            var t = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var l = new Line { Message = m, Text = t, Own = own, Plate = new Border { Child = t, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 1) } };
            if (m.Name == null) t.FontStyle = FontStyle.Italic;
            else { l.Who = new Run(Said(m)); l.Gap = new Run(); t.Inlines.Add(l.Who); t.Inlines.Add(l.Gap); }
            var p = m.Picture; bool show = p != null && Loader != null; t.Inlines.Add(new Run(Words(m, show)));
            if (show)
            {
                l.Image = new Smooth { Stretch = Stretch.Uniform }; l.Wait = new TextBlock { Text = "Loading picture", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                l.Frame = new Border { HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = new Panel { Children = { l.Wait, l.Image } } };
                if (m.Clip != null) ((Panel)l.Frame.Child).Children.Add(new Panel { Children = { Disc(l, 44), Pill(l) } });
                l.Plate.Child = null; l.Plate.Child = new StackPanel { Children = { t, l.Frame } };
            }
            else if (m.Clip != null) { l.Plate.Child = null; l.Plate.Child = new StackPanel { Children = { t, Strip(l) } }; }
            if (m.Name != null)
            {
                var inside = l.Plate.Child; l.Plate.Child = null; l.Face = Style.Face(m.Name, theme.Accent, size, true); l.Face.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(l.Face, Dock.Left);
                t.VerticalAlignment = VerticalAlignment.Center; l.Plate.Child = new DockPanel { Children = { l.Face, inside } };
            }
            Dress(l); return l;
        }

        static string Words(Message m, bool shown) { return m.Clip != null ? m.Picture != null ? m.Text : m.Clip.Said : m.Picture == null || shown ? m.Text : ("[image] " + m.Picture.Name + " " + m.Text).Trim(); }

        // ---- Videos and sounds: a disc to play them, and for a sound how far it is

        Border Disc(Line l, double across) { return l.Disc = new Border { Width = across, Height = across, CornerRadius = new CornerRadius(across / 2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; }
        Border Pill(Line l) { l.Time = new TextBlock { FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White }; return new Border { Child = l.Time, Background = new SolidColorBrush(Color.Parse("#B0000000")), CornerRadius = new CornerRadius(7), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, IsVisible = l.Message.Clip.Length > 0 }; }
        Border Strip(Line l)
        {
            l.Title = new TextBlock { Text = l.Message.Clip.Name == "" ? l.Message.Clip.Video ? "Video" : "Sound" : l.Message.Clip.Name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }; l.Time = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis }; l.Played = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 }; l.Track = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Child = l.Played, Margin = new Thickness(0, 5, 0, 4), IsVisible = !l.Message.Clip.Video };
            var row = new DockPanel(); var d = Disc(l, 36); d.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(d, Dock.Left); row.Children.Add(d); row.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { l.Title, l.Track, l.Time } }); return l.Strip = new Border { Child = row, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 7, 12, 7) };
        }

        void DressClip(Line l)
        {
            if (l.Sign == null) { l.Sign = "play"; l.Time.Text = l.Message.Clip.Length > 0 ? Widget.Clock(l.Message.Clip.Length) : l.Message.Clip.Video ? "Video" : "Sound"; } l.Disc.Background = Paint(theme.Accent); var i = Style.Icon(l.Sign, Style.On(theme.Accent), l.Disc.Width * .5); i.HorizontalAlignment = HorizontalAlignment.Center; if (l.Sign == "play") { i.Fill = i.Stroke; i.Margin = new Thickness(l.Disc.Width * .07, 0, 0, 0); } l.Disc.Child = i;
            if (l.Strip == null) return; l.Strip.Width = Math.Max(140, Math.Min(size * 17, Width - 60 - (l.Face != null && theme.Faces ? size * 1.8 : 0))); l.Strip.CornerRadius = Style.Round(theme, 12); l.Strip.Background = Style.Tint(theme, .1); l.Strip.Margin = new Thickness(0, size * .15, 0, size * .2); l.Title.Foreground = Paint(theme.Text); l.Time.Foreground = Paint(theme.Notice); l.Title.FontSize = size * .82; l.Time.FontSize = size * .72; l.Track.Background = Style.Tint(theme, .22); l.Played.Background = Paint(theme.Accent);
        }

        // Where the one that is playing is now. Said replaces the time, such as when it can't be played.
        public void Progress(Message m, double at, double length, bool on, string said = null)
        {
            var l = lines.LastOrDefault(x => x.Message == m); if (l == null || l.Disc == null) return; var sign = on ? "pause" : "play"; if (l.Sign != sign) { l.Sign = sign; DressClip(l); } if (length <= 0) length = m.Clip.Length;
            if (l.Strip != null) { l.Time.Text = said ?? (at > 0 || on ? Widget.Clock(at) + (length > 0 ? " of " + Widget.Clock(length) : "") : length > 0 ? Widget.Clock(length) : "Sound"); double w = l.Track.Bounds.Width; l.Played.Width = length > 0 ? w * Math.Min(1, at / length) : 0; } if (on && l.Until < DateTime.UtcNow.AddSeconds(2) && !m.Old) l.Until = DateTime.UtcNow.AddSeconds(2);
        }

        // While open, only pictures that are in view or about to be.
        void LoadSeen()
        {
            if (!open || scroll.Viewport.Height < 1) return; double from = scroll.Offset.Y - scroll.Viewport.Height, to = scroll.Offset.Y + 2 * scroll.Viewport.Height;
            foreach (var l in lines) if (l.Frame != null && !l.Asked && l.Plate.Bounds.Bottom >= from && l.Plate.Bounds.Y <= to) Load(l);
        }

        // Only once it can be seen, so history costs nothing until chat is opened.
        async void Load(Line l)
        {
            if (l.Frame == null || l.Asked || !l.Plate.IsVisible) return;
            l.Asked = true;
            try { l.Image.Source = await Loader(l.Message.Picture); }
            catch (Exception) { l.Wait.Text = "Couldn't load " + (l.Message.Picture.Name == "" ? "this picture" : l.Message.Picture.Name); l.Failed = true; Fit(l); return; }
            l.Wait.IsVisible = false; Dress(l);
            // Its time on screen starts now, not while it was still loading.
            if (l.Until > DateTime.UtcNow && !l.Message.Old) l.Until = DateTime.UtcNow.AddSeconds(FadeSeconds);
            if (chosen == null) ToEnd();
        }

        // ---- Choosing a message with the keyboard

        public Message Chosen { get { return chosen == null ? null : chosen.Message; } }

        public void Choose(Message m) { SetChosen(lines.LastOrDefault(l => l.Message == m)); }

        // From the newest message up through the history.
        public void Step(int direction)
        {
            var all = lines.Where(l => l.Message.Name != null).ToList(); if (all.Count == 0) return;
            int at = chosen == null ? all.Count - 1 : all.IndexOf(chosen) + direction; SetChosen(all[(at + all.Count) % all.Count]);
        }

        void SetChosen(Line l)
        {
            var before = chosen; chosen = l; if (before != null) Dress(before);
            Fresh(Orientation.Horizontal); suggestions.IsVisible = l != null; if (l == null) return;
            Dress(l); l.Plate.BringIntoView();
            suggestions.Children.Add(new TextBlock { Text = "Up and Down choose a message. Ctrl+P pins it, Ctrl+C copies it.", FontSize = size * .8, Foreground = Paint(theme.Notice), Margin = new Thickness(size * .3, 6, 0, 0) });
        }

        public void Add(Message m, bool own)
        {
            bool old = m.Old; var l = Make(m, own); l.Follows = m.Name != null && lines.Count > 0 && lines[lines.Count - 1].Message.Name == m.Name && lines[lines.Count - 1].Message.Whisper == m.Whisper; Dress(l); l.Until = old ? DateTime.MinValue : DateTime.UtcNow.AddSeconds(FadeSeconds);
            lines.Add(l); stack.Children.Add(l.Plate);
            if (lines.Count > MaxLines) { if (lines[0] == chosen) SetChosen(null); stack.Children.RemoveAt(0); lines.RemoveAt(0); lines[0].Follows = false; Dress(lines[0]); }
            if (!open)
            {
                if (old) l.Plate.IsVisible = false;
                else { Trim(); clock.Start(); if (theme.Motion == "slide" && !Still) SlideIn(l.Plate); }
            }
            Keep(); if (own) reading = false; if (!open && l.Plate.IsVisible) Load(l); if (chosen == null) ToEnd();
        }

        // Takes everything of one account off the screen.
        public void Remove(string from) { Take(l => l.Message.From == from && !l.Own); }
        // Another room. What the app itself told you stays.
        public void Clear() { Take(l => l.Message.Name != null); reading = false; }
        void Take(Func<Line, bool> which)
        {
            if (chosen != null && which(chosen)) SetChosen(null); hovered = null; tools.IsVisible = false;
            foreach (var l in lines.Where(which).ToArray()) { lines.Remove(l); stack.Children.Remove(l.Plate); }
            for (int i = 0; i < lines.Count; i++) { bool f = i > 0 && lines[i].Message.Name != null && lines[i - 1].Message.Name == lines[i].Message.Name && lines[i - 1].Message.Whisper == lines[i].Message.Whisper; if (lines[i].Follows != f) { lines[i].Follows = f; Dress(lines[i]); } }
            Keep();
        }

        // Which ones are the last few. Those show, and the one they push out goes.
        void Keep()
        {
            int n = 0; for (int i = lines.Count - 1; i >= 0; i--)
            {
                var l = lines[i]; bool was = l.Kept; l.Kept = latest > 0 && l.Message.Name != null && n++ < latest; if (!Plain || l.Message.Name == null) continue;
                if (!l.Kept) { if (was || l.Plate.IsVisible) l.Plate.IsVisible = false; } else if (!l.Plate.IsVisible) { l.Plate.Opacity = 1; l.Plate.IsVisible = true; Load(l); }
            }
        }

        static void SlideIn(Border plate)
        {
            plate.RenderTransform = TransformOperations.Parse("translateX(-28px)");
            plate.Transitions = new Transitions { new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(180), Easing = new Avalonia.Animation.Easings.CubicEaseOut() } };
            Dispatcher.UIThread.Post(() => plate.RenderTransform = TransformOperations.Parse("translateX(0px)"), DispatcherPriority.Background);
        }

        bool ending, reading;   // many messages at once need it only once; reading: scrolled up, so stay there
        void Scrolled() { UpdateLayout(); reading = scroll.Offset.Y < scroll.Extent.Height - scroll.Viewport.Height - 3; LoadSeen(); }
        void ToEnd() { if (ending || reading) return; ending = true; Dispatcher.UIThread.Post(() => { ending = false; UpdateLayout(); scroll.ScrollToEnd(); LoadSeen(); }, DispatcherPriority.Loaded); }

        void Trim() { int n = 0; foreach (var l in Enumerable.Reverse(lines)) if (!l.Kept && l.Plate.IsVisible && ++n > MaxWhilePlaying) l.Plate.IsVisible = false; }

        public void SetOpen(bool value)
        {
            chosen = null; reading = false; open = value; Frame(); box.Opacity = open ? 1 : 0; box.IsHitTestVisible = open; if (!open) Suggest(null);
            var now = DateTime.UtcNow;
            Keep(); foreach (var l in lines)
            {
                l.Plate.Transitions = null; l.Plate.Opacity = 1; l.Fading = DateTime.MaxValue; Dress(l);
                l.Plate.IsVisible = open || (latest > 0 && l.Message.Name != null ? l.Kept : l.Until > now); if (!open) Load(l);
            }
            hovered = null; tools.IsVisible = false; if (!open) Attach(null, null);
            if (open) clock.Stop(); else { Trim(); clock.Start(); caret.IsVisible = false; }
            ToEnd();
        }

        // Each message leaves on its own schedule instead of the whole chat vanishing at once.
        public void Expire(DateTime now)
        {
            bool any = false, kept = false;
            foreach (var l in lines)
            {
                if (!l.Plate.IsVisible) continue; if (l.Kept) { kept = true; continue; }
                if (l.Until <= now && l.Fading == DateTime.MaxValue)
                {
                    if (theme.Motion == "none" || Still) { l.Plate.IsVisible = false; continue; }
                    l.Fading = now.AddMilliseconds(FadeMs);
                    l.Plate.Transitions = new Transitions { new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(FadeMs) } }; l.Plate.Opacity = 0;
                }
                else if (l.Fading <= now) { l.Plate.IsVisible = false; continue; }
                any = true;
            }
            if (!any) { clock.Stop(); if (!kept && Idle != null) Idle(); }
        }

        public int ShownLines { get { return lines.Count(l => l.Plate.IsVisible); } }
        public Message Last { get { return lines.Count == 0 ? null : lines[lines.Count - 1].Message; } }
        public void Page(int direction) { scroll.Offset = new Vector(0, Math.Max(0, Math.Min(scroll.Extent.Height - scroll.Viewport.Height, scroll.Offset.Y + direction * scroll.Viewport.Height * .8))); Scrolled(); }

        // The emoji that match a shortcode being typed. The first one is what Tab picks.
        public void Suggest(IList<KeyValuePair<string, string>> found)
        {
            if (chosen != null) SetChosen(null);
            Fresh(Orientation.Horizontal); suggestions.IsVisible = found != null && found.Count > 0;
            if (!suggestions.IsVisible) return;
            for (int i = 0; i < found.Count; i++)
            {
                var emoji = found[i].Value;
                var t = new TextBlock { FontSize = i == 0 ? size : size * 1.1, Foreground = Paint(theme.Text), VerticalAlignment = VerticalAlignment.Center, Text = i == 0 ? emoji + "  Tab" : emoji };
                var b = new Border { Child = t, Padding = new Thickness(size * .4, size * .15), Margin = new Thickness(0, 6, 4, 0), CornerRadius = Style.Round(theme, 10), Background = Paint(theme.Field), BorderThickness = new Thickness(1), BorderBrush = i == 0 ? Paint(theme.Accent) : null };
                b.Tag = (Action)(() => { if (Picked != null) Picked(emoji); });
                suggestions.Children.Add(b);
            }
        }

        // ---- Mouse. The overlay moves its own pointer and tells the chat where it is.

        static TextBlock Label(Border b) { return ((StackPanel)b.Child).Children.OfType<TextBlock>().First(); }
        static Border Button(string text, string icon, Action click)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } } }; if (icon != null) p.Children.Insert(0, Style.Icon(icon, null, 16));
            return new Border { Child = p, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, Tag = click };
        }

        IEnumerable<Border> All { get { return tools.Children.Concat(foot.Children).Concat(side.Children).Concat(attached.Children.Concat(suggestions.Children).OfType<Panel>().SelectMany(p => p.Children.Concat(p.Children.OfType<WrapPanel>().SelectMany(w => w.Children)))).OfType<Border>().Where(b => b.Tag != null); } }

        void Buttons()
        {
            bool soft = Style.Soft(theme);
            foreach (var b in All)
            {
                bool tool = tools.Children.Contains(b), small = tool || Width < size * 26 && side.Children.Contains(b); Label(b).IsVisible = !small;   // only pictures when there is little room
                b.Padding = soft ? new Thickness(size * .55, size * .22) : new Thickness(size * .4, size * .12); b.CornerRadius = Style.Round(theme, soft ? 10 : 6); Light(b, b == lit); var t = Label(b); t.FontSize = size * .75; t.FontWeight = soft ? FontWeight.SemiBold : FontWeight.Normal;
                foreach (var i in ((StackPanel)b.Child).Children.OfType<Path>()) { i.IsVisible = soft || small; i.Width = i.Height = size * (tool ? .8 : .72); i.Margin = new Thickness(0, size * .06, small ? 0 : size * .35, 0); }
                if (tool) { b.Padding = new Thickness(size * .38, size * .3); b.CornerRadius = Style.Round(theme, 7); }
            }
            var c = Color.Parse(theme.Panel ?? Style.Ink); var text = Color.Parse(theme.Text); Func<byte, byte, byte> mix = (x, y) => (byte)(x + (y - x) * (soft ? .13 : 0));
            bar.Background = new SolidColorBrush(Color.FromRgb(mix(c.R, text.R), mix(c.G, text.G), mix(c.B, text.B))).ToImmutable(); bar.BorderBrush = soft ? Style.Tint(theme, .12) : Paint(theme.PanelEdge ?? theme.Notice); bar.CornerRadius = Style.Round(theme, 10); bar.Padding = new Thickness(2);
            does.FontSize = size * .75; does.Foreground = Paint(theme.Text); does.FontWeight = soft ? FontWeight.SemiBold : FontWeight.Normal; does.Margin = new Thickness(size * .5, 0, size * .25, size * .05);
        }
        void Light(Border b, bool on)
        {
            // Those on a message, and those that are always there, stay quiet until you point at them.
            bool tool = tools.Children.Contains(b), still = side.Children.Contains(b) || b == who; var inside = b.Child as StackPanel;
            if (inside != null) { var ink = Paint(still && !on && Style.Soft(theme) ? theme.Notice : theme.Text); foreach (var x in inside.Children) { var t = x as TextBlock; var i = x as Path; if (t != null) t.Foreground = ink; else if (i != null) i.Stroke = ink; } }
            if (tool) { b.BorderBrush = null; b.Background = on ? Style.Tint(theme, .16) : null; does.IsVisible = tools.Children.Contains(lit); if (on) does.Text = Label(b).Text; return; }
            if (still && !on && Style.Soft(theme)) { b.Background = b.BorderBrush = null; return; }
            if (Style.Soft(theme))
            {
                // Over messages it needs a solid background to be readable.
                var c = Color.Parse(theme.Panel ?? Style.Ink); var text = Color.Parse(theme.Text); double how = .1; if (on) how += .14; Func<byte, byte, byte> mix = (x, y) => (byte)(x + (y - x) * how);
                b.Background = new SolidColorBrush(Color.FromRgb(mix(c.R, text.R), mix(c.G, text.G), mix(c.B, text.B))).ToImmutable(); b.BorderBrush = Brushes.Transparent; return;
            }
            b.Background = Paint(theme.Panel); b.BorderBrush = Paint(on ? theme.Accent : theme.PanelEdge ?? theme.Notice);
        }

        bool Over(Control c, Point p) { if (!c.IsEffectivelyVisible) return false; var at = c.TranslatePoint(default(Point), this); return at != null && new Rect(at.Value, c.Bounds.Size).Contains(p); }
        Border ButtonAt(Point p) { return All.Concat(suggestions.Children.OfType<Border>()).Concat(suggestions.Children.OfType<WrapPanel>().SelectMany(w => w.Children.OfType<Border>())).FirstOrDefault(b => b.Tag != null && Over(b, p)); }

        public void Hover(Point? at)
        {
            if (!open) return;
            var p = at ?? new Point(-1, -1); var b = ButtonAt(p);
            if (b != lit) { var was = lit; lit = b; if (was != null) Light(was, false); if (b != null) Light(b, true); }
            if (Over(bar, p)) return;
            var l = Over(scroll, p) ? lines.FirstOrDefault(x => x.Plate.IsVisible && Row(x).Contains(p)) : null;
            if (l == hovered && (l == null || tools.IsVisible)) return;
            hovered = l; tools.IsVisible = l != null; if (l == null) return;
            tools.Children[1].IsVisible = tools.Children[2].IsVisible = l.Message.Name != null; tools.Children[3].IsVisible = l.Message.Name != null && (!l.Message.Own || l.Message.Whisper != null); Label((Border)tools.Children[2]).Text = l.Message.Bundle != null && l.Message.Bundle.Posts.Count > 1 ? "Save all" : "Save"; tools.Children[4].IsVisible = l.Message.From != null && !l.Message.Own; bar.Measure(Size.Infinity);
            var row = Row(l); var top = scroll.TranslatePoint(default(Point), over).Value.Y; Canvas.SetTop(bar, Math.Max(top, row.Y - Padding.Top - bar.DesiredSize.Height + size * .5));   // over the end of the line above, so what you point at can still be read
        }
        Rect Row(Line l) { var at = l.Plate.TranslatePoint(default(Point), this) ?? default(Point); return new Rect(0, at.Y - 1, Width, l.Plate.Bounds.Height + 2); }

        // True when something was clicked; a click in the text box is reported by TextAt instead.
        public bool Click(Point p)
        {
            var b = ButtonAt(p); if (b != null) { ((Action)b.Tag)(); return true; }
            var l = Over(scroll, p) ? lines.FirstOrDefault(x => x.Frame != null && (x.Image.Source != null || x.Message.Clip != null) && Over(x.Frame, p)) : null;
            var s = Over(scroll, p) ? lines.FirstOrDefault(x => x.Strip != null && Over(x.Strip, p)) : null;
            if (s != null) { var t = s.Track.TranslatePoint(default(Point), this); if (s.Sign == "pause" && s.Track.IsVisible && t != null && p.X >= t.Value.X && Math.Abs(p.Y - t.Value.Y - 2) < 8) { if (SeekAsked != null) SeekAsked(s.Message, (p.X - t.Value.X) / s.Track.Bounds.Width); } else if (PlayAsked != null) PlayAsked(s.Message); return true; }
            if (l == null) return false;
            var asked = l.Message.Clip != null ? PlayAsked : ViewAsked; if (asked != null) asked(l.Message); return true;
        }

        // The place in the typed text under the pointer.
        public int? TextAt(Point p, bool anywhere)
        {
            if (!anywhere && !Over(Input, p)) return null;
            var t = Input.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault(); var at = t == null ? null : this.TranslatePoint(p, t);
            if (at == null) return null;
            var h = t.TextLayout.HitTestPoint(new Point(at.Value.X, 1)); return h.TextPosition;
        }

        public void Wheel(int notches) { scroll.Offset = new Vector(0, Math.Max(0, Math.Min(scroll.Extent.Height - scroll.Viewport.Height, scroll.Offset.Y - notches * size * 3.5))); Scrolled(); hovered = null; tools.IsVisible = false; }

        // The commands that fit what is typed. Once one is chosen, how to use it.
        public void Offer(IList<Command> found, bool chosenOne, int at = -1, string more = "")
        {
            if (chosen != null) SetChosen(null);
            Fresh(Orientation.Vertical); double wide = Width - 24;
            bool many = !chosenOne && found.Count > 4; var row = many ? new WrapPanel { MaxWidth = wide } : null; if (many) suggestions.Children.Add(row);
            foreach (var x in found)
            {
                var c = x; var t = new TextBlock { FontSize = size * .9, TextWrapping = TextWrapping.Wrap, Foreground = Paint(theme.Notice), Inlines = { new Run("/" + c.Kind + " ") { FontWeight = FontWeight.SemiBold, Foreground = Paint(theme.Text) }, new Run(many ? "" : c.Takes) } };
                (many ? row.Children : suggestions.Children).Add(new Border { Child = t, MaxWidth = wide, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(size * .4, size * .12), CornerRadius = Style.Round(theme, 8), BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Background = at >= 0 && x == found[at] ? Paint(theme.Field) : Brushes.Transparent, Tag = (Action)(() => { if (CommandPicked != null) CommandPicked(c.Kind); }) });
            }
            var tip = found.Count == 0 ? "There is no such command. To send it as a message, start with two slashes." : chosenOne ? found[0].Example + (found[0].Kind == "plan" || found[0].Kind == "room" || found[0].Private || found[0].Person ? "" : " Only you see it.") + more : at >= 0 && many ? found[at].Example : many ? "/plan is for everyone, /whisper and /reply for one person, the rest only for you. Tab goes through them." : "Tab goes through them.";
            suggestions.Children.Insert(0, new TextBlock { Text = tip, FontSize = size * .8, TextWrapping = TextWrapping.Wrap, MaxWidth = wide, HorizontalAlignment = HorizontalAlignment.Left, Foreground = Paint(theme.Notice), Margin = new Thickness(size * .4, 6, 0, 2) });
        }
        void Fresh(Orientation o) { suggestions.Children.Clear(); suggestions.Orientation = o; suggestions.IsVisible = true; }

        // A short answer to what was just done, such as "Copied".
        public void Tell(string text)
        {
            if (chosen != null) SetChosen(null);
            Fresh(Orientation.Horizontal); suggestions.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = Width - 24, FontSize = size * .8, Foreground = Paint(theme.Notice), Margin = new Thickness(size * .3, 6, 0, 0) });
        }

        // The picture that goes along with the next message.
        public void Attach(Bitmap picture, string note, IList<string> tabs = null, string current = "")
        {
            attached.Children.Clear(); attached.IsVisible = picture != null; if (picture == null) return;
            var top = new DockPanel(); var image = new Smooth { Source = picture, MaxHeight = size * 4, MaxWidth = Width * .4, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly }; var frame = new Border { Child = image, CornerRadius = Style.Round(theme, 8), ClipToBounds = true, Margin = new Thickness(0, 0, size * .5, 0) }; DockPanel.SetDock(frame, Dock.Left); top.Children.Add(frame);
            top.Children.Add(new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, FontSize = size * .8, Foreground = Paint(theme.Notice), VerticalAlignment = VerticalAlignment.Center }); attached.Children.Add(top);
            Action<string> save = t => { if (SaveAttachedAsked != null) SaveAttachedAsked(t); }; var row = new WrapPanel(); tabs = tabs ?? new string[0];
            row.Children.Add(Button(current == "" ? "Save" : "Save in " + current, "save", () => save(current))); foreach (var t0 in tabs.Where(t => t != current).Take(6)) { var t = t0; row.Children.Add(Button("In " + t, null, () => save(t))); }
            row.Children.Add(Button("Pin", "pin", () => { if (PinAttachedAsked != null) PinAttachedAsked(); })); row.Children.Add(Button("Remove", "close", () => { if (DetachAsked != null) DetachAsked(); }));
            foreach (var b in row.Children) b.Margin = new Thickness(0, 0, 4, 4); attached.Children.Add(row); Buttons(); ToEnd();
        }

        // Mirrors text typed without focus, including selection and caret.
        public void Show(TextEdit edit)
        {
            Input.Text = edit.Text; Input.SelectionStart = edit.Anchor; Input.SelectionEnd = edit.Caret; if (edit.Anchor == edit.Caret) Input.CaretIndex = edit.Caret;
            Input.UpdateLayout();
            var p = Input.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault();
            if (p == null) return;
            p.ShowSelectionHighlight = true;
            var r = p.TextLayout.HitTestTextPosition(edit.Caret); p.BringIntoView(new Rect(r.X, r.Y, 2, Math.Max(1, r.Height))); Input.UpdateLayout();
            var at = p.TranslatePoint(new Point(r.X, r.Y), Input) ?? default(Point);
            Canvas.SetLeft(caret, at.X); Canvas.SetTop(caret, at.Y); caret.Height = r.Height > 1 ? r.Height : size * 1.3; caret.IsVisible = true;
        }
    }
}
