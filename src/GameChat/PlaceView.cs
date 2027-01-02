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
        PinCard Add(string kind); PinCard AddPicture(Picture p); void Remove(PinCard c); WidgetView Edit(PinCard c, Item line); void Only(bool here);   // for this program, or for every one
    }

    // Placing the chat on the real screen, at its real size. All positions are in screen units, the same ones the overlay uses.
    public partial class PlaceView : UserControl
    {
        readonly Config cfg; readonly string game; readonly double w, h; readonly ChatView chat = new ChatView();
        Spot spot; Point? from; Box start; int sideX, sideY;
        public event Action<bool> Finished;   // true = saved
        ICards desk; IPlatform platform; PinCard held, picked, near; PixelPoint origin, grip, took; double scale = 1; PixelRect area;   // held: being dragged, picked: what the arrow keys move, near: has the small bar next to it
        IEnumerable<PinCard> Cards { get { return desk == null ? new PinCard[0] : PinCard.InOrder(desk.All); } }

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

            Title();
            Get<TextBlock>("Help").Text = (game != "" && !running ? game + " isn't running, so this is your desktop. " : "") + "Drag the chat to move it, or an edge or corner to resize it. Arrow keys move it a little, and with Shift they resize it.";
            Get<Grid>("Scope").IsVisible = game != ""; bool own = cfg.Layout(game) != ""; Get<RadioButton>(own ? "ThisGame" : "AllGames").IsChecked = true;
            Get<RadioButton>("ThisGame").IsCheckedChanged += delegate { Reach(own); };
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
            Title(); usual = Get<TextBlock>("Help").Text = Get<TextBlock>("Help").Text.Split(new[] { "Drag the chat" }, StringSplitOptions.None)[0] + "Drag to move, drag a corner to resize. Hold Ctrl and nothing lines up by itself. Draw a box around widgets to pick several, then group or lock them."; Get<Button>("Save").Content = "Save";
            var add = Get<Button>("Add"); add.IsVisible = true; add.Content = Labelled("plus", "Add widget", Style.Paper); add.Click += delegate { OpenTray(); };
            Get<Button>("Pinned").Click += delegate { if (near == null) return; var all = Together(near); near.NextShow(); foreach (var c in all) { if (c.Pin.Hide != near.Pin.Hide) c.NextShow(); if (c.Pin.Hide && !typing) c.Hide(); } Say(near.Pin.Hide ? "It only shows while the chat is open." : desk.WhilePlaying ? null : "Pins while playing are turned off in the Timpa window."); if (!near.IsVisible) Pick(null); Draw(); };
            Get<Button>("Group").Click += delegate { Bind(); }; Get<Button>("Order").Click += delegate { Reorder(Covered(Together(near))); }; Get<Button>("Lock").Click += delegate { var all = Together(near); bool on = !Fixed(near); foreach (var c in all) c.Pin.Locked = on; Draw(); };
            Get<Button>("Edit").Click += delegate { if (near != null) Change(near, null); }; Get<Button>("Fade").Click += delegate { if (near == null) return; near.NextFade(); FadeAll(near.Pin.Fade); }; Get<Button>("Back").Click += delegate { if (near == null) return; near.NextBack(); Draw(); }; Get<Button>("Remove").Click += delegate { TakeOff(near); };
            Get<Button>("Less").Click += delegate { Grow(s => Math.Ceiling(s * 10 - 1.001) / 10); }; Get<Button>("Usual").Click += delegate { Grow(s => 1); }; Get<Button>("More").Click += delegate { Grow(s => Math.Floor(s * 10 + 1.001) / 10); };
            AddHandler(PointerPressedEvent, Pressed, RoutingStrategies.Tunnel); AddHandler(PointerMovedEvent, Moved, RoutingStrategies.Tunnel); AddHandler(PointerReleasedEvent, Released, RoutingStrategies.Tunnel);
            AddHandler(PointerWheelChangedEvent, (o, e) =>
            {
                if (tray != null || panel != null) { e.Handled = true; return; } int by = e.Delta.Y > 0 ? 1 : e.Delta.Y < 0 ? -1 : 0; if (by == 0) return; var c = Card(At(e));
                if (c == null) { if (near != null && Get<Button>("Fade").IsPointerOver) { FadeAll(near.Pin.Fade + by * .05); e.Handled = true; } else if (near != null && Get<Button>("Back").IsPointerOver) { near.BackTo(near.Pin.Back + by * .05); Draw(); e.Handled = true; } return; } if (!Together(near).Contains(c)) Pick(c); near = c; Grow(by); Draw(); e.Handled = true;
            }, RoutingStrategies.Tunnel);
            AddHandler(KeyUpEvent, (o, e) => { if (e.Key == usedKey) usedKey = Key.None; }, RoutingStrategies.Tunnel);
            Get<RadioButton>("WhileTyping").IsCheckedChanged += delegate { typing = Get<RadioButton>("WhileTyping").IsChecked == true; foreach (var c in Cards) if (c.Pin.Hide) { if (typing) Up(c); else c.Hide(); } if (chosen.Any(c => !c.IsVisible)) chosen.Clear(); if (picked != null && !picked.IsVisible) picked = null; if (near != null && !near.IsVisible) near = null; Draw(); };
            PointerCaptureLost += delegate { if (sizing != null) { sizing = null; Draw(); } band = null; if (held != null) Let(); };
            foreach (var c in Cards) if (c.Pin.Group != null) c.Free();
            // A widget changes size by itself, such as when another song starts.
            ticking.Tick += delegate { if (tray != null) tray.Tick(DateTime.UtcNow); else if (near != null && held == null && Of(Together(near)) != last) Draw(); }; ticking.Start();
            Draw();
        }
        bool typing = true, changed, warned; string usual; Key usedKey;
        static Control Labelled(string icon, string words, string ink) { var c = ChatView.Paint(ink); return new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 7, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, Children = { Style.Icon(icon, c, 15), new TextBlock { Text = words, Foreground = c, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center } } }; }
        bool Here { get { return Get<RadioButton>("ThisGame").IsChecked == true; } }
        void Title() { Get<TextBlock>("Heading").Text = Here ? "Layout only for " + game : "Layout for every program"; }
        // Whether this is for every program or only for the one below it.
        void Reach(bool own)
        {
            Title(); Pick(null); if (desk != null) { desk.Only(Here); foreach (var c in Cards) if (!typing && c.Pin.Hide) c.Hide(); }
            Say(Here == own ? null : Here ? game + " gets a layout of its own. The one for every other program stays as it is." : "This becomes the layout for every program, except those that have their own."); Draw();
        }
        void Say(string s) { Get<TextBlock>("Help").Text = s ?? usual; }
        void Up(Glass g) { if (platform == null) { g.Show(); return; } g.Present(platform); var c = g as PinCard; if (c != null) Stack(Cards.SkipWhile(o => o != c).Skip(1)); }
        void Stack(IEnumerable<PinCard> all) { if (platform != null) foreach (var c in all) if (c.IsVisible) platform.Raise(c); }
        // What lies above this window, from the bottom up.
        public IEnumerable<Glass> Above { get { return Cards.Concat(new Glass[] { tray, sheet }).Where(g => g != null && g.IsVisible); } }

        PixelPoint At(PointerEventArgs e) { var p = e.GetPosition(this); return new PixelPoint(origin.X + (int)(p.X * scale), origin.Y + (int)(p.Y * scale)); }
        PinCard Card(PixelPoint p) { return Cards.LastOrDefault(c => c.IsVisible && c.Area.Contains(p)); }
        Rect Of(params PinCard[] all) { var a = Box(all); return new Rect((a.X - origin.X) / scale, (a.Y - origin.Y) / scale, a.Width / scale, a.Height / scale); }
        static bool Editable(PinCard c) { return c.Pin.Kind != null && c.Pin.Kind != "plan" && c.Pin.Kind != "performance"; }

        void Pressed(object o, PointerPressedEventArgs e)
        {
            var p = At(e); bool left = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed;
            if (tray != null) { e.Handled = true; var kind = left ? tray.KindAt(p) : null; if (kind == null) EndTray(); else if (kind == "picture") { EndTray(); ChoosePicture(); } else { Take(kind, p); e.Pointer.Capture(this); } return; }
            if (panel != null)
            {
                e.Handled = true; if (left && !sheet.Area.Contains(p)) panel.Finish(); else if (left) { panel.Press(Inside(p)); e.Pointer.Capture(this); }
                Dispatcher.UIThread.Post(() => { if (panel != null) Get<TextBox>("Words").Focus(); }); return;
            }
            var c = Card(p); var q = e.GetPosition(this); int sx, sy; if (left && Corner(q, c, out sx, out sy)) { e.Handled = true; Focus(); picked = sizing = near; sizes = Sizes(Together(near)); size0 = near.Pin.Scale; area0 = Box(Together(near)); cornerX = sx; cornerY = sy; took = p; e.Pointer.Capture(this); Draw(); return; }
            if (c == null) { if (OnBars(q)) return; Pick(null); Draw(); if (left && !Get<Border>("Frame").Bounds.Contains(q)) { e.Handled = true; Focus(); band = q; e.Pointer.Capture(this); } return; }
            e.Handled = true; Focus(); if (left && (e.KeyModifiers & KeyModifiers.Shift) != 0) { Choose(c); return; }
            if (!chosen.Contains(c)) chosen.Clear(); picked = near = c; if (left && e.ClickCount == 2 && Editable(c)) { Change(c, c.ItemAt(p)); return; }
            if (!left || Fixed(c)) { if (left) { band = q; e.Pointer.Capture(this); } Draw(); return; }   // so a locked background doesn't keep you from drawing a box on it
            Hold(c, new PixelPoint(p.X - c.Position.X, p.Y - c.Position.Y), p); e.Pointer.Capture(this); Draw();
        }

        // ---- Several at once: picked with Shift or a box around them, or for good in a group

        readonly List<PinCard> chosen = new List<PinCard>(); Point? band; List<Sized> sizes;
        class Sized { public PinCard Card; public double Size; public PixelRect Area; }
        static List<Sized> Sizes(PinCard[] all) { return all.Select(c => new Sized { Card = c, Size = c.Pin.Scale, Area = c.Area }).ToList(); }
        static PixelRect Box(IEnumerable<PinCard> all) { return all.Select(c => c.Area).Aggregate((a, b) => a.Union(b)); }
        PinCard[] Grouped(PinCard c) { return c.Pin.Group == null ? new[] { c } : Cards.Where(o => o.Pin.Group == c.Pin.Group).ToArray(); }
        // Everything that what you do to this one goes for.
        PinCard[] Together(PinCard c) { return c == null ? new PinCard[0] : chosen.Contains(c) ? chosen.ToArray() : Grouped(c); }
        bool Fixed(PinCard c) { return Together(c).Any(o => o.Pin.Locked); }
        static bool Whole(PinCard[] all) { return all[0].Pin.Group != null && all.All(c => c.Pin.Group == all[0].Pin.Group); }
        void Pick(PinCard c) { chosen.Clear(); picked = near = c; }
        void Choose(PinCard c)
        {
            if (c.Pin.Kind == "plan") return; if (chosen.Count == 0 && picked != null && picked.Pin.Kind != "plan") chosen.AddRange(Grouped(picked)); var all = Grouped(c);
            if (chosen.Contains(c)) chosen.RemoveAll(all.Contains); else chosen.AddRange(all);
            picked = near = chosen.LastOrDefault(); if (chosen.Contains(c)) picked = near = c; Draw();
        }
        void Catch(Rect r)
        {
            Pick(null); chosen.AddRange(Cards.Where(c => c.IsVisible && !c.Pin.Locked && c.Pin.Kind != "plan" && Of(c).Intersects(r)).SelectMany(Grouped).Distinct().ToArray()); picked = near = chosen.FirstOrDefault(); if (chosen.Count < 2) chosen.Clear();
        }
        void Bind()
        {
            var all = Together(near); if (all.Length < 2) return; changed = true; warned = false; if (Whole(all)) { foreach (var c in all) c.Pin.Group = null; chosen.Clear(); chosen.AddRange(all); Draw(); return; }
            var name = Guid.NewGuid().ToString("N"); bool show = all.Any(c => !c.Pin.Hide), locked = all.All(c => c.Pin.Locked); foreach (var c in all) { c.Free(); c.Pin.Group = name; c.Pin.GroupW = 0; c.Pin.Locked = locked; if (show && c.Pin.Hide) c.NextShow(); } chosen.Clear(); Draw();
        }
        // ---- What lies over what

        static bool Over(PinCard a, PinCard b) { return a.IsVisible && a.Area.Intersects(b.Area); }
        bool Meets(PinCard[] all) { return Cards.Any(o => !all.Contains(o) && all.Any(c => Over(o, c))); }
        // Something lies over one of these.
        bool Covered(PinCard[] all) { var o = Cards.ToList(); return o.Any(x => !all.Contains(x) && all.Any(c => Over(x, c) && o.IndexOf(x) > o.IndexOf(c))); }
        // All the way, and several keep their order among themselves.
        void Reorder(bool front)
        {
            var all = PinCard.InOrder(Together(near)); var rest = Cards.Except(all).ToArray(); if (all.Length == 0 || rest.Length == 0) return; changed = true; warned = false;
            int at = front ? rest.Max(c => c.Pin.Layer) + 1 : rest.Min(c => c.Pin.Layer) - all.Length; foreach (var c in all) c.Pin.Layer = at++; Stack(Cards); Draw();
        }
        void FadeAll(double to) { foreach (var c in Together(near)) c.FadeTo(to); Draw(); }

        // All of them by as much as the one that has the least room, around the point that stays.
        void SizeAll(List<Sized> all, PixelRect box, double by, double stayX, double stayY)
        {
            double ax = box.X + box.Width * stayX, ay = box.Y + box.Height * stayY, edge = Spot.Edge * scale; Func<double, double, double> room = (free, part) => part < 1 ? 99 : free / part;
            double most = all.Min(s => s.Card.Largest / s.Size), least = all.Max(s => .4 / s.Size); most = new[] { most, room(ax - area.X - edge, box.Width * stayX), room(area.Right - edge - ax, box.Width * (1 - stayX)), room(ay - area.Y - edge, box.Height * stayY), room(area.Bottom - edge - ay, box.Height * (1 - stayY)) }.Min();
            by = Math.Max(Math.Min(1, least), Math.Min(Math.Max(1, most), by)); foreach (var s in all) { s.Card.SizeTo(s.Size * by, s.Area, 0, 0); s.Card.MoveTo((int)Math.Round(ax + (s.Area.X - ax) * by), (int)Math.Round(ay + (s.Area.Y - ay) * by)); }
        }
        void Grow(int notches) { var all = Together(near); if (all.Length == 0 || Fixed(near)) return; if (all.Length == 1) near.Resize(notches); else SizeAll(Sizes(all), Box(all), Math.Pow(1.12, notches), .5, .5); }
        // Moves them as one, and none of them off the screen.
        void Shift(PinCard[] all, int dx, int dy)
        {
            var b = Box(all); var to = Inside(new PixelRect(b.X + dx, b.Y + dy, b.Width, b.Height)); foreach (var c in all) c.MoveTo(c.Position.X + to.X - b.X, c.Position.Y + to.Y - b.Y);
        }
        PixelRect Inside(PixelRect r) { int e = (int)Math.Round(Spot.Edge * scale); return new PixelRect(Math.Max(area.X + e, Math.Min(area.Right - e - r.Width, r.X)), Math.Max(area.Y + e, Math.Min(area.Bottom - e - r.Height, r.Y)), r.Width, r.Height); }

        // ---- Lines up with the others, the chat and the middle of the screen

        double? lineX, lineY;
        PixelRect[] Others(PinCard[] but) { var b = Chat; return Cards.Where(c => c.IsVisible && !but.Contains(c)).Select(c => c.Area).Append(new PixelRect(origin.X + (int)(b.X * scale), origin.Y + (int)(b.Y * scale), (int)(b.W * scale), (int)(b.H * scale))).ToArray(); }
        // The closest place within reach where one of its sides or its middle meets theirs. Right next to another one it can also leave a small gap.
        double Snap(double at, double size, IEnumerable<Tuple<double, double, bool>> others, double middle, out double? line)
        {
            var all = new List<Tuple<double, double>> { Tuple.Create(middle - size / 2, middle) }; double gap = 8 * scale; line = null;
            foreach (var o in others)
            {
                double a = o.Item1, z = o.Item2, m = (a + z) / 2; all.Add(Tuple.Create(a, a)); all.Add(Tuple.Create(z - size, z)); if (size > 0) all.Add(Tuple.Create(m - size / 2, m));
                if (o.Item3) { all.Add(Tuple.Create(a - size, a)); all.Add(Tuple.Create(z, z)); all.Add(Tuple.Create(a - size - gap, a)); all.Add(Tuple.Create(z + gap, z)); }
            }
            var best = all.OrderBy(t => Math.Abs(t.Item1 - at)).First(); if (Math.Abs(best.Item1 - at) > 6 * scale) return at; line = best.Item2; return best.Item1;
        }
        PixelPoint Snap(PixelRect r, PinCard[] but)
        {
            var o = Others(but); double x = Snap(r.X, r.Width, o.Select(t => Tuple.Create((double)t.X, (double)t.Right, r.Y < t.Bottom && r.Bottom > t.Y)), area.X + area.Width / 2.0, out lineX), y = Snap(r.Y, r.Height, o.Select(t => Tuple.Create((double)t.Y, (double)t.Bottom, r.X < t.Right && r.Right > t.X)), area.Y + area.Height / 2.0, out lineY);
            return new PixelPoint((int)Math.Round(x), (int)Math.Round(y));
        }
        void DragTo(PixelPoint p, bool free)
        {
            var all = Together(held); var b = Box(all); var to = Inside(new PixelRect(b.X + p.X - grip.X - held.Position.X, b.Y + p.Y - grip.Y - held.Position.Y, b.Width, b.Height)); lineX = lineY = null;
            if (!free) to = new PixelRect(Snap(to, all), to.Size); Shift(all, to.X - b.X, to.Y - b.Y); Guide(); Mark(held);
        }
        void Guide()
        {
            bool on = held != null || sizing != null; var gx = Get<Rectangle>("GuideX"); var gy = Get<Rectangle>("GuideY"); if (!on) { lineX = lineY = null; return; }
            gx.IsVisible = lineX != null; gy.IsVisible = lineY != null; gx.Height = h; gy.Width = w; if (lineX != null) Canvas.SetLeft(gx, (lineX.Value - origin.X) / scale); if (lineY != null) Canvas.SetTop(gy, (lineY.Value - origin.Y) / scale);
        }

        // A corner of the outline makes it larger or smaller, and the corner across from it stays.
        PinCard sizing; double size0; PixelRect area0; int cornerX, cornerY;
        bool OnBars(Point q) { return new[] { "Tools", "Bar" }.Select(Get<Border>).Any(b => b.IsVisible && b.Bounds.Contains(q)); }
        bool Corner(Point q, PinCard over, out int x, out int y)
        {
            x = y = 0; if (near == null || !near.IsVisible || over != null && !Together(near).Contains(over) || OnBars(q) || Fixed(near)) return false; var r = Of(Together(near)).Inflate(5); const double reach = 9;
            x = Math.Abs(q.X - r.X) <= reach ? -1 : Math.Abs(q.X - r.Right) <= reach ? 1 : 0; y = Math.Abs(q.Y - r.Y) <= reach ? -1 : Math.Abs(q.Y - r.Bottom) <= reach ? 1 : 0; return x != 0 && y != 0;
        }
        void SizeBy(PixelPoint p, bool shift, bool free)
        {
            lineX = lineY = null; if (sizes.Count == 1 && sizing.Pin.Kind == "shape" && !shift && !free)
            {
                int cx = (cornerX < 0 ? area0.X : area0.Right) + p.X - took.X, cy = (cornerY < 0 ? area0.Y : area0.Bottom) + p.Y - took.Y; var to = Snap(new PixelRect(cx, cy, 0, 0), new[] { sizing }); p = new PixelPoint(p.X + to.X - cx, p.Y + to.Y - cy);
            }
            double ax = cornerX < 0 ? area0.Right : area0.X, ay = cornerY < 0 ? area0.Bottom : area0.Y, x0 = took.X - ax, y0 = took.Y - ay;
            if (sizes.Count > 1) { SizeAll(sizes, area0, ((p.X - ax) * x0 + (p.Y - ay) * y0) / Math.Max(1, x0 * x0 + y0 * y0), cornerX < 0 ? 1 : 0, cornerY < 0 ? 1 : 0); Draw(); return; }
            if (sizing.Pin.Kind == "shape" && !shift) { sizing.StretchTo(area0.Width + (p.X - took.X) * cornerX, area0.Height + (p.Y - took.Y) * cornerY, area0, cornerX < 0 ? 1 : 0, cornerY < 0 ? 1 : 0); Draw(); return; }
            if (sizing.Pin.Kind == "shape") { double by = Math.Max(0, ((p.X - ax) * x0 + (p.Y - ay) * y0) / Math.Max(1, x0 * x0 + y0 * y0)); sizing.StretchTo(area0.Width * by, area0.Height * by, area0, cornerX < 0 ? 1 : 0, cornerY < 0 ? 1 : 0); Draw(); return; }
            sizing.SizeTo(size0 * ((p.X - ax) * x0 + (p.Y - ay) * y0) / Math.Max(1, x0 * x0 + y0 * y0), area0, cornerX < 0 ? 1 : 0, cornerY < 0 ? 1 : 0); Draw();
        }
        // From the small bar: the side next to the bar stays, so the button stays under the pointer.
        void Grow(Func<double, double> to)
        {
            if (near == null) return; var all = Together(near); var b = Get<Border>("Tools").Bounds; var r = Of(all); double x = b.X >= r.Right || b.X > r.X && b.Right > r.Right ? 1 : 0, y = b.Y >= r.Bottom ? 1 : 0; if (all.Length == 1) near.SizeTo(to(near.Pin.Scale), near.Area, x, y); else SizeAll(Sizes(all), Box(all), to(near.Pin.Scale) / near.Pin.Scale, x, y); Draw();
        }

        void Hold(PinCard c, PixelPoint at, PixelPoint p) { held = c; grip = at; took = p; }

        void Moved(object o, PointerEventArgs e)
        {
            if (from != null) return; var p = At(e);
            if (sizing != null) { SizeBy(p, (e.KeyModifiers & KeyModifiers.Shift) != 0, (e.KeyModifiers & KeyModifiers.Control) != 0); e.Handled = true; return; }
            if (held != null) { DragTo(p, (e.KeyModifiers & KeyModifiers.Control) != 0); e.Handled = true; return; }
            if (band != null) { var r = new Rect(band.Value, e.GetPosition(this)).Normalize(); var s = Get<Rectangle>("Band"); s.IsVisible = true; s.Width = r.Width; s.Height = r.Height; Canvas.SetLeft(s, r.X); Canvas.SetTop(s, r.Y); e.Handled = true; return; }
            if (tray != null) { tray.Hover(p); e.Handled = true; return; } if (panel != null) { panel.Move(Inside(p)); e.Handled = true; return; }
            var c = Card(p); int sx, sy; var hand = Corner(e.GetPosition(this), c, out sx, out sy) ? sx == sy ? falling : rising : c == null || Fixed(c) ? null : all; if (Cursor != hand) Cursor = hand; if (c != null && c != near && (chosen.Count == 0 || chosen.Contains(c))) { near = c; warned = false; Say(null); Draw(); }
        }
        readonly Cursor all = new Cursor(StandardCursorType.SizeAll), falling = new Cursor(StandardCursorType.TopLeftCorner), rising = new Cursor(StandardCursorType.TopRightCorner);

        void Released(object o, PointerReleasedEventArgs e)
        {
            if (panel != null) { panel.Release(Inside(At(e))); e.Pointer.Capture(null); e.Handled = true; return; }
            if (sizing != null) { sizing = null; e.Pointer.Capture(null); e.Handled = true; Draw(); return; }
            if (band != null) { var r = new Rect(band.Value, e.GetPosition(this)).Normalize(); band = null; if (r.Width + r.Height > 8) Catch(r); e.Pointer.Capture(null); e.Handled = true; Draw(); return; }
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
            born = !had.Contains(c); changed |= born; warned = false; home = new Point(c.Pin.X, c.Pin.Y); Pick(c); var a = c.Area; Hold(c, new PixelPoint(a.Width / 2, a.Height / 2), p); c.MoveTo(p.X - grip.X, p.Y - grip.Y); if (!c.IsVisible) Up(c); Draw();
        }

        void TakeOff(PinCard c) { if (c == null) return; var all = Together(c); if (Fixed(c)) { Say("It's locked. Unlock it first."); return; } Pick(null); changed = true; warned = false; foreach (var o in all) desk.Remove(o); Focus(); Draw(); }

        // ---- A picture of your own

        public Func<System.Threading.Tasks.Task<byte[]>> Ask; public bool Choosing { get; private set; }   // Choosing: the window to pick a file is open
        async System.Threading.Tasks.Task<byte[]> AskFile()
        {
            var all = await TopLevel.GetTopLevel(this).StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions { Title = "Choose a picture", FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("Pictures") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp", "*.gif" }, MimeTypes = new[] { "image/*" }, AppleUniformTypeIdentifiers = new[] { "public.image" } } } });
            var path = all.Count == 0 ? null : Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(all[0]); return path == null ? null : await System.Threading.Tasks.Task.Run(() => Pictures.Read(path));
        }
        async void ChoosePicture()
        {
            if (Choosing) return; Choosing = true; foreach (var c in Cards) c.Hide(); Pick(null); Draw(); byte[] b = null; string no = null;   // they would lie over it
            try { b = await (Ask ?? AskFile)(); } catch (Exception) { no = "Couldn't open that picture."; } Choosing = false; if (ended) return;
            foreach (var c in Cards) if (typing || !c.Pin.Hide) Up(c); Say(no); if (b != null) AddPicture(b); else Draw();
        }
        async void PastePicture() { try { var p = await TopLevel.GetTopLevel(this).Clipboard.TryGetBitmapAsync(); if (p == null || ended) { if (!ended) Say("There is no picture on the clipboard."); return; } var s = new System.IO.MemoryStream(); p.Save(s, new Avalonia.Media.Imaging.PngBitmapEncoderOptions()); AddPicture(s.ToArray()); } catch (Exception) { Say("Another program is using the clipboard. Try again."); } }
        public void AddPicture(byte[] b)
        {
            Picture p; try { using (var d = Pictures.Decode(b, 1920)) p = new Picture { Data = b, Name = "picture", W = d.PixelSize.Width, H = d.PixelSize.Height }; } catch (Exception) { Say("Timpa can't show that one. Try a PNG, JPG, WebP or GIF picture."); return; }
            var c = desk.AddPicture(p); if (c == null) return; changed = true; warned = false; Pick(c); if (!c.IsVisible) Up(c); Draw();
        }
        bool ended;

        // ---- Changing one, right where it is

        WidgetView panel; WidgetGlass sheet; PinCard changing;
        public WidgetView Panel { get { return panel; } } public WidgetGlass Sheet { get { return sheet; } }
        Point Inside(PixelPoint p) { return new Point((p.X - sheet.Position.X) / sheet.Scale / sheet.Zoom, (p.Y - sheet.Position.Y) / sheet.Scale / sheet.Zoom); }
        void Change(PinCard c, Item line)
        {
            EndPanel(); chosen.Clear(); changing = c; near = null; changed = true; warned = false; panel = desk.Edit(c, line); panel.Closed += EndPanel; var words = Get<TextBox>("Words"); words.IsVisible = true; panel.Engine = words;
            bool own = Live(c); if (own) { c.Open = true; panel.Shown += () => { c.Draw(); if (changing == c) Mark(c); }; } sheet = new WidgetGlass(panel, scale, area, c.Position, own ? () => c.Area : (Func<PixelRect>)null); Up(sheet); if (!own) c.Hide(); Cursor = null; Draw(); words.Focus();
        }
        static bool Live(PinCard c) { return c.Pin.Kind == "own" || c.Pin.Kind == "shape"; }   // stays in view and follows
        void EndPanel()
        {
            if (panel == null) return; var p = panel; var c = changing; panel = null; changing = null; p.Engine = null; sheet.Close(); sheet = null; var words = Get<TextBox>("Words"); words.Text = ""; Focus(); words.IsVisible = false;
            c.Open = false; if (c.Pin.Kind == "note" && c.Pin.Items.Count == 0 || c.Pin.Kind == "own" && c.Pin.Parts.Count == 0) { picked = null; desk.Remove(c); } else { if (typing || !c.Pin.Hide) Up(c); picked = near = c.IsVisible ? c : null; } Draw();   // an empty one is of no use
        }
        async void Paste() { try { var t = await TopLevel.GetTopLevel(this).Clipboard.TryGetTextAsync(); if (panel != null) panel.Paste(t); } catch (Exception) { } }   // busy in another program
        // Also when the window goes away by itself.
        public void Leave() { ended = true; ticking.Stop(); if (tray != null) { held = null; EndTray(); } EndPanel(); }

        // ---- The outline, and the small bar next to the one you point at

        void Mark(PinCard c) { var m = Get<Panel>("Around"); m.IsVisible = c != null && c.IsVisible; Get<Panel>("Grips").IsVisible = c == near && !Fixed(c) && held == null && panel == null && tray == null; var all = m.IsVisible && panel == null ? Together(c) : new PinCard[0]; Each(all.Length > 1 ? all : new PinCard[0]); if (!m.IsVisible) return; var r = Of(all.Length == 0 ? new[] { c } : all).Inflate(5); m.Width = r.Width; m.Height = r.Height; Canvas.SetLeft(m, r.X); Canvas.SetTop(m, r.Y); }
        // A thin line around each of several: yellow while they are only picked.
        readonly List<Rectangle> lines = new List<Rectangle>();
        void Each(PinCard[] all)
        {
            while (lines.Count < all.Length) { var l = new Rectangle { StrokeThickness = 1.5, RadiusX = 10, RadiusY = 10, IsHitTestVisible = false }; lines.Add(l); var on = Get<Canvas>("Area").Children; on.Insert(on.IndexOf(Get<Panel>("Around")), l); }
            for (int i = 0; i < lines.Count; i++) { var l = lines[i]; l.IsVisible = i < all.Length && all[i].IsVisible; if (!l.IsVisible) continue; var r = Of(all[i]).Inflate(2); l.Width = r.Width; l.Height = r.Height; Canvas.SetLeft(l, r.X); Canvas.SetTop(l, r.Y); l.Stroke = ChatView.Paint(Whole(all) ? "#90F4F4F2" : Style.Warm); }
        }
        void ShowTools()
        {
            var bar = Get<Border>("Tools"); bar.IsVisible = near != null && near.IsVisible && held == null && sizing == null && from == null && panel == null && tray == null; if (!bar.IsVisible) return; var p = near.Pin; bool on = !p.Hide; var all = Together(near); bool one = all.Length == 1, locked = Fixed(near);
            Get<Button>("Group").IsVisible = !one; if (!one) Get<Button>("Group").Content = Labelled("group", Whole(all) ? "Ungroup" : "Group " + all.Length + " widgets", Style.Paper); Get<Button>("Order").IsVisible = Meets(all); bool under = Covered(all); Get<Button>("Order").Content = Labelled(under ? "front" : "back", under ? "To front" : "To back", Style.Paper); Get<Button>("Lock").IsVisible = p.Kind != "plan"; Get<Button>("Lock").Content = Labelled("lock", locked ? "Unlock" : "Lock", locked ? Style.Warm : Style.Paper); foreach (var n in new[] { "Less", "Usual", "More", "Remove" }) Get<Button>(n).IsVisible = !locked;
            var pin = Get<Button>("Pinned"); pin.IsVisible = p.Kind != "plan";  var row = (StackPanel)Labelled("pin", on ? "Always shown" : "Only with the chat", on ? Style.Warm : Style.Paper); var icon = (Avalonia.Controls.Shapes.Path)row.Children[0]; if (on) icon.Fill = icon.Stroke; else icon.RenderTransform = new RotateTransform(45); pin.Content = row;
            Get<Button>("Edit").IsVisible = one && Editable(near); Get<Button>("Edit").Content = Labelled("edit", Widget.Bare(p.Kind) ? "Choose keys" : "Edit", Style.Paper); Get<Button>("Fade").Content = "Opacity " + Math.Round(p.Fade * 100) + "%"; Get<Button>("Back").IsVisible = one && near.Backed; Get<Button>("Back").Content = p.Back == 0 ? "No background" : "Background " + Math.Round(p.Back * 100) + "%"; Get<Button>("Usual").Content = "Size " + Math.Round(p.Scale * 100) + "%";
            if (!sized) { sized = true; bar.SizeChanged += delegate { PutTools(); }; } PutTools();
        }
        bool sized;
        void PutTools()
        {
            var bar = Get<Border>("Tools"); if (!bar.IsVisible || near == null) return; bar.Measure(Size.Infinity); double bw = Math.Max(bar.DesiredSize.Width, bar.Bounds.Width), bh = Math.Max(bar.DesiredSize.Height, bar.Bounds.Height); var all = Together(near); last = Of(all); var r = last.Inflate(13);
            var taken = Cards.Where(c => !all.Contains(c) && c.IsVisible).Select(c => Of(c)).Append(Get<Border>("Bar").Bounds).ToArray(); Func<double, double, Point> put = (x, y) => new Point(Math.Max(8, Math.Min(w - bw - 8, x)), Math.Max(8, Math.Min(h - bh - 8, y)));
            if (bar.IsPointerOver) { var stay = put(bar.Bounds.X, bar.Bounds.Y); if (Over(new Rect(stay, new Size(bw, bh)), last) == 0) { Canvas.SetLeft(bar, stay.X); Canvas.SetTop(bar, stay.Y); return; } }   // not away from under the pointer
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
            if (picked != null) { near = picked; if (Fixed(picked)) Say("It's locked. Unlock it first."); else if (resize) Grow(dx + dy > 0 ? 1 : -1); else Shift(Together(picked), (int)Math.Round(dx * scale), (int)Math.Round(dy * scale)); Draw(); return; }
            var b = Chat; if (resize) spot.Resize(b, dx == 0 ? 0 : 1, dy == 0 ? 0 : 1, dx, dy, w, h); else spot.Move(b.X + dx, b.Y + dy, w, h);
            Draw();
        }

        void OnKey(object s, KeyEventArgs e)
        {
            if (usedKey == e.Key && e.Key != Key.None) { e.Handled = true; return; }   // still held down from closing something
            if (panel != null) { if (panel.Hear(e, Paste)) usedKey = e.Key; return; }
            if (tray != null) { if (e.Key == Key.Escape && held == null) { usedKey = e.Key; EndTray(); } e.Handled = true; return; }
            if (e.Key == Key.V && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0) { e.Handled = true; PastePicture(); return; }
            if (e.Key == Key.Delete && picked != null) { e.Handled = true; TakeOff(picked); return; }
            if (e.Key == Key.G && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0) { e.Handled = true; Bind(); return; }
            if ((e.Key == Key.PageUp || e.Key == Key.PageDown) && near != null) { e.Handled = true; Reorder(e.Key == Key.PageUp); return; }
            double dx = e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0, dy = e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 : 0;
            if (dx != 0 || dy != 0) { double step = (e.KeyModifiers & KeyModifiers.Control) != 0 ? 1 : 8; Nudge(dx * step, dy * step, (e.KeyModifiers & KeyModifiers.Shift) != 0); e.Handled = true; }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true; if (chosen.Count > 0) { usedKey = e.Key; Pick(null); Draw(); return; } if (!changed || warned) { Finish(false); return; }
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
            Guide(); if (band == null) Get<Rectangle>("Band").IsVisible = false;
            var bar = Get<Border>("Bar"); bar.Opacity = from == null ? 1 : 0; bar.IsHitTestVisible = from == null;   // out of the way while dragging
            if (held != null || sizing != null || tray != null || panel != null) { bar.Opacity = 0; bar.IsHitTestVisible = false; } Mark(panel != null && Live(changing) ? changing : panel != null || tray != null && held == null ? null : held ?? near ?? picked);
            if (from == null && held == null && sizing == null) PlaceBar(b); ShowTools();
        }

        // The spot that hides the least of the chat and the widgets, which is almost always none of it. Only moves between drags.
        void PlaceBar(Box b)
        {
            var bar = Get<Border>("Bar"); double bw = bar.Bounds.Width, bh = bar.Bounds.Height; if (bw == 0) return;
            var chatArea = new Rect(b.X, b.Y, b.W, b.H).Inflate(20); double midX = (w - bw) / 2, right = w - bw - 24, low = h - bh - 24;
            var spots = new[] { new Point(midX, 24), new Point(right, 24), new Point(24, 24), new Point(right, low), new Point(24, low), new Point(midX, low) };
            var taken = Cards.Where(c => c.IsVisible).Select(c => Of(c)).Append(chatArea).ToArray();
            var at = spots.OrderBy(p => taken.Sum(t => Over(new Rect(p, new Size(bw, bh)), t))).First();
            Canvas.SetLeft(bar, at.X); Canvas.SetTop(bar, at.Y);
        }

        // You went to another program: what you have is kept, also what you were still writing.
        public void Away() { held = sizing = null; band = null; from = null; if (panel != null) panel.Finish(); Finish(true); }

        public void Finish(bool save)
        {
            if (save)
            {
                foreach (var g in Cards.Where(c => c.Pin.Group != null).GroupBy(c => c.Pin.Group).ToArray()) { var box = Box(g); foreach (var c in g) c.Tie(box); }
                if (Here) cfg.GameSpot[game] = spot; else { cfg.Everywhere = spot; if (game != "") cfg.GameSpot.Remove(game); }
            }
            if (Finished != null) Finished(save);
        }
    }

    public class PlaceWindow : Window
    {
        public readonly PlaceView View; readonly PixelRect area; bool done; public bool Left { get; private set; }

        public PlaceWindow(Config cfg, string game, Theme theme, PixelRect area, bool running, IPlatform platform, ICards cards, Action<bool> finished)
        {
            this.area = area;
            Title = "Place your chat"; WindowDecorations = WindowDecorations.None; Background = Brushes.Transparent; TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
            ShowInTaskbar = false; Topmost = true; CanResize = false; WindowStartupLocation = WindowStartupLocation.Manual; Position = area.Position;
            var s = Screens.ScreenFromPoint(area.Center); double scale = s == null ? 1 : s.Scaling;
            Content = View = new PlaceView(cfg, game, theme, area.Width / scale, area.Height / scale, running); if (cards != null) View.With(cards, area.Position, scale, platform);
            Action<bool> end = saved => { if (done) return; done = true; View.Leave(); Close(); finished(saved); };
            View.Finished += end; Closed += delegate { end(false); };
            // After Alt+Tab it makes way at once, and ends when you really are somewhere else. Staying would leave the widgets on top of everything, out of reach, and the chat key off.
            var gone = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; gone.Tick += delegate { if (!done && !IsActive && (platform.Switching || View.Choosing)) return; gone.Stop(); if (done || IsActive) return; Left = true; View.Away(); }; Closed += delegate { gone.Stop(); };
            Action above = () => { foreach (var c in View.Above.ToArray()) platform.Raise(c); }; Activated += delegate { gone.Stop(); Topmost = true; Dispatcher.UIThread.Post(above); }; Deactivated += delegate { if (done) return; Topmost = false; gone.Start(); };
            platform.Ready(this); Fill(scale); Show(); Fill(scale);
            platform.Focus(TryGetPlatformHandle().Handle); Activate(); View.Focus(); above();
        }

        void Fill(double scale) { Width = area.Width / scale; Height = area.Height / scale; Position = area.Position; }
    }
}
