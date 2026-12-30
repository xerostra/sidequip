using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

// What the chat looks like. Used both over the game and in the settings preview.
public class ChatView : Border
{
    class Line { public Border Plate; public TextBlock Text; public Run Who, Gap; public string Name; public bool Own; public DateTime Until; }

    const int MaxLines = 100, MaxWhilePlaying = 6;
    Theme theme = new Theme();

    public readonly TextBox Input = new TextBox();
    readonly TextBlock hint = new TextBlock();
    readonly Rectangle caret = new Rectangle { Width = 2, Visibility = Visibility.Collapsed };
    readonly Grid box = new Grid();
    readonly StackPanel stack = new StackPanel();
    readonly ScrollViewer scroll = new ScrollViewer();
    readonly List<Line> lines = new List<Line>();
    readonly DispatcherTimer clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
    double size = 16; bool open;
    public int FadeSeconds = 8;
    public event Action Idle;   // nothing left to show

    public ChatView()
    {
        BorderThickness = new Thickness(1); Padding = new Thickness(8);
        scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden; scroll.VerticalAlignment = VerticalAlignment.Bottom;
        scroll.Focusable = false; scroll.Content = stack;

        Input.MaxLength = 1000; Input.SelectionOpacity = 0.35;
        Input.BorderThickness = new Thickness(0, 0, 0, 2); Input.IsInactiveSelectionHighlightEnabled = true;
        // A plain template: the Windows one changes colors on hover and focus.
        Input.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate TargetType='TextBox' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'><Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}'><ScrollViewer x:Name='PART_ContentHost'/></Border></ControlTemplate>");
        hint.IsHitTestVisible = false; hint.VerticalAlignment = VerticalAlignment.Center; hint.TextTrimming = TextTrimming.CharacterEllipsis;
        Input.TextChanged += delegate { hint.Visibility = Input.Text == "" ? Visibility.Visible : Visibility.Collapsed; };
        // The real caret only shows with focus, so "keep game active" draws its own.
        var canvas = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        canvas.Children.Add(caret);
        box.Children.Add(Input); box.Children.Add(hint); box.Children.Add(canvas);
        box.Margin = new Thickness(0, 6, 0, 0); box.Visibility = Visibility.Hidden;

        var dock = new DockPanel();
        DockPanel.SetDock(box, Dock.Bottom); dock.Children.Add(box); dock.Children.Add(scroll);
        Child = dock;
        clock.Tick += delegate { Expire(DateTime.UtcNow); };
        TextSize = 16; Theme = theme;
    }

    public Theme Theme
    {
        get { return theme; }
        set
        {
            theme = value;
            TextElement.SetFontFamily(this, theme.Font); Input.FontFamily = theme.Font;
            Input.Background = theme.Field; Input.Foreground = theme.Text; hint.Foreground = theme.Notice;
            Input.BorderBrush = Input.CaretBrush = Input.SelectionBrush = caret.Fill = theme.Accent;
            CornerRadius = new CornerRadius(theme.Corner == 0 ? 0 : theme.Corner + 3);
            Frame(); foreach (var l in lines) Dress(l);
        }
    }

    void Frame() { Background = open ? theme.Panel : null; BorderBrush = open ? theme.PanelEdge : null; }

    void Dress(Line l)
    {
        l.Text.Foreground = l.Name == null ? theme.Notice : theme.Text;
        l.Text.FontWeight = theme.BoldText ? FontWeights.SemiBold : FontWeights.Normal;
        l.Text.Effect = theme.Shadow ? new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 1 } : null;
        if (l.Who != null)
        {
            l.Who.Foreground = l.Own ? theme.Own : ColorOf(l.Name); l.Who.FontWeight = theme.BoldNames ? FontWeights.Bold : l.Text.FontWeight;
            l.Gap.Text = theme.Separator; l.Gap.Foreground = l.Who.Foreground;
        }
        l.Plate.CornerRadius = new CornerRadius(theme.Corner); l.Plate.BorderThickness = new Thickness(theme.Edge == null ? 0 : 1);
        l.Plate.Background = open ? null : theme.Plate; l.Plate.BorderBrush = open ? null : theme.Edge;
    }

    public string Hint { set { hint.Text = value; } }
    public bool ShowOwnCaret { set { caret.Visibility = value ? Visibility.Visible : Visibility.Collapsed; if (value) MoveCaret(); } }

    public double TextSize
    {
        get { return size; }
        set
        {
            size = value; Width = Math.Round(size * 29); Height = Math.Round(size * 18);
            Input.FontSize = hint.FontSize = size; Input.Padding = new Thickness(size * .5, size * .35, size * .5, size * .35); hint.Margin = new Thickness(size * .5 + 2, 0, 8, 2);
            foreach (var l in lines) Fit(l);
        }
    }

    void Fit(Line l) { l.Text.FontSize = size; l.Plate.Padding = new Thickness(size * .5, size * .14, size * .5, size * .2); }

    Brush ColorOf(string name) { int h = 0; foreach (char c in name) h = (h * 31 + c) & 0xFFFFFF; return theme.People[h % theme.People.Length]; }

    public void Add(string name, string text, bool old, bool own)
    {
        var t = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var l = new Line { Text = t, Name = name, Own = own, Until = old ? DateTime.MinValue : DateTime.UtcNow.AddSeconds(FadeSeconds),
            Plate = new Border { Child = t, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 1, 0, 1) } };
        if (name == null) t.FontStyle = FontStyles.Italic;
        else { l.Who = new Run(name); l.Gap = new Run(); t.Inlines.Add(l.Who); t.Inlines.Add(l.Gap); }
        t.Inlines.Add(new Run(text));
        Fit(l); Dress(l); lines.Add(l); stack.Children.Add(l.Plate);
        if (lines.Count > MaxLines) { stack.Children.RemoveAt(0); lines.RemoveAt(0); }
        if (!open) { if (old) l.Plate.Visibility = Visibility.Collapsed; else { Trim(); clock.Start(); if (theme.Motion == "slide" && SystemParameters.ClientAreaAnimation) SlideIn(l.Plate); } }
        scroll.ScrollToEnd();
    }

    static void SlideIn(Border plate)
    {
        var move = new TranslateTransform(); plate.RenderTransform = move;
        move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-28, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase() });
    }

    void Trim()
    {
        int n = 0;
        for (int i = lines.Count - 1; i >= 0; i--) if (lines[i].Plate.Visibility == Visibility.Visible && ++n > MaxWhilePlaying) lines[i].Plate.Visibility = Visibility.Collapsed;
    }

    public void SetOpen(bool value)
    {
        open = value; Frame(); box.Visibility = open ? Visibility.Visible : Visibility.Hidden;
        var now = DateTime.UtcNow;
        foreach (var l in lines)
        {
            l.Plate.BeginAnimation(OpacityProperty, null); Dress(l);
            l.Plate.Visibility = open || l.Until > now ? Visibility.Visible : Visibility.Collapsed;
        }
        if (open) clock.Stop(); else { Trim(); clock.Start(); caret.Visibility = Visibility.Collapsed; }
        UpdateLayout(); scroll.ScrollToEnd();
    }

    // Each message leaves on its own schedule instead of the whole chat vanishing at once.
    public void Expire(DateTime now)
    {
        bool any = false;
        foreach (var line in lines)
        {
            var l = line;
            if (l.Plate.Visibility != Visibility.Visible) continue;
            any = true;
            if (l.Until > now || l.Plate.HasAnimatedProperties) continue;
            if (theme.Motion == "none" || !SystemParameters.ClientAreaAnimation) { l.Plate.Visibility = Visibility.Collapsed; continue; }
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(450));
            a.Completed += delegate { if (!open && l.Until <= DateTime.UtcNow) l.Plate.Visibility = Visibility.Collapsed; };
            l.Plate.BeginAnimation(OpacityProperty, a);
        }
        if (!any) { clock.Stop(); if (Idle != null) Idle(); }
    }

    public int ShownLines { get { int n = 0; foreach (var l in lines) if (l.Plate.Visibility == Visibility.Visible) n++; return n; } }
    public void Page(int direction) { scroll.ScrollToVerticalOffset(scroll.VerticalOffset + direction * scroll.ViewportHeight * .8); }

    public void MoveCaret()
    {
        Input.UpdateLayout();
        var r = Input.GetRectFromCharacterIndex(Input.CaretIndex);
        if (r.IsEmpty) return;
        double max = Input.ActualWidth - size, min = size * .5;
        if (r.X > max || r.X < min - 1)
        {
            Input.ScrollToHorizontalOffset(Math.Max(0, Input.HorizontalOffset + r.X - (r.X > max ? max : min)));
            Input.UpdateLayout(); r = Input.GetRectFromCharacterIndex(Input.CaretIndex);
        }
        Canvas.SetLeft(caret, r.X); Canvas.SetTop(caret, r.Y); caret.Height = r.Height;
    }
}
