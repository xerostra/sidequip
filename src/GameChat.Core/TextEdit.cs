using System;
using System.Collections.Generic;
using System.Globalization;

namespace GameChat
{
    public enum EditKey { None, Back, Delete, Left, Right, Home, End, Up, Down, PageUp, PageDown, Tab, SelectAll, Copy, Cut, Paste, Undo, Place, Pin, Snip, Gallery, Enter, Esc, Quick }

    // A one-line text editor without a window: used while the game keeps the real keyboard focus.
    public class TextEdit
    {
        public string Text { get; private set; }
        public int Caret { get; private set; }
        public int Anchor { get; private set; }
        public int Max = 1000;
        readonly Stack<KeyValuePair<string, int>> undo = new Stack<KeyValuePair<string, int>>();

        public TextEdit() { Text = ""; }
        public int Start { get { return Math.Min(Caret, Anchor); } }
        public int End { get { return Math.Max(Caret, Anchor); } }
        public string Selected { get { return Text.Substring(Start, End - Start); } }

        public void Set(string text) { undo.Clear(); Text = text; Caret = Anchor = text.Length; }

        public void Insert(string s)
        {
            int room = Max - (Text.Length - (End - Start));
            if (s.Length > room) { s = s.Substring(0, Math.Max(0, room)); if (s.Length > 0 && char.IsHighSurrogate(s[s.Length - 1])) s = s.Substring(0, s.Length - 1); }
            if (s != "") Replace(Start, End, s);
        }

        // Swaps out the characters just before the caret, for completing a shortcode.
        public void ReplaceBefore(int count, string s) { Replace(Math.Max(0, Caret - count), Caret, s); }

        void Replace(int from, int to, string s)
        {
            if (from == to && s == "") return;
            undo.Push(new KeyValuePair<string, int>(Text, Caret));
            Text = Text.Substring(0, from) + s + Text.Substring(to); Caret = Anchor = from + s.Length;
        }

        public void Apply(EditKey key, bool shift, bool ctrl)
        {
            bool some = Caret != Anchor;
            switch (key)
            {
                case EditKey.Back: if (some) Replace(Start, End, ""); else Replace(ctrl ? WordLeft() : Prev(Caret), Caret, ""); break;
                case EditKey.Delete: if (some) Replace(Start, End, ""); else { int to = ctrl ? WordRight() : Next(Caret); Replace(Caret, to, ""); } break;
                case EditKey.Left: Move(some && !shift && !ctrl ? Start : ctrl ? WordLeft() : Prev(Caret), shift); break;
                case EditKey.Right: Move(some && !shift && !ctrl ? End : ctrl ? WordRight() : Next(Caret), shift); break;
                case EditKey.Home: Move(0, shift); break;
                case EditKey.End: Move(Text.Length, shift); break;
                case EditKey.SelectAll: Anchor = 0; Caret = Text.Length; break;
                case EditKey.Cut: if (some) Replace(Start, End, ""); break;
                case EditKey.Undo: if (undo.Count > 0) { var u = undo.Pop(); Text = u.Key; Caret = Anchor = u.Value; } break;
            }
        }

        // From the mouse.
        public void Point(int at, bool select) { at = Math.Max(0, Math.Min(Text.Length, at)); if (at > 0 && at < Text.Length) at = Next(Prev(at)); Move(at, select); }
        public void SelectAll() { Anchor = 0; Caret = Text.Length; }

        void Move(int to, bool select) { Caret = to; if (!select) Anchor = to; }

        // Whole visible characters, so an emoji made of several code points is one step.
        int Next(int i) { return i >= Text.Length ? i : i + StringInfo.GetNextTextElementLength(Text, i); }
        int Prev(int i) { int at = 0; while (at < i) { int n = Next(at); if (n >= i) return at; at = n; } return 0; }
        int WordLeft() { int i = Caret; while (i > 0 && Text[i - 1] == ' ') i--; while (i > 0 && Text[i - 1] != ' ') i--; return i; }
        int WordRight() { int i = Caret; while (i < Text.Length && Text[i] != ' ') i++; while (i < Text.Length && Text[i] == ' ') i++; return i; }
    }
}
