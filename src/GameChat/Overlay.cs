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
        readonly PinStore pins; readonly Gallery store; GalleryView gallery; GalleryGlass glass; string draft; Picture unsaved; Avalonia.Input.Key usedKey; readonly List<PinCard> cards = new List<PinCard>(); readonly Pointer pointer = new Pointer();
        Viewer viewer; SnipWindow snip; PinCard dragged; Picture attachment; string caption = ""; bool selecting, snipping, mouse; double px, py, dragX, dragY;
        readonly List<string> typed = new List<string>();
        readonly HashSet<string> warned = new HashSet<string>();
        readonly DispatcherTimer watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        GameWindow game; int recall; string claimed, shownFor; bool resized, paused, keyFailed, open, closing, fullBlock;
        public event Action<string> Problem, GameSeen; public event Action SettingsChanged;
        public event Action<GameWindow> PlaceAsked;   // F2 while chatting

        public Overlay(Config cfg, ITransport transport, ThemeStore themes, IPlatform platform, PinStore pins, Gallery store)
        {
            this.cfg = cfg; this.transport = transport; this.themes = themes; this.platform = platform; this.pins = pins; this.store = store;
            window = new Window { Title = "Sidequip overlay", Content = view, WindowDecorations = WindowDecorations.None, Background = Brushes.Transparent, TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
                ShowInTaskbar = false, ShowActivated = false, Topmost = true, CanResize = false, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.Manual };
            window.Deactivated += delegate { if (open && fullBlock) Close(false); };   // e.g. Alt+Tab
            view.Input.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            view.Input.AddHandler(InputElement.KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
            view.Input.TextChanged += delegate { if (open && gallery == null && panel == null) { Suggest(); Hold(); ShowReader(); } };
            view.Picked += Complete; view.CommandPicked += c => Put("/" + c + " ");
            view.Idle += delegate { if (!open) { window.Hide(); shownFor = null; } };
            platform.KeyPressed += () => Dispatcher.UIThread.Post(() => { if (open) Close(true); else if (!paused) Open(); });
            platform.Typed += s => Caught(() => { if (snip != null) return; if (gallery != null) { gallery.Type(s); return; } if (panel != null) { panel.Type(s); return; } edit.Insert(s); view.Show(edit); });
            platform.Edited += (k, shift, ctrl) => Caught(() => Edit(k, shift, ctrl));
            platform.Finishing += send => Caught(() => { if (gallery != null || snip != null || panel != null) return; if (send) Send(edit.Text); edit.Set(""); });
            platform.Finished += () => Caught(() => Close(false));
            transport.Received += m => Dispatcher.UIThread.Post(() => { AddLine(m); if (m.Whisper != null && !m.Own) lastFrom = m.Whisper; if (m.Plan != null) Planned(m); });
            platform.SnipPressed += () => Dispatcher.UIThread.Post(() => { if (!paused) StartSnip(); });
            platform.GalleryPressed += () => Dispatcher.UIThread.Post(() => { if (!paused) { if (!open) Open(); if (gallery == null) OpenGallery(); } });
            platform.QuickPressed += () => Dispatcher.UIThread.Post(Quick); platform.WidgetKey += k => Dispatcher.UIThread.Post(() => WidgetKey(k)); platform.KeyAsked += k => Dispatcher.UIThread.Post(() => { if (panel != null) panel.Chosen(k); });
            platform.MouseMoved += Moved;
            platform.MouseButton += (b, down) => After(() => Button(b, down));
            platform.MouseWheel += n => After(() => Wheel(n));
            view.CopyAsked += Copy; view.PinAsked += PinIt; view.ViewAsked += View; view.PlayAsked += PlayIt; view.SeekAsked += (m, to) => { if (m == playing && player != null) player.Seek(to * player.Length); }; film.Tick += delegate { Roll(); }; view.PasteAsked += Paste; view.SnipAsked += StartSnip; view.DetachAsked += () => Attach(null, ""); view.SaveAsked += SaveMessage; view.GalleryAsked += OpenGallery; view.WhoAsked += SwitchWho; view.WhisperAsked += m => { var t = Input ?? ""; Put("/w " + (m.Whisper ?? m.Name) + " " + (Command.Is(t) ? "" : t)); }; view.IgnoreAsked += m => { var t = (Input ?? "").Trim(); if (t != "" && !Command.Is(t)) Remember(t); var n = transport.NameOf(m.From); Put("/ignore " + (transport.People.Contains(n) ? n : m.From)); };   // Enter does it; what you were typing comes back with Up
            view.SaveAttachedAsked += t => { var p = attachment; var words = Input; if (!Keep(words, p, null, t, true)) return; Attach(null, ""); Clear(); };
            view.PinAttachedAsked += () => { var p = attachment; var c = caption; Attach(null, ""); PinIt(new Message { Name = transport.Self ?? "You", Text = c, Picture = p }); };
            watch.Tick += delegate { Watch(); };
            Apply(); watch.Start();
        }

        // Only if the chat is still open and catching by the time the interface gets to it.
        void Caught(Action a) { Dispatcher.UIThread.Post(() => { if (open && !fullBlock) a(); }); }

        // Settings changed while running.
        public void Apply() { view.FadeSeconds = cfg.FadeSeconds; view.Loader = cfg.Pictures ? Load : (Func<Picture, Task<Bitmap>>)null; keyFailed = false; if (claimed != null && claimed != cfg.Key) { platform.ReleaseKey(); claimed = null; } Watch(); }

        // Out of the way while the position is being chosen.
        public void Pause(bool on) { paused = on; if (on) { if (open) Close(false); window.Hide(); shownFor = null; ShowCards(null); } Watch(); }

        // What you pinned and your widgets, also those hidden while playing, to be moved together with the chat.
        bool arranging; Dictionary<Pin, double[]> before;
        public PinCard[] Arrange(string name, PixelRect screen) { arranging = true; ShowCards(new GameWindow { Name = name, Screen = screen }); before = cards.ToDictionary(c => c.Pin, c => new[] { c.Pin.X, c.Pin.Y, c.Pin.Scale }); return cards.ToArray(); }
        public void Arranged(bool keep)
        {
            if (!arranging) return; arranging = false; if (keep) Safely(pins.Save); else foreach (var b in before) { b.Key.X = b.Value[0]; b.Key.Y = b.Value[1]; b.Key.Scale = b.Value[2]; }
            ShowCards(null);
        }

        void Watch()
        {
            RunClocks(); if (resized) { resized = false; Safely(pins.Save); }   // once for a whole turn of the wheel
            if (paused) { if (claimed != null) { platform.ReleaseKey(); claimed = null; } SetKeys(game); return; }
            var front = platform.Front();
            if (open && !fullBlock && front.Handle != game.Handle) Close(false);
            if (!open)
            {
                Wear(front.Name);
                // Pins stay up only over a game, not on the desktop.
                ShowCards(front.Fullscreen ? front : null);
                if (view.ShownLines == 0 && window.IsVisible) { window.Hide(); shownFor = null; }
            }
            SetKeys(open ? game : front); Played(open ? game : front); if (cards.Any(c => c.Pin.Kind == "volume" && !c.Sliding) && DateTime.UtcNow - heard > TimeSpan.FromSeconds(1)) Listen(); Measure(); if ((open ? game : front).Fullscreen) Sitting();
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
            var before = game; game = platform.Front(); bool showing; var real = platform.MouseAt(out showing); fullBlock = cfg.FullBlock(game.Name);
            if (GameSeen != null) GameSeen(game.Name);
            Wear(game.Name);
            // If the keys cannot be caught, taking focus still keeps typing out of the game.
            if (!fullBlock && !platform.StartCatching(cfg.Key, game)) fullBlock = true;
            open = true; closing = false; recall = typed.Count; SetKeys(game);
            mouse = platform.StartMouse(game.Handle);
            if (fullBlock || !mouse) platform.ShowShield(game.Screen, mouse || !fullBlock);
            ShowWho(); view.SetOpen(true); if (unsaved != null) { Attach(unsaved, ""); unsaved = null; }
            Place(game, fullBlock); Style.Pop(view); ShowCards(game);
            // Ours starts where the game's pointer is, or where you left it when the game hides its own. It shows once you move the mouse.
            if (mouse) { if (showing || before == null || before.Handle != game.Handle || px == 0 && py == 0) { px = real.X; py = real.Y; } aimed = showing; pointer.Scale = Scale; Clip(); ShowBar(); }
            if (!fullBlock) { view.Show(edit); return; }
            platform.Focus(window.TryGetPlatformHandle().Handle); window.Activate(); view.Input.Focus();
        }

        void Close(bool returnToGame)
        {
            open = closing = selecting = false; dragged = null; EndSnip(); EndGallery(); EndTray(); EndPanel(); if (bar != null) bar.Hide(); born = null; EndView(); pointer.Hide(); platform.StopMouse(); Attach(null, ""); foreach (var c in cards.ToArray()) if (!Wanted(c.Pin)) { c.LetGo(); cards.Remove(c); c.Close(); } else c.Open = false;
            if (!fullBlock) platform.StopCatching();
            if (fullBlock) view.Input.Text = "";
            view.SetOpen(false); platform.HideShield(); platform.Dress(window, false);
            if (returnToGame && fullBlock) platform.Focus(game.Handle);
            SetKeys(platform.Front());
        }

        void Place(GameWindow on, bool interactive)
        {
            var screen = on.Screen; var s = window.Screens.ScreenFromPoint(screen.Center); double scale = s == null ? 1 : s.Scaling;
            var spot = cfg.SpotFor(on.Name); var b = spot.On(screen.Width / scale, screen.Height / scale); view.Fill(spot.TextSize, b);
            if (!window.IsVisible) { platform.Ready(window); window.Show(); }
            platform.Dress(window, interactive);
            window.Position = new PixelPoint(screen.X + (int)Math.Round(b.X * scale), screen.Y + (int)Math.Round(b.Y * scale));
            platform.Raise(window); shownFor = on.Name;
        }

        // Each picture is loaded once, a few at a time, and forgotten when no message shows it any more.
        readonly ConditionalWeakTable<Picture, Task<Bitmap>> pictures = new ConditionalWeakTable<Picture, Task<Bitmap>>(); readonly SemaphoreSlim few = new SemaphoreSlim(3);
        Task<Bitmap> Load(Picture p) { return pictures.GetValue(p, _ => Task.Run(async () => { await few.WaitAsync(); try { return Pictures.Decode(transport.Fetch(p, false)); } finally { few.Release(); } })); }

        double Scale { get { var s = window.Screens.ScreenFromPoint(game.Screen.Center); return s == null ? 1 : s.Scaling; } }

        // ---- Mouse. Our own pointer, because games hide, lock or recenter the real one.

        readonly object moving = new object(); int moveX, moveY; bool moved;
        void Moved(int dx, int dy)
        {
            // A fast mouse reports thousands of times a second; the interface only needs the latest place.
            lock (moving) { moveX += dx; moveY += dy; if (moved) return; moved = true; }
            Dispatcher.UIThread.Post(() => { var by = Pending(true); if (open) Move(by.X, by.Y); }, DispatcherPriority.Input);
        }
        PixelPoint Pending(bool last) { lock (moving) { var by = new PixelPoint(moveX, moveY); moveX = moveY = 0; if (last) moved = false; return by; } }
        // A click lands where the pointer was when it was made: it takes along the movement before it, and leaves what comes after.
        void After(Action a) { var by = Pending(false); Dispatcher.UIThread.Post(() => { if (!open) return; if (by.X != 0 || by.Y != 0) Move(by.X, by.Y); a(); }); }

        PixelPoint At { get { return new PixelPoint((int)px, (int)py); } }
        Point In(Window w) { return new Point((px - w.Position.X) / Scale, (py - w.Position.Y) / Scale); }
        PixelPoint OnShot { get { return new PixelPoint((int)px - game.Screen.X, (int)py - game.Screen.Y); } }
        bool aimed;   // the game showed a pointer, so you know where a click goes
        void Clip() { var s = game.Screen; px = Math.Max(s.X, Math.Min(s.Right - 1, px)); py = Math.Max(s.Y, Math.Min(s.Bottom - 1, py)); }
        void PutPointer() { pointer.Position = At; }
        void ShowPointer() { PutPointer(); if (!pointer.IsVisible) pointer.Present(platform); }

        void Move(double dx, double dy)
        {
            px += dx; py += dy; Clip();
            if (snip != null) { snip.View.Move(OnShot); return; }
            ShowPointer(); if (bar != null) bar.Lit = OnBar; if (gallery == null && panel == null && tray == null && dragged == null && viewer == null) { var over = CardAt(); foreach (var c in cards) c.Hover(c == over ? At : (PixelPoint?)null); }
            if (gallery != null) { gallery.Move(In(glass)); return; }
            if (panel != null) { panel.Move(In(sheet)); return; }
            if (tray != null && born == null) { tray.Hover(At); return; }
            var slid = cards.FirstOrDefault(c => c.Sliding); if (slid != null) { slid.SlideTo(At); return; }
            if (dragged != null) dragged.MoveTo((int)(px - dragX), (int)(py - dragY));
            else if (selecting) SelectTo(view.TextAt(In(window), true), true);
            else view.Hover(viewer != null || OnBar || CardAt() != null ? (Point?)null : In(window));
        }

        bool OnBar { get { return bar != null && bar.IsVisible && bar.Area.Contains(At); } }
        PinCard CardAt() { return cards.LastOrDefault(c => c.Area.Contains(At)); }

        void Button(int button, bool down)
        {
            if (snip != null)
            {
                if (button == 1) { if (down) EndSnip(); return; }
                if (!down) { if (snip.View.Dragging) Cut(); return; }
                var b = snip.View.ButtonAt(OnShot); if (b != EditKey.None) SnipKey(b); else snip.View.Press(OnShot);
                return;
            }
            if (!pointer.IsVisible) { if (down) ShowPointer(); if (!aimed) return; }   // first show where it is
            if (gallery != null) { if (button == 0) { if (down) gallery.Press(In(glass)); else gallery.Release(In(glass)); } return; }
            if (panel != null) { if (button == 0) { if (down && !sheet.Area.Contains(At)) panel.Finish(); else if (down) panel.Press(In(sheet)); else panel.Release(In(sheet)); } return; }
            if (!down) { if (button == 0) { foreach (var c in cards) c.LetGo(); if (dragged != null) Safely(pins.Save); dragged = null; selecting = false; if (born != null) Drop(); } return; }
            if (tray != null) { var kind = born != null || button != 0 ? null : tray.KindAt(At); if (kind != null) Grab(kind); else if (born == null) EndTray(); return; }
            if (viewer != null) { var f = viewer as Film; if (f != null && f.Area.Contains(At)) { double to; var act = f.Press(At, out to); if (button == 0) { if (act == Film.Act.Close) EndView(); else if (act == Film.Act.Seek && player != null) player.Seek(to * player.Length); else if (act == Film.Act.Toggle) Toggle(); } return; } EndView(); return; }
            if (OnBar) { if (button == 0) OpenTray(); return; }
            var card = CardAt();
            if (card != null)
            {
                if (button != 0) { var i = card.ItemAt(At); if (i != null) OpenPanel(card, i); return; }
                if (card.OnClose(At)) { if (card.Pin.Kind == "plan") { card.Pin.Count = 1; Safely(pins.Save); } else Safely(() => pins.Remove(card.Pin)); ShowCards(game); return; }
                if (card.OnShow(At)) { card.NextShow(); Safely(pins.Save); view.Tell(card.Pin.Hide ? "Unpinned. It only shows while chat is open." : cfg.PinsWhilePlaying ? "Pinned. It stays on the screen while you play." : "Pinned, but pins while playing are turned off in the Sidequip window."); return; }
                if (card.OnFade(At)) { card.NextFade(); Safely(pins.Save); return; }
                if (card.Click(At) || card.TakeSlider(At)) return;
                dragged = card; dragX = px - card.Position.X; dragY = py - card.Position.Y; return;
            }
            var p = In(window); var at = view.TextAt(p, false);
            if (button == 1) { if (at != null) { if (Selected != "") Edit(EditKey.Copy, false, true); else Paste(); } return; }
            if (view.Click(p) || at == null) return;
            selecting = true; SelectTo(at, false);
        }

        void Wheel(int notches)
        {
            if (snip != null || viewer != null || panel != null || tray != null) return;
            if (gallery != null) { gallery.Wheel(notches, In(glass)); return; }
            var card = pointer.IsVisible ? CardAt() : null; if (card != null) { if (card.WheelSlider(At, notches)) return; if (card.OnFade(At)) { card.FadeTo(card.Pin.Fade + notches * .05); resized = true; return; } card.Resize(notches); resized = true; } else view.Wheel(notches);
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
                if (panel != null) { if (string.IsNullOrEmpty(t)) return; if (panel.Kind == "note" && t.Trim().Contains('\n')) panel.Lines(t); else panel.Type(t.Replace("\r", "").Replace("\n", " ")); return; }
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
                EndTray(); EndPanel(); EndGallery(); EndView(); var g = open ? game : platform.Front(); var ours = new Window[] { window }.Concat(cards).Where(w => w.IsVisible).ToArray(); var hide = ours.Select(w => w.TryGetPlatformHandle().Handle).ToList(); foreach (var w in new Window[] { pointer, bar }) if (w != null && w.IsVisible) hide.Add(w.TryGetPlatformHandle().Handle);
                var taking = Task.Run(() => platform.Capture(g.Screen, hide.ToArray()));
                // Our own windows are painted back into the same frame, instead of taking a second, later one.
                var layers = ours.Where(w => w != window || open || view.ShownLines > 0).Select(w => Layer.Of((Control)w.Content, w.Position - new PixelVector(g.Screen.X, g.Screen.Y), w.DesktopScaling)).ToArray();
                var shot = await taking; var full = layers.Length == 0 || shot.Empty ? null : await Task.Run(() => shot.With(layers));
                if (paused || open && g != game) return;
                if (!open) Open();
                if (shot.Empty) { view.Tell("This game doesn't let itself be captured. Try borderless or windowed fullscreen."); return; }
                if (!mouse) { view.Tell("Snipping needs the mouse, and another program is holding on to it."); return; }
                snip = new SnipWindow(shot, full, cfg.SnipOverlays, Scale) { Position = game.Screen.Position }; snip.View.Marked = CoordsOn(shot.W, shot.H); snip.View.Move(OnShot); pointer.Hide(); snip.Present(platform); Hold();
            }
            catch (Exception e) { if (open) view.Tell("Couldn't take a picture: " + e.Message); }
            finally { snipping = false; }
        }

        void Cut()
        {
            var r = snip.View.Selection; if (r.Width < 8 || r.Height < 8) { snip.View.Clear(); return; }
            if (snip.View.Marking) Mark(r); else Take(r);
        }

        void SnipKey(EditKey k)
        {
            if (snip.View.Marking)
            {
                if (k == EditKey.Delete && snip.View.Marked != null) { cfg.GameCoords.Remove(game.Name); snip.View.Marked = null; snip.View.Told = null; if (SettingsChanged != null) SettingsChanged(); }
                if (k == EditKey.Esc || k == EditKey.Place || k == EditKey.Delete) { snip.View.Marking = false; snip.View.Clear(); }
            }
            else if (k == EditKey.Place) { snip.View.Marking = true; snip.View.Told = null; snip.View.Clear(); }
            else if (k == EditKey.Esc) EndSnip();
            else if (k == EditKey.Enter) Take(new PixelRect(0, 0, snip.Shot.W, snip.Shot.H));
            else if (k == EditKey.Tab && !snip.View.Dragging) { snip.View.Ours = cfg.SnipOverlays = !cfg.SnipOverlays; snip.View.InvalidateVisual(); if (SettingsChanged != null) SettingsChanged(); }
        }

        void Take(PixelRect r)
        {
            var spot = CoordsOn(snip.Clean.W, snip.Clean.H); var piece = snip.Shot.Part(r); var where = spot == null ? null : snip.Clean.Part(spot.Value);
            if (where != null && r.Intersect(spot.Value) != spot.Value) piece = piece.Under(where);   // already in the picture otherwise
            var p = piece.Crop(new PixelRect(0, 0, piece.W, piece.H), "snip"); EndSnip();
            Attach(p, "From " + NameHere); if (where != null) AddCoords(where, p);
        }

        // ---- Coordinates, read from the place on the screen that the player marked for this game

        PixelRect? CoordsOn(int w, int h)
        {
            Box b; if (!cfg.GameCoords.TryGetValue(game.Name, out b)) return null; var r = new PixelRect((int)Math.Round(b.X * w), (int)Math.Round(b.Y * h), Math.Max(8, (int)Math.Round(b.W * w)), Math.Max(8, (int)Math.Round(b.H * h))).Intersect(new PixelRect(0, 0, w, h)); return r.Width < 4 || r.Height < 4 ? (PixelRect?)null : r;
        }

        Task<string> ReadCoords(Shot s) { return Task.Run(() => { try { return s.Words(platform.ReadText); } catch (Exception) { return null; } }); }

        async void Mark(PixelRect r)
        {
            var s = snip; double w = s.Clean.W, h = s.Clean.H; cfg.GameCoords[game.Name] = new Box { X = r.X / w, Y = r.Y / h, W = r.Width / w, H = r.Height / h }; if (SettingsChanged != null) SettingsChanged();
            var v = s.View; v.Marked = CoordsOn(s.Clean.W, s.Clean.H); v.Marking = false; v.Told = "Reading it..."; v.Clear(); var t = await ReadCoords(s.Clean.Part(r)); if (snip != s || v.Marking) return;
            v.Told = string.IsNullOrEmpty(t) ? "Marked. It can't be read as text here, so a small picture of it goes under your snips." : "Marked. It reads: " + t; v.InvalidateVisual();
        }

        // Into the text box, where a misread number can still be put right.
        async void AddCoords(Shot where, Picture p)
        {
            var t = await ReadCoords(where); if (string.IsNullOrEmpty(t) || !open || attachment != p) return; var now = Input ?? ""; if (Command.Is(now) && !Command.All.Any(c => c.Private && Command.Read(now).Kind == c.Kind)) return;
            PutBefore(now, t);
        }

        // What you type next goes in front of the numbers.
        void PutBefore(string words, string coords)
        {
            words = words.TrimEnd(); var all = words + " " + coords; if (words != "" && words.EndsWith(coords)) return; Put(all);
            if (fullBlock) view.Input.CaretIndex = words.Length; else { edit.Point(words.Length, false); view.Show(edit); }
        }

        async void Here(string words)
        {
            var g = game; var area = CoordsOn(g.Screen.Width, g.Screen.Height); if (area == null) { view.Tell("First show where this game has its coordinates: click Snip, then Mark coordinates."); return; }
            var hide = new Window[] { window, pointer, bar }.Concat(cards).Where(w => w != null && w.IsVisible).Select(w => w.TryGetPlatformHandle().Handle).ToArray(); var r = new PixelRect(g.Screen.X + area.Value.X, g.Screen.Y + area.Value.Y, area.Value.Width, area.Value.Height); var before = Input;
            string t; try { var s = await Task.Run(() => platform.Capture(r, hide)); t = await ReadCoords(s); } catch (Exception) { t = null; } if (!open || game != g || Input != before) return;
            if (string.IsNullOrEmpty(t)) { view.Tell("Couldn't read any coordinates there. A snip would show them as a picture."); return; }
            PutBefore(words, t); view.Tell("Check the numbers, then press Enter to send.");
        }

        void EndSnip() { if (snip == null) return; snip.Close(); snip = null; Hold(); if (open) { PutPointer(); pointer.Present(platform); } }

        void Attach(Picture p, string words)
        {
            attachment = p; caption = words; Hold(); if (p == null) { view.Attach(null, null); return; }
            var s = Here(); view.Attach(Pictures.Decode(p.Data), Alone ? "Enter keeps it in " + s.Name + ". Only you will see it." : "Enter sends it to the room" + (words == "" ? "" : " as \"" + words + "\"") + ". Save keeps it just for you, in " + s.Name + ".", s.Tabs, s.Current);
        }

        // ---- Keeping things for yourself

        // Without a room, everything you write is for yourself.
        bool Alone { get { return transport.Room == null || cfg.Solo.Contains(game.Name); } }
        void ShowWho() { view.Who = Alone ? "Only you" : "To friends"; view.Hint = Alone ? "Write a note to yourself" : transport.Hint; }
        void SwitchWho()
        {
            if (transport.Room == null) { view.Tell("To write to friends, join a room in the Sidequip window first."); return; }
            if (!cfg.Solo.Remove(game.Name)) cfg.Solo.Add(game.Name); if (SettingsChanged != null) SettingsChanged(); ShowWho(); if (attachment != null) Attach(attachment, caption);
            view.Tell(Alone ? "In this game, what you write is saved for you and not sent." : "In this game, what you write goes to your friends again.");
        }

        // A game's window title is its proper name; other programs may show private things there.
        string NameHere { get { return Regex.Replace(game.Fullscreen && !string.IsNullOrWhiteSpace(game.Title) && game.Title.Length <= 60 ? game.Title : game.Name, @"[\p{Cc}\p{Cf}]", "").Trim(); } }
        Section Here() { return store.For(game.Fullscreen || store.Sections.Any(s => string.Equals(s.Game, game.Name, StringComparison.OrdinalIgnoreCase)) ? game.Name : "", NameHere); }

        bool Keep(string text, Picture p, string from, string tab, bool tell)
        {
            var s = Here();
            try { store.Add(s, tab, Emoji.Expand((text ?? "").Trim()), p == null ? null : p.Data, p == null ? 0 : p.W, p == null ? 0 : p.H, from); }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException) { Notice("Couldn't save that: " + e.Message, tell); return false; }
            Notice("Saved in " + s.Name + (string.IsNullOrEmpty(tab) ? "" : ", " + tab), tell); return true;
        }
        void Notice(string text, bool tell) { if (tell) view.Tell(text); else AddLine(new Message { Text = text }); }

        async void SaveMessage(Message m)
        {
            if (m.Bundle != null) { SaveBundle(m); return; } var g = game; Picture p = null;
            try { if (m.Picture != null) { var data = await Task.Run(() => transport.Fetch(m.Picture, true)); p = new Picture { Data = data, W = m.Picture.W, H = m.Picture.H }; } }
            catch (Exception) { if (open) view.Tell("Couldn't load the picture, so it wasn't saved. Try again."); return; }
            if (open && g == game) Keep(m.Text, p, m.Name, Here().Current, true);
        }

        // What a friend shared goes where it was with them: the same game, the same tab. What you have already is left out.
        bool saving;
        async void SaveBundle(Message m)
        {
            if (saving) { view.Tell("Still saving the last ones."); return; } saving = true; int kept = 0, had = 0, lost = 0; var b = m.Bundle; if (b.Posts.Count > 1) view.Tell("Saving " + b.Posts.Count + " things...");
            try
            {
                var s = store.Match(b.Game, b.Section);
                foreach (var post in Enumerable.Reverse(b.Posts))   // the newest one last, so it is the newest here too
                {
                    byte[] data = null; var p = post.Picture; if (p != null) try { data = await Task.Run(() => { var d = transport.Fetch(p, true); Pictures.Decode(d, 32).Dispose(); return d; }); } catch (Exception) { lost++; continue; }
                    if (store.Find(s.Id) == null) s = store.Match(b.Game, b.Section); if (store.Has(s, post.Text, data)) { had++; continue; }
                    store.Add(s, store.MatchTab(s, post.Tab), post.Text, data, p == null ? 0 : p.W, p == null ? 0 : p.H, m.Name); kept++;
                }
                var tab = b.Posts[0].Tab; var at = " in " + s.Name + (tab != "" && b.Posts.All(x => x.Tab == tab) ? ", " + tab : "") + ".";
                Notice(b.Posts.Count == 1 ? kept == 1 ? "Saved" + at : had == 1 ? "You already have this" + at : "Couldn't load the picture, so it wasn't saved. Try again." : (kept == 0 ? lost == 0 ? "You already have all of these" + at : "Nothing was saved." : "Saved " + kept + at + (had > 0 ? " You already had " + had + "." : "")) + (lost > 0 ? " " + lost + " couldn't be loaded. Try again." : ""), open);
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException) { Notice("Couldn't save that: " + e.Message, open); }
            finally { saving = false; }
        }

        string Input { get { return fullBlock ? view.Input.Text : edit.Text; } }
        void Clear() { if (fullBlock) view.Input.Text = ""; else { edit.Set(""); view.Show(edit); } }

        // ---- The gallery, over the game

        void OpenGallery()
        {
            if (gallery != null || snip != null || snipping || !open) return;
            if (!mouse) { view.Tell("The gallery needs the mouse, and another program is holding on to it."); return; }
            EndTray(); EndPanel(); EndView(); var here = Here(); double w = game.Screen.Width / Scale, h = game.Screen.Height / Scale;
            gallery = new GalleryView(store, themes.Get(cfg.ThemeFor(game.Name)), Math.Max(14, Math.Min(20, cfg.SpotFor(game.Name).TextSize)), here, false) { Width = Math.Round(Math.Min(1500, w * .86)), Height = Math.Round(Math.Min(960, h * .84)), Recycle = platform.Recycle };
            gallery.Closed += EndGallery; gallery.PinAsked += PinEntry; gallery.Share = es => GalleryView.ShareWith(transport, store, es);
            glass = new GalleryGlass(gallery, Scale) { Position = new PixelPoint(game.Screen.X + (int)((w - gallery.Width) / 2 * Scale), game.Screen.Y + (int)((h - gallery.Height) / 2 * Scale)) };
            view.Hover(null); view.Opacity = 0; draft = view.Input.Text; Hold(); if (bar != null) bar.Hide(); if (fullBlock) gallery.Engine = view.Input;
            glass.Present(platform); Style.Pop(gallery); platform.Raise(pointer);
        }

        void EndGallery()
        {
            if (gallery == null) return;
            var g = gallery; gallery = null; g.Leave(); glass.Close(); glass = null; view.Opacity = 1; Hold(); if (open) ShowBar();
            if (fullBlock) { view.Input.Text = draft; view.Input.CaretIndex = (draft ?? "").Length; } if (open && attachment != null) Attach(attachment, caption);
        }

        void PinEntry(Entry e)
        {
            byte[] data = null; var path = store.PathOf(e); try { if (path != null) data = Pictures.Read(path); } catch (Exception) { return; }
            EndGallery(); PinIt(new Message { Name = e.From, Text = e.Text, Picture = data == null ? null : new Picture { Data = data, Name = System.IO.Path.GetFileName(path), W = e.W, H = e.H } });
        }

        // ---- Looking at a picture

        void View(Message m)
        {
            EndView(); viewer = new Viewer(m.Picture, game.Screen, Scale, Load(m.Picture), () => Task.Run(() => Pictures.Decode(transport.Fetch(m.Picture, true), 2560))); view.Hover(null); viewer.Present(platform); platform.Raise(pointer);
        }
        void EndView() { if (viewer is Film) EndPlay(); if (viewer != null) viewer.Close(); viewer = null; }

        // ---- Playing a video or a sound. A sound goes on when the chat closes, a video ends with it.

        Player player; Message playing; string playFile; readonly DispatcherTimer film = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        void Toggle() { if (player != null && player.Trouble == null) player.Pause(!player.Ended && !player.Paused); }
        async void PlayIt(Message m)
        {
            if (m == playing) { if (player != null && player.Trouble == null || player == null) { Toggle(); return; } } EndView(); EndPlay(); playing = m; var c = m.Clip; string file = null, no = null;
            if (c.Video) { viewer = new Film(themes.Get(cfg.ThemeFor(game.Name)), game.Screen, Scale, m.Picture == null ? 0 : m.Picture.W, m.Picture == null ? 0 : m.Picture.H, m.Picture == null ? null : Load(m.Picture)); view.Hover(null); viewer.Present(platform); platform.Raise(pointer); } else view.Progress(m, 0, 0, true, "Loading");
            try { file = await Task.Run(() => { var data = transport.Fetch(c); var f = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sidequip-" + Guid.NewGuid().ToString("N") + c.Ending); System.IO.File.WriteAllBytes(f, data); return f; }); } catch (Exception e) { no = "Couldn't load it: " + e.Message; }
            if (playing != m) { if (file != null) Forget(file); return; } if (no != null) { var v = viewer as Film; if (v != null) v.Tell(0, 0, false, no); else view.Progress(m, 0, 0, false, no); playing = null; return; }
            playFile = file; player = platform.Play(file, c.Video); film.Start();
        }
        void Roll()
        {
            var p = player; if (p == null) return; var v = viewer as Film; byte[] f; int w, h; if (v != null && p.Take(out f, out w, out h)) v.Frame(f, w, h); bool on = !p.Paused && !p.Ended; var no = p.Trouble;
            if (v != null) v.Tell(p.At, p.Length, on && no == null, no ?? (p.Length <= 0 && p.At <= 0 ? "Loading video" : null)); else if (no != null) { var m = playing; EndPlay(); view.Progress(m, 0, 0, false, no); } else if (p.Ended) EndPlay(); else view.Progress(playing, p.At, p.Length, on);
        }
        public void EndPlay() { film.Stop(); var p = player; var f = playFile; var m = playing; player = null; playFile = null; playing = null; if (m != null) view.Progress(m, 0, 0, false); if (p != null) Task.Run(() => { p.Dispose(); Forget(f); }); }
        static void Forget(string file) { try { System.IO.File.Delete(file); } catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException) { } }

        // ---- Pins: only on this screen, only for the game they were made in.

        void PinIt(Message m)
        {
            int n = cards.Count; if (!Safely(() => pins.Add(new Pin { Game = game.Name, Message = m, X = 1, Y = Math.Min(1, n * .16) }))) return; ShowCards(game); view.Tell("Pinned. Drag it anywhere, scroll over it to resize.");
        }

        void ShowCards(GameWindow g)
        {
            var want = g == null ? new Pin[0] : pins.For(g.Name).Where(Wanted).ToArray(); var look = themes.Get(cfg.ThemeFor(g == null ? "" : g.Name)); bool added = false;
            foreach (var c in cards.Where(c => !want.Contains(c.Pin) || c.On != g.Screen || c.Look != look).ToArray()) { cards.Remove(c); c.Close(); }
            foreach (var p in want.Where(p => cards.All(c => c.Pin != p)))
            {
                var s = window.Screens.ScreenFromPoint(g.Screen.Center); var c = new PinCard(p, look, g.Screen, s == null ? 1 : s.Scaling, LoadPin); c.Did += (what, item) => Use(c, what, item); c.Turned += Turn; if (p.Kind == "clock") { c.Since = SinceWhen(g.Name); c.Draw(); } if (p.Kind == "microphone") c.Mic = micNow; if (p.Kind == "performance" && loadNow != null) c.Load0 = loadNow; if (p.Kind == "volume") { if (sounds != null && soundsOf == g.Name) c.Sounds = Copy(sounds); Listen(); } if (p.Kind == "music" && songKnown) { c.Players = songs.Length; c.Song0 = songNow; } cards.Add(c); c.Present(platform); added = true;
            }
            foreach (var c in cards) c.Open = open; var q = g == null ? null : QuickPin(g.Name); foreach (var c in cards) c.Quick = c.Pin == q;
            if (added && open && pointer.IsVisible) platform.Raise(pointer);
        }

        Task<Bitmap> LoadPin(Pin p)
        {
            return Task.Run(() => { var b = pins.Picture(p); if (b == null) { b = transport.Fetch(p.Message.Picture, true); try { pins.Keep(p, b); } catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException) { } } return Pictures.Decode(b, 1920); });
        }

        // ---- Widgets: pins with buttons. Made with their own form or with a slash command, never by what is meant for friends.

        WidgetView panel; WidgetGlass sheet; AddBar bar; string keysNow = "";

        void ShowBar()
        {
            if (!mouse) return; var look = themes.Get(cfg.ThemeFor(game.Name)); if (bar == null || bar.Look != look || bar.Scale != Scale) { if (bar != null) bar.Close(); bar = new AddBar(look, Scale); }
            // Wherever it doesn't cover the chat or a pin.
            var s = game.Screen; var a = bar.Area; int e = (int)(16 * Scale); var chat = PixelRect.FromRect(new Rect(window.Position.X, window.Position.Y, view.Width * Scale, view.Height * Scale), 1);
            var spots = from y in new[] { s.Y + e, s.Bottom - e - a.Height } from x in new[] { s.X + (s.Width - a.Width) / 2, s.X + e, s.Right - e - a.Width } select new PixelPoint(x, y);
            var free = spots.Where(p => { var r = new PixelRect(p, a.Size); return !r.Intersects(chat) && !cards.Any(c => c.Area.Intersects(r)); }).ToArray(); bar.Position = free.Length > 0 ? free[0] : spots.First(); bar.Lit = false; bar.Present(platform);
        }

        // ---- Taking a widget out of the tray

        Tray tray; PinCard born; double bornX, bornY;

        void OpenTray() { EndPanel(); EndView(); var a = bar.Area; tray = new Tray(themes.Get(cfg.ThemeFor(game.Name)), Scale, game.Screen, a.X + a.Width / 2, a.Y); view.Hover(null); bar.Hide(); tray.Present(platform); platform.Raise(pointer); Hold(); }
        void EndTray() { if (tray == null) return; tray.End(); tray = null; Hold(); if (open && snip == null && gallery == null && panel == null) ShowBar(); if (pointer.IsVisible) platform.Raise(pointer); }

        PinCard Add(string kind)
        {
            var one = Widget.Single(kind) ? cards.FirstOrDefault(c => c.Pin.Kind == kind) : null; if (one != null) return one;
            var p = Placed(Widget.Make(kind, "")); if (!Safely(() => pins.Add(p))) return null; ShowCards(game); return cards.FirstOrDefault(c => c.Pin == p);
        }

        // It is in your hand right away; letting go puts it down.
        void Grab(string kind)
        {
            born = Add(kind); tray.Hide(); if (born == null) { EndTray(); return; }
            var a = born.Area; dragged = born; dragX = a.Width / 2; dragY = a.Height / 2; bornX = px; bornY = py; born.MoveTo((int)(px - dragX), (int)(py - dragY));
        }

        // A click instead of a drag puts it at the side, under the others.
        void Drop()
        {
            var c = born; born = null; if (Math.Abs(px - bornX) + Math.Abs(py - bornY) < 12 * Scale) { c.Pin.X = 1; c.Pin.Y = Math.Min(1, (cards.Count - 1) * .16); c.Draw(); Safely(pins.Save); }
            EndTray(); if (!Widget.Bare(c.Pin.Kind)) OpenPanel(c, null); else Safely(pins.Save);
        }

        // ---- Changing one, right where it is

        PinCard changing;
        void OpenPanel(PinCard c, Item i)
        {
            EndTray(); EndPanel(); EndView(); if (c == null) return; changing = c; panel = new WidgetView(themes.Get(cfg.ThemeFor(game.Name)), c.Pin, i);
            panel.Closed += EndPanel; panel.Changed += x => { pins.Settle(x); Changed(c); foreach (var o in cards) if (o != c) o.Draw(); };
            panel.KeyAsked += on => { if (!fullBlock) platform.AskKey(on); }; panel.Refuse = k => Hotkey.Base(k) == cfg.Key ? "That's your chat key. Pick another one." : null;
            sheet = new WidgetGlass(panel, Scale, game.Screen, c.Position); view.Hover(null); if (bar != null) bar.Hide(); draft = view.Input.Text; if (fullBlock) panel.Engine = view.Input; Hold(); sheet.Present(platform); c.Hide(); platform.Raise(pointer);
        }

        void EndPanel()
        {
            if (panel == null) return; var p = panel; var c = changing; panel = null; changing = null; platform.AskKey(false); p.Engine = null; sheet.Close(); sheet = null; if (fullBlock) { view.Input.Text = draft; view.Input.CaretIndex = (draft ?? "").Length; }
            if (c.Pin.Kind == "note" && c.Pin.Items.Count == 0) { Safely(() => pins.Remove(c.Pin)); cards.Remove(c); c.Close(); } else c.Present(platform);   // an empty note is of no use
            Hold(); if (open) ShowBar(); if (pointer.IsVisible) platform.Raise(pointer);
        }

        Pin Placed(Pin p) { p.Game = game.Name; p.X = 1; p.Y = Math.Min(1, cards.Count * .16); return p; }

        // Enter and Esc belong to whatever is on top of the chat, and to a command until it is right.
        void Hold() { platform.HoldKeys(snip != null || gallery != null || panel != null || tray != null || !fullBlock && attachment == null && Command.Is(edit.Text)); }

        // True when the chat can close again.
        bool Run(string text)
        {
            var o = Command.Read(text.Trim()); if (o.Trouble == null && o.Up != null && Hotkey.Base(o.Up) == cfg.Key || o.Down != null && Hotkey.Base(o.Down) == cfg.Key) o.Trouble = "That's your chat key. Pick another one.";
            if (o.Trouble != null) { Notice(o.Trouble, open); return false; }
            if (o.Kind == "whisper" || o.Kind == "reply") { if (!Whisper(o, null, open)) return false; Remember(text.Trim()); return true; }
            if (o.Kind == "here") { if (open) Here(o.Text); return false; }
            if (o.Kind == "ignore" || o.Kind == "unignore")
            {
                bool on = o.Kind == "ignore"; var none = transport.Ignored; string id = null, no = transport.Room == null ? "To ignore someone, join a room in the Sidequip window first." : !on && none.Length == 0 ? "You aren't ignoring anyone." : o.Text == "" ? "Write a name. Tab goes through the names." : (id = transport.Ignore(o.Text, on)) == null ? on ? "Nobody here has that name. Type /ignore and press Tab to go through the names." : "You aren't ignoring anyone called that. You ignore " + string.Join(", ", none) + "." : null;
                if (no != null) { Notice(no, open); return false; } var name0 = transport.NameOf(id); if (on) { view.Remove(id); if (lastFrom == name0) lastFrom = null; }
                AddLine(new Message { Text = on ? "You won't see anything from " + name0 + " any more, and they aren't told. To undo it, type /unignore " + name0 + "." : "You see what " + name0 + " writes again, from now on." }); return true;
            }
            if (o.Kind == "plan")
            {
                if (Alone) { Notice(transport.Room == null ? "To plan with friends, join a room in the Sidequip window first." : "You're writing only to yourself here. Switch to friends first, or use /clock for just you.", open); return false; }
                var w = Widget.Make("clock", Emoji.Expand(o.Text)); transport.Send(w.Message.Text, null, DateTime.UtcNow + Widget.Left(w, DateTime.Now)); Remember(text.Trim()); return true;
            }
            if (o.Text == "" && o.Up == null && o.Down == null && open) { Clear(); var c = Add(o.Kind); if (!Widget.Bare(o.Kind)) OpenPanel(c, null); return false; }
            var fresh = Widget.Make(o.Kind, Emoji.Expand(o.Text)); var name = fresh.Message.Text; var p = name == "" && !Widget.Everywhere(o.Kind) || o.Kind == "note" ? null : pins.For(game.Name).FirstOrDefault(x => x.Kind == o.Kind && (Widget.Single(o.Kind) || string.Equals(x.Message.Text, name, StringComparison.OrdinalIgnoreCase))); bool known = p != null;
            if (known) Widget.Set(p, Emoji.Expand(o.Text)); else p = fresh; if (o.Up != null) p.Up = o.Up; if (o.Down != null) p.Down = o.Down; if (Widget.Timed(p) && !Widget.Running(p)) Widget.Toggle(p, DateTime.UtcNow);
            if (known) Changed(cards.FirstOrDefault(c => c.Pin == p), p); else if (!Safely(() => pins.Add(Placed(p)))) return false;
            pins.Settle(p); Safely(pins.Save); Remember(text.Trim()); if (open) ShowCards(game); return true;
        }

        // ---- Whispers. What was meant for one person is never sent to the room instead.

        string lastFrom;
        string Whom(Command.Order o, out string words) { words = o.Text; return o.Kind == "reply" ? lastFrom : Command.Whom(o.Text, transport.People, out words); }
        bool Whisper(Command.Order o, Picture p, bool tell)
        {
            string words; var to = Whom(o, out words); string no = transport.Room == null ? "To whisper, join a room in the Sidequip window first." : to == null ? o.Kind == "reply" ? "Nobody has whispered to you yet." : o.Text == "" ? "Write a name and a message. Tab goes through the names." : Command.Whom(o.Text, transport.Ignored, out words) != null ? "You are ignoring them. Type /unignore first." : "Nobody here has that name. Type /w and press Tab to go through the names." : words == "" && p == null ? "Write something for " + to + " too." : null;
            if (no != null) { Notice(no, tell); return false; } transport.Send(words, p, null, to); return true;
        }

        // The button under the text box says who will read it.
        void ShowReader()
        {
            var t = Input ?? ""; string words, to = null; if (Command.Is(t) && transport.Room != null) { var o = Command.Read(t); if (o.Kind == "whisper" || o.Kind == "reply") to = Whom(o, out words); } var who = to == null ? Alone ? "Only you" : "To friends" : "Only " + to; if (view.Who != who) view.Who = who;
        }

        // Only while playing: with the chat open, those keys type.
        void SetKeys(GameWindow front)
        {
            var want = paused || open || cfg.OnlyFullscreen && !front.Fullscreen ? new string[0] : pins.For(front.Name).SelectMany(p => new[] { p.Up, p.Down }).Where(k => k != null && Hotkey.Base(k) != cfg.Key).Distinct().ToArray();
            var id = string.Join(" ", want); if (id == keysNow) return; keysNow = id;
            foreach (var k in platform.ClaimKeys(want)) if (warned.Add("key " + k)) AddLine(new Message { Text = Hotkey.Label(k) + " is already used by another program, so it can't work your widget. Pick another key for it." });
        }

        void WidgetKey(string key)
        {
            if (paused || open) return; var name = platform.Front().Name; var p = pins.For(name).FirstOrDefault(x => x.Up == key || x.Down == key); if (p == null) return;
            if (p.Kind == "volume") { Nudge(name, p.Up == key ? .05 : -.05); return; } if (p.Kind == "microphone") { Mute(); return; } if (p.Kind == "music") { Media(p.Up == key ? "playpause" : "next"); return; }
            Act(p, Widget.Timed(p) ? "toggle" : p.Up == key ? "plus" : "minus"); Flash(p); Changed(cards.FirstOrDefault(c => c.Pin == p), p);
        }

        // The one you used last, so one key is enough while playing.
        Pin QuickPin(string name) { return pins.For(name).LastOrDefault(p => Widget.Timed(p) || Widget.Counts(p)); }

        void Quick()
        {
            if (paused || snip != null || gallery != null || panel != null || tray != null) return;
            var p = QuickPin(open ? game.Name : platform.Front().Name); if (p == null) return;
            Act(p, Widget.Timed(p) ? "toggle" : "plus"); Flash(p); Changed(cards.FirstOrDefault(x => x.Pin == p), p);
        }

        void Act(Pin p, string what)
        {
            var now = DateTime.UtcNow;
            if (what == "plus") Widget.Bump(p, 1); else if (what == "minus") Widget.Bump(p, -1); else if (what == "toggle") Widget.Toggle(p, now); else if (what == "reset") Widget.Reset(p); else if (what == "clear") p.Items.RemoveAll(i => i.Done);
        }

        void Use(PinCard c, string what, Item item)
        {
            if (what == "edit" || what == "add") { OpenPanel(c, null); return; }
            if (what == "mute") { Mute(); return; } if (c.Pin.Kind == "music") { Media(what); return; }
            if (what == "tick") item.Done = !item.Done; else Act(c.Pin, what);
            Changed(c);
        }

        void Changed(PinCard c, Pin p = null)
        {
            Safely(() => pins.Touch(p ?? c.Pin)); if (c != null) c.Draw(); if (!open) return;
            var q = QuickPin(game.Name); foreach (var x in cards) x.Quick = x.Pin == q;
        }

        bool Safely(Action a) { try { a(); return true; } catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException) { Notice("Couldn't save that: " + e.Message, open); return false; } }
        void Put(string t) { if (fullBlock) { view.Input.Text = t; view.Input.CaretIndex = t.Length; } else { edit.Set(t); view.Show(edit); } }

        void RunClocks()
        {
            var now = DateTime.UtcNow; if (tray != null) tray.Tick(now); foreach (var c in cards) c.Tick(now);
            var local = DateTime.Now; var from = looked; looked = local;
            foreach (var p in pins.All)
            {
                var named = p.Message.Text == "" ? "" : ": " + p.Message.Text;
                if (Widget.Passed(p, from, local)) { platform.Chime(); AddLine(new Message { Text = "It's " + Widget.TimeText(p.At) + named }); }
                else if (Widget.Passed(p, from.AddMinutes(10), local.AddMinutes(10))) AddLine(new Message { Text = "In 10 minutes it's " + Widget.TimeText(p.At) + named });
                if (p.Kind == "plan")
                {
                    var at = p.Started.Value; if (now - at > TimeSpan.FromMinutes(10)) { var gone = p; Safely(() => pins.Remove(gone)); continue; } if (p.Count == 1) continue;
                    bool starts = Widget.Crossed(at, from.ToUniversalTime(), now); if (starts || Widget.Crossed(at.AddMinutes(-10), from.ToUniversalTime(), now)) { platform.Chime(); AddLine(new Message { Text = (starts ? "It's time: " : "In 10 minutes with friends: ") + p.Message.Text }); } continue;
                }
                if (p.Kind == "reset") { var at = Widget.NextReset(p, from.ToUniversalTime()); if (Widget.Crossed(at, from.ToUniversalTime(), now) && string.Equals(p.Game, (open ? game : platform.Front()).Name, StringComparison.OrdinalIgnoreCase)) AddLine(new Message { Text = (p.Message.Text == "" ? "A new day" : p.Message.Text) + " has just started over" }); continue; }
                if (!Widget.RanOut(p, now)) continue;
                var c = cards.FirstOrDefault(x => x.Pin == p); if (c != null) c.Draw(); Safely(pins.Save);
                platform.Chime(); AddLine(new Message { Text = "Time's up" + named });
            }
        }

        // One that is hidden while playing still shows for a moment when its key is used.
        void Flash(Pin p) { if (open || paused || p == null) return; flashed = p; flash = DateTime.UtcNow.AddSeconds(2); var f = platform.Front(); if (f.Fullscreen) ShowCards(f); }
        Pin Of(string kind) { return pins.All.FirstOrDefault(p => p.Kind == kind); }

        // A plan only shows while playing shortly before it starts.
        bool Wanted(Pin p)
        {
            if (p.Kind == "plan") return p.Count != 1 && (open || arranging || cfg.PinsWhilePlaying && (p.Started.Value - DateTime.UtcNow).TotalMinutes <= 10); if (open || arranging) return true;
            return p == flashed && DateTime.UtcNow < flash || !p.Hide && cfg.PinsWhilePlaying;
        }

        // ---- Plans made in the room. Everyone keeps their own copy, so it also works after a restart.

        void Planned(Message m)
        {
            var all = pins.All.Where(p => p.Kind == "plan").ToArray(); if (m.At <= DateTime.UtcNow || all.Length >= 10 || all.Any(p => p.Started == m.At && p.Message.Text == m.Plan)) return;
            Safely(() => pins.Add(new Pin { Kind = "plan", Game = "", Message = new Message { Name = m.Own ? "you" : m.Name, Text = m.Plan, Old = true }, Started = m.At, X = .5, Y = Math.Min(1, .1 + all.Length * .14) })); if (open) ShowCards(game);
        }

        // ---- Microphone, music and how busy the PC is

        string micNow; Pin flashed; Song songNow; bool songKnown; Song[] songs = new Song[0]; string picked; Load loadNow; DateTime measured; bool measuring, muting;

        // Once a second, and only what is on the screen.
        async void Measure()
        {
            bool mic = cards.Any(c => c.Pin.Kind == "microphone"), busy = cards.Any(c => c.Pin.Kind == "performance"), music = cards.Any(c => c.Pin.Kind == "music"); if (measuring || !mic && !busy && !music || DateTime.UtcNow - measured < TimeSpan.FromSeconds(.9)) return;
            measuring = true; measured = DateTime.UtcNow; var h = (open ? game : platform.Front()).Handle;
            try { bool? muted = null; Load l = null; Song[] all = null; await Task.Run(() => { if (mic) muted = platform.Mic(); if (busy) l = platform.Load(h); if (music) all = platform.Songs(); }); if (music) Playing(all); if (mic && !muting) MicIs(muted); if (l != null) { loadNow = l; foreach (var c in cards) if (c.Pin.Kind == "performance") c.Load0 = l; } }
            catch (Exception) { } finally { measuring = false; }   // the next look may work
        }
        void MicIs(bool? muted) { micNow = muted == null ? "none" : muted.Value ? "muted" : "on"; foreach (var c in cards) if (c.Pin.Kind == "microphone") c.Mic = micNow; }

        // What is shown is read back from the system, never assumed.
        async void Mute()
        {
            if (muting) return; muting = true;
            try { var now = await Task.Run(() => { var m = platform.Mic(); if (m == null) return m; platform.SetMic(!m.Value); return platform.Mic(); }); Flash(Of("microphone")); MicIs(now); }
            catch (Exception) { AddLine(new Message { Text = "Couldn't change the microphone. Try again." }); } finally { muting = false; }
        }

        void Playing(Song[] all) { songs = all; songNow = Song.Pick(all, picked); songKnown = true; foreach (var c in cards) if (c.Pin.Kind == "music") { c.Players = all.Length; c.Song0 = songNow; } }

        // Goes to the player on the card, so it never pauses another one.
        async void Media(string what)
        {
            if (what == "player") { if (songs.Length > 1 && songNow != null) { var ids = songs.Select(s => s.Id).OrderBy(i => i, StringComparer.Ordinal).ToArray(); picked = ids[(Array.IndexOf(ids, songNow.Id) + 1) % ids.Length]; Playing(songs); } return; }
            var mine = picked; try { bool done = await Task.Run(() => { var to = Song.Pick(platform.Songs(), mine); return platform.Media(what, to == null ? null : to.Id); }); if (!done && open) view.Tell("The player didn't do that. Some websites can't skip songs."); await Task.Delay(400); measured = default(DateTime); Flash(Of("music")); Measure(); } catch (Exception) { }
        }

        // Reminds you to rest after so much playing, counted over every game.
        DateTime lastPlay;
        void Sitting()
        {
            var now = DateTime.UtcNow; bool away = now - lastPlay > TimeSpan.FromMinutes(5); lastPlay = now;
            foreach (var p in pins.All) if (p.Kind == "break")
            {
                if (away || p.Started == null || p.Started > now) { p.Started = now; p.Before = 0; continue; } if ((now - p.Started.Value).TotalSeconds < p.Length) continue;
                p.Started = now; platform.Chime(); AddLine(new Message { Text = "You've been playing for " + Widget.Long((int)p.Length / 60) + ". Time for a short break." });
            }
        }

        // ---- Volume, through the system's own mixer. Reading and setting it never holds up the interface.

        Sound[] sounds; string soundsOf; DateTime heard, flash, looked = DateTime.Now; bool listening, turning; int turns; string nudged; double nudge; readonly Dictionary<string, Sound> toTurn = new Dictionary<string, Sound>();
        static Sound Copy(Sound s) { return new Sound { Id = s.Id, Name = s.Name, Level = s.Level, Muted = s.Muted, Game = s.Game, Playing = s.Playing }; }
        static Sound[] Copy(Sound[] all) { return all.Select(Copy).ToArray(); }

        async void Listen()
        {
            if (listening) return; listening = true; heard = DateTime.UtcNow; int at = turns; var name = (open ? game : platform.Front()).Name;
            try { var all = await Task.Run(() => platform.Sounds(name)); if (at == turns && !turning) Heard(name, all); } catch (Exception) { if (sounds == null) Heard(name, new Sound[0]); } finally { listening = false; }   // the next look may work
        }
        void Heard(string name, Sound[] all) { sounds = all; soundsOf = name; foreach (var c in cards) if (c.Pin.Kind == "volume" && !c.Sliding) c.Sounds = Copy(all.Take(7).ToArray()); }

        void Turn(Sound s) { turns++; toTurn[s.Id] = Copy(s); Work(); }
        void Nudge(string name, double by) { turns++; if (nudged != name) nudge = 0; nudged = name; nudge += by; Work(); }

        // Only the latest place of a slider matters, so the ones in between are skipped.
        async void Work()
        {
            if (turning) return; turning = true;
            try
            {
                while (toTurn.Count > 0 || nudged != null)
                {
                    var set = toTurn.Values.ToArray(); toTurn.Clear(); var name = nudged; double by = nudge; nudged = null; nudge = 0;
                    var all = await Task.Run(() =>
                    {
                        foreach (var s in set) platform.SetSound(s.Id, s.Level, s.Muted); if (name == null) return null;
                        var now = platform.Sounds(name); var g = now.FirstOrDefault(s => s.Game); if (g != null) { g.Level = Math.Max(0, Math.Min(1, Math.Round(g.Level + by, 2))); g.Muted = false; platform.SetSound(g.Id, g.Level, false); } return now;
                    });
                    if (all == null || open || paused) continue; sounds = all; soundsOf = name; if (platform.Front().Name == name) Flash(Of("volume")); Heard(name, all);
                }
            }
            catch (Exception) { toTurn.Clear(); nudged = null; }   // the sound device just went away
            finally { turning = false; }
        }

        // How long you have been playing. Fifteen minutes away starts over.
        readonly Dictionary<string, DateTime[]> played = new Dictionary<string, DateTime[]>();
        void Played(GameWindow g) { if (!g.Fullscreen || string.IsNullOrEmpty(g.Name)) return; var now = DateTime.UtcNow; DateTime[] t; if (!played.TryGetValue(g.Name, out t) || now - t[1] > TimeSpan.FromMinutes(15)) played[g.Name] = t = new[] { now, now }; t[1] = now; }
        DateTime? SinceWhen(string name) { DateTime[] t; return played.TryGetValue(name, out t) ? t[0] : (DateTime?)null; }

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
            view.Add(m, m.Own);
            if (!m.Old && !open && !paused) Place(front, false);   // history waits until the chat is opened
        }

        void AskPlace() { var g = game; Close(false); if (PlaceAsked != null) PlaceAsked(g); }

        void Send(string text)
        {
            text = (text ?? "").Trim(); var p = attachment; if (text == "" && p == null) return;
            if (Command.Is(text)) { var o = Command.Read(text); if (o.Trouble == null && Command.All.First(c => c.Kind == o.Kind).Private) { Remember(text); Attach(null, ""); if (!Whisper(o, p, false)) unsaved = p; return; } }   // a picture too
            if (p == null && Command.Is(text)) { Run(text); return; } text = Command.Plain(text);
            if (Alone)
            {
                Attach(null, ""); if (text != "") Remember(text); if (!Keep(text, p, null, Here().Current, false)) unsaved = p;   // the words come back with Up
                return;
            }
            if (p != null) { var c = caption; Attach(null, ""); transport.Send(text == "" ? c : text, p); if (text == "") return; }
            Remember(text); if (p == null) transport.Send(text);
        }
        void Remember(string text) { typed.Remove(text); typed.Add(text); if (typed.Count > 30) typed.RemoveAt(0); }

        // ---- Editing without focus

        async void Edit(EditKey k, bool shift, bool ctrl)
        {
            if (k == EditKey.Snip) { StartSnip(); return; }
            if (snip != null) { SnipKey(k); return; }
            if (gallery != null) { if (k == EditKey.Gallery) EndGallery(); else gallery.Keys(k, shift, ctrl); return; }
            if (k == EditKey.Gallery) { OpenGallery(); return; }
            if (k == EditKey.Quick) { Quick(); return; }
            if (tray != null) { if (k == EditKey.Esc) { EndTray(); return; } if (k == EditKey.Enter) return; EndTray(); }
            if (panel != null)
            {
                if (k == EditKey.Paste) { Paste(); return; }
                var p = panel; if ((k == EditKey.Copy || k == EditKey.Cut) && p.Selected != "") try { await window.Clipboard.SetTextAsync(p.Selected); } catch (Exception) { return; }
                if (p == panel) p.Keys(k, shift, ctrl); return;
            }
            if ((k == EditKey.Enter || k == EditKey.Esc) && !fullBlock && Command.Is(edit.Text)) { if (k == EditKey.Esc || Run(edit.Text)) { edit.Set(""); Close(true); } return; }
            if (k == EditKey.Enter || k == EditKey.Esc) return;   // meant for something that just closed
            if (k == EditKey.Place) { AskPlace(); return; }
            if (k == EditKey.Pin) { ChooseOrPin(); return; }
            if (k == EditKey.Paste) { Paste(); return; }
            if (k == EditKey.Copy && Selected == "" && view.Chosen != null) { Copy(view.Chosen); return; }
            if (Navigate(k, shift)) return;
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
        // Pressing Tab again goes on to the next one, with Shift to the one before.
        string tabFrom, tabTo; int tabAt;
        string[] Fills(string t) { if (Command.Find(t).Any(c => c.Kind == "whisper" || c.Person) && t.Contains(' ')) return Command.Fill(t, kind => kind == "unignore" ? transport.Ignored : transport.People); return Command.Fill(t, kind => pins.For(game.Name).Where(p => p.Kind == kind).Reverse().Select(p => p.Message.Text)); }
        void Fill(int by)
        {
            var o = Input == tabTo ? Fills(tabFrom) : new string[0]; if (o.Length > 1) tabAt = (tabAt + by + o.Length) % o.Length;
            else { tabFrom = Input; o = Fills(tabFrom); if (o.Length == 0) return; tabAt = by < 0 ? o.Length - 1 : 0; }
            tabTo = o[tabAt]; Put(tabTo); Suggest();
        }

        bool Navigate(EditKey k, bool back = false)
        {
            if (k == EditKey.PageUp || k == EditKey.PageDown) { view.Page(k == EditKey.PageUp ? -1 : 1); return true; }
            if (k == EditKey.Tab && Command.Is(Input)) { Fill(back ? -1 : 1); return true; }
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
        void Suggest() { var t = view.Input.Text ?? ""; if (Command.Is(t))
            {
                if (t == tabTo && !tabFrom.Contains(' ') && Command.Find(tabFrom).Length > 1) { view.Offer(Command.Find(tabFrom), false, tabAt); return; }   // still going through the list
                var names = t.Contains(' ') ? Fills(t).Select(x => x.Substring(x.IndexOf(' ')).Trim()).Where(n => !t.TrimEnd().EndsWith(" " + n)).Take(4).ToArray() : new string[0]; view.Offer(Command.Find(t), t.Contains(' '), -1, names.Length == 0 ? "" : " Tab fills in " + string.Join(", ", names) + ".");
            }
            else view.Suggest(Found()); }

        void Complete(string emoji)
        {
            int n = Partial().Length; if (n == 0) return;
            if (!fullBlock) { edit.ReplaceBefore(n, emoji); view.Show(edit); return; }
            int c = view.Input.CaretIndex; view.Input.Text = view.Input.Text.Substring(0, c - n) + emoji + view.Input.Text.Substring(c); view.Input.CaretIndex = c - n + emoji.Length;
        }

        // ---- "Block everything": the text box has real focus

        void OnKeyDown(object s, KeyEventArgs e)
        {
            if (closing || usedKey == e.Key) { e.Handled = true; return; }
            if (snip != null || gallery != null)
            {
                var g = GalleryView.KeyOf(e); if (g == EditKey.Enter || g == EditKey.Esc) usedKey = e.Key;   // held down, it shouldn't close the chat too
                if (snip != null) { SnipKey(e.Key == Key.F2 ? EditKey.Place : e.Key == Key.Delete ? EditKey.Delete : g); e.Handled = true; }
                else if (e.Key == Key.G && e.KeyModifiers == KeyModifiers.Control) { EndGallery(); e.Handled = true; }
                else if (gallery.Keys(g, e.KeyModifiers == KeyModifiers.Shift, e.KeyModifiers == KeyModifiers.Control)) e.Handled = true;
                return;
            }
            if (tray != null && born == null) { EndTray(); if (e.Key == Key.Escape) { usedKey = e.Key; e.Handled = true; return; } }
            if (panel != null)
            {
                bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control), alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt), shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
                if (panel.Asking)
                {
                    e.Handled = true; if (e.Key >= Key.LeftShift && e.Key <= Key.RightAlt || e.Key == Key.LWin || e.Key == Key.RWin) return; usedKey = e.Key;
                    panel.Chosen(e.Key == Key.Escape ? null : Hotkey.From(Hotkey.Names.FirstOrDefault(n => { Key x; return Enum.TryParse(n, out x) && x == e.Key; }), ctrl, alt, shift)); return;
                }
                var k = GalleryView.KeyOf(e); if (k == EditKey.Enter || k == EditKey.Esc) usedKey = e.Key;
                if (k == EditKey.Paste) { e.Handled = true; Paste(); } else if (k != EditKey.Copy && k != EditKey.Left && k != EditKey.Right && panel.Keys(k, shift, ctrl)) e.Handled = true;
                return;
            }
            if (e.Key == Key.G && e.KeyModifiers == KeyModifiers.Control) { OpenGallery(); e.Handled = true; return; }
            if (e.Key == Key.Enter && attachment == null && Command.Is(view.Input.Text)) { e.Handled = true; usedKey = e.Key; if (Run(view.Input.Text)) { view.Input.Text = ""; closing = true; } }
            else if (e.Key == Key.Enter) { Send(view.Input.Text); view.Input.Text = ""; closing = true; e.Handled = true; }
            else if (e.Key == Key.P && e.KeyModifiers == KeyModifiers.Control) { e.Handled = true; ChooseOrPin(); }
            else if (e.Key == Key.V && e.KeyModifiers == KeyModifiers.Control) { e.Handled = true; Paste(); }
            else if (e.Key == Key.C && e.KeyModifiers == KeyModifiers.Control && Selected == "" && view.Chosen != null) { e.Handled = true; Copy(view.Chosen); }
            else if (e.Key == Key.F2) { e.Handled = true; AskPlace(); }
            else if (e.Key == Key.Escape) { closing = true; e.Handled = true; }
            else
            {
                var k = e.Key == Key.Up ? EditKey.Up : e.Key == Key.Down ? EditKey.Down : e.Key == Key.PageUp ? EditKey.PageUp : e.Key == Key.PageDown ? EditKey.PageDown : e.Key == Key.Tab ? EditKey.Tab : EditKey.None;
                if (k != EditKey.None && Navigate(k, e.KeyModifiers == KeyModifiers.Shift)) e.Handled = true;
            }
        }

        // Hand control back on release, so the game never sees the Enter or Esc that closed the chat.
        void OnKeyUp(object s, KeyEventArgs e) { if (e.Key == usedKey) usedKey = Key.None; if (closing && (e.Key == Key.Enter || e.Key == Key.Escape)) { e.Handled = true; Close(true); } }
    }
}
