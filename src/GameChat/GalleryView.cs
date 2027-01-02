using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace GameChat
{
    // One line of text with its own caret and selection, because over a game nothing has real focus.
    public class TypeLine : Control
    {
        public string Text = "", Hint = "", Font = "Segoe UI"; public int Caret, Anchor; public bool Live; public double Size = 16; public FontWeight Weight = FontWeight.Normal; public IBrush Ink, Faint, Mark, Select; double shift;

        TextLayout Lay(string s, IBrush b) { return new TextLayout(s, new Typeface(Style.Font(Font), FontStyle.Normal, Weight), Size, b); }
        protected override Size MeasureOverride(Size room) { return new Size(double.IsInfinity(room.Width) ? 200 : room.Width, Math.Ceiling(Size * 1.45)); }

        public override void Render(DrawingContext c)
        {
            using (c.PushClip(new Rect(Bounds.Size)))
            {
                if (Text == "") using (var h = Lay(Hint, Faint)) h.Draw(c, new Point(Live ? 4 : 0, 0));
                using (var t = Lay(Text, Ink))
                {
                    double at = t.HitTestTextPosition(Live ? Caret : 0).X; if (at - shift > Bounds.Width - 3) shift = at - Bounds.Width + 3; if (at < shift) shift = at;
                    if (Live && Caret != Anchor) { double a = t.HitTestTextPosition(Math.Min(Caret, Anchor)).X, b = t.HitTestTextPosition(Math.Max(Caret, Anchor)).X; c.FillRectangle(Select, new Rect(a - shift, 0, b - a, Bounds.Height)); }
                    t.Draw(c, new Point(-shift, 0)); if (Live) c.FillRectangle(Mark, new Rect(at - shift, 1, 2, Bounds.Height - 2));
                }
            }
        }

        public int At(double x) { using (var t = Lay(Text, Ink)) return t.HitTestPoint(new Point(Math.Max(0, x + shift), 1)).TextPosition; }
    }

    // Everything a player kept. It has no idea where its mouse and keys come from: over a game that is the overlay, on the desktop a normal window.
    public class GalleryView : Border
    {
        class Act { public Action Click; public IBrush Rest; public object Carry; public string Label; public Func<object, bool> Takes; public Action<object> Drop; public TypeLine Line; public Field Field; public Border Frame; public IBrush Edge; }
        enum Field { Search, NewSection, SectionName, NewTab, TabName, Note, Words }
        const int Batch = 60;

        readonly Gallery store; readonly bool soft; readonly Theme theme; readonly double size; readonly bool desktop;
        readonly TextEdit edit = new TextEdit(); readonly StackPanel side = new StackPanel { Spacing = 2 }, head = new StackPanel { Spacing = 8 };
        readonly ScrollViewer sideScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false }, scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
        readonly Border body = new Border(); readonly Canvas over = new Canvas { IsHitTestVisible = false }; readonly Border ghost = new Border { IsVisible = false }; readonly TextBlock notice = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }; readonly StackPanel foot = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        readonly Dictionary<string, Task<Bitmap>> thumbs = new Dictionary<string, Task<Bitmap>>(); readonly SemaphoreSlim few = new SemaphoreSlim(3);
        Section section; string tab, search = ""; bool hideDone, organize, selecting, syncing, gone, sending; int shown = Batch; Entry open, undo; Field mode; Border lit; Act down; Point downAt; bool dragging; TextBox engine;

        public event Action Closed; public event Action<Entry> PinAsked;   // no one listening: not offered
        public Action<string> Recycle = delegate { };
        Func<Entry[], string> share; public Func<Entry[], string> Share { set { share = value; Build(); } }   // gives things to the room and tells how it went. Null: not offered

        public static string ShareWith(ITransport to, Gallery store, Entry[] es)
        {
            if (to.Room == null) return "To share with friends, join a room in the Timpa window first."; if (es.Length == 0) return "There is nothing here to share.";
            var s = store.Find(es[0].Section); var b = new Bundle { Game = s.Game ?? "", Section = s.Id == Gallery.General ? "" : s.Name };
            foreach (var e in es.Take(Bundle.Most)) { var path = store.PathOf(e); b.Posts.Add(new Post { Text = e.Text, Tab = e.Tab, Open = path == null ? (Func<Picture>)null : () => Pictures.ForFriends(path) }); }
            to.Share(b); return es.Length == 1 ? "Sending it to the room." : "Sending " + b.Posts.Count + " things to the room. You can go on playing.";
        }

        // Nothing goes out at the first click: it can't be taken back.
        void Give(Entry[] es) { sending = false; Say(share(es)); Build(); }

        public GalleryView(Gallery store, Theme theme, double textSize, Section start, bool desktop)
        {
            this.store = store; this.theme = theme; this.desktop = desktop; soft = Style.Soft(theme); size = textSize; section = start; tab = start != null && start.Current != "" && start.Tabs.Contains(start.Current) ? start.Current : null;
            var c = Color.Parse(theme.Panel ?? Style.Ink); Background = new SolidColorBrush(new Color(desktop ? (byte)255 : (byte)248, c.R, c.G, c.B)).ToImmutable();
            if (!desktop) { BorderThickness = new Thickness(soft ? 0 : 1); BorderBrush = Ink(theme.PanelEdge ?? theme.Accent); CornerRadius = new CornerRadius(theme.Corner == 0 ? 0 : theme.Corner + (soft ? 9 : 3)); }
            TextElement.SetFontFamily(this, Style.Font(theme.Font)); Padding = new Thickness(size * (soft ? 1.3 : 1));
            notice.FontSize = size * .85; notice.Foreground = Ink(theme.Notice);
            sideScroll.Content = side; sideScroll.Width = size * 12; sideScroll.Margin = new Thickness(0, 0, size, 0); foot.Margin = new Thickness(0, size * .5, 0, 0);
            var right = new DockPanel(); DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom); right.Children.Add(head); right.Children.Add(foot); body.Margin = new Thickness(0, size * .7, 0, 0); right.Children.Add(body);
            var all = new DockPanel(); DockPanel.SetDock(sideScroll, Dock.Left); all.Children.Add(sideScroll); all.Children.Add(right);
            ghost.Background = Ink(theme.Accent); ghost.CornerRadius = new CornerRadius(soft ? 10 : 4); ghost.Padding = new Thickness(10, 4); ghost.MaxWidth = 260; over.Children.Add(ghost);
            Child = new Panel { Children = { all, over } };
            store.Changed += Refresh; SizeChanged += delegate { Build(); }; Build();
        }

        static IBrush Ink(string c) { return ChatView.Paint(c); }
        void Refresh() { Dispatcher.UIThread.Post(() => { if (!gone) { if (section != null && store.Find(section.Id) != section) { section = null; tab = null; } if (section != null && tab != null && tab != "" && !section.Tabs.Contains(tab)) tab = null; if (open != null && !store.Entries.Contains(open)) open = null; Build(); Relight(); } }); }

        // Finished with it: undo ends here, and pictures it held are let go.
        public void Leave() { if (gone) return; Commit(); gone = true; store.Changed -= Refresh; Engine = null; Forget(); foreach (var t in thumbs.Values) t.ContinueWith(x => { if (x.Status != TaskStatus.RanToCompletion) { var e = x.Exception; } }); thumbs.Clear(); }
        void Forget() { var p = undo == null ? null : store.PathOf(undo); undo = null; if (p != null && File.Exists(p)) Recycle(p); }

        void Try(Action a) { try { a(); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Say("Couldn't save that: " + e.Message); } }
        void Say(string s) { notice.Text = s; Foot(); }

        // ---- Drawing. Small enough to simply draw again after every change.

        TextBlock Words(string s, double by = 1, bool faint = false) { return new TextBlock { Text = s, FontSize = size * by, Foreground = Ink(faint ? theme.Notice : theme.Text), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }; }

        Border Chip(string text, bool on, Action click, bool quiet = false, string icon = null)
        {
            var t = Words(text, .9, quiet); if (on || soft) t.FontWeight = FontWeight.SemiBold; var edge = soft ? Brushes.Transparent : on ? Ink(theme.Accent) : quiet ? Brushes.Transparent : Ink(theme.PanelEdge ?? "#4B6373");
            var back = soft ? on ? Ink(theme.Accent) : quiet ? Brushes.Transparent : Style.Tint(theme, .1) : on ? Ink(theme.Field) ?? Brushes.Transparent : Brushes.Transparent; if (soft && on) t.Foreground = Style.On(theme.Accent);
            Control inside = t; if (icon != null && soft) { var i = Style.Icon(icon, t.Foreground, size * .85); i.Margin = new Thickness(0, size * .1, size * .4, 0); inside = new StackPanel { Orientation = Orientation.Horizontal, Children = { i, t } }; }
            return new Border { Child = inside, Background = back, BorderThickness = new Thickness(1), BorderBrush = edge, CornerRadius = Style.Round(theme, soft ? 11 : 6), Padding = soft ? new Thickness(size * .7, size * .32) : new Thickness(size * .55, size * .22), Margin = new Thickness(0, 0, size * .35, size * .35), MaxWidth = size * 14, Tag = new Act { Click = click, Edge = edge, Rest = back } };
        }

        Border Box(Field f, string text, string hint, double width)
        {
            bool live = mode == f && !(f == Field.Search && open != null); var c = Color.Parse(theme.Accent);
            var l = new TypeLine { Text = live ? edit.Text : text, Hint = hint, Live = live, Caret = live ? edit.Caret : 0, Anchor = live ? edit.Anchor : 0, Size = size * .95, Font = theme.Font, Ink = Ink(theme.Text), Faint = Ink(theme.Notice), Mark = Ink(theme.Accent), Select = new SolidColorBrush(new Color(110, c.R, c.G, c.B)).ToImmutable() };
            var edge = live && f != Field.Search ? Ink(theme.Accent) : soft ? Brushes.Transparent : Ink(theme.PanelEdge ?? "#4B6373");
            return new Border { Child = l, Background = Ink(theme.Field) ?? Brushes.Transparent, BorderBrush = edge, BorderThickness = new Thickness(1), CornerRadius = Style.Round(theme, soft ? 11 : 6), Padding = soft ? new Thickness(size * .7, size * .3) : new Thickness(size * .5, size * .2), Width = width, Margin = new Thickness(0, 0, size * .35, size * .35), Tag = new Act { Line = l, Field = f, Edge = edge } };
        }

        object asked;   // what "Share" was clicked for; anything else has to be asked again
        void Build()
        {
            if (gone) return; lit = null; var now = Tuple.Create(open, section, tab); if (!now.Equals(asked)) sending = false; asked = now; Side(); Head(); Body(); Foot();
        }

        void Side()
        {
            side.Children.Clear(); double w = size * 12;
            Func<string, int, Section, Border> row = (name, n, s) =>
            {
                bool on = s == section; var count = Words(n.ToString(), .8, true); DockPanel.SetDock(count, Dock.Right); var name1 = Words(name); if (on) name1.FontWeight = FontWeight.SemiBold;
                var line = new DockPanel { Children = { count } }; if (theme.Faces) { var face = s == null ? new Border { Width = size * 1.7, Height = size * 1.7, CornerRadius = new CornerRadius(size * .51), Background = Style.Tint(theme, .14), Child = Style.Icon("gallery", Ink(theme.Text), size) } : Style.Face(name, Style.ColorOf(theme, name), size * 1.7, false); if (s == null) face.Child.HorizontalAlignment = HorizontalAlignment.Center; face.Margin = new Thickness(0, 0, size * .6, 0); DockPanel.SetDock(face, Dock.Left); line.Children.Add(face); } line.Children.Add(name1);
                var back = !on ? Brushes.Transparent : soft ? Style.Tint(theme, .11) : Ink(theme.Field) ?? Brushes.Transparent; var edge = on && !soft ? Ink(theme.Accent) : Brushes.Transparent;
                return new Border { Width = w, Padding = new Thickness(size * .5, size * .35), Background = back, CornerRadius = soft ? Style.Round(theme, 12) : default(CornerRadius), BorderThickness = soft ? new Thickness(1) : new Thickness(3, 0, 0, 0), BorderBrush = edge, Child = line,
                    Tag = new Act { Rest = back, Edge = edge, Label = name, Carry = s, Click = () => Go(s, null), Takes = x => s != null && x != s && (x is Entry || x is Section), Drop = x => { if (x is Entry) Try(() => store.Move((Entry)x, s, "")); else Try(() => store.Shift((Section)x, store.Sections.IndexOf(s) - store.Sections.IndexOf((Section)x))); } } };
            };
            side.Children.Add(row("Everything", store.Entries.Count, null));
            foreach (var s in store.Sections) side.Children.Add(mode == Field.SectionName && s == section ? Box(Field.SectionName, s.Name, "Section name", w) : row(s.Name, store.Entries.Count(e => e.Section == s.Id), s));
            side.Children.Add(mode == Field.NewSection ? Box(Field.NewSection, "", "Section name", w) : Chip("New section", false, () => Begin(Field.NewSection, ""), true, "plus"));
        }

        void Head()
        {
            head.Children.Clear();
            var top = new DockPanel(); var find = Box(Field.Search, search, "Type to search", size * 14); DockPanel.SetDock(find, Dock.Right);
            if (!desktop) { var x = Chip("Close", false, () => { if (Closed != null) Closed(); }, false, "close"); DockPanel.SetDock(x, Dock.Right); top.Children.Add(x); }
            top.Children.Add(find); var title = Words(section == null ? "Everything" : section.Name, soft ? 1.75 : 1.5); title.FontFamily = Style.Title(theme); title.FontWeight = FontWeight.SemiBold; title.Margin = new Thickness(0, 0, size, 0); top.Children.Add(title); head.Children.Add(top);

            var tabs = new WrapPanel();
            if (section != null)
            {
                var s = section; tabs.Children.Add(Chip("All", tab == null, () => Go(s, null))); Drops(tabs, s, "");
                foreach (var t0 in s.Tabs)
                {
                    var t = t0; if (mode == Field.TabName && t == tab) { tabs.Children.Add(Box(Field.TabName, t, "Tab name", size * 10)); continue; }
                    tabs.Children.Add(Chip(t, tab == t, () => Go(s, t))); Drops(tabs, s, t);
                }
                tabs.Children.Add(mode == Field.NewTab ? Box(Field.NewTab, "", "Tab name", size * 10) : Chip("New tab", false, () => Begin(Field.NewTab, ""), true, "plus"));
            }
            if (section != null) tabs.Children.Add(new Border { Width = 1, Height = size * 1.3, Background = Style.Tint(theme, .2), Margin = new Thickness(size * .35, 0, size * .7, size * .35) });
            tabs.Children.Add(Chip("New note", false, () => Begin(Field.Note, ""), true, "note"));
            if (store.Entries.Any(e => e.Done)) tabs.Children.Add(Chip(hideDone ? "Show done" : "Hide done", false, () => { hideDone = !hideDone; Build(); }, true, "check"));
            if (section != null) tabs.Children.Add(Chip("Organize", organize, () => { organize = !organize; Build(); }, !organize, "tidy"));
            if (share != null && section != null && open == null) tabs.Children.Add(Chip("Share", sending, () => { sending = !sending; Build(); }, !sending, "us"));
            head.Children.Add(tabs);
            if (sending && section != null && open == null)
            {
                var es = Found(); int n = Math.Min(es.Length, Bundle.Most); var ask = new WrapPanel(); if (n > 0) ask.Children.Add(Chip(n == 1 ? "Send this one" : es.Length > n ? "Send the newest " + n : "Send these " + n, soft, () => Give(es), false, "us")); ask.Children.Add(Chip("Cancel", false, () => { sending = false; Build(); }, true));
                var what = Words(n == 0 ? "There is nothing here to share." : "Everyone in the room can see and keep what you see here now.", .85, true); what.Margin = new Thickness(size * .3, 0, 0, size * .3); ask.Children.Add(what); head.Children.Add(ask);
            }
            if (mode == Field.Note) head.Children.Add(Box(Field.Note, "", "Write a note, then press Enter", Math.Max(200, Bounds.Width - size * 17)));
            if (!organize || section == null) return;
            var tools = new WrapPanel(); var sec = section; tools.Children.Add(Chip("Rename section", false, () => Begin(Field.SectionName, sec.Name)));
            if (sec.Id != Gallery.General) tools.Children.Add(Chip("Remove section", false, () => { Try(() => store.Remove(sec)); Say("Removed " + sec.Name + ". What was in it is now in " + store.Find(Gallery.General).Name + "."); }));
            if (!string.IsNullOrEmpty(tab)) { var t = tab; tools.Children.Add(Chip("Rename tab", false, () => Begin(Field.TabName, t))); tools.Children.Add(Chip("Remove tab", false, () => { Try(() => store.RemoveTab(sec, t)); Say("Removed " + t + ". What was in it stays in " + sec.Name + "."); })); }
            var help = Words("Drag sections and tabs to reorder them. Drag a picture onto one to move it there.", .85, true); help.Margin = new Thickness(size * .3, 0, 0, size * .3); tools.Children.Add(help); head.Children.Add(tools);
        }

        // Makes the tab that was just added something to drop things on.
        void Drops(WrapPanel tabs, Section s, string t)
        {
            var a = (Act)tabs.Children.Last().Tag; if (t != "") { a.Carry = new KeyValuePair<Section, string>(s, t); a.Label = t; }
            a.Takes = x => x is Entry || t != "" && x is KeyValuePair<Section, string> && ((KeyValuePair<Section, string>)x).Value != t;
            a.Drop = x => { var e = x as Entry; if (e != null) Try(() => store.Move(e, s, t)); else { var other = ((KeyValuePair<Section, string>)x).Value; Try(() => store.ShiftTab(s, other, s.Tabs.IndexOf(t) - s.Tabs.IndexOf(other))); } };
        }

        Entry[] Found() { return store.Look(section, tab, search, hideDone); }

        void Body()
        {
            if (open != null) { body.Child = Big(open); return; }
            var found = Found(); var wrap = new WrapPanel { Margin = new Thickness(0, 0, -size * 1.1, 0) }; double room = Math.Max(200, Bounds.Width - size * (soft ? 15.7 : 15.2)), gap = size * (soft ? 1 : .7); int across = Math.Max(1, (int)((room + gap) / (size * 15))); double w = Math.Floor((room + gap) / across - gap);
            foreach (var e in found.Take(shown)) wrap.Children.Add(Card(e, w, gap));
            if (found.Length == 0)
            {
                var t = Words(search != "" ? "Nothing matches \"" + search + "\"." : hideDone && store.Look(section, tab, "", false).Length > 0 ? "Everything here is done." : "Nothing here yet. Press Ctrl and the chat key to snip something, then click Save.", 1, true); t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(0, size, 0, 0); body.Child = t; return;
            }
            scroll.Content = wrap; body.Child = null; body.Child = scroll;
        }

        Border Card(Entry e, double w, double gap)
        {
            double h = Math.Round(w * .6); var top = new Border { Height = h, Background = soft ? Style.Tint(theme, .07) : Ink(theme.Field) ?? Brushes.Transparent, ClipToBounds = true, CornerRadius = soft ? new CornerRadius(theme.Corner + 1) : default(CornerRadius) }; var under = new StackPanel { Margin = new Thickness(size * (soft ? .2 : .4), size * (soft ? .5 : .3), size * .2, 0), Height = size * 2.9 };
            var home = store.Find(e.Section); var where = section == null ? home.Name + (e.Tab == "" ? "" : ", " + e.Tab) : tab == null ? e.Tab : "";
            var meta = Words((e.Done ? "Done. " : "") + (where == "" ? "" : where + ", ") + When(e.When), .78, true);
            if (e.File != null)
            {
                // Fills the card, unless that would cut away too much of a tall or very wide snip.
                bool fill = soft && e.W >= w * .8 && e.H >= 1 && e.W / e.H > 1.1 && e.W / e.H < 2.6; var i = new Smooth { Stretch = fill ? Stretch.UniformToFill : Stretch.Uniform, StretchDirection = fill ? StretchDirection.Both : StretchDirection.DownOnly }; top.Child = i; Fill(i, top, e); var name = Words(e.Text == "" ? "No description" : e.Text, .95, e.Text == ""); if (soft && e.Text != "") name.FontWeight = FontWeight.SemiBold; under.Children.Add(name);
            }
            else
            {
                var t = Words(e.Text, 1.05); t.TextWrapping = TextWrapping.Wrap; t.VerticalAlignment = VerticalAlignment.Top; t.Margin = new Thickness(size * (soft ? .9 : .6), size * (soft ? .7 : .5)); top.Child = t; under.Children.Add(Words("Note", .95, true)); Paper(top, t, e);
            }
            under.Children.Add(meta); if (e.Done) top.Opacity = .45; var edge = soft ? Brushes.Transparent : Ink(theme.PanelEdge ?? "#4B6373");
            return new Border { Width = w, Margin = new Thickness(0, 0, gap, gap * (soft ? .5 : 1)), BorderThickness = new Thickness(soft ? 0 : 1), BorderBrush = edge, Background = Brushes.Transparent, Child = new StackPanel { Children = { top, under } }, Tag = new Act { Edge = edge, Frame = soft ? top : null, Carry = e, Label = e.Text == "" ? "Picture" : e.Text, Click = () => { open = e; Build(); } } };
        }

        // Notes are colored paper, one color per tab.
        void Paper(Border b, TextBlock t, Entry e) { if (!soft) return; var c = Style.ColorOf(theme, e.Tab == "" ? store.Find(e.Section).Name : e.Tab); b.Background = Ink(c); t.Foreground = Style.On(c); t.FontWeight = FontWeight.SemiBold; }

        async void Fill(Image i, Border frame, Entry e)
        {
            Task<Bitmap> t; var path = store.PathOf(e);
            if (!thumbs.TryGetValue(e.Id, out t)) thumbs[e.Id] = t = Task.Run(async () => { await few.WaitAsync(); try { return Pictures.Decode(Pictures.Read(path), 520); } finally { few.Release(); } });
            try { i.Source = await t; } catch (Exception) { var m = Words("The picture file is missing", .85, true); m.HorizontalAlignment = HorizontalAlignment.Center; frame.Child = m; }
        }

        // One thing on its own, with everything you can do with it.
        Control Big(Entry e)
        {
            var info = new StackPanel { Width = size * 15, Margin = new Thickness(size, 0, 0, 0), Spacing = size * .35 }; var s = store.Find(e.Section);
            if (mode == Field.Words) info.Children.Add(Box(Field.Words, e.Text, "Describe it, then press Enter", size * 15));
            else if (e.File != null) { var t = Words(e.Text == "" ? "No description" : e.Text, 1.05, e.Text == ""); t.TextWrapping = TextWrapping.Wrap; t.MaxLines = 8; info.Children.Add(t); }
            var from = Words((e.From == null ? "" : "From " + e.From + ", ") + When(e.When) + (e.Done ? ", done" : ""), .85, true); from.TextWrapping = TextWrapping.Wrap; info.Children.Add(from);
            var acts = new WrapPanel { Margin = new Thickness(0, size * .5, 0, 0) };
            if (PinAsked != null) acts.Children.Add(Chip("Pin on screen", soft && !sending, () => PinAsked(e), false, "pin"));
            if (share != null) acts.Children.Add(sending ? Chip("Send to everyone", true, () => Give(new[] { e }), false, "us") : Chip("Share", false, () => { sending = true; Build(); }, false, "us"));
            acts.Children.Add(Chip("Copy", false, Copy, false, "copy")); acts.Children.Add(Chip(e.Text == "" ? "Describe" : "Edit text", false, () => Begin(Field.Words, e.Text), false, "edit"));
            acts.Children.Add(Chip(e.Done ? "Not done" : "Mark as done", false, () => Try(() => { e.Done = !e.Done; store.Save(); }), false, "check")); acts.Children.Add(Chip("Delete", false, () => Delete(e), false, "bin")); info.Children.Add(acts);
            var note = Words("In " + s.Name, .85, true); note.Margin = new Thickness(0, size * .7, 0, 0); info.Children.Add(note);
            if (s.Tabs.Count > 0) { var tabs = new WrapPanel(); tabs.Children.Add(Chip("No tab", e.Tab == "", () => Try(() => store.Move(e, s, "")))); foreach (var t0 in s.Tabs) { var t = t0; tabs.Children.Add(Chip(t, e.Tab == t, () => Try(() => store.Move(e, s, t)))); } info.Children.Add(tabs); }
            var step = new WrapPanel { Margin = new Thickness(0, size * .7, 0, 0) }; step.Children.Add(Chip("Back", false, () => { open = null; Build(); })); step.Children.Add(Chip("Newer", false, () => Step(-1))); step.Children.Add(Chip("Older", false, () => Step(1))); info.Children.Add(step);
            var show = new Border { ClipToBounds = true, CornerRadius = soft ? new CornerRadius(theme.Corner + 3) : default(CornerRadius), Background = Ink(theme.Field) ?? Brushes.Transparent, Tag = new Act { Carry = e, Label = e.Text == "" ? "Picture" : e.Text, Edge = Brushes.Transparent } };
            if (e.File == null) { var t = Words(e.Text, 1.4); t.TextWrapping = TextWrapping.Wrap; t.VerticalAlignment = VerticalAlignment.Top; t.Margin = new Thickness(size * 1.3); show.Child = t; Paper(show, t, e); }
            else { var i = new Smooth { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(4) }; show.Child = i; Sharp(i, show, e); }
            var d = new DockPanel(); DockPanel.SetDock(info, Dock.Right); d.Children.Add(info); d.Children.Add(show); return d;
        }

        async void Sharp(Image i, Border frame, Entry e)
        {
            var path = store.PathOf(e); Task<Bitmap> small; if (thumbs.TryGetValue(e.Id, out small) && small.Status == TaskStatus.RanToCompletion) i.Source = small.Result;
            try { i.Source = await Task.Run(() => Pictures.Decode(Pictures.Read(path), 2560)); } catch (Exception) { frame.Child = Words("The picture file is missing", 1, true); }
        }

        void Foot()
        {
            foot.Children.Clear(); foot.Children.Add(notice);
            if (undo != null) { var u = Chip("Undo", false, () => { var e = undo; undo = null; notice.Text = ""; Try(() => store.PutBack(e)); }); u.Margin = default(Thickness); foot.Children.Add(u); }
            else if (string.IsNullOrEmpty(notice.Text) && desktop) { var f = Chip("Open the folder", false, () => { Directory.CreateDirectory(store.Folder); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(store.Folder) { UseShellExecute = true }); }, true); f.Margin = default(Thickness); foot.Children.Add(f); }
        }

        static string When(DateTime utc)
        {
            var t = utc.ToLocalTime(); var now = DateTime.Now; var ago = now - t;
            return ago.TotalSeconds >= 0 && ago.TotalMinutes < 1 ? "just now" : ago.TotalSeconds >= 0 && ago.TotalHours < 1 ? (int)ago.TotalMinutes + " min ago" : t.Date == now.Date ? "today " + t.ToString("t") : t.Date == now.Date.AddDays(-1) ? "yesterday " + t.ToString("t") : t.ToString(t.Year == now.Year ? "d MMM" : "d MMM yyyy", CultureInfo.CurrentCulture);
        }

        // ---- Doing things

        void Go(Section s, string t)
        {
            section = s; tab = t; open = null; shown = Batch; scroll.Offset = default(Vector); if (undo == null) notice.Text = "";
            // New things go where you last looked.
            if (s != null && s.Current != (t ?? "")) { s.Current = t ?? ""; Try(store.Save); }
            Build();
        }

        void Step(int by) { var l = Found(); int i = Array.IndexOf(l, open) + by; if (i < 0 || i >= l.Length) return; open = l[i]; Build(); }

        void Delete(Entry e) { Forget(); var l = Found(); int i = Array.IndexOf(l, e); open = i >= 0 && l.Length > 1 ? l[i + 1 < l.Length ? i + 1 : i - 1] : null; undo = e; Try(() => store.Take(e)); Say(e.File == null ? "Note deleted." : "Picture deleted."); Build(); }

        async void Copy()
        {
            var e = open; if (e == null) return; var clip = TopLevel.GetTopLevel(this).Clipboard;
            try { if (e.File != null) { var p = store.PathOf(e); await clip.SetBitmapAsync(await Task.Run(() => Pictures.Decode(Pictures.Read(p), 4096))); } else await clip.SetTextAsync(e.Text); Say("Copied."); }
            catch (Exception) { Say("Couldn't copy it. Try again."); }
        }

        // Text goes where you are typing; a picture is kept right here.
        async void Paste()
        {
            try
            {
                var clip = TopLevel.GetTopLevel(this).Clipboard; var t = await clip.TryGetTextAsync(); if (gone) return;
                if (!string.IsNullOrEmpty(t)) { Type(t.Replace("\r", "").Replace("\n", " ")); return; }
                var b = await clip.TryGetBitmapAsync(); if (b == null) return;
                var p = await Task.Run(() => Pictures.From(b, "picture")); if (gone) return;
                var s = section ?? store.Find(Gallery.General); Try(() => { store.Add(s, tab, "", p.Data, p.W, p.H, null); Say("Picture added to " + s.Name + "."); });
            }
            catch (Exception) { Say("Another program is using the clipboard. Try again."); }
        }

        // ---- Typing. Without anything else open, it searches.

        public string Typing { get { return edit.Text; } }

        // Over a game that takes focus, and on the desktop, a real text box does the typing, so every language works.
        public TextBox Engine
        {
            get { return engine; }
            set { if (engine != null) engine.PropertyChanged -= Synced; engine = value; if (engine != null) { Push(); engine.PropertyChanged += Synced; } }
        }
        void Push() { if (engine == null) return; syncing = true; engine.Text = edit.Text; engine.CaretIndex = edit.Caret; engine.SelectionStart = edit.Anchor; engine.SelectionEnd = edit.Caret; syncing = false; }
        void Synced(object o, AvaloniaPropertyChangedEventArgs e)
        {
            if (syncing || e.Property != TextBox.TextProperty && e.Property != TextBox.SelectionStartProperty && e.Property != TextBox.SelectionEndProperty && e.Property != TextBox.CaretIndexProperty) return;
            var t = engine.Text ?? ""; if (Idle && t != edit.Text) { Dispatcher.UIThread.Post(Push); return; }
            bool changed = t != edit.Text; if (changed) edit.Set(t);
            if (engine.SelectionStart == engine.SelectionEnd) edit.Point(engine.CaretIndex, false); else { edit.Point(engine.SelectionStart, false); edit.Point(engine.SelectionEnd, true); }
            Typed(changed);
        }
        bool Idle { get { return open != null && mode == Field.Search; } }   // looking at one thing

        void Begin(Field f, string text) { mode = f; edit.Max = f == Field.Note || f == Field.Words ? 1000 : 60; edit.Set(text); if (f != Field.Search) edit.SelectAll(); if (f == Field.SectionName) organize = true; Push(); Build(); }
        void Stop() { if (mode != Field.Search) Begin(Field.Search, search); }

        void Commit()
        {
            var f = mode; var t = edit.Text.Trim(); if (f == Field.Search) return; mode = Field.Search; edit.Set(search); Push();
            if (t != "" || f == Field.Words) Try(() =>
            {
                if (f == Field.NewSection) { var s = store.AddSection(t); if (s != null) { section = s; tab = null; open = null; } }
                else if (f == Field.SectionName) store.Rename(section, t);
                else if (f == Field.NewTab) { if (store.AddTab(section, t)) { tab = section.Tabs.Last(); section.Current = tab; store.Save(); } else Say("There is already a tab called " + t + "."); }
                else if (f == Field.TabName) { int i = section.Tabs.IndexOf(tab); if (store.RenameTab(section, tab, t)) tab = section.Tabs[i]; else Say("There is already a tab called " + t + "."); }
                else if (f == Field.Note) { open = null; store.Add(section ?? store.Find(Gallery.General), tab, Emoji.Expand(t), null, 0, 0, null); }
                else if (f == Field.Words && open != null && (t != "" || open.File != null)) { open.Text = Emoji.Expand(t); store.Save(); }
            });
            Build();
        }

        // After the text or caret changed. Only searching has to look again.
        void Typed(bool text)
        {
            if (mode == Field.Search && text) { search = edit.Text; shown = Batch; scroll.Offset = default(Vector); if (sending) { Build(); return; } Body(); }
            foreach (var l in this.GetVisualDescendants().OfType<TypeLine>().Where(l => l.Live)) { l.Text = edit.Text; l.Caret = edit.Caret; l.Anchor = edit.Anchor; l.InvalidateVisual(); }
        }

        public void Type(string s) { if (Idle) return; if (engine != null) { engine.SelectedText = s; return; } edit.Insert(s); Typed(true); }

        // True when it was used up here.
        public bool Keys(EditKey k, bool shift, bool ctrl)
        {
            if (k == EditKey.Esc) { if (dragging) { down = null; EndDrag(); } else if (mode != Field.Search) Stop(); else if (sending) { sending = false; Build(); } else if (open != null) { open = null; Build(); } else if (search != "") { search = ""; Begin(Field.Search, ""); } else if (Closed != null) Closed(); return true; }
            if (k == EditKey.Enter) { if (mode != Field.Search) Commit(); else if (open == null) { var l = Found(); if (l.Length > 0 && search != "") { open = l[0]; Build(); } } return true; }
            if (k == EditKey.Paste) { Paste(); return true; }
            if (k == EditKey.Copy && edit.Selected == "") { Copy(); return true; }
            if (Idle && (k == EditKey.Left || k == EditKey.Right)) { Step(k == EditKey.Left ? -1 : 1); return true; }
            if (mode == Field.Search && (k == EditKey.Up || k == EditKey.Down)) { Wheel(k == EditKey.Up ? 2 : -2); return true; }
            if (k == EditKey.PageUp || k == EditKey.PageDown) { Wheel(k == EditKey.PageUp ? 6 : -6); return true; }
            if (k == EditKey.Tab) return true;
            if (engine != null || Idle || k == EditKey.None) return false;
            var clip = TopLevel.GetTopLevel(this).Clipboard; if ((k == EditKey.Copy || k == EditKey.Cut) && clip != null) Put(clip, edit.Selected);
            var was = edit.Text; edit.Apply(k, shift, ctrl); Typed(was != edit.Text); return true;
        }
        async void Put(IClipboard clip, string s) { try { if (s != "") await clip.SetTextAsync(s); } catch (Exception) { Say("Another program is using the clipboard. Try again."); } }

        // ---- Mouse

        Border Under(Point p) { var v = Style.At(this, p); while (v != null && v != this) { var b = v as Border; if (b != null && b.Tag is Act) return b; v = v.GetVisualParent(); } return null; }

        void Light(Border b, bool on)
        {
            if (b == null) return; var a = (Act)b.Tag;
            if (!soft) { b.BorderBrush = on ? Ink(theme.Accent) : a.Edge; return; }
            if (a.Frame != null) { a.Frame.BoxShadow = on ? new BoxShadows(new BoxShadow { Spread = 3, Color = Color.Parse(theme.Accent) }) : default(BoxShadows); return; }
            // Something being dragged needs a clearer sign than a tint.
            b.BorderBrush = on && (dragging || a.Line != null) ? Ink(theme.Accent) : a.Edge; if (a.Rest != null) b.Background = on && !(a.Rest is ISolidColorBrush && ((ISolidColorBrush)a.Rest).Color == Color.Parse(theme.Accent)) ? Style.Tint(theme, .2) : a.Rest;
        }

        // Everything was drawn again, so what you point at has to light up again, before anyone sees it without.
        Point? pointed; void Relight() { if (gone || pointed == null || dragging || selecting) return; UpdateLayout(); Move(pointed.Value); }

        public void Move(Point p)
        {
            pointed = p;
            if (selecting) { Pick(p, true); return; }
            if (down != null && down.Carry != null && !dragging && (Math.Abs(p.X - downAt.X) > 8 || Math.Abs(p.Y - downAt.Y) > 8))
            { dragging = true; ghost.IsVisible = true; var t = Words(down.Label, .85); t.Foreground = Style.On(theme.Accent); ghost.Child = t; }
            var b = Under(p); if (dragging) { Canvas.SetLeft(ghost, p.X - Padding.Left + 14); Canvas.SetTop(ghost, p.Y - Padding.Top + 6); if (b != null && !Takes(b)) b = null; }
            if (b == lit) return; Light(lit, false); lit = b; Light(lit, true);
        }
        bool Takes(Border b) { var a = (Act)b.Tag; return a.Takes != null && a.Takes(down.Carry); }

        public void Press(Point p)
        {
            var b = Under(p); var a = b == null ? null : (Act)b.Tag;
            if (a != null && a.Line != null) { if (a.Field != mode || Idle) { Commit(); open = a.Field == Field.Search ? null : open; Begin(a.Field, a.Field == Field.Search ? search : a.Line.Text); UpdateLayout(); } selecting = true; Pick(p, false); return; }
            if (mode != Field.Search) { Commit(); return; }   // clicking elsewhere finishes it
            down = a; downAt = p;
        }

        void Pick(Point p, bool select)
        {
            var l = this.GetVisualDescendants().OfType<TypeLine>().FirstOrDefault(x => x.Live); var at = l == null ? null : this.TranslatePoint(p, l); if (at == null) return;
            edit.Point(l.At(at.Value.X), select); Push(); Typed(false);
        }

        public void Release(Point p)
        {
            selecting = false; var a = down; if (a == null) return;
            var b = Under(p); if (dragging) { bool ok = b != null && Takes(b); down = null; EndDrag(); if (ok) ((Act)b.Tag).Drop(a.Carry); return; }
            down = null; if (b != null && b.Tag == a && a.Click != null) { a.Click(); Relight(); }
        }
        void EndDrag() { dragging = false; ghost.IsVisible = false; Light(lit, false); lit = null; }

        public void Wheel(int notches, Point? at = null)
        {
            var s = at != null && at.Value.X < size * 13.5 ? sideScroll : scroll; double max = Math.Max(0, s.Extent.Height - s.Viewport.Height);
            s.Offset = new Vector(0, Math.Max(0, Math.Min(max, s.Offset.Y - notches * size * 4)));
            if (s == scroll && open == null && s.Offset.Y > max - 200 && notches < 0 && Found().Length > shown) { shown += Batch; Body(); }
        }

        public static EditKey KeyOf(KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Escape: return EditKey.Esc; case Key.Enter: return EditKey.Enter; case Key.Tab: return EditKey.Tab; case Key.Up: return EditKey.Up; case Key.Down: return EditKey.Down; case Key.Left: return EditKey.Left; case Key.Right: return EditKey.Right; case Key.PageUp: return EditKey.PageUp; case Key.PageDown: return EditKey.PageDown;
                case Key.V: return e.KeyModifiers == KeyModifiers.Control ? EditKey.Paste : EditKey.None; case Key.C: return e.KeyModifiers == KeyModifiers.Control ? EditKey.Copy : EditKey.None;
            }
            return EditKey.None;
        }
    }

    // The gallery as an ordinary window, for when no game is running.
    public class GalleryWindow : Window
    {
        public readonly GalleryView View; readonly TextBox engine = new TextBox { Opacity = 0, Width = 200, Height = 30, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

        public GalleryWindow(Gallery store, Theme theme, Action<string> recycle)
        {
            Title = "Timpa gallery"; Width = 1120; Height = 760; MinWidth = 640; MinHeight = 420; WindowStartupLocation = WindowStartupLocation.CenterScreen; Icon = MainWindow.DrawIcon();
            View = new GalleryView(store, theme, 16, null, true) { Recycle = recycle }; Content = new Panel { Children = { engine, View } }; View.Closed += Close; View.Engine = engine;
            AddHandler(PointerMovedEvent, (o, e) => View.Move(e.GetPosition(View)), Avalonia.Interactivity.RoutingStrategies.Tunnel);
            AddHandler(PointerPressedEvent, (o, e) => { e.Handled = true; engine.Focus(); if (e.GetCurrentPoint(View).Properties.IsLeftButtonPressed) View.Press(e.GetPosition(View)); }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            AddHandler(PointerReleasedEvent, (o, e) => { e.Handled = true; if (e.InitialPressMouseButton == MouseButton.Left) View.Release(e.GetPosition(View)); }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            AddHandler(PointerWheelChangedEvent, (o, e) => { e.Handled = true; View.Wheel(Math.Sign(e.Delta.Y), e.GetPosition(View)); }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            AddHandler(KeyDownEvent, (o, e) => { if (View.Keys(GalleryView.KeyOf(e), e.KeyModifiers == KeyModifiers.Shift, e.KeyModifiers == KeyModifiers.Control)) e.Handled = true; }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            Activated += delegate { engine.Focus(); }; Closed += delegate { View.Leave(); };
        }
    }
}
