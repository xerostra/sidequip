using System;
using System.Collections.Generic;
using System.Threading;

namespace GameChat
{
    // The rules for typing while the game stays the active window, the same on every system. Keys go by their
    // Windows numbers. A system's own part takes the keyboard, and everything runs on its platform thread.
    public abstract class Typing
    {
        protected const int Back = 0x08, Tab = 0x09, Enter = 0x0D, Caps = 0x14, Esc = 0x1B, End = 0x23, Home = 0x24, Left = 0x25, Right = 0x27,
            PrintScreen = 0x2C, Delete = 0x2E, LWin = 0x5B, RWin = 0x5C, LShift = 0xA0, RShift = 0xA1, LCtrl = 0xA2, RCtrl = 0xA3, LAlt = 0xA4, RAlt = 0xA5;

        public event Action<string> Typed;
        public event Action<EditKey, bool, bool> Edited;
        public event Action<bool> Finishing;
        public event Action Finished;
        public event Action<int, bool, bool, bool> Asked;   // key, ctrl, alt, shift

        readonly Action<Action> post; readonly Timer drainLimit;
        protected IntPtr front; protected int chatKey, ending; protected bool draining, caps; bool guessed;
        public volatile bool Hold, Asking;   // Enter and Esc are ordinary keys, for things on top of the chat
        protected readonly HashSet<int> held = new HashSet<int>();        // down before chat opened: the game must see their release
        protected readonly HashSet<int> swallowed = new HashSet<int>();   // pressed in chat: the game must see neither press nor release
        protected readonly HashSet<int> mods = new HashSet<int>();

        protected Typing(Action<Action> post) { this.post = post; drainLimit = new Timer(delegate { post(() => { if (draining) End0(); }); }); }

        // What each system does its own way
        protected abstract bool Taken { get; }
        protected abstract bool Take();
        protected abstract void Release();
        protected abstract IEnumerable<int> Down();             // held right now
        protected abstract bool CapsOn { get; }
        protected abstract bool Elsewhere();                    // another program has come forward
        protected abstract string Translate(int vk, uint scan, bool shift, bool altGr);

        // The Windows number of a key by the name it has in the settings.
        public static int CodeOf(string n)
        {
            if (n.Length == 1) return n[0]; if (n == "Oem3") return 0xC0; if (n == "Oem5") return 0xDC; if (n == "Oem8") return 0xDF; if (n == "Oem102") return 0xE2; if (n.Length == 2 && n[0] == 'D') return n[1]; if (n[0] == 'F' && char.IsDigit(n[1])) return 0x6F + int.Parse(n.Substring(1)); if (n.StartsWith("NumPad")) return 0x60 + n[6] - '0';
            switch (n)
            {
                case "Multiply": return 0x6A; case "Add": return 0x6B; case "Subtract": return 0x6D; case "Decimal": return 0x6E; case "Divide": return 0x6F; case "Insert": return 0x2D; case "Delete": return 0x2E; case "Home": return 0x24; case "End": return 0x23; case "PageUp": return 0x21; case "PageDown": return 0x22;
                case "Pause": return 0x13; case "Scroll": return 0x91; case "Left": return 0x25; case "Up": return 0x26; case "Right": return 0x27; case "Down": return 0x28; case "OemPlus": return 0xBB; case "OemComma": return 0xBC; case "OemMinus": return 0xBD; default: return 0xBE;
            }
        }

        protected bool Start(int chatKey, IntPtr front)
        {
            drainLimit.Change(Timeout.Infinite, Timeout.Infinite); this.chatKey = chatKey; this.front = front;
            draining = false; ending = 0; Hold = Asking = false; held.Clear(); mods.Clear();
            if (!Taken) { swallowed.Clear(); if (!Take()) return false; }
            foreach (var vk in Down()) { held.Add(vk); if (IsMod(vk)) mods.Add(vk); } caps = CapsOn;
            guessed = held.Add(chatKey);   // still physically down, but systems can hide hotkeys from the key state
            return true;
        }

        // The chat key was let go before the chat had opened. Without this its next press would count as still the first one.
        protected internal void LetUp() { if (guessed) held.Remove(chatKey); guessed = false; }

        // Stop catching new keys, but keep hiding the ones typed in chat until they are let go.
        public void Drain()
        {
            if (!Taken || draining) return;
            draining = true;
            if (swallowed.Count == 0) End0(); else drainLimit.Change(2000, Timeout.Infinite);
        }

        void End0() { drainLimit.Change(Timeout.Infinite, Timeout.Infinite); if (Taken) Release(); draining = false; swallowed.Clear(); }

        static bool IsMod(int vk) { return vk >= LShift && vk <= RAlt || vk == LWin || vk == RWin; }

        // Returns true to hide the key from the game.
        protected bool OnKey(int vk, uint scan, bool down)
        {
            if (draining)
            {
                if (down) return swallowed.Contains(vk);
                bool mine = swallowed.Remove(vk);
                if (swallowed.Count == 0) post(() => { if (draining && swallowed.Count == 0) End0(); });
                return mine;
            }
            if (!down)
            {
                mods.Remove(vk);
                if (held.Remove(vk)) return false;
                bool ours = swallowed.Remove(vk);
                if (ours && ending == vk) { Drain(); if (Finished != null) Finished(); }
                return ours;
            }
            if (Elsewhere()) return false;
            if (held.Contains(vk)) return true;   // auto-repeat of a key held since before the chat opened
            if (IsMod(vk)) mods.Add(vk);
            bool win = mods.Contains(LWin) || mods.Contains(RWin), alt = mods.Contains(LAlt);
            // Leave Windows shortcuts, Alt+Tab, screenshots and media keys alone. Alt+F4 is not passed on.
            if (win || vk == LAlt || alt && (vk == Tab || vk == Esc) || vk == PrintScreen || vk >= 0xA6 && vk <= 0xB7) return false;

            bool again = !swallowed.Add(vk); if (again && (vk == Enter || vk == Esc || vk == chatKey)) return true;   // still held from its last use
            if (Asking && ending == 0 && !IsMod(vk))
            {
                if (!again) { Asking = false; if (Asked != null) Asked(vk, mods.Contains(LCtrl) || mods.Contains(RCtrl), alt || mods.Contains(RAlt), mods.Contains(LShift) || mods.Contains(RShift)); }
                return true;
            }
            if (vk == chatKey && vk != 0x73 && alt && ending == 0) { if (Edited != null) Edited(EditKey.Quick, false, false); return true; }
            if (ending != 0 || IsMod(vk) || alt) return true;
            if (vk == Caps) { caps = !caps; return true; }
            if (vk == chatKey && (mods.Contains(LCtrl) || mods.Contains(RCtrl))) { if (Edited != null) Edited(EditKey.Snip, false, true); return true; }
            if (vk == chatKey && (mods.Contains(LShift) || mods.Contains(RShift))) { if (Edited != null) Edited(EditKey.Gallery, true, false); return true; }
            if (Hold && (vk == Enter || vk == Esc)) { if (Edited != null) Edited(vk == Enter ? EditKey.Enter : EditKey.Esc, false, false); return true; }
            if (vk == Enter || vk == Esc || vk == chatKey) { ending = vk; if (Finishing != null) Finishing(vk == Enter); return true; }

            bool shift = mods.Contains(LShift) || mods.Contains(RShift);
            bool altGr = mods.Contains(RAlt);
            bool ctrl = (mods.Contains(LCtrl) || mods.Contains(RCtrl)) && !altGr;
            var edit = ToEdit(vk, ctrl);
            if (edit != EditKey.None || ctrl) { if (edit != EditKey.None && Edited != null) Edited(edit, shift, ctrl); return true; }

            string s = Translate(vk, scan, shift, altGr);
            if (s != "" && Typed != null) Typed(s);
            return true;
        }

        static EditKey ToEdit(int vk, bool ctrl)
        {
            switch (vk)
            {
                case Back: return EditKey.Back; case Delete: return EditKey.Delete; case Left: return EditKey.Left; case Right: return EditKey.Right;
                case Home: return EditKey.Home; case End: return EditKey.End; case 0x26: return EditKey.Up; case 0x28: return EditKey.Down;
                case 0x21: return EditKey.PageUp; case 0x22: return EditKey.PageDown; case Tab: return EditKey.Tab; case 0x71: return EditKey.Place;   // F2
            }
            if (ctrl) switch (vk) { case 'A': return EditKey.SelectAll; case 'C': return EditKey.Copy; case 'X': return EditKey.Cut; case 'V': return EditKey.Paste; case 'Z': return EditKey.Undo; case 'P': return EditKey.Pin; case 'G': return EditKey.Gallery; }
            return EditKey.None;
        }
    }
}
