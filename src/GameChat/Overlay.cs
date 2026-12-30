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
        readonly List<string> typed = new List<string>();
        readonly HashSet<string> warned = new HashSet<string>();
        readonly DispatcherTimer watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        GameWindow game; int recall; string claimed, shownFor; bool paused, keyFailed, open, closing, fullBlock;
        public event Action<string> Problem, GameSeen;
        public event Action<GameWindow> PlaceAsked;   // F2 while chatting

        public Overlay(Config cfg, ITransport transport, ThemeStore themes, IPlatform platform)
        {
            this.cfg = cfg; this.transport = transport; this.themes = themes; this.platform = platform;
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
            transport.Pinned += p => Dispatcher.UIThread.Post(() => { view.SetPins(p, IsOwn); Watch(); });
            watch.Tick += delegate { Watch(); };
            Apply(); watch.Start();
        }

        // Only if the chat is still open and catching by the time the interface gets to it.
        void Caught(Action a) { Dispatcher.UIThread.Post(() => { if (open && !fullBlock) a(); }); }

        // Settings changed while running.
        public void Apply() { view.FadeSeconds = cfg.FadeSeconds; view.Loader = cfg.Pictures ? Load : (Func<Picture, Task<Bitmap>>)null; keyFailed = false; if (claimed != null && claimed != cfg.Key) { platform.ReleaseKey(); claimed = null; } Watch(); }

        // Out of the way while the position is being chosen.
        public void Pause(bool on) { paused = on; if (on) { if (open) Close(false); view.PinsUp = false; window.Hide(); shownFor = null; } Watch(); }

        void Watch()
        {
            if (paused) { if (claimed != null) { platform.ReleaseKey(); claimed = null; } return; }
            var front = platform.Front();
            if (open && !fullBlock && front.Handle != game.Handle) Close(false);
            if (!open)
            {
                Wear(front.Name);
                // Pins stay up only over a game, not on the desktop.
                view.PinsUp = cfg.PinsWhilePlaying && front.Fullscreen;
                if (view.ShownPins > 0) { if (shownFor != front.Name || !window.IsVisible) Place(front, false); }
                else if (view.ShownLines == 0 && window.IsVisible) { window.Hide(); shownFor = null; }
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
            platform.ShowShield(game.Screen, !fullBlock);
            view.Hint = transport.Hint; view.SetOpen(true);
            Place(game, fullBlock);
            if (!fullBlock) { view.Show(edit); return; }
            platform.Focus(window.TryGetPlatformHandle().Handle); window.Activate(); view.Input.Focus();
        }

        void Close(bool returnToGame)
        {
            open = closing = false;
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
        Task<Bitmap> Load(Picture p) { return pictures.GetValue(p, _ => Task.Run(async () => { await few.WaitAsync(); try { return Pictures.Decode(transport.Fetch(p)); } finally { few.Release(); } })); }

        bool IsOwn(Message m) { return m.Name != null && m.Name == transport.Self; }

        // The first Ctrl+P picks the newest message, the second one pins it (or unpins it).
        void Pin()
        {
            var m = view.Chosen; if (m == null) { view.Step(0); return; }
            view.Choose(null); Task.Run(() => { try { transport.TogglePin(m); } catch (Exception e) { Dispatcher.UIThread.Post(() => AddLine(new Message { Text = "Couldn't change the pin. " + Matrix.Friendly(e) })); } });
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
            text = (text ?? "").Trim(); if (text == "") return;
            typed.Remove(text); typed.Add(text); if (typed.Count > 30) typed.RemoveAt(0);
            transport.Send(text);
        }

        // ---- Editing without focus

        async void Edit(EditKey k, bool shift, bool ctrl)
        {
            if (k == EditKey.Place) { AskPlace(); return; }
            if (k == EditKey.Pin) { Pin(); return; }
            if (Navigate(k)) return;
            var clip = window.Clipboard;
            try
            {
                if ((k == EditKey.Copy || k == EditKey.Cut) && edit.Selected != "" && clip != null) await clip.SetTextAsync(edit.Selected);
                if (k == EditKey.Paste && clip != null) { var t = await clip.TryGetTextAsync(); if (!string.IsNullOrEmpty(t)) edit.Insert(t.Replace("\r", "").Replace("\n", " ")); }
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
            else if (e.Key == Key.P && e.KeyModifiers == KeyModifiers.Control) { e.Handled = true; Pin(); }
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
