using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace GameChat
{
    // A widget while you change it: the same look in the same place, with its name, numbers and keys ready to type over.
    // Like the gallery, it is told about the mouse and keys by whoever shows it.
    public partial class WidgetView : Border
    {
        class Act { public Action Click; public Action<Point> Slide; public Part Part; public string Field; public TypeLine Line; }

        readonly Theme theme; readonly bool soft; IBrush ink, letters; readonly TextEdit edit = new TextEdit(); readonly StackPanel all = new StackPanel { MinWidth = 214 };
        readonly Dictionary<string, string> said = new Dictionary<string, string>();
        readonly Pin pin; bool plain; Item item; string kind, at, asking, up, down, trouble = ""; Border lit; Act pressed; TextBox engine; bool syncing, selecting;

        public event Action Closed, Grown; public event Action<Pin> Changed; public event Action<bool> KeyAsked;
        public Func<string, string> Refuse = k => null;   // why a key can't be had

        // With an item it changes that line of a note, otherwise it adds lines.
        public WidgetView(Theme theme, Pin pin, Item item)
        {
            this.theme = theme; soft = Style.Soft(theme); kind = pin.Kind; this.pin = pin; this.item = item; if (Shape) { was = pin.Copy(); picking = "words"; } Padding = new Thickness(14, 12, 14, 13); BorderThickness = new Thickness(2); BorderBrush = Ink(theme.Accent); CornerRadius = new CornerRadius(theme.Corner);
            paper = pin.Paper; words = pin.Ink; plain = pin.Plain; Recolor();
            TextElement.SetFontFamily(this, Style.Font(theme.Font)); Child = all; up = pin.Up; down = pin.Down;
            said["name"] = pin.Message.Text; said["now"] = pin.Count.ToString(); said["goal"] = pin.Goal.ToString(); said["time"] = kind == "clock" ? Widget.TimeTyped(pin.At) : kind == "reset" ? Widget.ResetTyped(pin) : kind == "break" ? Widget.Long((int)pin.Length / 60) : Widget.Clock(pin.Length); said["line"] = item == null ? "" : item.Text; if (Own) { was = pin.Copy(); all.MinWidth = Broad; } if (Shape) Aim(); if (Widget.Bare(kind)) Build(); else Begin(Fields[0]);
        }

        // ---- A note's colors: its paper and its words, any color there is

        string paper, words, picking; double hue, strong, bright; Point grabbed; Act sliding;   // picking: "paper" or "words" while the colors are open
        const double Wide = 236, Tall = 104;
        string Paper { get { return kind != "note" ? null : paper ?? (soft ? Style.ColorOf(theme, pin.Items.Count == 0 ? "note" : pin.Items[0].Text) : null); } }
        static string Hex(Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }
        string Picked { get { return Hex(picking == "paper" ? ((ISolidColorBrush)Background).Color : ((ISolidColorBrush)letters).Color); } }
        void Recolor() { var p = Paper; ink = p == null ? Ink(theme.Text) : Style.On(p); letters = words == null ? Shape ? Ink(theme.Accent) : ink : Ink(words) /* only the lines, so the buttons can always be read */; var c = Color.Parse(p ?? theme.Panel ?? theme.Plate ?? Style.Ink); Background = new SolidColorBrush(new Color(255, c.R, c.G, c.B)).ToImmutable(); }
        void Aim() { var h = Color.Parse(Picked).ToHsv(); if (h.S > 0 && h.V > 0) hue = h.H; strong = h.S; bright = h.V; said["hex"] = Picked; if (at == "hex") { edit.Set(said["hex"]); Push(); } }   // gray has no hue, so the last one stays
        void Paint(string c) { if (picking == "paper") paper = c; else words = c; Recolor(); if (Shape) { pin.Ink = words; See(); } }
        void Mix() { Paint(Hex(new HsvColor(1, hue, strong, bright).ToRgb())); said["hex"] = Picked; if (at == "hex") { edit.Set(said["hex"]); Push(); } Build(); }
        void Pick(string which) { if (at == "hex") Begin("line"); picking = picking == which ? null : which; if (picking != null) Aim(); Build(); }

        bool Shape { get { return kind == "shape"; } }
        void Reform(Action a) { Keep(); a(); See(); Build(); }
        void DrawShape()
        {
            var forms = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 }; all.Children.Add(forms);
            foreach (var x in Widget.Forms) { var f = x; forms.Children.Add(Chip("", pin.Form == f, () => Reform(() => pin.Form = f), f == "cross" ? "plus" : f)); }
            if (!Figure.Open(pin.Form)) all.Children.Add(Row(Chip("Filled", !pin.Hollow, () => Reform(() => pin.Hollow = false)), Chip("Outline", pin.Hollow, () => Reform(() => pin.Hollow = true))));
            if (Figure.Open(pin.Form) || pin.Hollow) Slider("Thickness", Math.Round(pin.Thick) + "", (pin.Thick - 1) / 39, v => pin.Thick = Math.Round(1 + v * 39)); if (pin.Form != "circle") Slider("Turned", Math.Round(pin.Turn) + "\u00B0", pin.Turn / 360, v => pin.Turn = Math.Round(v * 72) * 5);
            DrawColors();
        }
        void Slider(string what, string now, double at, Action<double> set)
        {
            var n = Words(now, 13, .8); n.HorizontalAlignment = HorizontalAlignment.Right; var t = Words(what, 13); t.HorizontalAlignment = HorizontalAlignment.Left; all.Children.Add(new Panel { Width = Wide, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Children = { t, n } }); at = Math.Max(0, Math.Min(1, at));
            all.Children.Add(new Border { Width = Wide, Height = 20, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left, Tag = new Act { Slide = p => Reform(() => set(Part(p.X - 7, Wide - 14))) }, Child = new Panel { IsHitTestVisible = false, Children = { new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Tint(.16) }, new Border { Height = 6, Width = 7 + at * (Wide - 14), CornerRadius = new CornerRadius(3), Background = Ink(theme.Accent), HorizontalAlignment = HorizontalAlignment.Left }, new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = Ink(theme.Accent), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(at * (Wide - 14), 0, 0, 0) } } } });
        }

        void DrawColors()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 8, 0, 0) }; if (!Shape) all.Children.Add(row);
            foreach (var w in new[] { "paper", "words" }) { var which = w; var c = Chip(which == "paper" ? "Paper color" : "Text color", picking == which, () => Pick(which)); ((StackPanel)c.Child).Children.Insert(0, new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), BorderBrush = Tint(.5), Background = which == "paper" ? Background : letters, VerticalAlignment = VerticalAlignment.Center }); row.Children.Add(c); }
            if (picking == null) return; Func<double, double, bool, Border> dot = (x, y, light) => new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(2.5), BorderBrush = light ? Brushes.White : Ink(Style.Ink), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(x, y, 0, 0), IsHitTestVisible = false };
            Func<bool, IBrush, IBrush, IBrush> fade = (down, a, b) => new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = down ? new RelativePoint(0, 1, RelativeUnit.Relative) : new RelativePoint(1, 0, RelativeUnit.Relative), GradientStops = { new GradientStop(((ISolidColorBrush)a).Color, 0), new GradientStop(((ISolidColorBrush)b).Color, 1) } };
            var round = Style.Round(theme, 8); var pure = new SolidColorBrush(new HsvColor(1, hue, 1, 1).ToRgb());
            var square = new Border { Width = Wide, Height = Tall, CornerRadius = round, ClipToBounds = true, Background = fade(false, Brushes.White, pure), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Tag = new Act { Slide = p => { strong = Part(p.X, Wide); bright = 1 - Part(p.Y, Tall); Mix(); } },
                Child = new Panel { Children = { new Border { Background = fade(true, new SolidColorBrush(new Color(0, 0, 0, 0)), Brushes.Black), CornerRadius = round, IsHitTestVisible = false }, dot(strong * (Wide - 14), (1 - bright) * (Tall - 14), bright < .6 || strong > .6) } } };
            var rainbow = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative) }; for (int i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(new HsvColor(1, i == 6 ? 359.9 : i * 60, 1, 1).ToRgb(), i / 6.0));
            var strip = new Border { Width = Wide, Height = 18, CornerRadius = Style.Round(theme, 9), Background = rainbow, Margin = new Thickness(0, 7, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Tag = new Act { Slide = p => { hue = Part(p.X, Wide) * 359.9; if (strong < .02) strong = .5; if (bright < .02) bright = .8; Mix(); } }, Child = dot(hue / 360 * (Wide - 14), 2, true) };
            var ready = new Avalonia.Controls.Primitives.UniformGrid { Columns = 8, Width = Wide + 6, Margin = new Thickness(-3, 5, 0, -3), HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var x in theme.Sixteen()) { var c = x; bool on = c == Picked; ready.Children.Add(new Border { Width = 24, Height = 24, Margin = new Thickness(3), CornerRadius = Style.Round(theme, 12), Background = Ink(c), BorderThickness = new Thickness(on ? 3 : 1), BorderBrush = on ? ink : Tint(.35), Tag = new Act { Click = () => { Paint(c); Aim(); Build(); } } }); }
            all.Children.Add(ready); all.Children.Add(square); all.Children.Add(strip); var last = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 7, 0, 0) }; last.Children.Add(Box("hex", 96, 14, "#FFD91A")); last.Children.Add(Chip("Automatic", (picking == "paper" ? paper : words) == null, () => { Paint(null); Aim(); Build(); })); all.Children.Add(last);
        }
        static double Part(double v, double of) { return Math.Max(0, Math.Min(1, v / of)); }

        static IBrush Ink(string c) { return ChatView.Paint(c); }
        IBrush Tint(double how) { var c = ((ISolidColorBrush)ink).Color; return new SolidColorBrush(new Color((byte)(255 * how), c.R, c.G, c.B)).ToImmutable(); }
        string[] Fields { get { return Own ? OwnFields : Shape ? new[] { "hex" } : kind == "counter" ? new[] { "name", "now" } : kind == "goal" ? new[] { "name", "now", "goal" } : kind == "countdown" ? new[] { "name", "time" } : kind == "clock" || kind == "reset" ? new[] { "name", "time" } : kind == "break" ? new[] { "time" } : kind == "note" ? picking == null ? new[] { "line" } : new[] { "line", "hex" } : Widget.Bare(kind) ? new string[0] : new[] { "name" }; } }
        bool Timed { get { return kind == "countdown" || kind == "stopwatch"; } }
        public string Kind { get { return kind; } }
        public string Typing { get { return edit.Text; } }
        public string Selected { get { return edit.Selected; } }
        public bool Asking { get { return asking != null; } }

        // ---- Drawing

        TextBlock Words(string s, double by, double strong = 1) { return new TextBlock { Text = s, FontSize = by, Foreground = ink, Opacity = strong, TextWrapping = TextWrapping.Wrap, MaxWidth = 250, VerticalAlignment = VerticalAlignment.Center }; }

        Border Chip(string text, bool on, Action click, string icon = null)
        {
            var c = on ? Style.On(theme.Accent) : ink; var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 }; if (icon != null) row.Children.Add(Style.Icon(icon, c, 14)); if (text != "") row.Children.Add(new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = c, VerticalAlignment = VerticalAlignment.Center });
            return new Border { Child = row, Height = 28, Padding = new Thickness(9, 0), CornerRadius = Style.Round(theme, 10), Background = on ? Ink(theme.Accent) : Tint(.13), Tag = new Act { Click = click } };
        }

        Border Box(string f, double width, double size, string hint)
        {
            bool live = at == f; var c = Color.Parse(theme.Accent);
            var l = new TypeLine { Text = live ? edit.Text : said[f], Hint = hint, Live = live, Caret = live ? edit.Caret : 0, Anchor = live ? edit.Anchor : 0, Size = size, Weight = size > 20 ? FontWeight.Bold : FontWeight.SemiBold, Font = theme.Font, Ink = f == "line" ? letters : ink, Faint = Tint(.55), Mark = ink, Select = new SolidColorBrush(new Color(110, c.R, c.G, c.B)).ToImmutable() };
            return new Border { Child = l, Width = width, Background = Tint(live ? .17 : .08), CornerRadius = Style.Round(theme, 8), Padding = new Thickness(8, size > 20 ? 0 : 3), Tag = new Act { Line = l, Field = f } };
        }

        // The key that does what the icon shows.
        void KeyRow(string which, string icon, string does)
        {
            var k = which == "down" ? down : up; bool now = asking == which; var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(0, 6, 0, 0) };
            row.Children.Add(Chip(now ? "Press a key now" : k == null ? "Key that " + does : Hotkey.Label(k) + " " + does, now, () => { asking = which; trouble = ""; Tell(true); }, icon)); if (k != null && !now) row.Children.Add(Chip("", false, () => { if (which == "down") down = null; else up = null; Build(); }, "close")); all.Children.Add(row);
        }
        void Tell(bool ask) { if (KeyAsked != null) KeyAsked(ask); Build(); }

        void Build()
        {
            lit = null; all.Children.Clear(); if (Own) { BuildOwn(); return; }
            if (kind == "note")
            {
                all.Spacing = 2; bool put = false;
                foreach (var i in pin.Items) { if (i == item) { all.Children.Add(Box("line", 236, 15, "")); put = true; continue; } var t = Words(i.Text, 15, i.Done ? .55 : 1); t.Foreground = letters; t.FontWeight = FontWeight.SemiBold; t.Margin = new Thickness(8, 2, 0, 2); if (i.Done) t.TextDecorations = TextDecorations.Strikethrough; var to = i; all.Children.Add(new Border { Child = t, CornerRadius = Style.Round(theme, 8), Background = Brushes.Transparent, Tag = new Act { Click = () => Go(to) } }); }
                if (!put) all.Children.Add(Box("line", 236, 15, pin.Items.Count == 0 ? "Come back to the locked door" : "Next line")); DrawColors();
            }
            else if (Shape) DrawShape();
            else if (Widget.Bare(kind)) { var t = Words(kind == "volume" ? "Volume" : kind == "music" ? "Music" : "Microphone", 15); t.FontWeight = FontWeight.SemiBold; t.Margin = new Thickness(1, 0, 0, 2); t.HorizontalAlignment = HorizontalAlignment.Left; all.Children.Add(t); if (kind == "volume") { KeyRow("up", "plus", "turns it up"); KeyRow("down", "minus", "turns it down"); } else if (kind == "music") { KeyRow("up", "play", "plays and pauses"); KeyRow("down", "next", "goes to the next song"); } else KeyRow("up", "micoff", "mutes and unmutes"); }
            else if (kind == "clock" || kind == "reset" || kind == "break")
            {
                if (kind != "break") { var name = Box("name", 214, 15, "Name it"); name.HorizontalAlignment = HorizontalAlignment.Left; all.Children.Add(name); } var ask = Words(kind == "clock" ? "Remind me every day at" : kind == "reset" ? "It starts over at" : "Remind me to rest after", 13); ask.Margin = new Thickness(1, 8, 0, 3); ask.HorizontalAlignment = HorizontalAlignment.Left; all.Children.Add(ask);
                var time = Box("time", 214, kind == "reset" ? 22 : 32, kind == "clock" ? Widget.TimeTyped(23 * 60) : kind == "reset" ? "Tue 15:00 UTC" : "1 h"); time.HorizontalAlignment = HorizontalAlignment.Left; all.Children.Add(time);
                if (kind == "clock") { var played = Chip("How long you've been playing", !plain, () => { Keep(); plain = !plain; Build(); }, plain ? null : "check"); played.HorizontalAlignment = HorizontalAlignment.Left; played.Margin = new Thickness(0, 8, 0, 0); all.Children.Add(played); }
            }
            else
            {
                var name = Box("name", 214, 15, "Name it"); name.HorizontalAlignment = HorizontalAlignment.Left; all.Children.Add(name); var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 5, 0, 0) };
                if (kind == "counter") row.Children.Add(Box("now", 214, 32, "0")); else if (kind == "countdown") row.Children.Add(Box("time", 214, 32, "5:00")); else if (kind == "goal") { row.Children.Add(Box("now", 92, 32, "0")); row.Children.Add(Words("/", 28, .6)); row.Children.Add(Box("goal", 92, 32, "40")); }
                else { var t = Words(Widget.Clock(Widget.Shown(pin, DateTime.UtcNow)), 32); t.FontWeight = FontWeight.Bold; t.Margin = new Thickness(8, 0, 0, 0); row.Children.Add(t); }
                all.Children.Add(row); if (Timed) KeyRow("up", "play", "starts and pauses it"); else { KeyRow("up", "plus", "adds one"); KeyRow("down", "minus", "takes one away"); }
            }
            if (trouble != "") { var t = Words(trouble, 13); t.FontWeight = FontWeight.SemiBold; t.MaxWidth = 236; t.HorizontalAlignment = HorizontalAlignment.Left; t.Margin = new Thickness(1, 7, 0, 0); all.Children.Add(t); }
            else { var t = Words(kind == "note" ? item != null ? "Empty removes the line" : pin.Items.Count > 0 ? "Click a line to change it" : "Enter goes to the next line"  : kind == "clock" ? "You also hear about it 10 minutes before. Leave the time empty for just a clock." : kind == "reset" ? "Put a day in front for a weekly one. UTC is world time; without it, it's your own." : kind == "break" ? "Counts only while you're at the PC" : Shape ? "Drag its corners to stretch it. Shift keeps its proportions." : "Keys work while the chat is closed", 12, .75); t.MaxWidth = 214; t.HorizontalAlignment = HorizontalAlignment.Left; t.Margin = new Thickness(1, 7, 0, 0); all.Children.Add(t); }
            var done = Chip("Done", true, Finish); done.HorizontalAlignment = HorizontalAlignment.Left; done.Margin = new Thickness(0, 8, 0, 0); all.Children.Add(done); if (Grown != null) Grown();
        }

        // ---- Doing things

        void Close() { if (was != null && !kept) { pin.Set(was); See(); } if (Closed != null) Closed(); }
        void Keep() { if (Own) { KeepOwn(); return; } if (at == "hex") { var c = Widget.Color(edit.Text); if (c != null && c != Picked) Paint(c); Aim(); } else if (at != null) said[at] = edit.Text; }
        void Begin(string f) { Keep(); at = f; if (Own) said[f] = Said(f); edit.Max = Own && f != "name" ? Room(f) : f == "hex" ? 7 : f == "line" ? 200 : f == "name" ? 60 : 14; edit.Set(said[f]); edit.SelectAll(); Push(); Build(); }

        // Also when clicking somewhere else. It stays open when something needs another look.
        public void Finish()
        {
            if (Own) { FinishOwn(); return; } Keep(); trouble = ""; if (Shape) { kept = true; Changed(pin); Close(); return; }
            if (kind == "note")
            {
                pin.Paper = paper; pin.Ink = words; var t = Emoji.Expand(said["line"].Trim()); if (item != null) { if (t == "") pin.Items.Remove(item); else item.Text = t; } else if (t != "" && Widget.AddLines(pin, t) == 0) { trouble = "A note can have 50 lines. Clear some first."; Build(); return; }
                Changed(pin); Close(); return;
            }
            trouble = Widget.Fill(pin, Emoji.Expand(said["name"]), said["now"], said["goal"], said["time"]) ?? ""; if (trouble != "") { Build(); return; }
            pin.Plain = plain; pin.Up = up; pin.Down = Timed || kind == "microphone" ? null : down; Changed(pin); Close();
        }

        // Line after line, or a whole pasted list.
        public void Lines(string text)
        {
            if (Shape) { Finish(); return; } if (at == "hex") { Begin("line"); return; } if (kind != "note" || item != null || text.Trim() == "") { Finish(); return; }
            pin.Paper = paper; pin.Ink = words;
            trouble = Widget.AddLines(pin, Emoji.Expand(text)) == 0 ? "A note can have 50 lines. Clear some first." : ""; Changed(pin); if (trouble == "") { said["line"] = ""; at = null; } Begin("line");
        }

        // To another line of the note, with this one kept.
        void Go(Item to)
        {
            Keep(); var t = Emoji.Expand(said["line"].Trim()); if (item == null) { if (t != "") Widget.AddLines(pin, t); } else if (t == "") pin.Items.Remove(item); else item.Text = t;
            Changed(pin); item = to; said["line"] = to.Text; at = null; Begin("line");
        }

        // The key that was pressed after "Choose a key": null for none after all, "" when it can't be used.
        public void Chosen(string key)
        {
            var f = asking; if (f == null) return; asking = null;
            if (Own) { OwnKey(key); Build(); return; } if (key == "") trouble = "That key can't be used by itself, because games need it. Try F1 to F11, the number pad, or a key together with Ctrl or Alt.";
            else if (key != null && (trouble = Refuse(key) ?? "") == "") { if (key == (f == "up" ? down : up)) trouble = Hotkey.Label(key) + " already does the other one."; else if (f == "up") up = key; else down = key; }
            Build();
        }

        // ---- Typing

        public TextBox Engine
        {
            get { return engine; }
            set { if (engine != null) engine.PropertyChanged -= Synced; engine = value; if (engine != null) { Push(); engine.PropertyChanged += Synced; } }
        }
        void Push() { if (engine == null) return; syncing = true; engine.Text = edit.Text; engine.CaretIndex = edit.Caret; engine.SelectionStart = edit.Anchor; engine.SelectionEnd = edit.Caret; syncing = false; }
        void Synced(object o, AvaloniaPropertyChangedEventArgs e)
        {
            if (syncing || e.Property != TextBox.TextProperty && e.Property != TextBox.SelectionStartProperty && e.Property != TextBox.SelectionEndProperty && e.Property != TextBox.CaretIndexProperty) return;
            var t = engine.Text ?? ""; if (t.Length > edit.Max) { Dispatcher.UIThread.Post(Push); return; }
            if (t != edit.Text) edit.Set(t); if (engine.SelectionStart == engine.SelectionEnd) edit.Point(engine.CaretIndex, false); else { edit.Point(engine.SelectionStart, false); edit.Point(engine.SelectionEnd, true); }
            Typed();
        }
        void Typed() { foreach (var l in this.GetVisualDescendants().OfType<TypeLine>().Where(l => l.Live)) { l.Text = edit.Text; l.Caret = edit.Caret; l.Anchor = edit.Anchor; l.InvalidateVisual(); } if (Own) TypedOwn(); }
        public void Type(string s) { if (asking != null) return; if (engine != null) { engine.SelectedText = s; return; } edit.Insert(s); Typed(); }

        public void Paste(string t) { if (string.IsNullOrEmpty(t)) return; if (kind == "note" && t.Trim().Contains('\n')) Lines(t); else Type(t.Replace("\r", "").Replace("\n", " ")); }

        // For a window that has the real keyboard. True when the key should do nothing else until it's let go.
        public bool Hear(KeyEventArgs e, Action paste)
        {
            bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control), alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt), shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            if (Asking)
            {
                e.Handled = true; if (e.Key >= Key.LeftShift && e.Key <= Key.RightAlt || e.Key == Key.LWin || e.Key == Key.RWin) return false;
                Chosen(e.Key == Key.Escape ? null : Hotkey.From(Hotkey.Names.FirstOrDefault(n => { Key x; return Enum.TryParse(n, out x) && x == e.Key; }), ctrl, alt, shift)); return true;
            }
            var k = GalleryView.KeyOf(e); if (k == EditKey.Paste) { e.Handled = true; paste(); } else if (k != EditKey.Copy && k != EditKey.Left && k != EditKey.Right && Keys(k, shift, ctrl)) e.Handled = true;
            return k == EditKey.Enter || k == EditKey.Esc;
        }

        // True when it was used up here.
        public bool Keys(EditKey k, bool shift, bool ctrl)
        {
            if (k == EditKey.Esc) { if (asking != null) { asking = null; Tell(false); } else Close(); return true; }
            if (k == EditKey.Enter) { Lines(edit.Text); return true; }
            if (k == EditKey.Tab || k == EditKey.Up || k == EditKey.Down) { var f = Fields; if (f.Length > 0) Begin(f[(Array.IndexOf(f, at) + (k == EditKey.Up || shift ? f.Length - 1 : 1)) % f.Length]); return true; }
            if (engine != null || k == EditKey.None) return false; edit.Apply(k, shift, ctrl); Typed(); return true;
        }

        // ---- Mouse

        Border Under(Point p) { var v = Style.At(this, p); while (v != null && v != this) { var b = v as Border; if (b != null && b.Tag is Act) return b; v = v.GetVisualParent(); } return null; }
        void Light(Border b, bool on) { if (b != null) b.Opacity = on && ((Act)b.Tag).Line == null && ((Act)b.Tag).Slide == null ? .75 : 1; }

        public void Move(Point p)
        {
            if (Carry(p)) return; if (sliding != null) { sliding.Slide(p - grabbed); return; } if (selecting) { Reach(p, true); return; }
            var b = Under(p); if (b == lit) return; Light(lit, false); lit = b; Light(lit, true);
        }
        public void Press(Point p)
        {
            var b = Under(p); var a = b == null ? null : (Act)b.Tag; pressed = a; moving = a == null ? null : a.Part; grabbed = p;
            if (asking != null) { asking = null; pressed = null; Tell(false); return; }
            if (a != null && a.Slide != null) { sliding = a; grabbed = b.TranslatePoint(default(Point), this) ?? default(Point); a.Slide(p - grabbed); return; }
            if (a != null && a.Line != null) { if (a.Field != at) { Begin(a.Field); UpdateLayout(); } selecting = true; Reach(p, false); }
        }
        public void Release(Point p) { selecting = false; if (Drop()) return; if (sliding != null) { sliding = null; pressed = null; return; } var a = pressed; pressed = null; var b = Under(p); if (a != null && a.Click != null && b != null && b.Tag == a) a.Click(); }
        void Reach(Point p, bool select)
        {
            var l = this.GetVisualDescendants().OfType<TypeLine>().FirstOrDefault(x => x.Live); var to = l == null ? null : this.TranslatePoint(p, l); if (to == null) return; edit.Point(l.At(to.Value.X), select); Push(); Typed();
        }
    }

    public class WidgetGlass : Glass
    {
        readonly PixelRect screen; readonly PixelPoint from; readonly WidgetView view; readonly Func<PixelRect> beside; readonly LayoutTransformControl small = new LayoutTransformControl();
        public double Zoom = 1;   // below 1 when it would be taller than the screen
        // Grows from the widget's own corner, and stays on the screen. Or next to the widget, when that stays in view.
        public WidgetGlass(WidgetView view, double scale, PixelRect screen, PixelPoint from, Func<PixelRect> beside = null) : base("Timpa widget") { this.view = view; this.screen = screen; this.from = from; this.beside = beside; Scale = scale; small.Child = view; Content = small; Fit(); view.Grown += Fit; }
        void Fit() { small.LayoutTransform = null; Zoom = 1; Measured(small); double most = (screen.Height / Scale - 32) / Math.Max(1, Height0); if (most < 1) { Zoom = most; small.LayoutTransform = new ScaleTransform(most, most); Measured(small); } int e = (int)(16 * Scale); var a = Area; var from = this.from; if (beside != null) { var c = beside(); from = new PixelPoint(c.Right + e + a.Width + e <= screen.Right || c.X - screen.X < screen.Right - c.Right ? c.Right + e : c.X - e - a.Width, c.Y); } Position = new PixelPoint(Math.Max(screen.X, Math.Min(from.X, screen.Right - e - a.Width)), Math.Max(screen.Y, Math.Min(from.Y, screen.Bottom - e - a.Height))); }
    }

    // One of each, already running. Drag one out onto the screen, or click it.
    public class Tray : Glass
    {
        readonly List<PinCard> samples = new List<PinCard>(); readonly List<Border> tiles = new List<Border>(); readonly Border root; readonly Theme theme;

        static Spectrum sample; static Spectrum Sample { get { if (sample != null) return sample; sample = new Spectrum(); for (int i = 0; i < Spectrum.Bars; i++) { double x = i / (double)Spectrum.Bars; sample.Level[i] = Math.Max(.08, (.9 - .6 * x) * (.62 + .38 * Math.Sin(i * 1.9) * Math.Cos(i * .7))); sample.Cap[i] = Math.Min(1, sample.Level[i] + .09); } return sample; } }

        public Tray(Theme t, double scale, PixelRect screen, int left, int top) : base("Timpa widgets")
        {
            Scale = scale; theme = t; bool soft = Style.Soft(t); var now = DateTime.UtcNow; double most = Math.Min(1240, screen.Width / scale - 32);
            Func<string, double, bool, TextBlock> words = (s, size, strong) => new TextBlock { Text = s, FontSize = size, FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal, Foreground = ChatView.Paint(strong ? t.Text : t.Notice), TextWrapping = TextWrapping.Wrap };
            int across = Math.Max(2, Math.Min(5, (int)((most - 28) / 168))); var row = new UniformGrid { Columns = across, HorizontalAlignment = HorizontalAlignment.Left }; var texts = new[] { "Deaths 12", "Titanium 26/40", "Boss 5:00", "Lap", "Find the wall jump\nSell the relics", "Bed 23:00", "Weekly Tue 15:00 UTC", "", "", "", "", "", "", "Boss run" };
            for (int i = 0; i < Widget.Kinds.Length; i++)
            {
                var kind = Widget.Kinds[i]; if (kind == "own") Tile("picture", Style.Icon("gallery", ChatView.Paint(t.Text), 52), words, row); var p = Widget.Make(kind, texts[i]); p.Scale = kind == "performance" || kind == "own" ? .72 : .85; if (kind == "own") { p.Parts[0].Text = "Deaths"; p.Parts[0].Count = 7; Own.Add(p, "number"); p.Parts[1].Text = "Phase"; p.Parts[1].Count = 2; p.Parts[1].Most = 4; Own.Add(p, "bar"); } if (Widget.Timed(p)) p.Started = now.AddSeconds(-83); if (kind == "note") p.Items[0].Done = true;
                var c = new PinCard(p, t, screen, scale, null); samples.Add(c); if (kind == "break") { p.Started = now.AddMinutes(-37); c.Draw(); } if (kind == "microphone") c.Mic = "on"; if (kind == "music") { c.Hears = true; c.Heard = Sample; c.Song0 = new Song { Title = "Night Drive", Artist = "Rin and the Hosts", Playing = true, Length = 214, Was = 83 }; } if (kind == "performance") c.Load0 = new Load { Frames = 143, Graphics = .88, Processor = .34, Memory = 11.2, MemoryAll = 32 }; if (kind == "volume") c.Sounds = new[] { new Sound { Id = "a", Name = "This game", Level = .7, Game = true }, new Sound { Id = "b", Name = "Voice chat", Level = .9, Game = true } }; var look = (Control)c.Content; c.Content = null; var plate = (Border)((LayoutTransformControl)look).Child; if (soft && kind != "note") plate.Background = null;   // the tile is enough of a card
                Tile(kind, look, words, row);
            }
            var title = words("Drag one onto your screen", 21, true); title.FontFamily = Style.Title(t); var only = words("Or click it. Only you see your widgets.", 13, false); only.Margin = new Thickness(0, 2, 0, 12); var pc = Color.Parse(t.Panel ?? t.Plate ?? Style.Ink);
            root = new Border { Child = new StackPanel { Children = { title, only, row } }, MaxWidth = most, Padding = new Thickness(20, 17, 12, 12), CornerRadius = new CornerRadius(t.Corner == 0 ? 0 : t.Corner + (soft ? 6 : 3)), Background = new SolidColorBrush(new Color(250, pc.R, pc.G, pc.B)).ToImmutable(), BorderThickness = new Thickness(soft ? 0 : 1), BorderBrush = ChatView.Paint(t.PanelEdge ?? t.Accent) };
            TextElement.SetFontFamily(root, Style.Font(t.Font)); Content = root; Light(null); Measured(root); var a = Area; int e = (int)(16 * scale);
            Position = new PixelPoint(Math.Max(screen.X + e, Math.Min(left - a.Width / 2, screen.Right - e - a.Width)), Math.Max(screen.Y + e, Math.Min(top, screen.Bottom - e - a.Height)));
        }

        void Tile(string kind, Control look, Func<string, double, bool, TextBlock> words, UniformGrid row)
        {
            var fit = new Viewbox { Child = look, StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var name = words(kind == "own" ? "Make your own" : char.ToUpperInvariant(kind[0]) + kind.Substring(1), 13, true); name.TextAlignment = TextAlignment.Center; name.Margin = new Thickness(0, 8, 0, 0); DockPanel.SetDock(name, Dock.Bottom);
            var tile = new Border { Child = new DockPanel { Children = { name, fit } }, Height = 138, Width = 160, Padding = new Thickness(10, 10), Margin = new Thickness(0, 0, 8, 8), CornerRadius = Style.Round(theme, 14), Tag = kind }; tiles.Add(tile); row.Children.Add(tile);
        }
        void Light(Border on) { foreach (var b in tiles) b.Background = Style.Tint(theme, b == on ? .2 : .07); }
        Border Under(PixelPoint p) { var at = new Point((p.X - Position.X) / Scale, (p.Y - Position.Y) / Scale); return tiles.FirstOrDefault(b => { var o = b.TranslatePoint(default(Point), root); return o != null && new Rect(o.Value, b.Bounds.Size).Contains(at); }); }
        public void Hover(PixelPoint p) { Light(Under(p)); }
        public string KindAt(PixelPoint p) { var b = Under(p); return b == null ? null : (string)b.Tag; }
        public void Tick(DateTime now) { foreach (var c in samples) c.Tick(now); }
        public void End() { foreach (var c in samples) c.Close(); Close(); }
    }
}
