using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace GameChat
{
    // The chat that sits on top of the game.
    public class Overlay
    {
        readonly Config cfg; readonly ITransport transport; readonly ThemeStore themes; readonly IPlatform platform;
        readonly ChatView view = new ChatView();
        readonly TextEdit edit = new TextEdit();
        readonly Window window;
        readonly PinStore pins; readonly List<PinCard> cards = new List<PinCard>(); readonly Pointer pointer = new Pointer();
        Viewer viewer; SnipWindow snip; PinCard dragged; Picture attachment; string caption = ""; bool selecting, snipping, mouse; double px, py, dragX, dragY;
        readonly List<string> typed = new List<string>();
        readonly HashSet<string> warned = new HashSet<string>();
        readonly DispatcherTimer watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        GameWindow game; int recall; string claimed, shownFor; bool paused, keyFailed, open, closing, fullBlock;
        public event Action<string> Problem, GameSeen;
        public event Action<GameWindow> PlaceAsked;   // F2 while chatting

        public Overlay(Config cfg, ITransport transport, ThemeStore themes, IPlatform platform, PinStore pins)
        {
            this.cfg = cfg; this.transport = transport; this.themes = themes; this.platform = platform; this.pins = pins;
            window = new Window { Title = "Game chat overlay", Content = view, WindowDecorations = WindowDecorations.None, Background = Brushes.Transparent, TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
                ShowInTaskbar = false, ShowActivated = false, Topmost = true, CanResize = false, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.Manual };
            window.Deactivated += delegate { if (open && fullBlock) Close(false); };   // e.g. Alt+Tab
            view.Input.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            view.Input.AddHandler(InputElement.KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
            view.Input.TextChanged += delegate { if (open) Suggest(); };
            view.Picked += Complete;
            view.Idle += delegate { if (!open) { window.Hide(); shownFor = null; } };
            platform.KeyPressed += () => Dispatcher.UIThread.Post(() => { if (open) Close(true); else if (!paused) Open(); });
            platform.Typed += s => Caught(() => { edit.Insert(s); view.Show(edit); });
            platform.Edited += (k, shift, ctrl) => Caught(() => Edit(k, shift, ctrl));
            platform.Finishing += send => Caught(() => { if (send) Send(edit.Text); edit.Set(""); });
            platform.Finished += () => Caught(() => Close(false));
            transport.Received += m => Dispatcher.UIThread.Post(() => AddLine(m));
            platform.SnipPressed += () => Dispatcher.UIThread.Post(() => { if (!paused) StartSnip(); });
            platform.MouseMoved += Moved;
            platform.MouseButton += (b, down) => Dispatcher.UIThread.Post(() => { if (open) Button(b, down); });
            platform.MouseWheel += n => Dispatcher.UIThread.Post(() => { if (open) Wheel(n); });
            view.CopyAsked += Copy; view.PinAsked += PinIt; view.ViewAsked += View; view.PasteAsked += Paste; view.SnipAsked += StartSnip; view.DetachAsked += () => Attach(null, "");
            view.PinAttachedAsked += () => { var p = attachment; var c = caption; Attach(null, ""); PinIt(new Message { Name = transport.Self, Text = c, Picture = p }); };
            watch.Tick += delegate { Watch(); };
            Apply(); watch.Start();
        }

        // Only if the chat is still open and catching by the time the interface gets to it.
        void Caught(Action a) { Dispatcher.UIThread.Post(() => { if (open && !fullBlock) a(); }); }

        // Settings changed while running.
        public void Apply() { view.FadeSeconds = cfg.FadeSeconds; view.Loader = cfg.Pictures ? Load : (Func<Picture, Task<Bitmap>>)null; keyFailed = false; if (claimed != null && claimed != cfg.Key) { platform.ReleaseKey(); claimed = null; } Watch(); }

        // Out of the way while the position is being chosen.
        public void Pause(bool on) { paused = on; if (on) { if (open) Close(false); window.Hide(); shownFor = null; ShowCards(null); } Watch(); }

        void Watch()
        {
            if (paused) { if (claimed != null) { platform.ReleaseKey(); claimed = null; } return; }
            var front = platform.Front();
            if (open && !fullBlock && front.Handle != game.Handle) Close(false);
            if (!open)
            {
                Wear(front.Name);
                // Pins stay up only over a game, not on the desktop.
                ShowCards(cfg.PinsWhilePlaying && front.Fullscreen ? front : null);
                if (view.ShownLines == 0 && window.IsVisible) { window.Hide(); shownFor = null; }
            }
            // The key is only claimed while a fullscreen window is in front, so it types normally elsewhere.
            bool want = open || !cfg.OnlyFullscreen || front.Fullscreen;
            if (!want && claimed != null) { platform.ReleaseKey(); claimed = null; }
            else if (want && claimed == null && !keyFailed)
            {
                if (platform.ClaimKey(cfg.Key)) claimed = cfg.Key;
                else { keyFailed = true; Say("Another program is already using " + platform.KeyLabel(cfg.Key) + ". Pick a different chat key."); }
            }
            // Said once per game: otherwise chat just seems broken there.
            if (front.Exclusive && front.Name != "" && warned.Add(front.Name))
                Say(front.Name + " is in exclusive fullscreen, so chat may not show over it. In the game's video settings, choose borderless or windowed fullscreen.");
        }

        void Say(string s) { if (Problem != null) Problem(s); }
        void Wear(string name) { var t = themes.Get(cfg.ThemeFor(name)); if (view.Look != t) view.Look = t; }

        void Open()
        {
            game = platform.Front(); fullBlock = cfg.FullBlock(game.Name);
            if (GameSeen != null) GameSeen(game.Name);
            Wear(game.Name);
            // If the keys cannot be caught, taking focus still keeps typing out of the game.
            if (!fullBlock && !platform.StartCatching(cfg.Key, game)) fullBlock = true;
            open = true; closing = false; recall = typed.Count;
            mouse = platform.StartMouse(game.Handle);
            if (fullBlock || !mouse) platform.ShowShield(game.Screen, mouse || !fullBlock);
            view.Hint = transport.Hint; view.SetOpen(true);
            Place(game, fullBlock); ShowCards(game);
            if (mouse) { var a = PixelRect.FromRect(new Rect(window.Position.X, window.Position.Y, view.Width * Scale, view.Height * Scale), 1); px = a.X + a.Width * .5; py = a.Y + a.Height * .6; pointer.Scale = Scale; PutPointer(); pointer.Present(platform); }
            if (!fullBlock) { view.Show(edit); return; }
            platform.Focus(window.TryGetPlatformHandle().Handle); window.Activate(); view.Input.Focus();
        }

        void Close(bool returnToGame)
        {
            open = closing = selecting = false; dragged = null; EndSnip(); EndView(); pointer.Hide(); platform.StopMouse(); Attach(null, ""); foreach (var c in cards) c.Open = false;
            if (!fullBlock) platform.StopCatching();
            if (fullBlock) view.Input.Text = "";
            view.SetOpen(false); platform.HideShield(); platform.Dress(window, false);
            if (returnToGame && fullBlock) platform.Focus(game.Handle);
        }

        void Place(GameWindow on, bool interactive)
        {
            var screen = on.Screen; var s = window.Screens.ScreenFromPoint(screen.Center); double scale = s == null ? 1 : s.Scaling;
            var spot = cfg.SpotFor(on.Name); var b = spot.On(screen.Width / scale, screen.Height / scale); view.Fill(spot.TextSize, b);
            if (!window.IsVisible) window.Show();
            platform.Dress(window, interactive);
            window.Position = new PixelPoint(screen.X + (int)Math.Round(b.X * scale), screen.Y + (int)Math.Round(b.Y * scale));
            platform.Raise(window); shownFor = on.Name;
        }

        // Each picture is loaded once, a few at a time, and forgotten when no message shows it any more.
        readonly ConditionalWeakTable<Picture, Task<Bitmap>> pictures = new ConditionalWeakTable<Picture, Task<Bitmap>>(); readonly SemaphoreSlim few = new SemaphoreSlim(3);
        Task<Bitmap> Load(Picture p) { return pictures.GetValue(p, _ => Task.Run(async () => { await few.WaitAsync(); try { return Pictures.Decode(transport.Fetch(p, false)); } finally { few.Release(); } })); }

        bool IsOwn(Message m) { return m.Name != null && m.Name == transport.Self; }

        double Scale { get { var s = window.Screens.ScreenFromPoint(game.Screen.Center); return s == null ? 1 : s.Scaling; } }

        // ---- Mouse. Our own pointer, because games hide, lock or recenter the real one.

        readonly object moving = new object(); int moveX, moveY; bool moved;
        void Moved(int dx, int dy)
        {
            // A fast mouse reports thousands of times a second; the interface only needs the latest place.
            lock (moving) { moveX += dx; moveY += dy; if (moved) return; moved = true; }
            Dispatcher.UIThread.Post(() => { int x, y; lock (moving) { x = moveX; y = moveY; moveX = moveY = 0; moved = false; } if (open) Move(x, y); }, DispatcherPriority.Input);
        }

        PixelPoint At { get { return new PixelPoint((int)px, (int)py); } }
        Point In(Window w) { return new Point((px - w.Position.X) / Scale, (py - w.Position.Y) / Scale); }
        PixelPoint OnShot { get { return new PixelPoint((int)px - game.Screen.X, (int)py - game.Screen.Y); } }
        void PutPointer() { pointer.Position = At; }

        void Move(double dx, double dy)
        {
            var s = game.Screen; px = Math.Max(s.X, Math.Min(s.Right - 1, px + dx)); py = Math.Max(s.Y, Math.Min(s.Bottom - 1, py + dy));
            if (snip != null) { snip.View.Move(OnShot); return; }
            PutPointer();
            if (dragged != null) dragged.MoveTo((int)(px - dragX), (int)(py - dragY));
            else if (selecting) SelectTo(view.TextAt(In(window), true), true);
            else view.Hover(viewer != null || CardAt() != null ? (Point?)null : In(window));
        }

        PinCard CardAt() { return cards.LastOrDefault(c => c.Area.Contains(At)); }

        void Button(int button, bool down)
        {
            if (snip != null)
            {
                if (button == 1) { if (down) EndSnip(); return; }
                if (down) snip.View.Press(OnShot); else Cut();
                return;
            }
            if (!down) { if (button == 0) { if (dragged != null) pins.Save(); dragged = null; selecting = false; } return; }
            if (viewer != null) { EndView(); return; }
            var card = CardAt();
            if (card != null)
            {
                if (button != 0) return;
                if (card.OnClose(At)) { pins.Remove(card.Pin); ShowCards(game); return; }
                dragged = card; dragX = px - card.Position.X; dragY = py - card.Position.Y; return;
            }
            var p = In(window); var at = view.TextAt(p, false);
            if (button == 1) { if (at != null) { if (Selected != "") Edit(EditKey.Copy, false, true); else Paste(); } return; }
            if (view.Click(p) || at == null) return;
            selecting = true; SelectTo(at, false);
        }

        void Wheel(int notches)
        {
            if (snip != null || viewer != null) return;
            var card = CardAt(); if (card != null) { card.Resize(notches); pins.Save(); } else view.Wheel(notches);
        }

        string Selected { get { return fullBlock ? view.Input.SelectedText ?? "" : edit.Selected; } }
        void SelectTo(int? at, bool select)
        {
            if (at == null) return;
            if (!fullBlock) { edit.Point(at.Value, select); view.Show(edit); return; }
            if (!select) view.Input.SelectionStart = at.Value; view.Input.SelectionEnd = at.Value; if (!select) view.Input.CaretIndex = at.Value;
        }

        // ---- Copy and paste

        async void Copy(Message m)
        {
            try
            {
                if (m.Picture != null) await window.Clipboard.SetBitmapAsync(await Task.Run(() => Pictures.Decode(transport.Fetch(m.Picture, true), 4096))); else await window.Clipboard.SetTextAsync(m.Text);
                if (open) view.Tell(m.Picture != null ? "Picture copied" : "Message copied");
            }
            catch (Exception) { if (open) view.Tell("Couldn't copy it. Try again."); }
        }

        async void Paste()
        {
            try
            {
                var t = await window.Clipboard.TryGetTextAsync();
                if (!string.IsNullOrEmpty(t)) { if (open) Insert(t.Replace("\r", "").Replace("\n", " ")); return; }
                var b = await window.Clipboard.TryGetBitmapAsync(); if (b != null && open) Attach(await Task.Run(() => Pictures.From(b, "picture")), "");
            }
            catch (Exception) { if (open) view.Tell("Another program is using the clipboard. Try again."); }
        }

        void Insert(string t) { if (fullBlock) view.Input.SelectedText = t; else { edit.Insert(t); view.Show(edit); } }

        // ---- Snip: cut a piece out of the screen and send it with the next message.

        async void StartSnip()
        {
            if (snip != null || snipping) return;
            snipping = true;
            try
            {
                // Taken before chat opens or takes focus, so the item under the mouse is still showing.
                var g = open ? game : platform.Front(); var ours = new Window[] { window, pointer, viewer }.Concat(cards).Where(w => w != null && w.IsVisible).Select(w => w.TryGetPlatformHandle().Handle).ToArray();
                var shot = await Task.Run(() => platform.Capture(g.Screen, ours));
                if (paused || open && g != game) return;
                if (!open) Open();
                if (shot.Empty) { view.Tell("This game doesn't let itself be captured. Try borderless or windowed fullscreen."); return; }
                if (!mouse) { view.Tell("Snipping needs the mouse, and another program is holding on to it."); return; }
                EndView(); snip = new SnipWindow(shot, Scale) { Position = game.Screen.Position }; snip.View.Move(OnShot); pointer.Hide(); snip.Present(platform);
            }
            catch (Exception e) { if (open) view.Tell("Couldn't take a picture: " + e.Message); }
            finally { snipping = false; }
        }

        void Cut()
        {
            var r = snip.View.Selection; if (r.Width < 8 || r.Height < 8) { snip.View.Clear(); return; }
            var p = snip.Shot.Crop(r, "snip"); EndSnip();
            // A game's window title is its proper name; other programs may show private things there.
            Attach(p, "From " + Regex.Replace(game.Fullscreen && !string.IsNullOrWhiteSpace(game.Title) && game.Title.Length <= 60 ? game.Title : game.Name, @"[\p{Cc}\p{Cf}]", "").Trim());
        }

        void EndSnip() { if (snip == null) return; snip.Close(); snip = null; if (open) { PutPointer(); pointer.Present(platform); } }

        void Attach(Picture p, string words)
        {
            attachment = p; caption = words; view.Attach(p == null ? null : Pictures.Decode(p.Data), "Enter sends it" + (words == "" ? "." : " as \"" + words + "\"."));
        }

        // ---- Looking at a picture

        void View(Message m)
        {
            EndView(); viewer = new Viewer(m.Picture, game.Screen, Scale, Load(m.Picture), () => Task.Run(() => Pictures.Decode(transport.Fetch(m.Picture, true), 2560))); view.Hover(null); viewer.Present(platform); platform.Raise(pointer);
        }
        void EndView() { if (viewer != null) viewer.Close(); viewer = null; }

        // ---- Pins: only on this screen, only for the game they were made in.

        void PinIt(Message m)
        {
            int n = cards.Count; pins.Add(new Pin { Room = transport.Room ?? "", Game = game.Name, Message = m, X = 1, Y = Math.Min(1, n * .16) }); ShowCards(game); view.Tell("Pinned. Drag it anywhere, scroll over it to resize.");
        }

        void ShowCards(GameWindow g)
        {
            var want = g == null ? new Pin[0] : pins.For(transport.Room, g.Name); var look = themes.Get(cfg.ThemeFor(g == null ? "" : g.Name)); bool added = false;
            foreach (var c in cards.Where(c => !want.Contains(c.Pin) || c.On != g.Screen || c.Look != look).ToArray()) { cards.Remove(c); c.Close(); }
            foreach (var p in want.Where(p => cards.All(c => c.Pin != p)))
            {
                var s = window.Screens.ScreenFromPoint(g.Screen.Center); var c = new PinCard(p, look, g.Screen, s == null ? 1 : s.Scaling, LoadPin); cards.Add(c); c.Present(platform); added = true;
            }
            foreach (var c in cards) c.Open = open;
            if (added && open && pointer.IsVisible) platform.Raise(pointer);
        }

        Task<Bitmap> LoadPin(Pin p)
        {
            return Task.Run(() => { var b = pins.Picture(p); if (b == null) { b = transport.Fetch(p.Message.Picture, true); pins.Keep(p, b); } return Pictures.Decode(b, 1920); });
        }

        // The first Ctrl+P picks the newest message, the second one pins it.
        void ChooseOrPin()
        {
            var m = view.Chosen; if (m == null) { view.Step(0); return; }
            view.Choose(null); PinIt(m);
        }

        void AddLine(Message m)
        {
            var front = open ? game : platform.Front();
            if (!open) Wear(front.Name);
            view.Add(m, IsOwn(m));
            if (!m.Old && !open && !paused) Place(front, false);   // history waits until the chat is opened
        }

        void AskPlace() { var g = game; Close(false); if (PlaceAsked != null) PlaceAsked(g); }

        void Send(string text)
        {
            text = (text ?? "").Trim(); var p = attachment; if (text == "" && p == null) return;
            if (p != null) { var c = caption; Attach(null, ""); transport.Send(text == "" ? c : text, p); if (text == "") return; }
            typed.Remove(text); typed.Add(text); if (typed.Count > 30) typed.RemoveAt(0);
            if (p == null) transport.Send(text);
        }

        // ---- Editing without focus

        async void Edit(EditKey k, bool shift, bool ctrl)
        {
            if (k == EditKey.Place) { AskPlace(); return; }
            if (k == EditKey.Pin) { ChooseOrPin(); return; }
            if (k == EditKey.Snip) { StartSnip(); return; }
            if (k == EditKey.Paste) { Paste(); return; }
            if (k == EditKey.Copy && Selected == "" && view.Chosen != null) { Copy(view.Chosen); return; }
            if (Navigate(k)) return;
            var clip = window.Clipboard;
            try
            {
                if ((k == EditKey.Copy || k == EditKey.Cut) && Selected != "" && clip != null) await clip.SetTextAsync(Selected);
            }
            catch (Exception) { return; }   // clipboard busy in another program
            if (!open || fullBlock) return;
            edit.Apply(k, shift, ctrl); view.Show(edit);
        }

        // Page Up/Down scroll the history, Up/Down bring back what you sent, Tab picks the suggested emoji.
        bool Navigate(EditKey k)
        {
            if (k == EditKey.PageUp || k == EditKey.PageDown) { view.Page(k == EditKey.PageUp ? -1 : 1); return true; }
            if (k == EditKey.Tab) { var f = Found(); if (f.Count > 0) Complete(f[0].Value); return true; }
            if (k != EditKey.Up && k != EditKey.Down) return false;
            if (view.Chosen != null) { view.Step(k == EditKey.Up ? -1 : 1); return true; }
            recall = Math.Max(0, Math.Min(typed.Count, recall + (k == EditKey.Up ? -1 : 1)));
            var t = recall < typed.Count ? typed[recall] : "";
            if (fullBlock) { view.Input.Text = t; view.Input.CaretIndex = t.Length; } else { edit.Set(t); view.Show(edit); }
            return true;
        }

        // ---- Emoji shortcodes: ":fi" offers fire, fist...

        string Partial() { var t = view.Input.Text ?? ""; int c = Math.Min(t.Length, fullBlock ? view.Input.CaretIndex : edit.Caret); return Regex.Match(t.Substring(0, c), @"(?<![\w/:]):[\w+\-]*$").Value; }
        List<KeyValuePair<string, string>> Found() { var p = Partial(); return p == "" ? new List<KeyValuePair<string, string>>() : Emoji.Search(p.Substring(1), 7).ToList(); }
        void Suggest() { view.Suggest(Found()); }

        void Complete(string emoji)
        {
            int n = Partial().Length; if (n == 0) return;
            if (!fullBlock) { edit.ReplaceBefore(n, emoji); view.Show(edit); return; }
            int c = view.Input.CaretIndex; view.Input.Text = view.Input.Text.Substring(0, c - n) + emoji + view.Input.Text.Substring(c); view.Input.CaretIndex = c - n + emoji.Length;
        }

        // ---- "Block everything": the text box has real focus

        void OnKeyDown(object s, KeyEventArgs e)
        {
            if (closing) { e.Handled = true; return; }
            if (e.Key == Key.Enter) { Send(view.Input.Text); view.Input.Text = ""; closing = true; e.Handled = true; }
            else if (e.Key == Key.P && e.KeyModifiers == KeyModifiers.Control) { e.Handled = true; ChooseOrPin(); }
            else if (e.Key == Key.V && e.KeyModifiers == KeyModifiers.Control) { e.Handled = true; Paste(); }
            else if (e.Key == Key.C && e.KeyModifiers == KeyModifiers.Control && Selected == "" && view.Chosen != null) { e.Handled = true; Copy(view.Chosen); }
            else if (e.Key == Key.F2) { e.Handled = true; AskPlace(); }
            else if (e.Key == Key.Escape) { closing = true; e.Handled = true; }
            else
            {
                var k = e.Key == Key.Up ? EditKey.Up : e.Key == Key.Down ? EditKey.Down : e.Key == Key.PageUp ? EditKey.PageUp : e.Key == Key.PageDown ? EditKey.PageDown : e.Key == Key.Tab ? EditKey.Tab : EditKey.None;
                if (k != EditKey.None && Navigate(k)) e.Handled = true;
            }
        }

        // Hand control back on release, so the game never sees the Enter or Esc that closed the chat.
        void OnKeyUp(object s, KeyEventArgs e) { if (closing && (e.Key == Key.Enter || e.Key == Key.Escape)) { e.Handled = true; Close(true); } }
    }
}
