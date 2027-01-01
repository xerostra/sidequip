using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;

namespace GameChat
{
    // The widgets and pins of one game, for the screen where they are changed. The overlay has them.
    public interface ICards
    {
        IEnumerable<PinCard> All { get; } Theme Look { get; } bool WhilePlaying { get; }
        PinCard Add(string kind); void Remove(PinCard c); WidgetView Edit(PinCard c, Item line);
    }

    // Placing the chat on the real screen, at its real size. All positions are in screen units, the same ones the overlay uses.
    public partial class PlaceView : UserControl
    {
        readonly Config cfg; readonly string game; readonly double w, h; readonly ChatView chat = new ChatView();
        Spot spot; Point? from; Box start; int sideX, sideY;
        public event Action<bool> Finished;   // true = saved
        ICards desk; IPlatform platform; PinCard held, picked, near; PixelPoint origin, grip, took; double scale = 1; PixelRect area;   // held: being dragged, picked: what the arrow keys move, near: has the small bar next to it
        IEnumerable<PinCard> Cards { get { return desk == null ? new PinCard[0] : desk.All; } }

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

        // Widgets and pins are windows of their own above this one, and let the mouse through.
        public void With(ICards all, PixelPoint origin, double scale, IPlatform on)
        {
            desk = all; platform = on; this.origin = origin; this.scale = scale; area = new PixelRect(origin, new PixelSize((int)Math.Round(w * scale), (int)Math.Round(h * scale)));
            Get<TextBlock>("Heading").Text = game == "" ? "Your chat and widgets" : "Your chat and widgets in " + game; usual = Get<TextBlock>("Help").Text = Get<TextBlock>("Help").Text.Split(new[] { "Drag the chat" }, StringSplitOptions.None)[0] + "Drag anything to move it. Scroll over a widget to resize it, and drag the chat's edges. Arrow keys move what you clicked last."; Get<Button>("Save").Content = "Save";
            var add = Get<Button>("Add"); add.IsVisible = true; add.Content = Labelled("plus", "Add widget", "#281C27"); add.Click += delegate { OpenTray(); };
            Get<Button>("Pinned").Click += delegate { if (near == null) return; near.NextShow(); if (near.Pin.Hide && !typing) near.Hide(); Say(near.Pin.Hide ? "It only shows while the chat is open." : desk.WhilePlaying ? null : "Pins while playing are turned off in the Sidequip window."); if (!near.IsVisible) near = picked = null; Draw(); };
            Get<Button>("Edit").Click += delegate { if (near != null) Change(near, null); }; Get<Button>("Fade").Click += delegate { if (near == null) return; near.NextFade(); Draw(); }; Get<Button>("Remove").Click += delegate { TakeOff(near); };
            AddHandler(PointerPressedEvent, Pressed, RoutingStrategies.Tunnel); AddHandler(PointerMovedEvent, Moved, RoutingStrategies.Tunnel); AddHandler(PointerReleasedEvent, Released, RoutingStrategies.Tunnel);
            AddHandler(PointerWheelChangedEvent, (o, e) =>
            {
                if (tray != null || panel != null) { e.Handled = true; return; } int by = e.Delta.Y > 0 ? 1 : e.Delta.Y < 0 ? -1 : 0; if (by == 0) return; var c = Card(At(e));
                if (c == null) { if (near != null && Get<Button>("Fade").IsPointerOver) { near.FadeTo(near.Pin.Fade + by * .05); Draw(); e.Handled = true; } return; } c.Resize(by); near = c; Draw(); e.Handled = true;
            }, RoutingStrategies.Tunnel);
            AddHandler(KeyUpEvent, (o, e) => { if (e.Key == usedKey) usedKey = Key.None; }, RoutingStrategies.Tunnel);
            Get<RadioButton>("WhileTyping").IsCheckedChanged += delegate { typing = Get<RadioButton>("WhileTyping").IsChecked == true; foreach (var c in Cards) if (c.Pin.Hide) { if (typing) Up(c); else c.Hide(); } if (picked != null && !picked.IsVisible) picked = null; if (near != null && !near.IsVisible) near = null; Draw(); };
            PointerCaptureLost += delegate { if (held != null) Let(); };
            // A widget changes size by itself, such as when another song starts.
            ticking.Tick += delegate { if (tray != null) tray.Tick(DateTime.UtcNow); else if (near != null && held == null && Of(near) != last) Draw(); }; ticking.Start();
            Draw();
        }
        bool typing = true, changed, warned; string usual; Key usedKey;
        static Control Labelled(string icon, string words, string ink) { var c = ChatView.Paint(ink); return new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 7, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, Children = { Style.Icon(icon, c, 15), new TextBlock { Text = words, Foreground = c, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center } } }; }
        void Say(string s) { Get<TextBlock>("Help").Text = s ?? usual; }
        void Up(Glass g) { if (platform == null) g.Show(); else g.Present(platform); }
        // What lies above this window, from the bottom up.
        public IEnumerable<Glass> Above { get { return Cards.Concat(new Glass[] { tray, sheet }).Where(g => g != null && g.IsVisible); } }

        PixelPoint At(PointerEventArgs e) { var p = e.GetPosition(this); return new PixelPoint(origin.X + (int)(p.X * scale), origin.Y + (int)(p.Y * scale)); }
        PinCard Card(PixelPoint p) { return Cards.LastOrDefault(c => c.IsVisible && c.Area.Contains(p)); }
        Rect Of(PinCard c) { var a = c.Area; return new Rect((a.X - origin.X) / scale, (a.Y - origin.Y) / scale, a.Width / scale, a.Height / scale); }
        static bool Editable(PinCard c) { return c.Pin.Kind != null && c.Pin.Kind != "plan" && c.Pin.Kind != "performance"; }

        void Pressed(object o, PointerPressedEventArgs e)
        {
            var p = At(e); bool left = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed;
            if (tray != null) { e.Handled = true; var kind = left ? tray.KindAt(p) : null; if (kind == null) EndTray(); else { Take(kind, p); e.Pointer.Capture(this); } return; }
            if (panel != null)
            {
                e.Handled = true; if (left && !sheet.Area.Contains(p)) panel.Finish(); else if (left) { panel.Press(Inside(p)); e.Pointer.Capture(this); }
                Dispatcher.UIThread.Post(() => { if (panel != null) Get<TextBox>("Words").Focus(); }); return;
            }
            var c = Card(p); if (c == null) { var q = e.GetPosition(this); if (new[] { "Tools", "Bar" }.Select(Get<Border>).Any(b => b.IsVisible && b.Bounds.Contains(q))) return; picked = near = null; Draw(); return; }
            e.Handled = true; Focus(); picked = near = c; if (left && e.ClickCount == 2 && Editable(c)) { Change(c, c.ItemAt(p)); return; }
            Hold(c, new PixelPoint(p.X - c.Position.X, p.Y - c.Position.Y), p); e.Pointer.Capture(this); Draw();
        }
        void Hold(PinCard c, PixelPoint at, PixelPoint p) { held = c; grip = at; took = p; }

        void Moved(object o, PointerEventArgs e)
        {
            if (from != null) return; var p = At(e);
            if (held != null) { held.MoveTo(p.X - grip.X, p.Y - grip.Y); e.Handled = true; Mark(held); return; }
            if (tray != null) { tray.Hover(p); e.Handled = true; return; } if (panel != null) { panel.Move(Inside(p)); e.Handled = true; return; }
            var c = Card(p); var hand = c == null ? null : all; if (Cursor != hand) Cursor = hand; if (c != null && c != near) { near = c; warned = false; Say(null); Draw(); }
        }
        readonly Cursor all = new Cursor(StandardCursorType.SizeAll);

        void Released(object o, PointerReleasedEventArgs e)
        {
            if (panel != null) { panel.Release(Inside(At(e))); e.Pointer.Capture(null); e.Handled = true; return; }
            if (held == null) return; var p = At(e); bool still = Math.Abs(p.X - took.X) + Math.Abs(p.Y - took.Y) < 12 * scale; Let(still); e.Pointer.Capture(null); e.Handled = true;
        }

        // Puts down what is in your hand. One that was only clicked in the tray goes to the side, under the others.
        void Let(bool still = false)
        {
            var c = held; held = null; if (tray == null) { Draw(); return; }
            if (still) { if (born) { c.Pin.X = 1; c.Pin.Y = Math.Min(1, (Cards.Count() - 1) * .16); } else { c.Pin.X = home.X; c.Pin.Y = home.Y; } c.Settle(); } bool open = born && !Widget.Bare(c.Pin.Kind); born = false; EndTray(); if (open) Change(c, null);
        }

        // ---- Adding one

        Tray tray; bool born; Point home; readonly DispatcherTimer ticking = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; Rect last;
        public Tray Open { get { return tray; } }
        void OpenTray()
        {
            var b = Get<Border>("Bar").Bounds; tray = new Tray(desk.Look, scale, area, area.X + area.Width / 2, origin.Y + (int)(b.Y * scale)); Up(tray); Draw();
        }
        void EndTray() { if (tray == null) return; tray.End(); tray = null; Focus(); Draw(); }

        // It is in your hand right away; letting go puts it down.
        void Take(string kind, PixelPoint p)
        {
            var had = Cards.ToArray(); tray.Hide(); var c = desk.Add(kind); if (c == null) { EndTray(); return; }
            born = !had.Contains(c); changed |= born; warned = false; home = new Point(c.Pin.X, c.Pin.Y); picked = near = c; var a = c.Area; Hold(c, new PixelPoint(a.Width / 2, a.Height / 2), p); c.MoveTo(p.X - grip.X, p.Y - grip.Y); if (!c.IsVisible) Up(c); Draw();
        }

        void TakeOff(PinCard c) { if (c == null) return; near = picked = null; changed = true; warned = false; desk.Remove(c); Focus(); Draw(); }

        // ---- Changing one, right where it is

        WidgetView panel; WidgetGlass sheet; PinCard changing;
        public WidgetView Panel { get { return panel; } } public WidgetGlass Sheet { get { return sheet; } }
        Point Inside(PixelPoint p) { return new Point((p.X - sheet.Position.X) / sheet.Scale / sheet.Zoom, (p.Y - sheet.Position.Y) / sheet.Scale / sheet.Zoom); }
        void Change(PinCard c, Item line)
        {
            EndPanel(); changing = c; near = null; changed = true; warned = false; panel = desk.Edit(c, line); panel.Closed += EndPanel; var words = Get<TextBox>("Words"); words.IsVisible = true; panel.Engine = words;
            bool own = c.Pin.Kind == "own"; if (own) { c.Open = true; panel.Shown += () => { c.Draw(); if (changing == c) Mark(c); }; } sheet = new WidgetGlass(panel, scale, area, c.Position, own ? () => c.Area : (Func<PixelRect>)null); Up(sheet); if (!own) c.Hide(); Cursor = null; Draw(); words.Focus();
        }
        void EndPanel()
        {
            if (panel == null) return; var p = panel; var c = changing; panel = null; changing = null; p.Engine = null; sheet.Close(); sheet = null; var words = Get<TextBox>("Words"); words.Text = ""; Focus(); words.IsVisible = false;
            c.Open = false; if (c.Pin.Kind == "note" && c.Pin.Items.Count == 0 || c.Pin.Kind == "own" && c.Pin.Parts.Count == 0) { picked = null; desk.Remove(c); } else { if (typing || !c.Pin.Hide) Up(c); picked = near = c.IsVisible ? c : null; } Draw();   // an empty one is of no use
        }
        async void Paste() { try { var t = await TopLevel.GetTopLevel(this).Clipboard.TryGetTextAsync(); if (panel != null) panel.Paste(t); } catch (Exception) { } }   // busy in another program
        // Also when the window goes away by itself.
        public void Leave() { ticking.Stop(); if (tray != null) { held = null; EndTray(); } EndPanel(); }

        // ---- The outline, and the small bar next to the one you point at

        void Mark(PinCard c) { var m = Get<Rectangle>("Around"); m.IsVisible = c != null && c.IsVisible; if (!m.IsVisible) return; var r = Of(c).Inflate(5); m.Width = r.Width; m.Height = r.Height; Canvas.SetLeft(m, r.X); Canvas.SetTop(m, r.Y); }
        void ShowTools()
        {
            var bar = Get<Border>("Tools"); bar.IsVisible = near != null && near.IsVisible && held == null && from == null && panel == null && tray == null; if (!bar.IsVisible) return; var p = near.Pin; bool on = !p.Hide;
            var pin = Get<Button>("Pinned"); pin.IsVisible = p.Kind != "plan"; pin.Classes.Set("main", on); var row = (StackPanel)Labelled("pin", on ? "Always shown" : "Only with the chat", on ? "#281C27" : "#FFF4EE"); var icon = (Avalonia.Controls.Shapes.Path)row.Children[0]; if (on) icon.Fill = icon.Stroke; else icon.RenderTransform = new RotateTransform(45); pin.Content = row;
            Get<Button>("Edit").IsVisible = Editable(near); Get<Button>("Edit").Content = Labelled("edit", Widget.Bare(p.Kind) ? "Choose keys" : "Edit", "#FFF4EE"); Get<Button>("Fade").IsVisible = near.Fades; Get<Button>("Fade").Content = "Solid " + Math.Round(p.Fade * 100) + "%";
            if (!sized) { sized = true; bar.SizeChanged += delegate { PutTools(); }; } PutTools();
        }
        bool sized;
        void PutTools()
        {
            var bar = Get<Border>("Tools"); if (!bar.IsVisible || near == null) return; bar.Measure(Size.Infinity); double bw = Math.Max(bar.DesiredSize.Width, bar.Bounds.Width), bh = Math.Max(bar.DesiredSize.Height, bar.Bounds.Height); last = Of(near); var r = last.Inflate(9);
            var taken = Cards.Where(c => c != near && c.IsVisible).Select(Of).Append(Get<Border>("Bar").Bounds).ToArray(); Func<double, double, Point> put = (x, y) => new Point(Math.Max(8, Math.Min(w - bw - 8, x)), Math.Max(8, Math.Min(h - bh - 8, y)));
            var at = new[] { put(r.X, r.Y - bh), put(r.X, r.Bottom), put(r.Right - bw, r.Y - bh), put(r.Right - bw, r.Bottom), put(r.Right, r.Y), put(r.X - bw, r.Y) }.OrderBy(q => { var me = new Rect(q, new Size(bw, bh)); return Over(me, r) * 9 + taken.Sum(t => Over(me, t)); }).First();
            Canvas.SetLeft(bar, at.X); Canvas.SetTop(bar, at.Y);
        }
        static double Over(Rect a, Rect b) { var o = a.Intersect(b); return o.Width > 0 && o.Height > 0 ? o.Width * o.Height : 0; }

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
            if (picked != null) { near = picked; if (resize) picked.Resize(dx + dy > 0 ? 1 : -1); else picked.MoveTo(picked.Position.X + (int)Math.Round(dx * scale), picked.Position.Y + (int)Math.Round(dy * scale)); Draw(); return; }
            var b = Chat; if (resize) spot.Resize(b, dx == 0 ? 0 : 1, dy == 0 ? 0 : 1, dx, dy, w, h); else spot.Move(b.X + dx, b.Y + dy, w, h);
            Draw();
        }

        void OnKey(object s, KeyEventArgs e)
        {
            if (usedKey == e.Key && e.Key != Key.None) { e.Handled = true; return; }   // still held down from closing something
            if (panel != null) { if (panel.Hear(e, Paste)) usedKey = e.Key; return; }
            if (tray != null) { if (e.Key == Key.Escape && held == null) { usedKey = e.Key; EndTray(); } e.Handled = true; return; }
            if (e.Key == Key.Delete && picked != null) { e.Handled = true; TakeOff(picked); return; }
            double dx = e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0, dy = e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 : 0;
            if (dx != 0 || dy != 0) { double step = (e.KeyModifiers & KeyModifiers.Control) != 0 ? 1 : 8; Nudge(dx * step, dy * step, (e.KeyModifiers & KeyModifiers.Shift) != 0); e.Handled = true; }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true; if (!changed || warned) { Finish(false); return; }
                warned = true; usedKey = e.Key; Say("Press Esc again to undo everything you changed here, or Enter to save it.");   // it would throw away what you just wrote
            }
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
            if (held != null || tray != null || panel != null) { bar.Opacity = 0; bar.IsHitTestVisible = false; } Mark(panel != null && changing.Pin.Kind == "own" ? changing : panel != null || tray != null && held == null ? null : held ?? near ?? picked);
            if (from == null && held == null) PlaceBar(b); ShowTools();
        }

        // The spot that hides the least of the chat and the widgets, which is almost always none of it. Only moves between drags.
        void PlaceBar(Box b)
        {
            var bar = Get<Border>("Bar"); double bw = bar.Bounds.Width, bh = bar.Bounds.Height; if (bw == 0) return;
            var chatArea = new Rect(b.X, b.Y, b.W, b.H).Inflate(20); double midX = (w - bw) / 2, right = w - bw - 24, low = h - bh - 24;
            var spots = new[] { new Point(midX, 24), new Point(right, 24), new Point(24, 24), new Point(right, low), new Point(24, low), new Point(midX, low) };
            var taken = Cards.Where(c => c.IsVisible).Select(Of).Append(chatArea).ToArray();
            var at = spots.OrderBy(p => taken.Sum(t => Over(new Rect(p, new Size(bw, bh)), t))).First();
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

        public PlaceWindow(Config cfg, string game, Theme theme, PixelRect area, bool running, IPlatform platform, ICards cards, Action<bool> finished)
        {
            this.area = area;
            Title = "Place your chat"; WindowDecorations = WindowDecorations.None; Background = Brushes.Transparent; TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
            ShowInTaskbar = false; Topmost = true; CanResize = false; WindowStartupLocation = WindowStartupLocation.Manual; Position = area.Position;
            var s = Screens.ScreenFromPoint(area.Center); double scale = s == null ? 1 : s.Scaling;
            Content = View = new PlaceView(cfg, game, theme, area.Width / scale, area.Height / scale, running); if (cards != null) View.With(cards, area.Position, scale, platform);
            Action<bool> end = saved => { if (done) return; done = true; View.Leave(); Close(); finished(saved); };
            View.Finished += end; Closed += delegate { end(false); };
            // Let other windows come forward after Alt+Tab.
            Action above = () => { foreach (var c in View.Above.ToArray()) platform.Raise(c); }; Activated += delegate { Topmost = true; Dispatcher.UIThread.Post(above); }; Deactivated += delegate { Topmost = false; };
            platform.Ready(this); Fill(scale); Show(); Fill(scale);
            platform.Focus(TryGetPlatformHandle().Handle); Activate(); View.Focus(); above();
        }

        void Fill(double scale) { Width = area.Width / scale; Height = area.Height / scale; Position = area.Position; }
    }
}
