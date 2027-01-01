using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameChat
{
    // Putting a widget together from parts. The widget itself stays in view next to this, and follows everything right away.
    public partial class WidgetView
    {
        const double Broad = 306; Pin was; bool kept, carried; Part chosen, moving; TextBlock sum; readonly List<Border> lines = new List<Border>();
        public event Action Shown;   // the widget looks different now
        bool Own { get { return kind == "own"; } }
        void See() { if (Shown != null) Shown(); }

        string[] OwnFields
        {
            get
            {
                var f = new List<string> { "name" }; if (chosen == null) return f.ToArray(); if (chosen.Type != "bar") f.Add("text"); if (chosen.Type == "number") f.Add("now"); if (chosen.Type == "number" || chosen.Type == "bar") f.Add("most"); for (int i = 0; i < chosen.Steps.Count; i++) f.Add("by" + i); return f.ToArray();
            }
        }
        Part Limited { get { return chosen.Type == "bar" ? GameChat.Own.Number(pin, chosen.Of) : chosen; } }
        Step StepOf(string f) { return chosen.Steps[int.Parse(f.Substring(2))]; }
        int Room(string f) { return f != "text" ? 9 : chosen.Type == "text" ? 200 : 40; }
        string Said(string f) { return f == "name" ? pin.Message.Text : f == "text" ? chosen.Text : f == "now" ? chosen.Count.ToString() : f == "most" ? Limited.Most == 0 ? "" : Limited.Most.ToString() : Math.Abs(StepOf(f).By).ToString(); }
        string Store(string f, string t)
        {
            if (f == "name") pin.Message.Text = Widget.Clean(t); else if (f == "text") chosen.Text = Widget.Clean(t); else return f == "now" ? GameChat.Own.SetNow(chosen, t) : f == "most" ? GameChat.Own.SetMost(Limited, t, chosen.Type == "bar") : GameChat.Own.SetBy(StepOf(f), t); return null;
        }
        void KeepOwn() { trouble = ""; if (at == null) return; trouble = Store(at, Emoji.Expand(edit.Text)) ?? ""; said[at] = Said(at); See(); }
        void TypedOwn() { if (at == null) return; Store(at, edit.Text); if (sum != null) sum.Text = GameChat.Own.Say(pin, chosen); See(); if (Grown != null) Grown(); }

        void Choose(Part p) { Keep(); var no = trouble; at = null; chosen = p == chosen ? null : p; var f = OwnFields; Begin(f[f.Length > 1 ? 1 : 0]); if (no != "") { trouble = no; Build(); } }
        void AddPart(string type) { Keep(); var no = GameChat.Own.Add(pin, type); if (no != null) { trouble = no; Build(); return; } at = null; chosen = null; See(); Choose(pin.Parts.Last()); }
        void RemovePart() { at = null; GameChat.Own.Remove(pin, chosen); chosen = null; See(); Begin("name"); }
        void Alter(Action a) { Keep(); at = null; a(); See(); Begin("text"); }   // something other than its words

        void OwnKey(string key)
        {
            if (key == "") { trouble = "That key can't be used by itself, because games need it. Try F1 to F11, the number pad, or a key together with Ctrl or Alt."; return; } if (key == null || (trouble = Refuse(key) ?? "") != "") return;
            var o = pin.Parts.FirstOrDefault(x => x != chosen && x.Key == key); if (o != null) { trouble = Hotkey.Label(key) + " is already used for " + GameChat.Own.Say(pin, o) + "."; return; } chosen.Key = key; See();
        }

        void FinishOwn() { Keep(); if (trouble != "") { edit.SelectAll(); Push(); Build(); return; } if (pin.Parts.Count == 0) { trouble = "Add a part first."; Build(); return; } GameChat.Own.Tidy(pin); kept = true; Changed(pin); Close(); }

        // ---- Another order, by dragging. They are all closed then, so every line is equally high.

        bool Carry(Point p)
        {
            if (moving == null) return false; if (!carried) { if (Math.Abs(p.Y - grabbed.Y) < 7) return true; carried = true; Keep(); at = null; chosen = null; Build(); }
            UpdateLayout(); int to = 0; for (int i = 0; i < lines.Count; i++) if (pin.Parts[i] != moving) { var m = lines[i].TranslatePoint(new Point(0, lines[i].Bounds.Height / 2), this); if (m != null && m.Value.Y < p.Y) to++; }
            if (pin.Parts.IndexOf(moving) != to) { pin.Parts.Remove(moving); pin.Parts.Insert(to, moving); See(); Build(); } return true;
        }
        bool Drop() { bool was0 = carried; moving = null; carried = false; if (was0) { pressed = null; Begin("name"); } return was0; }

        // ---- Drawing

        static string Short(string s) { return s.Length > 14 ? s.Substring(0, char.IsHighSurrogate(s[12]) ? 12 : 13).TrimEnd() + "\u2026" : s; }
        StackPanel Row(params Control[] all) { var r = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 6, 0, 0) }; foreach (var c in all) r.Children.Add(c); return r; }
        Border Spot(string f, double width, string hint) { var b = Box(f, width, 15, hint); b.HorizontalAlignment = HorizontalAlignment.Left; return b; }

        void BuildOwn()
        {
            foreach (var f in OwnFields) if (f != at) said[f] = Said(f); lines.Clear(); sum = null; all.Children.Add(Spot("name", Broad, "Name your widget"));
            foreach (var x in pin.Parts)
            {
                var p = x; bool on = p == chosen; var type = Words(char.ToUpperInvariant(p.Type[0]) + p.Type.Substring(1), 13); type.FontWeight = FontWeight.SemiBold; type.Width = 58; DockPanel.SetDock(type, Dock.Left); var s = Words(GameChat.Own.Say(pin, p), 13, .8); s.TextWrapping = TextWrapping.NoWrap; s.TextTrimming = TextTrimming.CharacterEllipsis; if (on) sum = s;
                var line = new Border { Child = new DockPanel { Children = { type, s } }, Width = Broad, Height = 30, Padding = new Thickness(8, 0), Margin = new Thickness(0, 6, 0, 0), CornerRadius = Style.Round(theme, 8), Background = Tint(p == moving && carried ? .3 : on ? .17 : .08), Tag = new Act { Click = () => Choose(p), Part = p } }; lines.Add(line); all.Children.Add(line); if (on) Open();
            }
            var add = Words("Add a part", 13); add.Margin = new Thickness(1, 12, 0, 0); add.HorizontalAlignment = HorizontalAlignment.Left; all.Children.Add(add); all.Children.Add(Row(GameChat.Own.Types.Select(t => (Control)Chip(char.ToUpperInvariant(t[0]) + t.Substring(1), false, () => AddPart(t))).ToArray()));
            var tip = Words(trouble != "" ? trouble : pin.Parts.Count > 1 ? "Click a part to change it, or drag it to another place. Keys work while the chat is closed." : "Click a part to change it. Keys work while the chat is closed.", trouble != "" ? 13 : 12, trouble != "" ? 1 : .75); if (trouble != "") tip.FontWeight = FontWeight.SemiBold; tip.MaxWidth = Broad; tip.HorizontalAlignment = HorizontalAlignment.Left; tip.Margin = new Thickness(1, 8, 0, 0); all.Children.Add(tip);
            var done = Chip("Done", true, Finish); done.HorizontalAlignment = HorizontalAlignment.Left; done.Margin = new Thickness(0, 9, 0, 0); all.Children.Add(done); if (Grown != null) Grown();
        }

        // What can be changed about the chosen part, right under it.
        void Open()
        {
            var p = chosen; var inside = new StackPanel { Margin = new Thickness(8, 0, 0, 4) }; all.Children.Add(inside); double wide = Broad - 8; var numbers = GameChat.Own.Numbers(pin).ToList(); Func<string, string> after = id => numbers[(numbers.FindIndex(n => n.Id == id) + 1) % numbers.Count].Id;
            if (p.Type != "bar") { var t = Spot("text", wide, p.Type == "text" ? "What it says" : p.Type == "number" ? "What you count" : "What the button says"); t.Margin = new Thickness(0, 6, 0, 0); inside.Children.Add(t); }
            if (p.Type == "text") inside.Children.Add(Row(Chip("Normal", !p.Big, () => Alter(() => p.Big = false)), Chip("Big", p.Big, () => Alter(() => p.Big = true))));
            if (p.Type == "number") inside.Children.Add(Row(Words("Now", 13), Spot("now", 92, "0"), Words("Up to", 13), Spot("most", 92, "No end")));
            if (p.Type == "bar") inside.Children.Add(Row(Words("Follows", 13), Chip(Short(GameChat.Own.Name(pin, p.Of)), false, () => { Keep(); at = null; p.Of = after(p.Of); if (Limited.Most == 0) Limited.Most = Math.Max(10, Limited.Count); See(); Begin("most"); }), Words("Full at", 13), Spot("most", 80, "10")));
            for (int i = 0; i < p.Steps.Count; i++)
            {
                var s = p.Steps[i]; var r = Row(Chip(s.Set ? "Sets" : s.By < 0 ? "Takes from" : "Adds to", false, () => Alter(() => GameChat.Own.Turn(s))), Chip(Short(GameChat.Own.Name(pin, s.Of)), false, () => Alter(() => s.Of = after(s.Of))), Spot("by" + i, 62, "1")); if (s.Set) r.Children.Insert(2, Words("to", 13)); if (p.Steps.Count > 1) r.Children.Add(Chip("", false, () => Alter(() => p.Steps.Remove(s)), "close")); inside.Children.Add(r);
            }
            if (p.Type == "button" && p.Steps.Count < numbers.Count) { var more = Row(Chip("Change another number too", false, () => Alter(() => p.Steps.Add(new Step { Of = numbers.First(n => p.Steps.All(s => s.Of != n.Id)).Id, By = 1 })), "plus")); inside.Children.Add(more); }
            var last = Row(); if (p.Type == "number" || p.Type == "button") { bool now = asking == "part"; var does = p.Type == "number" ? "adds one" : "presses it"; last.Children.Add(Chip(now ? "Press a key now" : p.Key == null ? "Key that " + does : Hotkey.Label(p.Key) + " " + does, now, () => { Keep(); asking = "part"; trouble = ""; Tell(true); })); if (p.Key != null && !now) last.Children.Add(Chip("", false, () => { p.Key = null; See(); Build(); }, "close")); }
            last.Children.Add(Chip("Remove", false, RemovePart, "bin")); inside.Children.Add(last);
        }
    }
}
