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

namespace GameChat
{
    // What the chat looks like. Used both over the game and in the settings preview.
    public class ChatView : Border
    {
        class Line { public Message Message; public Border Plate, Frame; public Image Image; public TextBlock Text, Wait; public Run Who, Gap; public bool Own, Asked, Failed; public DateTime Until, Fading = DateTime.MaxValue; }

        const int MaxLines = 100, MaxWhilePlaying = 6, FadeMs = 450;
        public static bool Still;   // the system asks for less motion

        public readonly TextBox Input = new TextBox { Name = "ChatInput" };
        public int FadeSeconds = 8;
        public Func<Picture, Task<Bitmap>> Loader;   // null = pictures are shown as text
        public event Action Idle;            // nothing left to show
        public event Action<string> Picked;  // an emoji suggestion was clicked
        public event Action<Message> CopyAsked, PinAsked, SaveAsked, ViewAsked;
        public event Action PasteAsked, SnipAsked, DetachAsked, PinAttachedAsked, GalleryAsked, WhoAsked;
        public event Action<string> SaveAttachedAsked;   // into this tab

        readonly TextBlock hint = new TextBlock { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly Rectangle caret = new Rectangle { Width = 2, IsVisible = false };
        readonly Grid box = new Grid { Margin = new Thickness(0, 6, 0, 0), RowDefinitions = new RowDefinitions("Auto,Auto") };
        readonly StackPanel suggestions = new StackPanel { Orientation = Orientation.Horizontal, IsVisible = false };
        readonly StackPanel stack = new StackPanel();
        readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalAlignment = VerticalAlignment.Bottom, Focusable = false };
        readonly StackPanel side = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 4 }; readonly DockPanel foot = new DockPanel { Margin = new Thickness(0, 6, 0, 0) }; readonly Border who;
        readonly StackPanel tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, IsVisible = false }, attached = new StackPanel { Spacing = 4, IsVisible = false, Margin = new Thickness(0, 6, 0, 0) };
        readonly Canvas over = new Canvas { IsHitTestVisible = false }; Line hovered; Border lit;
        readonly List<Line> lines = new List<Line>();
        Line chosen;
        readonly DispatcherTimer clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        Theme theme = new Theme(); double size = 18; bool open;

        public static IBrush Paint(string color) { return color == null ? null : new SolidColorBrush(Color.Parse(color)).ToImmutable(); }

        public ChatView()
        {
            BorderThickness = new Thickness(1); Padding = new Thickness(8);
            Input.Classes.Add("chat"); Input.MaxLength = 1000; Input.BorderThickness = new Thickness(0, 0, 0, 2); Input.AcceptsReturn = false; Input.ContextFlyout = null; Input.ContextMenu = null;
            Input.TextChanged += delegate { hint.IsVisible = string.IsNullOrEmpty(Input.Text); };
            // The real caret only shows with focus, so "keep game active" draws its own.
            var canvas = new Canvas { IsHitTestVisible = false, ClipToBounds = true }; canvas.Children.Add(caret);
            box.Children.Add(Input); box.Children.Add(hint); box.Children.Add(canvas); Grid.SetRow(foot, 1); box.Children.Add(foot);
            who = Button("To friends", () => { if (WhoAsked != null) WhoAsked(); }); DockPanel.SetDock(who, Dock.Left); foot.Children.Add(who); foot.Children.Add(side);
            side.Children.Add(Button("Paste", () => { if (PasteAsked != null) PasteAsked(); })); side.Children.Add(Button("Snip", () => { if (SnipAsked != null) SnipAsked(); })); side.Children.Add(Button("Gallery", () => { if (GalleryAsked != null) GalleryAsked(); }));
            tools.Children.Add(Button("Copy", () => { if (hovered != null && CopyAsked != null) CopyAsked(hovered.Message); })); tools.Children.Add(Button("Pin", () => { if (hovered != null && PinAsked != null) PinAsked(hovered.Message); })); tools.Children.Add(Button("Save", () => { if (hovered != null && SaveAsked != null) SaveAsked(hovered.Message); })); over.Children.Add(tools);
            scroll.Content = stack;
            var dock = new DockPanel();
            DockPanel.SetDock(box, Dock.Bottom); DockPanel.SetDock(suggestions, Dock.Bottom); DockPanel.SetDock(attached, Dock.Bottom);
            dock.Children.Add(box); dock.Children.Add(attached); dock.Children.Add(suggestions); dock.Children.Add(scroll);
            Child = new Panel { Children = { dock, over } };
            clock.Tick += delegate { Expire(DateTime.UtcNow); };
            SetOpen(false); TextSize = size; Look = theme;
        }

        public string Hint { set { hint.Text = value; } }
        public string Who { get { return ((TextBlock)who.Child).Text; } set { ((TextBlock)who.Child).Text = value; } }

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
            l.Text.FontSize = size; l.Plate.Padding = new Thickness(size * .5, size * .14, size * .5, size * .2);
            if (l.Frame == null) return;
            l.Wait.FontSize = size * .8; l.Frame.Margin = new Thickness(0, size * .15, 0, size * .25);
            if (l.Failed) { l.Frame.Width = l.Frame.Height = double.NaN; l.Frame.Padding = new Thickness(size * .4, size * .15); return; }
            // Never bigger than sent, and at most a part of the chat. Making the chat bigger makes pictures bigger.
            double w = l.Message.Picture.W, h = l.Message.Picture.H; if (l.Image.Source != null) { w = l.Image.Source.Size.Width * Math.Max(1, l.Message.Picture.W / Math.Max(1, l.Image.Source.Size.Width)); h = w * l.Image.Source.Size.Height / l.Image.Source.Size.Width; }
            if (!(w >= 1 && h >= 1 && w < 1e5 && h < 1e5)) { w = 400; h = 300; }
            double by = Math.Min(1, Math.Min((Width - 24 - size * 1.2) / w, Height * .42 / h));
            l.Frame.Width = Math.Max(24, w * by); l.Frame.Height = Math.Max(24, h * by);
        }

        public Theme Look
        {
            get { return theme; }
            set
            {
                theme = value;
                var font = new FontFamily(theme.Font); TextElement.SetFontFamily(this, font); Input.FontFamily = font;
                Input.Background = Paint(theme.Field); Input.Foreground = Paint(theme.Text); hint.Foreground = Paint(theme.Notice);
                Input.BorderBrush = Input.CaretBrush = caret.Fill = Paint(theme.Accent);
                var c = Color.Parse(theme.Accent); Input.SelectionBrush = new SolidColorBrush(new Color(110, c.R, c.G, c.B)); Input.SelectionForegroundBrush = Input.Foreground;
                CornerRadius = new CornerRadius(theme.Corner == 0 ? 0 : theme.Corner + 3);
                Frame(); foreach (var l in lines) Dress(l); Buttons();
            }
        }

        void Frame() { Background = open ? Paint(theme.Panel) : null; BorderBrush = open ? Paint(theme.PanelEdge) : null; }

        void Dress(Line l)
        {
            l.Text.Foreground = Paint(l.Message.Name == null ? theme.Notice : theme.Text);
            l.Text.FontWeight = theme.BoldText ? FontWeight.SemiBold : FontWeight.Normal;
            l.Text.Effect = theme.Shadow ? new DropShadowEffect { BlurRadius = 4, OffsetX = 1, OffsetY = 1, Color = Colors.Black, Opacity = 1 } : null;
            if (l.Who != null)
            {
                l.Who.Foreground = l.Gap.Foreground = Paint(l.Own ? theme.Own : ColorOf(l.Message.Name));
                l.Who.FontWeight = theme.BoldNames ? FontWeight.Bold : l.Text.FontWeight; l.Gap.Text = theme.Separator;
            }
            l.Plate.CornerRadius = new CornerRadius(theme.Corner); l.Plate.BorderThickness = new Thickness(theme.Edge == null ? 0 : 1);
            l.Plate.Background = open ? null : Paint(theme.Plate); l.Plate.BorderBrush = open ? null : Paint(theme.Edge);
            if (l == chosen) { l.Plate.BorderThickness = new Thickness(1); l.Plate.BorderBrush = Paint(theme.Accent); l.Plate.Background = Paint(theme.Field); }
            if (l.Frame != null) { l.Frame.Background = l.Image.Source == null ? Paint(theme.Field) : null; l.Wait.Foreground = Paint(theme.Notice); }
        }

        string ColorOf(string name) { int h = 0; foreach (char c in name) h = (h * 31 + c) & 0xFFFFFF; return theme.People[h % theme.People.Length]; }

        Line Make(Message m, bool own)
        {
            var t = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var l = new Line { Message = m, Text = t, Own = own, Plate = new Border { Child = t, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 1) } };
            if (m.Name == null) t.FontStyle = FontStyle.Italic;
            else { l.Who = new Run(m.Name); l.Gap = new Run(); t.Inlines.Add(l.Who); t.Inlines.Add(l.Gap); }
            var p = m.Picture; bool show = p != null && Loader != null; string kind = p == null ? "" : (p.Video ? "[video] " : "[image] ") + p.Name;
            t.Inlines.Add(new Run(p == null || show && !p.Video ? m.Text : (kind + " " + m.Text).Trim()));
            if (show)
            {
                l.Image = new Image { Stretch = Stretch.Uniform }; l.Wait = new TextBlock { Text = "Loading picture", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                l.Frame = new Border { HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(3), ClipToBounds = true, Child = new Panel { Children = { l.Wait, l.Image } } };
                l.Plate.Child = null; l.Plate.Child = new StackPanel { Children = { t, l.Frame } };
            }
            Fit(l); Dress(l); return l;
        }

        // Only once it can be seen, so history costs nothing until chat is opened.
        async void Load(Line l)
        {
            if (l.Frame == null || l.Asked || !l.Plate.IsVisible) return;
            l.Asked = true;
            try { l.Image.Source = await Loader(l.Message.Picture); }
            catch (Exception) { l.Wait.Text = "Couldn't load " + (l.Message.Picture.Name == "" ? "this picture" : l.Message.Picture.Name); l.Failed = true; Fit(l); return; }
            l.Wait.IsVisible = false; Fit(l); Dress(l);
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
            suggestions.Children.Clear(); suggestions.IsVisible = l != null; if (l == null) return;
            Dress(l); l.Plate.BringIntoView();
            suggestions.Children.Add(new TextBlock { Text = "Up and Down choose a message. Ctrl+P pins it, Ctrl+C copies it.", FontSize = size * .8, Foreground = Paint(theme.Notice), Margin = new Thickness(size * .3, 6, 0, 0) });
        }

        public void Add(Message m, bool own)
        {
            bool old = m.Old; var l = Make(m, own); l.Until = old ? DateTime.MinValue : DateTime.UtcNow.AddSeconds(FadeSeconds);
            lines.Add(l); stack.Children.Add(l.Plate);
            if (lines.Count > MaxLines) { if (lines[0] == chosen) SetChosen(null); stack.Children.RemoveAt(0); lines.RemoveAt(0); }
            if (!open)
            {
                if (old) l.Plate.IsVisible = false;
                else { Trim(); clock.Start(); if (theme.Motion == "slide" && !Still) SlideIn(l.Plate); }
            }
            Load(l); if (chosen == null) ToEnd();
        }

        static void SlideIn(Border plate)
        {
            plate.RenderTransform = TransformOperations.Parse("translateX(-28px)");
            plate.Transitions = new Transitions { new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(180), Easing = new Avalonia.Animation.Easings.CubicEaseOut() } };
            Dispatcher.UIThread.Post(() => plate.RenderTransform = TransformOperations.Parse("translateX(0px)"), DispatcherPriority.Background);
        }

        void ToEnd() { Dispatcher.UIThread.Post(() => { UpdateLayout(); scroll.ScrollToEnd(); }, DispatcherPriority.Loaded); }

        void Trim() { int n = 0; foreach (var l in Enumerable.Reverse(lines)) if (l.Plate.IsVisible && ++n > MaxWhilePlaying) l.Plate.IsVisible = false; }

        public void SetOpen(bool value)
        {
            chosen = null; open = value; Frame(); box.Opacity = open ? 1 : 0; box.IsHitTestVisible = open; if (!open) Suggest(null);
            var now = DateTime.UtcNow;
            foreach (var l in lines)
            {
                l.Plate.Transitions = null; l.Plate.Opacity = 1; l.Fading = DateTime.MaxValue; Dress(l);
                l.Plate.IsVisible = open || l.Until > now; Load(l);
            }
            hovered = null; tools.IsVisible = false; if (!open) Attach(null, null);
            if (open) clock.Stop(); else { Trim(); clock.Start(); caret.IsVisible = false; }
            ToEnd();
        }

        // Each message leaves on its own schedule instead of the whole chat vanishing at once.
        public void Expire(DateTime now)
        {
            bool any = false;
            foreach (var l in lines)
            {
                if (!l.Plate.IsVisible) continue;
                if (l.Until <= now && l.Fading == DateTime.MaxValue)
                {
                    if (theme.Motion == "none" || Still) { l.Plate.IsVisible = false; continue; }
                    l.Fading = now.AddMilliseconds(FadeMs);
                    l.Plate.Transitions = new Transitions { new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(FadeMs) } }; l.Plate.Opacity = 0;
                }
                else if (l.Fading <= now) { l.Plate.IsVisible = false; continue; }
                any = true;
            }
            if (!any) { clock.Stop(); if (Idle != null) Idle(); }
        }

        public int ShownLines { get { return lines.Count(l => l.Plate.IsVisible); } }
        public Message Last { get { return lines.Count == 0 ? null : lines[lines.Count - 1].Message; } }
        public void Page(int direction) { scroll.Offset = new Vector(0, Math.Max(0, Math.Min(scroll.Extent.Height - scroll.Viewport.Height, scroll.Offset.Y + direction * scroll.Viewport.Height * .8))); }

        // The emoji that match a shortcode being typed. The first one is what Tab picks.
        public void Suggest(IList<KeyValuePair<string, string>> found)
        {
            if (chosen != null) SetChosen(null);
            suggestions.Children.Clear(); suggestions.IsVisible = found != null && found.Count > 0;
            if (!suggestions.IsVisible) return;
            for (int i = 0; i < found.Count; i++)
            {
                var emoji = found[i].Value;
                var t = new TextBlock { FontSize = i == 0 ? size : size * 1.1, Foreground = Paint(theme.Text), VerticalAlignment = VerticalAlignment.Center, Text = i == 0 ? emoji + "  Tab" : emoji };
                var b = new Border { Child = t, Padding = new Thickness(size * .4, size * .15), Margin = new Thickness(0, 6, 4, 0), CornerRadius = new CornerRadius(theme.Corner), Background = Paint(theme.Field), BorderThickness = new Thickness(1), BorderBrush = i == 0 ? Paint(theme.Accent) : null };
                b.Tag = (Action)(() => { if (Picked != null) Picked(emoji); });
                suggestions.Children.Add(b);
            }
        }

        // ---- Mouse. The overlay moves its own pointer and tells the chat where it is.

        Border Button(string text, Action click) { return new Border { Child = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, Tag = click }; }

        IEnumerable<Border> All { get { return tools.Children.Concat(foot.Children).Concat(side.Children).Concat(attached.Children.OfType<Panel>().SelectMany(p => p.Children)).OfType<Border>().Where(b => b.Tag != null); } }

        void Buttons()
        {
            foreach (var b in All) { b.Background = Paint(theme.Panel); b.Padding = new Thickness(size * .4, size * .12); b.CornerRadius = new CornerRadius(Math.Min(theme.Corner, 6)); Light(b, b == lit); var t = (TextBlock)b.Child; t.FontSize = size * .75; t.Foreground = Paint(theme.Text); }
        }
        void Light(Border b, bool on) { b.BorderBrush = Paint(on ? theme.Accent : theme.PanelEdge ?? theme.Notice); }

        bool Over(Control c, Point p) { if (!c.IsEffectivelyVisible) return false; var at = c.TranslatePoint(default(Point), this); return at != null && new Rect(at.Value, c.Bounds.Size).Contains(p); }
        Border ButtonAt(Point p) { return All.Concat(suggestions.Children.OfType<Border>()).FirstOrDefault(b => b.Tag != null && Over(b, p)); }

        public void Hover(Point? at)
        {
            if (!open) return;
            var p = at ?? new Point(-1, -1); var b = ButtonAt(p);
            if (b != lit) { if (lit != null) Light(lit, false); lit = b; if (b != null) Light(b, true); }
            if (b != null && tools.Children.Contains(b)) return;
            var l = Over(scroll, p) ? lines.FirstOrDefault(x => x.Plate.IsVisible && Row(x).Contains(p)) : null;
            if (l == hovered && (l == null || tools.IsVisible)) return;
            hovered = l; tools.IsVisible = l != null; if (l == null) return;
            tools.Children[1].IsVisible = tools.Children[2].IsVisible = l.Message.Name != null; tools.Measure(Size.Infinity);
            var row = Row(l); var top = scroll.TranslatePoint(default(Point), over).Value.Y; Canvas.SetLeft(tools, over.Bounds.Width - tools.DesiredSize.Width - 2); Canvas.SetTop(tools, Math.Max(top, row.Y - Padding.Top - 1));
        }
        Rect Row(Line l) { var at = l.Plate.TranslatePoint(default(Point), this) ?? default(Point); return new Rect(0, at.Y - 1, Width, l.Plate.Bounds.Height + 2); }

        // True when something was clicked; a click in the text box is reported by TextAt instead.
        public bool Click(Point p)
        {
            var b = ButtonAt(p); if (b != null) { ((Action)b.Tag)(); return true; }
            var l = Over(scroll, p) ? lines.FirstOrDefault(x => x.Frame != null && x.Image.Source != null && Over(x.Frame, p)) : null;
            if (l == null) return false;
            if (ViewAsked != null) ViewAsked(l.Message); return true;
        }

        // The place in the typed text under the pointer.
        public int? TextAt(Point p, bool anywhere)
        {
            if (!anywhere && !Over(Input, p)) return null;
            var t = Input.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault(); var at = t == null ? null : this.TranslatePoint(p, t);
            if (at == null) return null;
            var h = t.TextLayout.HitTestPoint(new Point(at.Value.X, 1)); return h.TextPosition;
        }

        public void Wheel(int notches) { scroll.Offset = new Vector(0, Math.Max(0, Math.Min(scroll.Extent.Height - scroll.Viewport.Height, scroll.Offset.Y - notches * size * 3.5))); UpdateLayout(); hovered = null; tools.IsVisible = false; }

        // A short answer to what was just done, such as "Copied".
        public void Tell(string text)
        {
            if (chosen != null) SetChosen(null);
            suggestions.Children.Clear(); suggestions.IsVisible = true; suggestions.Children.Add(new TextBlock { Text = text, FontSize = size * .8, Foreground = Paint(theme.Notice), Margin = new Thickness(size * .3, 6, 0, 0) });
        }

        // The picture that goes along with the next message.
        public void Attach(Bitmap picture, string note, IList<string> tabs = null, string current = "")
        {
            attached.Children.Clear(); attached.IsVisible = picture != null; if (picture == null) return;
            var top = new DockPanel(); var image = new Image { Source = picture, MaxHeight = size * 4, MaxWidth = Width * .4, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(0, 0, size * .5, 0) }; DockPanel.SetDock(image, Dock.Left); top.Children.Add(image);
            top.Children.Add(new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, FontSize = size * .8, Foreground = Paint(theme.Notice), VerticalAlignment = VerticalAlignment.Center }); attached.Children.Add(top);
            Action<string> save = t => { if (SaveAttachedAsked != null) SaveAttachedAsked(t); }; var row = new WrapPanel(); tabs = tabs ?? new string[0];
            row.Children.Add(Button(current == "" ? "Save" : "Save in " + current, () => save(current))); foreach (var t0 in tabs.Where(t => t != current).Take(6)) { var t = t0; row.Children.Add(Button("In " + t, () => save(t))); }
            row.Children.Add(Button("Pin", () => { if (PinAttachedAsked != null) PinAttachedAsked(); })); row.Children.Add(Button("Remove", () => { if (DetachAsked != null) DetachAsked(); }));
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
