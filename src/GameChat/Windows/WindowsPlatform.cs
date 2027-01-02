using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Avalonia;
using Avalonia.Controls;

// Only from the Windows folder, never a file with the same name lying next to the app.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace GameChat.Windows
{
    [SupportedOSPlatform("windows")]
    public class WindowsPlatform : IPlatform
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr w, l; public uint time; public int x, y; public uint extra; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int size; public RECT monitor, work; public uint flags; }
        delegate IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct WNDCLASS { public uint style; public WndProc proc; public int c1, c2; public IntPtr instance, icon, cursor, back; public string menu, name; }

        [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
        [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);
        [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG m);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint m, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint f);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClass(ref WNDCLASS c);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
        [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr c);
        [DllImport("user32.dll")] static extern IntPtr LoadCursor(IntPtr i, IntPtr name);
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint a, uint b, out int v, uint f);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string n);
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

        const int Layered = 0x80000, ClickThrough = 0x20, ToolWindow = 0x80, NoActivate = 0x08000000, TopMost = 8;
        static readonly Dictionary<string, int> keys = MakeKeys();

        readonly ConcurrentQueue<Action> work = new ConcurrentQueue<Action>();
        readonly KeyCatcher catcher;
        readonly WndProc shieldProc;   // kept so it is not collected
        uint thread; IntPtr shield; bool hideCursor; int seenDown;   // the chat key, when Windows showed it as held
       
        IntPtr lastWindow; string lastName;

        public event Action KeyPressed, SnipPressed, GalleryPressed, QuickPressed;
        readonly MouseCatcher mouse;
        public event Action<int, int> MouseMoved { add { mouse.Moved += value; } remove { mouse.Moved -= value; } }
        public event Action<int, bool> MouseButton { add { mouse.Button += value; } remove { mouse.Button -= value; } }
        public event Action<int> MouseWheel { add { mouse.Wheel += value; } remove { mouse.Wheel -= value; } }
        public bool StartMouse(IntPtr front) { return Ask(() => mouse.Start(front)); }
        public void StopMouse() { Post(mouse.Stop); }
        public event Action<string> Typed { add { catcher.Typed += value; } remove { catcher.Typed -= value; } }
        public event Action<EditKey, bool, bool> Edited { add { catcher.Edited += value; } remove { catcher.Edited -= value; } }
        public event Action<bool> Finishing { add { catcher.Finishing += value; } remove { catcher.Finishing -= value; } }
        public event Action Finished { add { catcher.Finished += value; } remove { catcher.Finished -= value; } }

        static Dictionary<string, int> MakeKeys()
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { { "Oem3", 0xC0 }, { "Oem5", 0xDC }, { "Oem8", 0xDF }, { "Oem102", 0xE2 }, { "Insert", 0x2D }, { "Pause", 0x13 }, { "Scroll", 0x91 } };
            for (int i = 1; i <= 24; i++) d["F" + i] = 0x6F + i;
            return d;
        }

        // One thread owns the hotkey, the key catching and the shield, so a busy interface can't delay the game's keys.
        public WindowsPlatform()
        {
            catcher = new KeyCatcher(Post); catcher.Asked += (vk, ctrl, alt, shift) => { if (KeyAsked != null) KeyAsked(vk == 0x1B ? null : Hotkey.From(codes.FirstOrDefault(c => c.Value == vk).Key, ctrl, alt, shift)); }; mouse = new MouseCatcher(Post);
            shieldProc = OnShield;
            var ready = new ManualResetEventSlim();
            var t = new Thread(() =>
            {
                MSG m; PeekMessage(out m, IntPtr.Zero, 0, 0, 0);
                thread = GetCurrentThreadId();
                var c = new WNDCLASS { proc = shieldProc, instance = GetModuleHandle(null), name = "GameChatShield" };
                RegisterClass(ref c);
                // Nearly invisible, but solid to the mouse.
                shield = CreateWindowEx(Layered | ToolWindow | NoActivate | TopMost, c.name, "", 0x80000000, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, c.instance, IntPtr.Zero);
                SetLayeredWindowAttributes(shield, 0, 1, 2);
                ready.Set();
                while (GetMessage(out m, IntPtr.Zero, 0, 0) > 0)
                {
                    if (m.hwnd == IntPtr.Zero && m.message == 0x0312) { int code = (int)(m.l.ToInt64() >> 16 & 0xFFFF); if (m.w.ToInt32() < 5) seenDown = KeyCatcher.IsDown(code) ? code : 0; var h = m.w.ToInt32() == 2 ? SnipPressed : m.w.ToInt32() == 3 ? GalleryPressed : m.w.ToInt32() == 4 ? QuickPressed : KeyPressed; string k; if (claims.TryGetValue(m.w.ToInt32(), out k)) { if (WidgetKey != null) WidgetKey(k); } else if (h != null) h(); }
                    else if (m.hwnd == IntPtr.Zero && m.message == 0x8000) { }
                    else DispatchMessage(ref m);
                    Action a; while (work.TryDequeue(out a)) a();
                }
            });
            t.IsBackground = true; t.Priority = ThreadPriority.AboveNormal; t.SetApartmentState(ApartmentState.STA); t.Start(); ready.Wait();
        }

        void Post(Action a) { work.Enqueue(a); PostThreadMessage(thread, 0x8000, IntPtr.Zero, IntPtr.Zero); }

        T Ask<T>(Func<T> f)
        {
            T r = default(T); using (var done = new ManualResetEventSlim()) { Post(() => { try { r = f(); } finally { done.Set(); } }); done.Wait(); }
            return r;
        }

        IntPtr OnShield(IntPtr h, uint m, IntPtr w, IntPtr l)
        {
            if (m == 0x21) return new IntPtr(4);   // clicked: don't activate, and eat the click
            if (m == 0x20) { SetCursor(hideCursor ? IntPtr.Zero : LoadCursor(IntPtr.Zero, new IntPtr(32512))); return new IntPtr(1); }
            return DefWindowProc(h, m, w, l);
        }

        public bool ReducedMotion { get { int on; return SystemParametersInfo(0x1042, 0, out on, 0) && on == 0; } }
        public ISecretStore Secrets(string folder) { return new ProtectedFile(Path.Combine(folder, "login.dat")); }

        static readonly string[] passing = { "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland", "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "TaskSwitcherWnd", "ForegroundStaging" }, start = { "StartMenuExperienceHost", "SearchHost", "ShellExperienceHost" };
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        public bool Showing(IntPtr h) { return IsWindowVisible(h) && !IsIconic(h); }
        public GameWindow Front()
        {
            var h = GetForegroundWindow(); var g = new GameWindow { Handle = h, Name = "", Passing = h == IntPtr.Zero };
            var info = new MONITORINFO { size = Marshal.SizeOf<MONITORINFO>() }; GetMonitorInfo(MonitorFromWindow(h, 1), ref info);
            var m = info.monitor; g.Screen = new PixelRect(m.L, m.T, m.R - m.L, m.B - m.T);
            if (h == IntPtr.Zero || h == GetShellWindow()) return g;
            if (h != lastWindow)
            {
                uint pid; GetWindowThreadProcessId(h, out pid); lastWindow = h; lastName = "";
                try { using (var p = System.Diagnostics.Process.GetProcessById((int)pid)) lastName = p.ProcessName; } catch (ArgumentException) { } catch (InvalidOperationException) { }
            }
            g.Name = lastName; var title = new StringBuilder(200); GetWindowText(h, title, 200); g.Title = title.ToString();
            var c = new StringBuilder(64); GetClassName(h, c, 64); RECT r; g.Passing = passing.Contains(c.ToString()) || start.Contains(lastName);
            if (c.ToString() == "WorkerW" || c.ToString() == "Progman" || !GetWindowRect(h, out r)) return g;
            g.Fullscreen = r.L <= m.L && r.T <= m.T && r.R >= m.R && r.B >= m.B;
            int state; g.Exclusive = g.Fullscreen && SHQueryUserNotificationState(out state) == 0 && state == 3;
            return g;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint how);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr d);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr d);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr d);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr d, IntPtr o);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr d, int[] info, uint use, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int sx, int sy, uint how);

        // An ordinary screenshot, the same one any screenshot tool takes.
        public Shot Capture(PixelRect a, IntPtr[] without)
        {
            foreach (var w in without) SetWindowDisplayAffinity(w, 0x11);
            IntPtr screen = IntPtr.Zero, memory = IntPtr.Zero, bitmap = IntPtr.Zero, bits, before = IntPtr.Zero;
            try
            {
                if (without.Length > 0) { DwmFlush(); DwmFlush(); }   // wait only until the screen has been drawn without them, one or two frames
                screen = GetDC(IntPtr.Zero); memory = CreateCompatibleDC(screen);
                bitmap = CreateDIBSection(screen, new[] { 40, a.Width, -a.Height, 1 | 32 << 16, 0, 0, 0, 0, 0, 0, 0 }, 0, out bits, IntPtr.Zero, 0);
                if (bitmap == IntPtr.Zero) throw new Win32Exception();
                before = SelectObject(memory, bitmap); BitBlt(memory, 0, 0, a.Width, a.Height, screen, a.X, a.Y, 0x00CC0020);
                var s = new Shot { W = a.Width, H = a.Height, Pixels = new byte[a.Width * a.Height * 4] }; Marshal.Copy(bits, s.Pixels, 0, s.Pixels.Length); return s;
            }
            finally
            {
                if (before != IntPtr.Zero) SelectObject(memory, before); if (bitmap != IntPtr.Zero) DeleteObject(bitmap); if (memory != IntPtr.Zero) DeleteDC(memory); if (screen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screen);
                foreach (var w in without) SetWindowDisplayAffinity(w, 0);
            }
        }

        public string ReadText(Shot s) { return Reader.Read(s); }

        public bool ClaimKey(string key) { int vk; return keys.TryGetValue(key, out vk) && Ask(() => { bool ok = RegisterHotKey(IntPtr.Zero, 1, 0x4000 /* no repeat */, (uint)vk); if (ok) { RegisterHotKey(IntPtr.Zero, 2, 0x4002 /* with Ctrl */, (uint)vk); RegisterHotKey(IntPtr.Zero, 3, 0x4004 /* with Shift */, (uint)vk); if (vk != 0x73) RegisterHotKey(IntPtr.Zero, 4, 0x4001 /* with Alt, but never Alt+F4 */, (uint)vk); } return ok; }); }
        public void ReleaseKey() { Ask(() => { UnregisterHotKey(IntPtr.Zero, 2); UnregisterHotKey(IntPtr.Zero, 3); UnregisterHotKey(IntPtr.Zero, 4); return UnregisterHotKey(IntPtr.Zero, 1); }); }

        // ---- Keys for widgets

        static readonly Dictionary<string, int> codes = Hotkey.Names.ToDictionary(n => n, Typing.CodeOf);
        readonly Dictionary<int, string> claims = new Dictionary<int, string>();   // platform thread only
        public event Action<string> WidgetKey, KeyAsked;
        public void AskKey(bool on) { catcher.Asking = on; }
        public string[] ClaimKeys(string[] want)
        {
            return Ask(() =>
            {
                foreach (var i in claims.Keys) UnregisterHotKey(IntPtr.Zero, i); claims.Clear(); int id = 100; var missed = new List<string>();
                foreach (var k in want)
                {
                    int vk; uint mods = 0x4000u | (Hotkey.Has(k, "Alt") ? 1u : 0) | (Hotkey.Has(k, "Ctrl") ? 2u : 0) | (Hotkey.Has(k, "Shift") ? 4u : 0);
                    if (codes.TryGetValue(Hotkey.Base(k), out vk) && RegisterHotKey(IntPtr.Zero, id, mods, (uint)vk)) claims[id++] = k; else missed.Add(k);
                }
                // Sprinting or crouching holds Shift or Ctrl; a key by itself should still count then.
                foreach (var k in want.Where(k => !k.Contains('+') && !missed.Contains(k))) foreach (uint with in new uint[] { 2, 4, 6 }) if (RegisterHotKey(IntPtr.Zero, id, 0x4000u | with, (uint)codes[k])) claims[id++] = k;
                return missed.ToArray();
            });
        }

        [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int size, flags; public IntPtr cursor; public int x, y; }
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO c);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("Magnification.dll")] static extern bool MagInitialize();
        [DllImport("Magnification.dll")] static extern bool MagShowSystemCursor(bool show);   // Windows shows it again by itself when we are gone
        bool magnified;
        public bool HidePointer() { return Ask(() => { try { return (magnified = magnified || MagInitialize()) && MagShowSystemCursor(false); } catch (DllNotFoundException) { return false; } }); }
        public void ShowPointer(PixelPoint? at) { Ask(() => { if (at != null) SetCursorPos(at.Value.X, at.Value.Y); return MagShowSystemCursor(true); }); }
        public PixelPoint MouseAt(out bool showing) { var c = new CURSORINFO { size = Marshal.SizeOf<CURSORINFO>() }; GetCursorInfo(ref c); showing = c.flags == 1 && c.cursor != IntPtr.Zero; return new PixelPoint(c.x, c.y); }

        public string KeyLabel(string key)
        {
            int vk; if (!keys.TryGetValue(key, out vk)) return key;
            if (key.StartsWith("Oem", StringComparison.OrdinalIgnoreCase)) { uint c = MapVirtualKey((uint)vk, 2) & 0xFFFF; if (c == '`') return "` (above Tab)"; if (c > 32) return ((char)c).ToString(); }
            return key == "Scroll" ? "Scroll Lock" : key;
        }

        public bool StartCatching(string key, GameWindow game)
        {
            int vk; if (!keys.TryGetValue(key, out vk)) return false;
            uint pid; var layout = GetKeyboardLayout(GetWindowThreadProcessId(game.Handle, out pid));
            return Ask(() => { if (!catcher.Start(vk, layout, game.Handle)) return false; if (seenDown == vk && !KeyCatcher.IsDown(vk)) catcher.LetUp(); return true; });
        }
        public void StopCatching() { Post(catcher.Drain); }
        [DllImport("user32.dll")] static extern bool MessageBeep(uint kind);
        static readonly string self = System.Diagnostics.Process.GetCurrentProcess().ProcessName;
        public Sound[] Sounds(string game) { return Mixer.List(game).Where(s => s.Id != self).ToArray(); }
        public void SetSound(string id, double level, bool muted) { Mixer.Set(id, level, muted); }
        public bool? Mic() { return Mixer.Mic(); }
        public void SetMic(bool muted) { Mixer.SetMic(muted); }
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);
        // Without a known player, the same as the media keys on a keyboard.
        public bool Media(string what, string player) { if (player != null) return Playing.Tell(player, what); byte k = (byte)(what == "next" ? 0xB0 : what == "previous" ? 0xB1 : 0xB3); keybd_event(k, 0, 1, IntPtr.Zero); keybd_event(k, 0, 3, IntPtr.Zero); return true; }
        public Song[] Songs() { return Playing.All(); }
        public bool Hears { get { return true; } }
        public Hearing Hear(string player) { return Listener.Player(player); }
        public bool Switching { get { return KeyCatcher.IsDown(0x12); } }
        public Load Load(IntPtr window) { return Meter.Read(window); }
        public Player Play(string file, bool video) { return new WinPlayer().Start(file, video); }
        public void Chime() { MessageBeep(0x40); }
        public void HoldKeys(bool on) { catcher.Hold = on; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct FILEOP { public IntPtr hwnd; public uint what; public string from, to; public ushort flags; public bool aborted; public IntPtr map; public string title; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref FILEOP o);
        public void Recycle(string file) { var o = new FILEOP { what = 3, from = file + "\0\0", flags = 0x40 | 0x10 | 0x4 | 0x400 | 0x4000 /* can be restored, no questions, unless this drive has no recycle bin */ }; SHFileOperation(ref o); }

        public void ShowShield(PixelRect s, bool hide) { Ask(() => { hideCursor = hide; return SetWindowPos(shield, new IntPtr(-1), s.X, s.Y, s.Width, s.Height, 0x50 /* show, don't activate */); }); }
        public void HideShield() { Post(() => ShowWindow(shield, 0)); }

        static IntPtr Handle(Window w) { var h = w.TryGetPlatformHandle(); return h == null ? IntPtr.Zero : h.Handle; }

        public void Ready(Window overlay) { }
        public string Warning { get { return null; } }
        public void Dress(Window overlay, bool interactive)
        {
            var h = Handle(overlay); int s = GetWindowLong(h, -20) | Layered | ToolWindow;
            SetWindowLong(h, -20, interactive ? s & ~(ClickThrough | NoActivate) : s | ClickThrough | NoActivate);
            SetLayeredWindowAttributes(h, 0, 255, 2);
        }
        public void Under(Window overlay, Window ours) { var h = Handle(ours); if (h != IntPtr.Zero) SetWindowPos(Handle(overlay), h, 0, 0, 0, 0, 0x13); }
        public void Raise(Window overlay) { SetWindowPos(Handle(overlay), new IntPtr(-1), 0, 0, 0, 0, 0x13); }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public int type; public int dx, dy, data, flags, time; public IntPtr extra; }
        [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] i, int size);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

        // Windows only lets the program that got the last input change the active window, so send an empty mouse move first.
        public void Focus(IntPtr window) { SendInput(1, new INPUT[1], Marshal.SizeOf<INPUT>()); SetForegroundWindow(window); }

        public byte[] Icon(string game) { return ProgramIcon.Of(game); }
        public bool Bring(string game)
        {
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(game)) using (p)
            {
                var h = p.MainWindowHandle; if (h == IntPtr.Zero) continue;
                if (IsIconic(h)) ShowWindow(h, 9);
                Focus(h); return true;
            }
            return false;
        }

        // Encrypted by Windows for this user account only.
        class ProtectedFile : ISecretStore
        {
            readonly string path; public ProtectedFile(string path) { this.path = path; }
            public string Load() { return File.Exists(path) ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser)) : null; }
            public void Save(string s)
            {
                if (s == null) { File.Delete(path); return; }
                Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path + ".new", ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, DataProtectionScope.CurrentUser)); File.Move(path + ".new", path, true);
            }
        }
    }
}
