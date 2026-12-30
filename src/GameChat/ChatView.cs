using System;
using System.Collections.Generic;
using System.Linq;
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
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace GameChat
{
    // What the chat looks like. Used both over the game and in the settings preview.
    public class ChatView : Border
    {
        class Line { public Border Plate; public TextBlock Text; public Run Who, Gap; public string Name; public bool Own; public DateTime Until, Fading = DateTime.MaxValue; }

        const int MaxLines = 100, MaxWhilePlaying = 6, FadeMs = 450;
        public static bool Still;   // the system asks for less motion

        public readonly TextBox Input = new TextBox { Name = "ChatInput" };
        public int FadeSeconds = 8;
        public event Action Idle;            // nothing left to show
        public event Action<string> Picked;  // an emoji suggestion was clicked

        readonly TextBlock hint = new TextBlock { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly Rectangle caret = new Rectangle { Width = 2, IsVisible = false };
        readonly Grid box = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        readonly StackPanel suggestions = new StackPanel { Orientation = Orientation.Horizontal, IsVisible = false };
        readonly StackPanel stack = new StackPanel();
        readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalAlignment = VerticalAlignment.Bottom, Focusable = false };
        readonly List<Line> lines = new List<Line>();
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
            box.Children.Add(Input); box.Children.Add(hint); box.Children.Add(canvas);
            scroll.Content = stack;
            var dock = new DockPanel();
            DockPanel.SetDock(box, Dock.Bottom); DockPanel.SetDock(suggestions, Dock.Bottom);
            dock.Children.Add(box); dock.Children.Add(suggestions); dock.Children.Add(scroll);
            Child = dock;
            clock.Tick += delegate { Expire(DateTime.UtcNow); };
            SetOpen(false); TextSize = size; Look = theme;
        }

        public string Hint { set { hint.Text = value; } }

        public double TextSize
        {
            get { return size; }
            set
            {
                size = value; Width = size * 29; Height = size * 18;
                Input.FontSize = hint.FontSize = size; Input.Padding = new Thickness(size * .5, size * .35); hint.Margin = new Thickness(size * .5 + 1, 0, 8, 2);
                foreach (var l in lines) Fit(l);
            }
        }

        // Text size first, because it also sets a default size.
        public void Fill(int textSize, Box b) { if (size != textSize) TextSize = textSize; if (Width != b.W) Width = b.W; if (Height != b.H) { Height = b.H; ToEnd(); } }

        void Fit(Line l) { l.Text.FontSize = size; l.Plate.Padding = new Thickness(size * .5, size * .14, size * .5, size * .2); }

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
                Frame(); foreach (var l in lines) Dress(l);
            }
        }

        void Frame() { Background = open ? Paint(theme.Panel) : null; BorderBrush = open ? Paint(theme.PanelEdge) : null; }

        void Dress(Line l)
        {
            l.Text.Foreground = Paint(l.Name == null ? theme.Notice : theme.Text);
            l.Text.FontWeight = theme.BoldText ? FontWeight.SemiBold : FontWeight.Normal;
            l.Text.Effect = theme.Shadow ? new DropShadowEffect { BlurRadius = 4, OffsetX = 1, OffsetY = 1, Color = Colors.Black, Opacity = 1 } : null;
            if (l.Who != null)
            {
                l.Who.Foreground = l.Gap.Foreground = Paint(l.Own ? theme.Own : ColorOf(l.Name));
                l.Who.FontWeight = theme.BoldNames ? FontWeight.Bold : l.Text.FontWeight; l.Gap.Text = theme.Separator;
            }
            l.Plate.CornerRadius = new CornerRadius(theme.Corner); l.Plate.BorderThickness = new Thickness(theme.Edge == null ? 0 : 1);
            l.Plate.Background = open ? null : Paint(theme.Plate); l.Plate.BorderBrush = open ? null : Paint(theme.Edge);
        }

        string ColorOf(string name) { int h = 0; foreach (char c in name) h = (h * 31 + c) & 0xFFFFFF; return theme.People[h % theme.People.Length]; }

        public void Add(string name, string text, bool old, bool own)
        {
            var t = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var l = new Line { Text = t, Name = name, Own = own, Until = old ? DateTime.MinValue : DateTime.UtcNow.AddSeconds(FadeSeconds),
                Plate = new Border { Child = t, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 1) } };
            if (name == null) t.FontStyle = FontStyle.Italic;
            else { l.Who = new Run(name); l.Gap = new Run(); t.Inlines.Add(l.Who); t.Inlines.Add(l.Gap); }
            t.Inlines.Add(new Run(text));
            Fit(l); Dress(l); lines.Add(l); stack.Children.Add(l.Plate);
            if (lines.Count > MaxLines) { stack.Children.RemoveAt(0); lines.RemoveAt(0); }
            if (!open)
            {
                if (old) l.Plate.IsVisible = false;
                else { Trim(); clock.Start(); if (theme.Motion == "slide" && !Still) SlideIn(l.Plate); }
            }
            ToEnd();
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
            open = value; Frame(); box.Opacity = open ? 1 : 0; box.IsHitTestVisible = open; if (!open) Suggest(null);
            var now = DateTime.UtcNow;
            foreach (var l in lines)
            {
                l.Plate.Transitions = null; l.Plate.Opacity = 1; l.Fading = DateTime.MaxValue; Dress(l);
                l.Plate.IsVisible = open || l.Until > now;
            }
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
        public void Page(int direction) { scroll.Offset = new Vector(0, Math.Max(0, Math.Min(scroll.Extent.Height - scroll.Viewport.Height, scroll.Offset.Y + direction * scroll.Viewport.Height * .8))); }

        // The emoji that match a shortcode being typed. The first one is what Tab picks.
        public void Suggest(IList<KeyValuePair<string, string>> found)
        {
            suggestions.Children.Clear(); suggestions.IsVisible = found != null && found.Count > 0;
            if (!suggestions.IsVisible) return;
            for (int i = 0; i < found.Count; i++)
            {
                var emoji = found[i].Value;
                var t = new TextBlock { FontSize = i == 0 ? size : size * 1.1, Foreground = Paint(theme.Text), VerticalAlignment = VerticalAlignment.Center, Text = i == 0 ? emoji + "  Tab" : emoji };
                var b = new Border { Child = t, Padding = new Thickness(size * .4, size * .15), Margin = new Thickness(0, 6, 4, 0), CornerRadius = new CornerRadius(theme.Corner), Background = Paint(theme.Field), BorderThickness = new Thickness(1), BorderBrush = i == 0 ? Paint(theme.Accent) : null };
                b.PointerPressed += (o, e) => { e.Handled = true; if (Picked != null) Picked(emoji); };
                suggestions.Children.Add(b);
            }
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
