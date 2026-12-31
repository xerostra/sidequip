using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace GameChat.Windows
{
    // Catches typing while the game stays the active window. The keyboard hook exists only
    // while the chat is open.
    internal class KeyCatcher : Typing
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

        readonly HookProc proc;
        IntPtr hook, layout; const int Packet = 0xE7;
        uint deadVk, deadScan; byte[] deadState;

        public KeyCatcher(Action<Action> post) : base(post) { proc = OnHook; }

        public bool Start(int chatKey, IntPtr layout, IntPtr front) { this.layout = layout; deadState = null; return Start(chatKey, front); }
        protected override bool Taken { get { return hook != IntPtr.Zero; } }
        protected override bool Take() { hook = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0); return Taken; }
        protected override void Release() { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
        protected override IEnumerable<int> Down() { for (int vk = 8; vk < 255; vk++) if ((vk < 0x10 || vk > 0x12) && (GetAsyncKeyState(vk) & 0x8000) != 0) yield return vk; }
        public static bool IsDown(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }
        protected override bool CapsOn { get { return (GetKeyState(Caps) & 1) != 0; } }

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
        protected override bool Elsewhere() { if (hook == IntPtr.Zero) return false; var f = GetForegroundWindow(); if (f == front) return false; uint pid; GetWindowThreadProcessId(f, out pid); return pid != Environment.ProcessId; }

        protected override string Translate(int key, uint scan, bool shift, bool altGr)
        {
            if (key == Packet) return ((char)scan).ToString(); uint vk = (uint)key;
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
