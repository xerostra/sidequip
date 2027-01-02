using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace GameChat.Mac
{
    // macOS. Keys and mouse are taken out of the stream of events before the game sees them, for which the owner of the Mac
    // has to give permission once. Places are in points, the same for Avalonia, windows and the mouse.
    public unsafe class MacPlatform : IPlatform
    {
        static MacPlatform me; readonly ConcurrentQueue<Action> work = new ConcurrentQueue<Action>(); readonly Thread thread; readonly KeyTaker typing; readonly MouseTaker mouse; readonly Keys keys;
        IntPtr loop, wake, keyTap, mouseTap; readonly IntPtr mode = M.Text("kCFRunLoopDefaultMode"); byte[] layout = new byte[0]; uint keyboard;

        // Runs on the main thread, where the system wants its questions about keyboard layouts.
        public MacPlatform()
        {
            me = this; ReadLayout(); typing = new KeyTaker(Post); typing.Keys = keys = new Keys(Plain, M.KBGetLayoutType((short)keyboard) == 0x49534F20);
            typing.Write = (code, with) => Letters(code, with, ref accent, 0); typing.Opened = () => accent = 0; typing.Away = Away; typing.Locked = () => (M.CGEventSourceFlagsState(0) & 0x10000) != 0;
            typing.Pressed = () => Enumerable.Range(0, 128).Where(c => M.CGEventSourceKeyState(0, (ushort)c) != 0); typing.IsHot = IsHot; typing.Hot += Hot;
            typing.Asked += (vk, ctrl, alt, shift) => { if (KeyAsked != null) KeyAsked(vk == 0x1B ? null : Hotkey.From(Keys.Names.FirstOrDefault(n => n.Value == vk).Key ?? "", ctrl, alt, shift)); }; mouse = new MouseTaker(this);
            var ok = new ManualResetEventSlim(); thread = new Thread(() => { Begin(); ok.Set(); Loop(); }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; thread.Start(); ok.Wait();
            if (M.AXIsProcessTrusted() == 0) AskOnce();
        }

        // ---- One thread owns the keys and the mouse, so a busy interface can't delay the game's.

        void Begin() { loop = M.CFRunLoopGetCurrent(); var c = new M.SourceContext { Perform = &Woken }; wake = M.CFRunLoopSourceCreate(IntPtr.Zero, IntPtr.Zero, ref c); M.CFRunLoopAddSource(loop, wake, mode); }
        void Loop()
        {
            while (true) try
            {
                // Permission can be given while we are running. Then it simply starts to work.
                if (keyTap == IntPtr.Zero && M.AXIsProcessTrusted() != 0) { keyTap = Tap(1 << 10 | 1 << 11 | 1 << 12, &Keyed); mouseTap = Tap(1 << 1 | 1 << 2 | 1 << 3 | 1 << 4 | 1 << 5 | 1 << 6 | 1 << 7 | 1 << 22 | 1 << 25 | 1 << 26 | 1 << 27, &Moused); if (mouseTap != IntPtr.Zero) M.CGEventTapEnable(mouseTap, 0); }
                M.Pool(() => M.CFRunLoopRunInMode(mode, keyTap == IntPtr.Zero ? 2 : 60, 0));
            }
            catch (Exception) { Thread.Sleep(100); }
        }
        IntPtr Tap(ulong what, delegate* unmanaged[Cdecl]<IntPtr, uint, IntPtr, IntPtr, IntPtr> f) { var t = M.CGEventTapCreate(1, 0, 0, what, f, IntPtr.Zero); if (t != IntPtr.Zero) { var s = M.CFMachPortCreateRunLoopSource(IntPtr.Zero, t, IntPtr.Zero); M.CFRunLoopAddSource(loop, s, mode); M.CFRelease(s); } return t; }

        void Post(Action a) { work.Enqueue(a); M.CFRunLoopSourceSignal(wake); M.CFRunLoopWakeUp(loop); }
        T Ask<T>(Func<T> f)
        {
            if (Thread.CurrentThread == thread) return f(); T r = default(T); using (var done = new ManualResetEventSlim()) { Post(() => { try { r = f(); } finally { done.Set(); } }); done.Wait(); }
            return r;
        }
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })] static void Woken(IntPtr info) { Action a; while (me.work.TryDequeue(out a)) try { a(); } catch (Exception) { } }

        // An event we keep is one the game never gets.
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static IntPtr Keyed(IntPtr proxy, uint type, IntPtr e, IntPtr info)
        {
            try
            {
                if (type >= 0xFFFFFFFE) { M.CGEventTapEnable(me.keyTap, 1); return e; }   // the system switches it off when the Mac was too busy
                int code = (int)M.CGEventGetIntegerValueField(e, 9); uint flags = (uint)M.CGEventGetFlags(e);
                bool ours = type == 12 ? me.typing.Changed(code, flags) : me.typing.Key(code, type == 10, M.CGEventGetIntegerValueField(e, 8) != 0, flags); return ours ? IntPtr.Zero : e;
            }
            catch (Exception) { return e; }
        }
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static IntPtr Moused(IntPtr proxy, uint type, IntPtr e, IntPtr info)
        {
            try
            {
                var m = me.mouse; if (type >= 0xFFFFFFFE) { if (m.Held) M.CGEventTapEnable(me.mouseTap, 1); return e; } if (!m.Held) return e;
                switch (type)
                {
                    case 1: case 3: case 25: return m.Click((int)M.CGEventGetIntegerValueField(e, 3), true) ? IntPtr.Zero : e;
                    case 2: case 4: case 26: return m.Click((int)M.CGEventGetIntegerValueField(e, 3), false) ? IntPtr.Zero : e;
                    case 22: m.Turn((int)M.CGEventGetIntegerValueField(e, 11)); return IntPtr.Zero;
                    default: m.Move((int)M.CGEventGetIntegerValueField(e, 4), (int)M.CGEventGetIntegerValueField(e, 5), M.CGEventGetLocation(e)); return IntPtr.Zero;
                }
            }
            catch (Exception) { return e; }
        }

        // ---- Letters

        void ReadLayout()
        {
            keyboard = M.LMGetKbdType(); var s = M.TISCopyCurrentKeyboardLayoutInputSource(); if (s == IntPtr.Zero) return; IntPtr lib, key; if (!NativeLibrary.TryLoad("/System/Library/Frameworks/Carbon.framework/Carbon", out lib) || !NativeLibrary.TryGetExport(lib, "kTISPropertyUnicodeKeyLayoutData", out key)) { M.CFRelease(s); return; }
            var d = M.TISGetInputSourceProperty(s, Marshal.ReadIntPtr(key)); if (d != IntPtr.Zero) { var b = GC.AllocateUninitializedArray<byte>((int)M.CFDataGetLength(d), true); Marshal.Copy(M.CFDataGetBytePtr(d), b, 0, b.Length); layout = b; } M.CFRelease(s);
        }
        uint accent;   // the first half of an accent, waiting for its letter
        string Letters(int code, int with, ref uint accent, uint options) { var l = layout; if (l.Length == 0) return ""; var t = stackalloc char[8]; UIntPtr n; fixed (byte* p = l) return M.UCKeyTranslate(p, (ushort)code, 0, (uint)with, keyboard, options, ref accent, (UIntPtr)8, out n, t) == 0 ? new string(t, 0, Math.Min(8, (int)n)) : ""; }
        string Plain(int code, int with) { uint none = 0; return Letters(code, with, ref none, 1); }

        // ---- Keys that work while playing

        int chatKey; readonly Dictionary<string, string> claims = new Dictionary<string, string>();
        public event Action KeyPressed, SnipPressed, GalleryPressed, QuickPressed; public event Action<string> WidgetKey, KeyAsked;
        static string Id(int vk, bool ctrl, bool alt, bool shift) { return vk + (ctrl ? "c" : "") + (alt ? "a" : "") + (shift ? "s" : ""); }
        bool IsHot(int vk, bool ctrl, bool alt, bool shift) { return chatKey != 0 && vk == chatKey && !(alt && vk == 0x73) || claims.ContainsKey(Id(vk, ctrl, alt, shift)); }
        void Hot(int vk, bool ctrl, bool alt, bool shift)
        {
            if (vk == chatKey) { var h = alt ? QuickPressed : ctrl ? SnipPressed : shift ? GalleryPressed : KeyPressed; if (h != null) h(); return; }
            string k; if (claims.TryGetValue(Id(vk, ctrl, alt, shift), out k) && WidgetKey != null) WidgetKey(k);
        }
        public bool ClaimKey(string key) { int vk = Keys.Place(key); if (vk == 0) return false; Ask(() => chatKey = vk); return true; }
        public void ReleaseKey() { Ask(() => chatKey = 0); }
        public string KeyLabel(string key) { return keys.Label(key); }
        public void AskKey(bool on) { typing.Asking = on; }
        public string[] ClaimKeys(string[] want)
        {
            return Ask(() =>
            {
                claims.Clear(); var missed = new List<string>(); foreach (var k in want) { int vk; if (Keys.Names.TryGetValue(Hotkey.Base(k), out vk) && keys.Code(vk) >= 0) claims[Id(vk, Hotkey.Has(k, "Ctrl"), Hotkey.Has(k, "Alt"), Hotkey.Has(k, "Shift"))] = k; else missed.Add(k); }
                // Sprinting or crouching holds Shift or Ctrl; a key by itself should still count then.
                foreach (var k in want.Where(k => !k.Contains('+') && !missed.Contains(k))) foreach (var id in new[] { Id(Keys.Names[k], false, false, true), Id(Keys.Names[k], true, false, false), Id(Keys.Names[k], true, false, true) }) if (!claims.ContainsKey(id)) claims[id] = k;
                return missed.ToArray();
            });
        }

        // ---- Typing

        int gamePid;
        bool Away() { int p = M.Pool(FrontPid); return p != gamePid && p != 0 && p != Environment.ProcessId; }
        public event Action<string> Typed { add { typing.Typed += value; } remove { typing.Typed -= value; } }
        public event Action<EditKey, bool, bool> Edited { add { typing.Edited += value; } remove { typing.Edited -= value; } }
        public event Action<bool> Finishing { add { typing.Finishing += value; } remove { typing.Finishing -= value; } }
        public event Action Finished { add { typing.Finished += value; } remove { typing.Finished -= value; } }
        public bool StartCatching(string key, GameWindow game)
        {
            int vk = Keys.Place(key); if (vk == 0 || keyTap == IntPtr.Zero) return false; if (Dispatcher.UIThread.CheckAccess()) ReadLayout(); bool european = M.KBGetLayoutType((short)keyboard) == 0x49534F20;
            return Ask(() => { keys.Read(Plain, european); gamePid = M.Pool(FrontPid); return typing.Open(vk, game.Handle); });
        }
        public void StopCatching() { Post(typing.Drain); }
        public void HoldKeys(bool on) { typing.Hold = on; }

        // ---- Mouse

        class MouseTaker
        {
            readonly MacPlatform on; readonly HashSet<int> pressed = new HashSet<int>(); M.Point at; bool loose, leaving, pinned; public bool Held;
            public event Action<int, int> Moved; public event Action<int, bool> Button; public event Action<int> Wheel;
            public MouseTaker(MacPlatform on) { this.on = on; }

            public bool Open()
            {
                if (on.mouseTap == IntPtr.Zero) return false; leaving = false; if (Held) return true; pressed.Clear(); at = Where(); pinned = false;
                // Loose from the mouse, the real pointer stays where it is. A game that hides it has done that already.
                loose = M.CGCursorIsVisible() != 0 && M.CGAssociateMouseAndMouseCursorPosition(0) == 0; Held = true; M.CGEventTapEnable(on.mouseTap, 1); return true;
            }
            // What was pressed in the chat is let go in the chat; then the game has its mouse back.
            public void Close() { if (!Held) return; leaving = true; if (pressed.Count == 0) Release(); else { var t = new Timer(_ => on.Post(() => { if (leaving) Release(); })); t.Change(2000, Timeout.Infinite); } }
            void Release() { if (!Held) return; Held = leaving = false; M.CGEventTapEnable(on.mouseTap, 0); if (loose || pinned) M.CGAssociateMouseAndMouseCursorPosition(1); loose = false; }

            // True to hide it from the game.
            public bool Click(int button, bool down)
            {
                if (down) { if (leaving) return true; pressed.Add(button); if (button < 2 && Button != null) Button(button, true); return true; }
                if (!pressed.Remove(button)) return false;   // held since before the chat opened
                if (leaving) { if (pressed.Count == 0) on.Post(Release); } else if (button < 2 && Button != null) Button(button, false); return true;
            }
            public void Turn(int by) { if (by != 0 && !leaving && Wheel != null) Wheel(Math.Sign(by)); }
            public void Move(int dx, int dy, M.Point now)
            {
                if (leaving) return; if ((dx != 0 || dy != 0) && Moved != null) Moved(dx, dy);
                // macOS only promises to let go of the pointer for the program in front, which is the game. Otherwise it is put back each time.
                if (loose && (Math.Abs(now.X - at.X) > 1 || Math.Abs(now.Y - at.Y) > 1)) { pinned = true; M.CGWarpMouseCursorPosition(at); M.CGAssociateMouseAndMouseCursorPosition(1); }
            }
        }
        static M.Point Where() { var e = M.CGEventCreate(IntPtr.Zero); try { return M.CGEventGetLocation(e); } finally { M.CFRelease(e); } }
        // macOS only lets the program in front hide it.
        public bool HidePointer() { return false; }
        public void ShowPointer(PixelPoint? at) { }
        public PixelPoint MouseAt(out bool showing) { showing = M.CGCursorIsVisible() != 0; var p = Where(); return new PixelPoint((int)p.X, (int)p.Y); }
        public event Action<int, int> MouseMoved { add { mouse.Moved += value; } remove { mouse.Moved -= value; } }
        public event Action<int, bool> MouseButton { add { mouse.Button += value; } remove { mouse.Button -= value; } }
        public event Action<int> MouseWheel { add { mouse.Wheel += value; } remove { mouse.Wheel -= value; } }
        public bool StartMouse(IntPtr front) { return Ask(mouse.Open); }
        public void StopMouse() { Post(mouse.Close); }

        // ---- Windows

        static IntPtr Desktop { get { return M.Call(M.Class("NSWorkspace"), "sharedWorkspace"); } }
        static int FrontPid() { var a = M.Call(Desktop, "frontmostApplication"); return a == IntPtr.Zero ? 0 : M.Int(a, "processIdentifier"); }
        static IntPtr Program(int pid) { return M.Call(M.Class("NSRunningApplication"), "runningApplicationWithProcessIdentifier:", (IntPtr)pid); }

        // The same name as on Windows when the game is a Windows one, so settings and shared things fit together.
        public static string NameOf(string file, string shown, Func<string> command)
        {
            shown = shown ?? ""; var program = Path.GetFileName(file ?? ""); if (shown.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return shown.Substring(0, shown.Length - 4);
            if (program.Contains("wine", StringComparison.OrdinalIgnoreCase)) { var m = Regex.Match(command() ?? "", @"([^\\/]+)\.exe\b", RegexOptions.IgnoreCase); if (m.Success) return m.Groups[1].Value; }
            return program == "" || program == "java" || program.StartsWith("python", StringComparison.OrdinalIgnoreCase) || program.Contains("wine", StringComparison.OrdinalIgnoreCase) ? shown == "" ? program : shown : program;
        }
        static string NameOf(int pid, IntPtr app)
        {
            if (app == IntPtr.Zero) return ""; var url = M.Call(app, "executableURL"); return NameOf(url == IntPtr.Zero ? "" : M.Said(M.Call(url, "path")), M.Said(M.Call(app, "localizedName")), () => Tool.Run("ps", 1000, "-ww", "-o", "command=", "-p", pid.ToString()));
        }

        class Seen { public uint Id; public PixelRect Place; public string Title; public bool Menu; }   // Menu: the menu bar is showing
        // Its biggest window. The list is in order from front to back.
        static Seen WindowOf(int pid)
        {
            var list = M.CGWindowListCopyWindowInfo(1 | 16, 0); if (list == IntPtr.Zero) return null; IntPtr owner = M.Text("kCGWindowOwnerPID"), number = M.Text("kCGWindowNumber"), bounds = M.Text("kCGWindowBounds"), name = M.Text("kCGWindowName"), layer = M.Text("kCGWindowLayer");
            try
            {
                Seen best = null; bool menu = false; for (long i = 0, n = (long)M.CFArrayGetCount(list); i < n; i++)
                {
                    var w = M.CFArrayGetValueAtIndex(list, (IntPtr)i); long p, id, on; if (Number(w, layer, out on) && on == 24) menu = true; if (Number(w, owner, out p) && p == pid && Number(w, number, out id)) { M.Rect r; var b = M.CFDictionaryGetValue(w, bounds); if (b == IntPtr.Zero || M.CGRectMakeWithDictionaryRepresentation(b, out r) == 0) continue; var at = Whole(r); if (best == null || (long)at.Width * at.Height > (long)best.Place.Width * best.Place.Height) best = new Seen { Id = (uint)id, Place = at, Title = M.Said(M.CFDictionaryGetValue(w, name)) ?? "" }; }
                }
                if (best != null) best.Menu = menu; return best;
            }
            finally { foreach (var o in new[] { list, owner, number, bounds, name, layer }) M.CFRelease(o); }
        }
        static bool Number(IntPtr d, IntPtr key, out long v) { v = 0; var n = M.CFDictionaryGetValue(d, key); return n != IntPtr.Zero && M.CFNumberGetValue(n, (IntPtr)4 /* 64 bits */, out v) != 0; }
        static PixelRect Whole(M.Rect r) { return new PixelRect((int)Math.Round(r.X), (int)Math.Round(r.Y), (int)Math.Round(r.W), (int)Math.Round(r.H)); }

        static PixelRect[] Screens() { var all = new uint[16]; uint n; if (M.CGGetActiveDisplayList(16, all, out n) != 0 || n == 0) return new[] { new PixelRect(0, 0, 1280, 720) }; return all.Take((int)n).Select(d => Whole(M.CGDisplayBounds(d))).ToArray(); }   // the main one first
        public static PixelRect ScreenOf(PixelRect r, PixelRect[] all) { return all.OrderByDescending(s => { var o = s.Intersect(r); return (long)Math.Max(0, o.Width) * Math.Max(0, o.Height); }).First(); }
        // On a Mac with a notch, a fullscreen game can start just below it. With the menu bar showing it is just a big window.
        public static bool Fills(PixelRect r, PixelRect screen, bool menu) { return r.X <= screen.X && r.Right >= screen.Right && r.Bottom >= screen.Bottom && r.Y <= screen.Y + (menu ? 0 : 40) && r.Width > 0; }

        readonly object naming = new object(); int lastPid; string lastName = "";
        public GameWindow Front()
        {
            return M.Pool(() =>
            {
                int pid = FrontPid(); var g = new GameWindow { Name = "", Title = "" }; var w = pid == 0 ? null : WindowOf(pid); g.Screen = ScreenOf(w == null ? default(PixelRect) : w.Place, Screens()); if (pid == 0) return g;
                lock (naming) { if (pid != lastPid) { lastName = NameOf(pid, Program(pid)); lastPid = pid; } g.Name = lastName; } if (w == null) return g;
                g.Handle = (IntPtr)w.Id; g.Title = w.Title; g.Fullscreen = pid != Environment.ProcessId && g.Name != "Finder" && Fills(w.Place, g.Screen, w.Menu); lock (owners) owners[w.Id] = pid; return g;
            });
        }
        readonly Dictionary<uint, int> owners = new Dictionary<uint, int>();   // which program a game's window belongs to

        public void Focus(IntPtr window)
        {
            if (window == IntPtr.Zero) return; M.Pool(() =>
            {
                int pid = 0; if ((ulong)(long)window <= uint.MaxValue) lock (owners) owners.TryGetValue((uint)(long)window, out pid); if (pid != 0) return Activate(Program(pid));
                M.Flag(M.Call(M.Class("NSApplication"), "sharedApplication"), "activateIgnoringOtherApps:", true); M.Call(window, "makeKeyAndOrderFront:", IntPtr.Zero); return true;
            });
        }
        static bool Activate(IntPtr app) { return app != IntPtr.Zero && M.Yes(app, "activateWithOptions:", (IntPtr)2); }
        public bool Bring(string game)
        {
            return M.Pool(() => Activate(Running(game)));
        }
        static IntPtr Running(string game) { var all = M.Call(Desktop, "runningApplications"); for (long i = 0, n = (long)M.Call(all, "count"); i < n; i++) { var a = M.Call(all, "objectAtIndex:", (IntPtr)i); if (M.Call(a, "activationPolicy") == IntPtr.Zero && string.Equals(NameOf(M.Int(a, "processIdentifier"), a), game, StringComparison.OrdinalIgnoreCase)) return a; } return IntPtr.Zero; }

        public byte[] Icon(string game)
        {
            return M.Pool(() =>
            {
                var app = Running(game); var icon = app == IntPtr.Zero ? app : M.Call(app, "icon"); var tiff = icon == IntPtr.Zero ? icon : M.Call(icon, "TIFFRepresentation"); if (tiff == IntPtr.Zero) return null;
                var all = M.Call(M.Class("NSBitmapImageRep"), "imageRepsWithData:", tiff); var reps = Enumerable.Range(0, all == IntPtr.Zero ? 0 : (int)(long)M.Call(all, "count")).Select(i => M.Call(all, "objectAtIndex:", (IntPtr)i)).ToArray();
                int best = ProgramIcons.Best(reps.Select(r => (int)(long)M.Call(r, "pixelsWide")).ToArray()); if (best < 0) return null;
                var png = M.Call(reps[best], "representationUsingType:properties:", (IntPtr)4 /* PNG */, M.Call(M.Class("NSDictionary"), "dictionary")); if (png == IntPtr.Zero) return null;
                var b = new byte[(int)(long)M.Call(png, "length")]; System.Runtime.InteropServices.Marshal.Copy(M.Call(png, "bytes"), b, 0, b.Length); return b;
            });
        }

        // Above fullscreen games, on whichever desktop they are.
        static IntPtr Handle(Window w) { var h = w.TryGetPlatformHandle(); return h == null ? IntPtr.Zero : h.Handle; }
        // Just after starting, a Mac can lose the first picture of a window, and nothing would draw it again until something changes.
        static void Again(Window w) { foreach (int ms in new[] { 150, 600, 2000 }) DispatcherTimer.RunOnce(() => { if (!w.IsVisible) return; w.InvalidateVisual(); foreach (var v in w.GetVisualDescendants()) v.InvalidateVisual(); }, TimeSpan.FromMilliseconds(ms)); }
        public void Ready(Window w) { Again(w); var h = Handle(w); if (h != IntPtr.Zero) { M.Call(h, "setCollectionBehavior:", (IntPtr)(1 | 16 | 64 | 256)); M.Call(h, "setLevel:", (IntPtr)1000); } }
        public void Dress(Window w, bool interactive) { var h = Handle(w); if (h != IntPtr.Zero) M.Flag(h, "setIgnoresMouseEvents:", !interactive); }
        public bool Showing(IntPtr w) { return true; }
        public void Under(Window w, Window ours) { var h = Handle(w); var o = Handle(ours); if (h == IntPtr.Zero || o == IntPtr.Zero) return; M.Call(h, "setLevel:", IntPtr.Zero); M.Call(h, "orderWindow:relativeTo:", (IntPtr)(-1), M.Call(o, "windowNumber")); }
        public void Raise(Window w) { var h = Handle(w); if (h == IntPtr.Zero) return; M.Call(h, "setLevel:", (IntPtr)1000); M.Call(h, "orderFrontRegardless"); }

        // Clicks are taken before they get anywhere, so the game needs no cover.
        public void ShowShield(PixelRect screen, bool hideCursor) { }
        public void HideShield() { }

        // ---- Pictures of the screen, by the Mac's own tool. It can take the game's window alone, so nothing of ours is in it.

        public Shot Capture(PixelRect a, IntPtr[] without)
        {
            if (M.CGPreflightScreenCaptureAccess() == 0) { M.CGRequestScreenCaptureAccess(); throw new Exception("your Mac doesn't let Timpa see the screen yet. Allow it in System Settings, Privacy & Security, Screen Recording, and start Timpa again."); }
            var s = new Shot { W = a.Width, H = a.Height, Pixels = new byte[a.Width * a.Height * 4] }; var w = without.Length == 0 ? null : M.Pool(() => { int p = FrontPid(); return p == Environment.ProcessId ? null : WindowOf(p); }); var part = w == null ? default(PixelRect) : w.Place.Intersect(a);
            bool done = part.Width > 0 && part.Height > 0 && Take(s, a, w.Place, "-o", "-l" + w.Id); if (done && part == a) return s; var under = done ? s : null; var all = new Shot { W = a.Width, H = a.Height, Pixels = new byte[s.Pixels.Length] };
            if (!Take(all, a, a, "-R" + a.X + "," + a.Y + "," + a.Width + "," + a.Height)) { if (done) return s; throw new Exception("the Mac didn't give one."); }
            if (under != null) for (int y = part.Y - a.Y; y < part.Bottom - a.Y; y++) Buffer.BlockCopy(s.Pixels, (y * a.Width + part.X - a.X) * 4, all.Pixels, (y * a.Width + part.X - a.X) * 4, part.Width * 4); return all;
        }

        // Sharp screens have two dots for every point; the rest of the app counts in points.
        static bool Take(Shot into, PixelRect area, PixelRect of, params string[] what)
        {
            var f = Path.Combine(Path.GetTempPath(), "gamechat-" + Guid.NewGuid().ToString("N") + ".png");
            try { if (Tool.Run("screencapture", 5000, new[] { "-x", "-t", "png" }.Concat(what).Concat(new[] { f }).ToArray()) == null || !File.Exists(f)) return false; Paste(into, area, of, File.ReadAllBytes(f)); return true; }
            finally { try { File.Delete(f); } catch (IOException) { } }
        }
        public static void Paste(Shot into, PixelRect area, PixelRect of, byte[] png)
        {
            using (var whole = SkiaSharp.SKBitmap.Decode(png)) using (var fit = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(area.Width, area.Height, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Opaque)))
            {
                if (whole == null) throw new Exception("the picture can't be read."); using (var c = new SkiaSharp.SKCanvas(fit)) using (var i = SkiaSharp.SKImage.FromBitmap(whole)) { c.Clear(SkiaSharp.SKColors.Black); c.DrawImage(i, SkiaSharp.SKRect.Create(of.X - area.X, of.Y - area.Y, of.Width, of.Height), whole.Width == of.Width ? new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Nearest) : new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Linear, SkiaSharp.SKMipmapMode.Linear)); }
                for (int y = 0; y < area.Height; y++) Marshal.Copy(fit.GetPixels() + y * fit.RowBytes, into.Pixels, y * area.Width * 4, area.Width * 4);
            }
        }

        // ---- Permission, and what the system itself does

        void AskOnce() { M.Pool(() => { var k = M.Text("AXTrustedCheckOptionPrompt"); try { return M.AXIsProcessTrustedWithOptions(M.Call(M.Class("NSDictionary"), "dictionaryWithObject:forKey:", M.Call(M.Class("NSNumber"), "numberWithInt:", (IntPtr)1), k)); } finally { M.CFRelease(k); } }); }
        public string Warning { get { return M.AXIsProcessTrusted() != 0 ? null : "Your Mac doesn't let Timpa use the keyboard in games yet. Allow it in System Settings, Privacy & Security, Accessibility. The chat key works a moment later."; } }

        public ISecretStore Secrets(string folder) { return new PrivateFile(Path.Combine(folder, "login.dat")); }
        public bool ReducedMotion { get { return M.Yes(Desktop, "accessibilityDisplayShouldReduceMotion"); } }
        public Sound[] Sounds(string game) { return Desk.Sounds(); }
        public void SetSound(string id, double level, bool muted) { Desk.SetSound(id, level, muted); }
        public bool? Mic() { return Desk.Mic(); }
        public void SetMic(bool muted) { Desk.SetMic(muted); }
        public bool Media(string what, string player) { return Desk.Media(what, player); }
        public Song[] Songs() { return Desk.Songs(); }
        public bool Hears { get { return false; } }
        public Hearing Hear(string player) { return null; }
        public bool Switching { get { return false; } }
        public Load Load(IntPtr window) { return Desk.Load(); }
        public Player Play(string file, bool video) { return new MacPlayer().Start(file, video); }
        public void Chime() { ThreadPool.QueueUserWorkItem(_ => Desk.Chime()); }
        public void Recycle(string file) { Desk.Recycle(file); }
        public string ReadText(Shot s) { return Desk.ReadText(s); }
    }
}
