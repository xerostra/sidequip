using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;

namespace GameChat
{
    // Placing the chat on the real screen, at its real size. All positions are in screen units, the same ones the overlay uses.
    public partial class PlaceView : UserControl
    {
        readonly Config cfg; readonly string game; readonly double w, h; readonly ChatView chat = new ChatView();
        Spot spot; Point? from; Box start; int sideX, sideY;
        public event Action<bool> Finished;   // true = saved

        T Get<T>(string name) where T : Control { return this.FindControl<T>(name); }
        public Box Chat { get { return spot.On(w, h); } }
        public Rect BarArea { get { return Get<Border>("Bar").Bounds; } }

        public PlaceView(Config cfg, string game, Theme theme, double width, double height, bool running)
        {
            AvaloniaXamlLoader.Load(this);
            this.cfg = cfg; this.game = game; w = width; h = height; Width = w; Height = h; spot = cfg.SpotFor(game).Copy();

            chat.FadeSeconds = 1000000; chat.Look = theme; chat.Hint = "Type a message"; chat.IsHitTestVisible = false; chat.Input.Focusable = false;
            chat.Add(new Message { Name = "Rin", Text = "anyone near the garage?", Old = false }, false); chat.Add(new Message { Name = "Mika", Text = "two minutes away 👍", Old = false }, false); chat.Add(new Message { Name = "You", Text = "save me a spot, I still have to finish this run and it is a long way back", Old = false }, true);
            chat.Add(new Message { Name = "Rin", Text = "no rush", Old = false }, false); chat.Add(new Message { Name = "Mika", Text = "bring the good car this time 😄", Old = false }, false); chat.Add(new Message { Name = "You", Text = "on my way", Old = false }, true);
            chat.SetOpen(true); Get<Canvas>("Area").Children.Insert(0, chat);

            Get<TextBlock>("Heading").Text = game == "" ? "Place your chat" : "Place your chat in " + game;
            Get<TextBlock>("Help").Text = (game != "" && !running ? game + " isn't running, so this is your desktop. " : "") + "Drag the chat to move it, or an edge or corner to resize it. Arrow keys move it a little, and with Shift they resize it.";
            Get<Grid>("Scope").IsVisible = game != ""; Get<RadioButton>(game != "" ? "ThisGame" : "AllGames").IsChecked = true;
            Get<Button>("Smaller").Click += delegate { Text(-1); }; Get<Button>("Bigger").Click += delegate { Text(1); };
            Get<RadioButton>("WhileTyping").IsCheckedChanged += delegate { chat.SetOpen(Get<RadioButton>("WhileTyping").IsChecked == true); };
            Get<Button>("Cancel").Click += delegate { Finish(false); }; Get<Button>("Save").Click += delegate { Finish(true); };

            var frame = Get<Border>("Frame");
            frame.PointerPressed += (o, e) => { Focus(); from = e.GetPosition(this); start = Chat; Sides(from.Value); e.Pointer.Capture(frame); };
            frame.PointerMoved += (o, e) => Drag(e.GetPosition(this));
            frame.PointerReleased += (o, e) => { from = null; e.Pointer.Capture(null); Draw(); };
            frame.PointerCaptureLost += delegate { from = null; Draw(); };
            AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
            Get<Border>("Bar").SizeChanged += delegate { Draw(); };
            Draw();
        }

        public void Typing(bool on) { Get<RadioButton>(on ? "WhileTyping" : "WhilePlaying").IsChecked = true; }

        void Text(int by) { var b = Chat; spot.TextSize = Math.Max(12, Math.Min(28, spot.TextSize + by)); spot.Move(b.X, b.Y, w, h); Draw(); }

        // Which sides are grabbed: within a few pixels of an edge resizes, anywhere else moves.
        void Sides(Point p)
        {
            var b = Chat; const double near = 10;
            sideX = p.X < b.X + near ? -1 : p.X > b.X + b.W - near ? 1 : 0; sideY = p.Y < b.Y + near ? -1 : p.Y > b.Y + b.H - near ? 1 : 0;
        }

        void Drag(Point p)
        {
            if (from == null)
            {
                Sides(p);
                Get<Border>("Frame").Cursor = new Cursor(sideX == 0 && sideY == 0 ? StandardCursorType.SizeAll : sideX == 0 ? StandardCursorType.SizeNorthSouth : sideY == 0 ? StandardCursorType.SizeWestEast : sideX == sideY ? StandardCursorType.TopLeftCorner : StandardCursorType.TopRightCorner);
                return;
            }
            double dx = p.X - from.Value.X, dy = p.Y - from.Value.Y;
            if (sideX != 0 || sideY != 0) spot.Resize(start, sideX, sideY, dx, dy, w, h);
            else
            {
                // Sticks lightly to the middle of the screen; the arrow keys still reach every position.
                double x = start.X + dx, y = start.Y + dy, midX = (w - start.W) / 2, midY = (h - start.H) / 2;
                if (Math.Abs(x - midX) < 6) x = midX; if (Math.Abs(y - midY) < 6) y = midY;
                spot.Move(x, y, w, h);
            }
            Draw();
        }

        public void Nudge(double dx, double dy, bool resize)
        {
            var b = Chat; if (resize) spot.Resize(b, dx == 0 ? 0 : 1, dy == 0 ? 0 : 1, dx, dy, w, h); else spot.Move(b.X + dx, b.Y + dy, w, h);
            Draw();
        }

        void OnKey(object s, KeyEventArgs e)
        {
            double dx = e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0, dy = e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 : 0;
            if (dx != 0 || dy != 0) { double step = (e.KeyModifiers & KeyModifiers.Control) != 0 ? 1 : 8; Nudge(dx * step, dy * step, (e.KeyModifiers & KeyModifiers.Shift) != 0); e.Handled = true; }
            else if (e.Key == Key.Escape) { e.Handled = true; Finish(false); }
            else if (e.Key == Key.Enter && !(e.Source is Button)) { e.Handled = true; Finish(true); }
        }

        void Draw()
        {
            var b = Chat; chat.Fill(spot.TextSize, b); Canvas.SetLeft(chat, b.X); Canvas.SetTop(chat, b.Y);
            var frame = Get<Border>("Frame"); frame.Width = b.W + 16; frame.Height = b.H + 16; Canvas.SetLeft(frame, b.X - 8); Canvas.SetTop(frame, b.Y - 8);
            Get<TextBlock>("SizeText").Text = "Text size " + spot.TextSize;
            var gx = Get<Rectangle>("GuideX"); gx.Height = h; Canvas.SetLeft(gx, w / 2); gx.IsVisible = from != null && sideX == 0 && sideY == 0 && Math.Abs(b.X + b.W / 2 - w / 2) < .6;
            var gy = Get<Rectangle>("GuideY"); gy.Width = w; Canvas.SetTop(gy, h / 2); gy.IsVisible = from != null && sideX == 0 && sideY == 0 && Math.Abs(b.Y + b.H / 2 - h / 2) < .6;
            var bar = Get<Border>("Bar"); bar.Opacity = from == null ? 1 : 0; bar.IsHitTestVisible = from == null;   // out of the way while dragging
            if (from == null) PlaceBar(b);
        }

        // The spot that hides the least of the chat, which is almost always none of it. Only moves between drags.
        void PlaceBar(Box b)
        {
            var bar = Get<Border>("Bar"); double bw = bar.Bounds.Width, bh = bar.Bounds.Height; if (bw == 0) return;
            var chatArea = new Rect(b.X, b.Y, b.W, b.H).Inflate(20); double midX = (w - bw) / 2, right = w - bw - 24, low = h - bh - 24;
            var spots = new[] { new Point(midX, 24), new Point(right, 24), new Point(24, 24), new Point(right, low), new Point(24, low), new Point(midX, low) };
            var at = spots.OrderBy(p => { var o = chatArea.Intersect(new Rect(p, new Size(bw, bh))); return o.Width > 0 && o.Height > 0 ? o.Width * o.Height : 0; }).First();
            Canvas.SetLeft(bar, at.X); Canvas.SetTop(bar, at.Y);
        }

        public void Finish(bool save)
        {
            if (save)
            {
                if (Get<RadioButton>("ThisGame").IsChecked == true) cfg.GameSpot[game] = spot; else { cfg.Everywhere = spot; if (game != "") cfg.GameSpot.Remove(game); }
            }
            if (Finished != null) Finished(save);
        }
    }

    public class PlaceWindow : Window
    {
        public readonly PlaceView View; readonly PixelRect area; bool done;

        public PlaceWindow(Config cfg, string game, Theme theme, PixelRect area, bool running, IPlatform platform, Action<bool> finished)
        {
            this.area = area;
            Title = "Place your chat"; WindowDecorations = WindowDecorations.None; Background = Brushes.Transparent; TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
            ShowInTaskbar = false; Topmost = true; CanResize = false; WindowStartupLocation = WindowStartupLocation.Manual; Position = area.Position;
            var s = Screens.ScreenFromPoint(area.Center); double scale = s == null ? 1 : s.Scaling;
            Content = View = new PlaceView(cfg, game, theme, area.Width / scale, area.Height / scale, running);
            Action<bool> end = saved => { if (done) return; done = true; Close(); finished(saved); };
            View.Finished += end; Closed += delegate { end(false); };
            // Let other windows come forward after Alt+Tab.
            Activated += delegate { Topmost = true; }; Deactivated += delegate { Topmost = false; };
            platform.Ready(this); Fill(scale); Show(); Fill(scale);
            platform.Focus(TryGetPlatformHandle().Handle); Activate(); View.Focus();
        }

        void Fill(double scale) { Width = area.Width / scale; Height = area.Height / scale; Position = area.Position; }
    }
}
