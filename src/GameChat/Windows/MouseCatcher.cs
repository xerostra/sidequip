using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace GameChat.Windows
{
    // Hands the mouse to the chat while it is open. The real pointer stays where it was, so the game keeps
    // showing whatever is under it. Everything here runs on the platform thread.
    internal class MouseCatcher
    {
        struct POINT { public int X, Y; }
        delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc p, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        public event Action<int, int> Moved;
        public event Action<int, bool> Button;   // 0 left, 1 right; down
        public event Action<int> Wheel;          // notches, up is positive

        readonly HookProc proc; readonly Action<Action> post; readonly Timer drainLimit;
        readonly HashSet<int> pressed = new HashSet<int>();   // the game must see neither press nor release
        IntPtr hook, front; bool draining;

        public MouseCatcher(Action<Action> post) { this.post = post; proc = OnHook; drainLimit = new Timer(delegate { post(() => { if (draining) Unhook(); }); }); }

        public bool Start(IntPtr front)
        {
            this.front = front; draining = false; drainLimit.Change(Timeout.Infinite, Timeout.Infinite);
            if (hook == IntPtr.Zero) { pressed.Clear(); hook = SetWindowsHookEx(14, proc, GetModuleHandle(null), 0); }
            return hook != IntPtr.Zero;
        }

        public void Stop() { if (hook == IntPtr.Zero) return; draining = true; if (pressed.Count == 0) Unhook(); else drainLimit.Change(2000, Timeout.Infinite); }
        void Unhook() { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; draining = false; pressed.Clear(); }

        IntPtr OnHook(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0 && OnMouse(w.ToInt32(), Marshal.ReadInt32(l), Marshal.ReadInt32(l, 4), Marshal.ReadInt32(l, 8))) return new IntPtr(1);
            return CallNextHookEx(IntPtr.Zero, code, w, l);
        }

        // Never hold the mouse once another program has come forward.
        bool Ours() { var f = GetForegroundWindow(); if (f == front) return true; uint pid; GetWindowThreadProcessId(f, out pid); return pid == Environment.ProcessId; }

        // Returns true to hide it from the game.
        bool OnMouse(int m, int x, int y, int data)
        {
            int button = m == 0x201 || m == 0x202 ? 0 : m == 0x204 || m == 0x205 ? 1 : m == 0x207 || m == 0x208 ? 2 : m == 0x20B || m == 0x20C ? 3 + (data >> 16) : -1;
            bool down = m == 0x201 || m == 0x204 || m == 0x207 || m == 0x20B;
            if (button >= 0 && !down)
            {
                if (!pressed.Remove(button)) return false;   // held since before chat opened
                if (draining) { if (pressed.Count == 0) post(() => { if (draining && pressed.Count == 0) Unhook(); }); }
                else if (button < 2 && Button != null) Button(button, false);
                return true;
            }
            if (draining || !Ours()) return false;
            if (button >= 0) { pressed.Add(button); if (button < 2 && Button != null) Button(button, true); }
            else if (m == 0x200) { POINT now; GetCursorPos(out now); if ((x != now.X || y != now.Y) && Moved != null) Moved(x - now.X, y - now.Y); }
            else if (m == 0x20A) { if (Wheel != null) Wheel(Math.Sign(data >> 16)); }
            return true;
        }
    }
}
