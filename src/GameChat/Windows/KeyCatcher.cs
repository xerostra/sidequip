using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace GameChat.Windows
{
    // Catches typing while the game stays the active window. The keyboard hook exists only
    // while the chat is open. Everything here runs on the platform thread.
    internal class KeyCatcher
    {
        delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc p, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern short GetKeyState(int vk);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, StringBuilder buf, int size, uint flags, IntPtr layout);

        const int Back = 0x08, Tab = 0x09, Enter = 0x0D, Caps = 0x14, Esc = 0x1B, End = 0x23, Home = 0x24, Left = 0x25, Right = 0x27,
            PrintScreen = 0x2C, Delete = 0x2E, LWin = 0x5B, RWin = 0x5C, LShift = 0xA0, RShift = 0xA1, LCtrl = 0xA2, RCtrl = 0xA3, LAlt = 0xA4, RAlt = 0xA5, Packet = 0xE7;

        public event Action<string> Typed;
        public event Action<EditKey, bool, bool> Edited;
        public event Action<bool> Finishing;
        public event Action Finished;
        public event Action<int, bool, bool, bool> Asked;   // key, ctrl, alt, shift

        readonly HookProc proc;
        readonly Action<Action> post; readonly Timer drainLimit;
        IntPtr hook, layout, front;
        int chatKey, ending;
        bool draining, caps; public volatile bool Hold, Asking;   // Enter and Esc are ordinary keys, for things on top of the chat
        readonly HashSet<int> held = new HashSet<int>();        // down before chat opened: the game must see their release
        readonly HashSet<int> swallowed = new HashSet<int>();   // pressed in chat: the game must see neither press nor release
        readonly HashSet<int> mods = new HashSet<int>();
        uint deadVk, deadScan; byte[] deadState;

        public KeyCatcher(Action<Action> post)
        {
            this.post = post; proc = OnHook;
            drainLimit = new Timer(delegate { post(() => { if (draining) Unhook(); }); });
        }

        public bool Start(int chatKey, IntPtr layout, IntPtr front)
        {
            drainLimit.Change(Timeout.Infinite, Timeout.Infinite);
            this.chatKey = chatKey; this.layout = layout; this.front = front;
            draining = false; ending = 0; deadState = null; Hold = Asking = false;
            held.Clear(); mods.Clear();
            if (hook == IntPtr.Zero) { swallowed.Clear(); hook = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0); }
            if (hook == IntPtr.Zero) return false;
            for (int vk = 8; vk < 255; vk++)
                if ((vk < 0x10 || vk > 0x12) && (GetAsyncKeyState(vk) & 0x8000) != 0) { held.Add(vk); if (IsMod(vk)) mods.Add(vk); }
            held.Add(chatKey);   // still physically down, but Windows hides hotkeys from the key state
            caps = (GetKeyState(Caps) & 1) != 0;
            return true;
        }

        // Stop catching new keys, but keep hiding the ones typed in chat until they are let go.
        public void Drain()
        {
            if (hook == IntPtr.Zero || draining) return;
            draining = true;
            if (swallowed.Count == 0) Unhook(); else drainLimit.Change(2000, Timeout.Infinite);
        }

        void Unhook()
        {
            drainLimit.Change(Timeout.Infinite, Timeout.Infinite);
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero; draining = false; swallowed.Clear();
        }

        static bool IsMod(int vk) { return vk >= LShift && vk <= RAlt || vk == LWin || vk == RWin; }

        IntPtr OnHook(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0)
            {
                int msg = w.ToInt32();
                if (OnKey(Marshal.ReadInt32(l), (uint)Marshal.ReadInt32(l, 4), msg == 0x100 || msg == 0x104)) return new IntPtr(1);
            }
            return CallNextHookEx(IntPtr.Zero, code, w, l);
        }

        // Someone who has just switched to another window, say to type a password, must not be typing into the chat.
        bool Elsewhere() { if (hook == IntPtr.Zero) return false; var f = GetForegroundWindow(); if (f == front) return false; uint pid; GetWindowThreadProcessId(f, out pid); return pid != Environment.ProcessId; }

        // Returns true to hide the key from the game.
        bool OnKey(int vk, uint scan, bool down)
        {
            if (draining)
            {
                if (down) return swallowed.Contains(vk);
                bool mine = swallowed.Remove(vk);
                if (swallowed.Count == 0) post(() => { if (draining && swallowed.Count == 0) Unhook(); });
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

            string s = vk == Packet ? ((char)scan).ToString() : Translate((uint)vk, scan, shift, altGr);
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

        string Translate(uint vk, uint scan, bool shift, bool altGr)
        {
            var state = new byte[256];
            if (shift) state[0x10] = state[LShift] = 0x80;
            if (altGr) state[0x11] = state[0x12] = state[LCtrl] = state[RAlt] = 0x80;
            if (caps) state[Caps] = 1;
            var buf = new StringBuilder(16);
            int n;
            if (deadState != null)   // second half of an accent such as ´ + e
            {
                ToUnicodeEx(deadVk, deadScan, deadState, buf, 16, 0, layout);
                deadState = null; buf = new StringBuilder(16);
                n = ToUnicodeEx(vk, scan, state, buf, 16, 0, layout);
            }
            else
            {
                n = ToUnicodeEx(vk, scan, state, buf, 16, 4 /* leave system state alone */, layout);
                if (n < 0) { deadVk = vk; deadScan = scan; deadState = state; return ""; }
            }
            if (n <= 0) return "";
            var s = new StringBuilder();
            foreach (char c in buf.ToString(0, Math.Min(n, buf.Length))) if (!char.IsControl(c)) s.Append(c);
            return s.ToString();
        }
    }
}
