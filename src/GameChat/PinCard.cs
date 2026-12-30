using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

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
        public void Present(IPlatform platform) { if (!IsVisible) Show(); platform.Dress(this, false); platform.Raise(this); }
    }

    // One pinned message or picture on the screen.
    public class PinCard : Glass
    {
        public readonly Pin Pin; readonly Border root = new Border(); readonly Image image; readonly TextBlock text = new TextBlock { TextWrapping = TextWrapping.Wrap }; readonly Border close; readonly PixelRect screen; bool open; public readonly Theme Look; public PixelRect On { get { return screen; } }
        const double Edge = 16;

        public PinCard(Pin pin, Theme theme, PixelRect screen, double scale, Func<Pin, Task<Bitmap>> loader) : base("Game chat pin")
        {
            Pin = pin; this.screen = screen; Look = theme; Scale = scale; var m = pin.Message;
            root.Background = ChatView.Paint(theme.Plate); root.BorderBrush = ChatView.Paint(theme.Accent); root.BorderThickness = new Thickness(3, 0, 0, 0); root.CornerRadius = new CornerRadius(theme.Corner);
            TextElement.SetFontFamily(root, new FontFamily(theme.Font)); text.Foreground = ChatView.Paint(theme.Text);
            if (m.Name != null) text.Inlines.Add(new Run(m.Name + theme.Separator) { Foreground = ChatView.Paint(theme.Accent), FontWeight = FontWeight.Bold });
            text.Inlines.Add(new Run(m.Text)); text.IsVisible = m.Text != "" || m.Picture == null;
            var stack = new StackPanel { Children = { text } };
            if (m.Picture != null) { image = new Image { Stretch = Stretch.Uniform }; stack.Children.Add(image); Load(loader); }
            close = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = ChatView.Paint(theme.Accent), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsVisible = false,
                Child = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0,0 L9,9 M9,0 L0,9"), Stroke = Brushes.Black, StrokeThickness = 2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            root.Child = new Panel { Children = { stack, close } }; Content = root; Fit();
        }

        async void Load(Func<Pin, Task<Bitmap>> loader)
        {
            try { image.Source = await loader(Pin); } catch (Exception) { image.IsVisible = false; text.IsVisible = true; text.Inlines.Add(new Run(" Couldn't load " + Pin.Message.Picture.Name)); }
            Fit();
        }

        void Fit()
        {
            double s = Pin.Scale, wide = 320 * s; text.FontSize = Math.Max(10, 16 * s);
            if (image != null && image.IsVisible)
            {
                double w = Pin.Message.Picture.W, h = Pin.Message.Picture.H; if (image.Source != null && !(w >= 1 && h >= 1)) { w = image.Source.Size.Width; h = image.Source.Size.Height; } if (!(w >= 1 && h >= 1)) { w = 400; h = 300; }
                double by = Math.Min(s * Math.Min(1, 380 / Math.Max(w, h)), Math.Min((screen.Width / Scale - 2 * Edge - 20) / w, (screen.Height / Scale - 2 * Edge - 40) / h));
                image.Width = w * by; image.Height = h * by; wide = Math.Max(120, image.Width); text.FontSize = Math.Max(10, Math.Min(18, 13 * s));
            }
            text.MaxWidth = Math.Min(wide, screen.Width / Scale - 60); root.Padding = image == null ? new Thickness(9, 4, 9, 6) : new Thickness(4);
            Measured(root); Put();
        }

        double FreeX { get { return Math.Max(0, screen.Width - (Width0 + 2 * Edge) * Scale); } }
        double FreeY { get { return Math.Max(0, screen.Height - (Height0 + 2 * Edge) * Scale); } }
        void Put() { Position = new PixelPoint((int)Math.Round(screen.X + Edge * Scale + Pin.X * FreeX), (int)Math.Round(screen.Y + Edge * Scale + Pin.Y * FreeY)); }

        // Sizes itself around its middle, so it doesn't run away from the pointer.
        public void Resize(int notches)
        {
            var a = Area; Pin.Scale = Math.Max(.4, Math.Min(5, Pin.Scale * Math.Pow(1.12, notches))); Fit(); MoveTo(a.X + (a.Width - Area.Width) / 2, a.Y + (a.Height - Area.Height) / 2);
        }

        public void MoveTo(int x, int y)
        {
            Pin.X = FreeX < 1 ? 0 : Math.Max(0, Math.Min(1, (x - screen.X - Edge * Scale) / FreeX)); Pin.Y = FreeY < 1 ? 0 : Math.Max(0, Math.Min(1, (y - screen.Y - Edge * Scale) / FreeY)); Put();
        }

        public bool Open { set { if (open == value) return; open = value; close.IsVisible = open; Fit(); } }
        public bool OnClose(PixelPoint p) { var a = Area; return open && p.X >= a.Right - 34 * Scale && p.Y <= a.Y + 34 * Scale; }
    }

    // A picture from the chat, big, until the next click.
    public class Viewer : Glass
    {
        public Viewer(Picture p, PixelRect screen, double scale, Task<Bitmap> small, Func<Task<Bitmap>> full) : base("Game chat picture")
        {
            Scale = scale; var image = new Image { Stretch = Stretch.Uniform }; var root = new Border { Child = image, Background = Brushes.Black, Padding = new Thickness(2) }; Content = root;
            Action<Bitmap> show = b =>
            {
                image.Source = b; double w = p.W >= 1 && p.H >= 1 ? p.W : b.Size.Width, h = w * b.Size.Height / b.Size.Width, by = Math.Min(2 / scale, Math.Min(.75 * screen.Width / scale / w, .75 * screen.Height / scale / h));
                image.Width = w * by; image.Height = h * by; Measured(root); Position = new PixelPoint(screen.X + (screen.Width - Area.Width) / 2, screen.Y + (screen.Height - Area.Height) / 2);
            };
            Load(show, small, full);
        }

        static async void Load(Action<Bitmap> show, Task<Bitmap> small, Func<Task<Bitmap>> full) { try { show(await small); show(await full()); } catch (Exception) { } }   // the small one is good enough
    }

    // Our own mouse pointer: the game may hide, lock or recenter the real one.
    public class Pointer : Glass
    {
        public Pointer() : base("Game chat pointer")
        {
            Content = new Canvas { Width = 22, Height = 28, Children = { new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M1,1 L1,20 L6,15.5 L9.5,23.5 L13,22 L9.5,14 L16,14 Z"), Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1.5, StrokeJoin = PenLineJoin.Round } } };
        }
    }

    // The frozen screen to cut a piece from.
    public class SnipView : Control
    {
        readonly Bitmap shot; readonly double scale; PixelPoint? from; PixelPoint at;
        static readonly IBrush veil = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)).ToImmutable(), accent = ChatView.Paint("#FFC857");
        public SnipView(Bitmap shot, double scale) { this.shot = shot; this.scale = scale; Width = shot.PixelSize.Width / scale; Height = shot.PixelSize.Height / scale; }

        public PixelRect Selection { get { if (from == null) return default(PixelRect); var f = from.Value; return new PixelRect(Math.Min(f.X, at.X), Math.Min(f.Y, at.Y), Math.Abs(f.X - at.X), Math.Abs(f.Y - at.Y)); } }
        public void Move(PixelPoint p) { at = p; InvalidateVisual(); }
        public void Press(PixelPoint p) { from = at = p; InvalidateVisual(); }
        public void Clear() { from = null; InvalidateVisual(); }

        public override void Render(DrawingContext c)
        {
            var all = new Rect(0, 0, Width, Height); c.DrawImage(shot, new Rect(0, 0, shot.PixelSize.Width, shot.PixelSize.Height), all);
            var s = Selection; var r = new Rect(s.X / scale, s.Y / scale, s.Width / scale, s.Height / scale);
            if (from == null) c.FillRectangle(veil, all);
            else
            {
                c.FillRectangle(veil, new Rect(0, 0, Width, r.Y)); c.FillRectangle(veil, new Rect(0, r.Bottom, Width, Math.Max(0, Height - r.Bottom))); c.FillRectangle(veil, new Rect(0, r.Y, r.X, r.Height)); c.FillRectangle(veil, new Rect(r.Right, r.Y, Math.Max(0, Width - r.Right), r.Height));
                c.DrawRectangle(new Pen(accent, 2), r.Inflate(1));
            }
            double x = at.X / scale, y = at.Y / scale; var line = new Pen(accent, 1);
            if (from == null) { c.DrawLine(line, new Point(x, 0), new Point(x, Height)); c.DrawLine(line, new Point(0, y), new Point(Width, y)); }
            var t = new FormattedText(from == null ? "Drag around what you want to show. Right-click to go back." : s.Width + " x " + s.Height, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI, Inter, Noto Sans"), 16, Brushes.White);
            var tp = from == null ? new Point((Width - t.Width) / 2, 28) : new Point(Math.Min(r.X, Width - t.Width - 12), r.Y > 36 ? r.Y - 32 : Math.Min(r.Bottom + 8, Height - 32));
            c.FillRectangle(ChatView.Paint("#E6172430"), new Rect(tp.X - 8, tp.Y - 4, t.Width + 16, t.Height + 8), 4); c.DrawText(t, tp);
        }
    }

    public class SnipWindow : Glass
    {
        public readonly SnipView View; public readonly Shot Shot;
        public SnipWindow(Shot shot, double scale) : base("Game chat snip") { Shot = shot; Scale = scale; Content = View = new SnipView(shot.ToBitmap(), scale); }
    }
}
