using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Avalonia;
using Avalonia.Controls;

namespace GameChat.Linux
{
    // Linux with X11, which on a Wayland desktop means games that run through XWayland, as nearly all of them do.
    public unsafe class X11Platform : IPlatform
    {
        readonly ConcurrentQueue<Action> work = new ConcurrentQueue<Action>(); readonly int[] wake = new int[2]; readonly Thread thread;
        IntPtr d; ulong root, shield, blank; int input; Keys keys; KeyTaker typing; MouseTaker mouse; bool ready, wayland; string trouble;
        static X.OnError onError; static IntPtr before; IntPtr failed; int error;   // kept so it is not collected

        public X11Platform()
        {
            var ok = new ManualResetEventSlim(); thread = new Thread(() => { try { Begin(); ready = true; } catch (Exception e) { trouble = e.Message; } ok.Set(); if (ready) Loop(); }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; thread.Start(); ok.Wait();
            if (!ready) throw new PlatformNotSupportedException(trouble);
        }

        // ---- One thread with a connection of its own owns the keys and the mouse, so a busy interface can't delay the game's.

        void Begin()
        {
            X.XInitThreads(); X.setlocale(0, ""); d = X.XOpenDisplay(null); if (d == IntPtr.Zero) throw new Exception("Timpa needs X11 or XWayland, and there is none here.");
            root = X.XDefaultRootWindow(d); int ev, er, major = 2, minor = 2; if (X.XQueryExtension(d, "XInputExtension", out input, out ev, out er) == 0 || X.XIQueryVersion(d, ref major, ref minor) != 0) throw new Exception("This desktop is too old for Timpa: it has no XInput 2.2.");
            onError = OnError; before = X.XSetErrorHandler(Marshal.GetFunctionPointerForDelegate(onError)); int a = 5, b = 0; X.XFixesQueryExtension(d, out ev, out er); X.XFixesQueryVersion(d, ref a, ref b); a = 0; b = 4; X.XCompositeQueryExtension(d, out ev, out er); X.XCompositeQueryVersion(d, ref a, ref b);
            var s = new X.SetAttributes { OverrideRedirect = 1 }; shield = X.XCreateWindow(d, root, 0, 0, 1, 1, 0, 0, 2 /* only takes clicks, shows nothing */, IntPtr.Zero, 1 << 9, ref s);
            blank = X.XCreatePixmapCursor(d, X.XCreateBitmapFromData(d, root, new byte[1], 1, 1), X.XCreateBitmapFromData(d, root, new byte[1], 1, 1), new short[8], new short[8], 0, 0);
            keys = new Keys(d); typing = new KeyTaker(this, Post); typing.Asked += (vk, ctrl, alt, shift) => { if (KeyAsked != null) KeyAsked(vk == 0x1B ? null : Hotkey.From(Keys.Names.FirstOrDefault(n => n.Value == vk).Key, ctrl, alt, shift)); }; mouse = new MouseTaker(this);
            wayland = OnWayland();
            X.XkbSetDetectableAutoRepeat(d, 1, out ev); X.pipe(wake); Watch(root, 1 /* every keyboard and mouse */, 13, 16); X.XSync(d, 0);
        }

        // X says so itself. Older ones don't, and only their keyboard and mouse tell, which come a little after X has started.
        bool OnWayland()
        {
            int a, b, c, n; if (X.XQueryExtension(d, "XWAYLAND", out a, out b, out c) != 0) return true; bool found = false;
            var all = X.XIQueryDevice(d, 0, out n); for (int i = 0; i < n; i++) if ((Marshal.PtrToStringUTF8(all[i].Name) ?? "").StartsWith("xwayland-")) found = true; X.XIFreeDeviceInfo(all); return found;
        }

        // A Wayland desktop asks "allow remote interaction?" when a program makes up keys or clicks, and that question takes the focus from the game. There the game's window is told by itself.
        void TellGame(int type, uint what)
        {
            ulong w, r, c; int x, y, wx = 0, wy = 0, revert; uint m = 0; X.XGetInputFocus(d, out w, out revert); if (w <= 1 || w == root) w = Active(); if (w == 0 || dressed.Contains(w)) return;
            Try(() => { X.XQueryPointer(d, w, out r, out c, out x, out y, out wx, out wy, out m); var e = new X.Event { Type = type, Display = d, Window = w, Root = root, X = wx, Y = wy, State = m, Key = what, Same = 1 }; X.XSendEvent(d, w, 1, 1L << type - 2, ref e); });
        }

        void Watch(ulong w, int device, params int[] what) { var bits = Bits(what); fixed (byte* p = bits) { var m = new X.Mask { Device = device, Length = bits.Length, Bits = p }; X.XISelectEvents(d, w, ref m, 1); } }
        static byte[] Bits(int[] what) { var b = new byte[4]; foreach (var i in what) b[i >> 3] |= (byte)(1 << (i & 7)); return b; }

        void Loop()
        {
            var p = new[] { new X.Poll { File = X.XConnectionNumber(d), Want = 1 }, new X.Poll { File = wake[0], Want = 1 } }; var junk = new byte[64];
            while (true)
            {
                while (X.XPending(d) > 0) { X.Event e; X.XNextEvent(d, out e); try { On(ref e); } catch (Exception) { } }
                Action a; if (work.TryDequeue(out a)) { try { a(); } catch (Exception) { } continue; }
                X.XFlush(d); if (X.XPending(d) > 0) continue; X.poll(p, 2, typing.Wait); if ((p[1].Got & 1) != 0) X.read(wake[0], junk, 64); typing.Repeat();
            }
        }

        void Post(Action a) { work.Enqueue(a); X.write(wake[1], new byte[1], 1); }
        T Ask<T>(Func<T> f)
        {
            if (Thread.CurrentThread == thread) return f(); T r = default(T); using (var done = new ManualResetEventSlim()) { Post(() => { try { r = f(); } finally { done.Set(); } }); done.Wait(); }
            return r;
        }

        // X tells about mistakes later, and by default ends the program for them.
        int OnError(IntPtr display, ref X.ErrorEvent e) { if (display == d) { failed = display; error = e.Code; return 0; } return before == IntPtr.Zero ? 0 : ((delegate* unmanaged[Cdecl]<IntPtr, ref X.ErrorEvent, int>)before)(display, ref e); }
        // True when X did it.
        bool Try(Action a)
        {
            X.XSync(d, 0); var old = X.XSetErrorHandler(Marshal.GetFunctionPointerForDelegate(onError)); if (old != Marshal.GetFunctionPointerForDelegate(onError)) before = old; error = 0;
            try { a(); X.XSync(d, 0); return error == 0; } finally { X.XSetErrorHandler(old); }
        }

        void On(ref X.Event e)
        {
            if (e.Type == 34) { X.XRefreshKeyboardMapping(ref e); keys.Read(); return; }   // another keyboard layout
            if (e.Type == 3) { if (!quiet && chatKey != 0 && keys.From(e.Key) == chatKey) { chatUp = true; if (typing.Busy) typing.LetUp(); } return; }   // whoever has a key pressed for them also hears it let go
            if (e.Type != 35 || e.Extension != input || X.XGetEventData(d, ref e) == 0) return;
            try
            {
                int what = e.What, source = *(int*)(e.Data + 52), detail = *(int*)(e.Data + 56);
                if (what == 13) { Pressed(detail); return; } if (what == 16) { mouse.LetGo(); return; }
                if (what == 2 || what == 3) typing.Key((uint)detail, what == 2);
                else if (what == 4 || what == 5) mouse.Click(detail, what == 4);
                else if (what == 17) mouse.Move(*(int*)(e.Data + 48), *(int*)(e.Data + 64), *(byte**)(e.Data + 72), *(double**)(e.Data + 80));
            }
            finally { X.XFreeEventData(d, ref e); }
        }

        // ---- Keys that work while playing. They are taken from the game, and also heard when a game has the whole keyboard to itself.

        int chatKey; bool chatUp; readonly Dictionary<string, string> claims = new Dictionary<string, string>(); readonly List<int[]> taken = new List<int[]>();
        public event Action KeyPressed, SnipPressed, GalleryPressed, QuickPressed; public event Action<string> WidgetKey, KeyAsked;

        void Pressed(int code)
        {
            if (quiet || typing.Busy) return; int vk = keys.From((uint)code); uint with = Held; bool ctrl = (with & 4) != 0, shift = (with & 1) != 0, alt = (with & 8) != 0;
            if (vk == chatKey && chatKey != 0) { chatUp = false; var h = alt ? vk == 0x73 ? null : QuickPressed : ctrl ? SnipPressed : shift ? GalleryPressed : KeyPressed; if (h != null) h(); return; }
            string k; if (claims.TryGetValue(Id(vk, ctrl, alt, shift), out k) && WidgetKey != null) WidgetKey(k);
        }
        static string Id(int vk, bool ctrl, bool alt, bool shift) { return vk + (ctrl ? "c" : "") + (alt ? "a" : "") + (shift ? "s" : ""); }

        // With and without CapsLock and NumLock, which X counts as different keys.
        bool Grab(int code, uint mods, bool chat) { bool all = true; foreach (uint locks in new uint[] { 0, 2, 16, 18 }) if (Try(() => X.XGrabKey(d, code, mods | locks, root, 1, 1, 1))) taken.Add(new[] { code, (int)(mods | locks), chat ? 1 : 0 }); else all = false; return all; }
        void LetGo(bool chat) { foreach (var t in taken.Where(t => (t[2] == 1) == chat).ToArray()) { X.XUngrabKey(d, t[0], (uint)t[1], root); taken.Remove(t); } }

        public bool ClaimKey(string key)
        {
            int vk; if (!Keys.Names.TryGetValue(key, out vk)) return false;
            return Ask(() => { int c = Place(vk); if (c == 0 || !Grab(c, 0, true)) { LetGo(true); return false; } Grab(c, 4, true); Grab(c, 1, true); if (vk != 0x73) Grab(c, 8, true); chatKey = keys.From((uint)c); X.XSync(d, 0); return true; });
        }
        int Place(int vk) { int c = keys.Code(vk); return c == 0 && vk == 0xDF ? 49 : c; }   // left of 1 on every keyboard
        public void ReleaseKey() { Ask(() => { LetGo(true); chatKey = 0; return X.XSync(d, 0); }); }
        public string KeyLabel(string key) { return Ask(() => keys.Label(key)); }
        public void AskKey(bool on) { typing.Asking = on; }

        public string[] ClaimKeys(string[] want)
        {
            return Ask(() =>
            {
                LetGo(false); claims.Clear(); var missed = new List<string>();
                foreach (var k in want)
                {
                    int vk; bool ctrl = Hotkey.Has(k, "Ctrl"), alt = Hotkey.Has(k, "Alt"), shift = Hotkey.Has(k, "Shift"); int c = Keys.Names.TryGetValue(Hotkey.Base(k), out vk) ? keys.Code(vk) : 0;
                    if (c != 0 && Grab(c, (ctrl ? 4u : 0) | (alt ? 8u : 0) | (shift ? 1u : 0), false)) claims[Id(vk, ctrl, alt, shift)] = k; else missed.Add(k);
                }
                // Sprinting or crouching holds Shift or Ctrl; a key by itself should still count then.
                foreach (var k in want.Where(k => !k.Contains('+') && !missed.Contains(k))) { int vk = Keys.Names[k]; foreach (uint with in new uint[] { 1, 4, 5 }) { var id = Id(vk, (with & 4) != 0, false, (with & 1) != 0); if (!claims.ContainsKey(id) && Grab(keys.Code(vk), with, false)) claims[id] = k; } }
                X.XSync(d, 0); return missed.ToArray();
            });
        }

        // ---- Taking the devices themselves. The game keeps its focus and even its own hold on the mouse, it just gets nothing.

        class Taker
        {
            protected readonly X11Platform on; protected readonly List<int> mine = new List<int>(); readonly int use; readonly int[] what; int made;   // made: the one that other programs type and click with
            public Taker(X11Platform on, int use, params int[] what) { this.on = on; this.use = use; this.what = what; }
            protected virtual void Seen(X.Device* x) { }

            public virtual bool Take()
            {
                int n; var all = X.XIQueryDevice(on.d, 0, out n); int real = 0, got = 0; made = 0;
                try { for (int i = 0; i < n; i++) if (all[i].Use == use && all[i].Enabled != 0) { bool x = (Marshal.PtrToStringUTF8(all[i].Name) ?? "").Contains("XTEST"); if (x) made = all[i].Id; else real++; Seen(all + i); if (Hold(all[i].Id)) { mine.Add(all[i].Id); if (!x) got++; } } }
                finally { X.XIFreeDeviceInfo(all); }
                X.XSync(on.d, 0); if (got > 0 && got == real) return true; Release(); return false;
            }
            protected bool Hold(int id) { var bits = Bits(what); fixed (byte* p = bits) { var m = new X.Mask { Device = id, Length = bits.Length, Bits = p }; return X.XIGrabDevice(on.d, id, on.root, 0, 0, 1, 1, 0, ref m) == 0; } }
            public virtual void Release() { foreach (var i in mine) X.XIUngrabDevice(on.d, i, 0); mine.Clear(); X.XSync(on.d, 0); }
            public bool Held { get { return mine.Count > 0; } }

            // Something the game should get after all.
            protected void Give(Action a) { bool had = mine.Contains(made); if (had) X.XIUngrabDevice(on.d, made, 0); a(); X.XSync(on.d, 0); if (had && !Hold(made)) mine.Remove(made); }
        }

        class KeyDevices : Taker
        {
            public KeyDevices(X11Platform on) : base(on, 4, 2, 3) { }
            // Taken by itself, a keyboard leaves X thinking that what was held then still is, and the next press is lost. Only made-up keys mend that, so on a Wayland desktop it is the keyboard as a whole, unless the game has that.
            public override bool Take()
            {
                if (on.wayland) { int n, whole = 0; var all = X.XIQueryDevice(on.d, 0, out n); for (int i = 0; i < n; i++) if (all[i].Use == 2) whole = all[i].Id; X.XIFreeDeviceInfo(all); if (whole != 0 && Hold(whole)) { mine.Add(whole); return true; } }
                return base.Take();
            }
            public void Press(uint code, bool down) { if (on.wayland) { on.TellGame(down ? 2 : 3, code); return; } Give(() => X.XTestFakeKeyEvent(on.d, code, down ? 1 : 0, 0)); }
            // Let go while it was ours, so the game still thinks it is held.
            public void Lift(uint code) { if (on.wayland) { on.TellGame(3, code); return; } Give(() => { X.XTestFakeKeyEvent(on.d, code, 1, 0); X.XTestFakeKeyEvent(on.d, code, 0, 0); }); }
        }

        class KeyTaker : Typing
        {
            readonly X11Platform on; readonly KeyDevices devices; readonly HashSet<uint> given = new HashSet<uint>(); readonly byte[] state = new byte[32]; IntPtr writing; bool wrote; ulong hidden; int group;
            uint again; DateTime next;   // a key that is held repeats; X only does that for the keyboard as a whole
            public KeyTaker(X11Platform on, Action<Action> post) : base(post) { this.on = on; devices = new KeyDevices(on); }

            public bool Busy { get { return devices.Held && !draining; } }
            public bool Open(int vk, IntPtr front) { again = 0; if (!on.wayland) on.wayland = on.OnWayland(); if (writing != IntPtr.Zero) X.XFree(X.Xutf8ResetIC(writing)); X.XkbGetState(on.d, 0x100, state); group = state[0]; if (!Start(vk, front)) return false; if (on.chatUp || !on.wayland && !Down().Contains(vk)) LetUp(); return true; }
            protected override bool Taken { get { return devices.Held; } }
            // The chat key holds the keyboard until it is let go. Each keyboard is taken before that ends, or a quick tap would be let go in between, where only the game hears it.
            protected override bool Take() { given.Clear(); if (on.wayland) { X.XUngrabKeyboard(on.d, 0); X.XSync(on.d, 0); return devices.Take(); } bool all = devices.Take(); X.XUngrabKeyboard(on.d, 0); X.XSync(on.d, 0); return all || devices.Take(); }
            protected override void Release() { again = 0; foreach (var c in given.ToArray()) devices.Press(c, false); given.Clear(); devices.Release(); }
            protected override IEnumerable<int> Down() { var k = new byte[32]; X.XQueryKeymap(on.d, k); for (int c = 8; c < 256; c++) if ((k[c >> 3] & 1 << (c & 7)) != 0) yield return on.keys.From((uint)c); }
            protected override bool CapsOn { get { return (on.Held & 2) != 0; } }
            protected override bool Elsewhere() { var a = on.Active(); return a != (ulong)front && a != 0 && !on.Ours(a); }

            public void Key(uint code, bool down)
            {
                int vk = on.keys.From(code); if ((on.Held & 16) == 0) vk = Keys.Pad(vk);
                if (down) { if (given.Contains(code)) return; again = code; next = DateTime.UtcNow.AddMilliseconds(450); } else if (again == code) again = 0;
                bool was = held.Contains(vk), chat = vk == chatKey; if (OnKey(vk, code, down)) return; if (down) { given.Add(code); again = 0; devices.Press(code, true); return; }
                if (given.Remove(code)) devices.Press(code, false); else if (was && chat) { if (!on.wayland) on.Quietly(() => devices.Lift(code)); } else if (was) devices.Lift(code);
            }

            public int Wait { get { return again == 0 ? -1 : Math.Max(0, (int)(next - DateTime.UtcNow).TotalMilliseconds) + 1; } }
            public void Repeat() { if (again == 0 || DateTime.UtcNow < next) return; if (!Busy) { again = 0; return; } next = DateTime.UtcNow.AddMilliseconds(33); int vk = on.keys.From(again); if (swallowed.Contains(vk)) OnKey(vk, again, true); }

            // X's own way from keys to letters, which knows every layout and how accents are put together.
            protected override string Translate(int vk, uint code, bool shift, bool altGr)
            {
                if (!wrote)
                {
                    wrote = true; X.XSetLocaleModifiers("@im=none"); hidden = X.XCreateSimpleWindow(on.d, on.root, 0, 0, 1, 1, 0, 0, 0); var im = X.XOpenIM(on.d, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    if (im == IntPtr.Zero) { X.setlocale(0, "C.UTF-8"); X.XSetLocaleModifiers("@im=none"); im = X.XOpenIM(on.d, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); } if (im != IntPtr.Zero) writing = X.XCreateIC(im, "inputStyle", new IntPtr(0x408), "clientWindow", hidden, IntPtr.Zero); if (writing != IntPtr.Zero) X.XSetICFocus(writing);
                }
                if (writing == IntPtr.Zero) return ""; uint m = (shift ? 1u : 0) | (caps ? 2u : 0) | (on.Held & 16) | (altGr ? X.XkbKeysymToModifiers(on.d, 0xfe03) : 0) | (uint)group << 13;
                var e = new X.Event { Type = 2, Display = on.d, Window = hidden, Root = on.root, State = m, Key = code, Same = 1 }; if (X.XFilterEvent(ref e, hidden) != 0 && X.XCheckTypedWindowEvent(on.d, hidden, 2, out e) == 0) return "";   // the first half of an accent; after the second, the finished letter waits as a key of its own
                var b = new byte[64]; ulong sym; int status; int n = X.Xutf8LookupString(writing, ref e, b, 64, out sym, out status); if (n <= 0 || status != 2 && status != 4) return ""; return new string(Encoding.UTF8.GetString(b, 0, n).Where(c => !char.IsControl(c)).ToArray());
            }
        }

        // Shift 1, CapsLock 2, Ctrl 4, Alt 8, NumLock 16
        uint Held { get { ulong r, c; int a, b, e, f; uint m; X.XQueryPointer(d, root, out r, out c, out a, out b, out e, out f, out m); return m; } }

        // Nobody hears this one, not the game and not our own hotkeys.
        bool quiet;
        void Quietly(Action a)
        {
            X.XGrabKeyboard(d, root, 0, 1, 1, 0); a(); X.XSync(d, 0); X.XUngrabKeyboard(d, 0); X.XSync(d, 0);
            quiet = true; try { while (X.XPending(d) > 0) { X.Event e; X.XNextEvent(d, out e); On(ref e); } } finally { quiet = false; }
        }

        class MouseTaker : Taker
        {
            public event Action<int, int> Moved; public event Action<int, bool> Button; public event Action<int> Wheel;
            readonly HashSet<int> pressed = new HashSet<int>(); readonly Dictionary<int, double[]> fixedAt = new Dictionary<int, double[]>();   // touch screens and tablets say where they are, not how far they moved: smallest and largest x and y, then the last ones
            double restX, restY; bool leaving, waiting; public IntPtr Front;
            public MouseTaker(X11Platform on) : base(on, 3, 4, 5, 17) { }
            // A Wayland desktop forgets to show the pointer again when the mouse comes back. Hiding it for a moment reminds it; one the game hides itself stays hidden.
            public override void Release() { bool had = Held; base.Release(); if (had && on.wayland) { X.XFixesHideCursor(on.d, on.root); X.XSync(on.d, 0); X.XFixesShowCursor(on.d, on.root); X.XSync(on.d, 0); } }

            protected override void Seen(X.Device* x)
            {
                var a = new double[] { 0, 0, 0, 0, double.NaN, double.NaN }; bool places = false; for (int i = 0; i < x->Classes; i++) { var v = (X.Axis*)x->Class[i]; if (v->Type == 2 && v->Number < 2 && v->Mode == 1 && v->Max > v->Min) { places = true; a[v->Number * 2] = v->Min; a[v->Number * 2 + 1] = v->Max; } }
                if (places) fixedAt[x->Id] = a;
            }
            public bool Open(IntPtr front) { Front = front; leaving = false; restX = restY = 0; if (Held) return true; pressed.Clear(); fixedAt.Clear(); if (on.wayland && Buttons) return waiting = true; return Take(); }
            // On a Wayland desktop the game keeps the mouse until it has heard that its buttons are let go.
            bool Buttons { get { return (on.Held & 0x1f00) != 0; } }
            public void LetGo() { if (waiting && !Buttons) { waiting = false; Take(); } }
            // What was pressed in the chat is let go in the chat; then the game has its mouse back.
            public void Close() { waiting = false; if (!Held) return; leaving = true; if (pressed.Count == 0) Release(); else { var t = new Timer(_ => on.Post(() => { if (leaving) Release(); })); t.Change(2000, Timeout.Infinite); } }

            public void Click(int button, bool down)
            {
                if (button >= 4 && button <= 7) { if (down && button < 6 && !leaving && Wheel != null) Wheel(button == 4 ? 1 : -1); return; }
                int b = button == 1 ? 0 : button == 3 ? 1 : button; if (down) { if (leaving) return; pressed.Add(button); if (b < 2 && Button != null) Button(b, true); return; }
                if (!pressed.Remove(button)) { if (!on.wayland) Give(() => { X.XTestFakeButtonEvent(on.d, (uint)button, 1, 0); X.XTestFakeButtonEvent(on.d, (uint)button, 0, 0); }); return; }   // held since before the chat opened
                if (leaving) { if (pressed.Count == 0) Release(); } else if (b < 2 && Button != null) Button(b, false);
            }

            public void Move(int device, int length, byte* mask, double* values)
            {
                if (leaving) return; double dx = 0, dy = 0; double[] a; fixedAt.TryGetValue(device, out a); int k = 0;
                for (int i = 0; i < 2 && i < length * 8; i++)
                {
                    if ((mask[0] & 1 << i) == 0) continue; double v = values[k++];
                    if (a != null && a[i * 2 + 1] > a[i * 2]) { double was = a[4 + i]; a[4 + i] = v; v = double.IsNaN(was) ? 0 : (v - was) / (a[i * 2 + 1] - a[i * 2]) * (i == 0 ? on.wide : on.high); }
                    if (i == 0) dx = v; else dy = v;
                }
                restX += dx; restY += dy; int x = (int)restX, y = (int)restY; restX -= x; restY -= y; if ((x != 0 || y != 0) && Moved != null) Moved(x, y);
            }
        }

        double wide = 1920, high = 1080;
        public event Action<string> Typed { add { typing.Typed += value; } remove { typing.Typed -= value; } }
        public event Action<EditKey, bool, bool> Edited { add { typing.Edited += value; } remove { typing.Edited -= value; } }
        public event Action<bool> Finishing { add { typing.Finishing += value; } remove { typing.Finishing -= value; } }
        public event Action Finished { add { typing.Finished += value; } remove { typing.Finished -= value; } }
        public bool StartCatching(string key, GameWindow game) { int vk; return Keys.Names.TryGetValue(key, out vk) && Ask(() => typing.Open(keys.From((uint)Place(vk)), game.Handle)); }
        public void StopCatching() { Post(typing.Drain); }
        public void HoldKeys(bool on) { typing.Hold = on; }
        public event Action<int, int> MouseMoved { add { mouse.Moved += value; } remove { mouse.Moved -= value; } }
        public event Action<int, bool> MouseButton { add { mouse.Button += value; } remove { mouse.Button -= value; } }
        public event Action<int> MouseWheel { add { mouse.Wheel += value; } remove { mouse.Wheel -= value; } }
        public bool StartMouse(IntPtr front) { return Ask(() => { X.Attributes a; X.XGetWindowAttributes(d, root, out a); wide = a.Width; high = a.Height; return mouse.Open(front); }); }
        public void StopMouse() { Post(mouse.Close); }

        // Only on X11: a Wayland desktop draws the pointer itself and doesn't let us move it.
        public bool HidePointer() { return !wayland && Ask(() => { X.XFixesHideCursor(d, root); X.XSync(d, 0); return true; }); }
        public void ShowPointer(PixelPoint? at) { Ask(() => { if (at != null) X.XWarpPointer(d, 0, root, 0, 0, 0, 0, at.Value.X, at.Value.Y); X.XFixesShowCursor(d, root); return X.XSync(d, 0); }); }

        // A game hides its pointer by making it see-through.
        public PixelPoint MouseAt(out bool showing)
        {
            bool seen = false; var at = Ask(() =>
            {
                ulong r, c; int x, y, wx, wy; uint m; X.XQueryPointer(d, root, out r, out c, out x, out y, out wx, out wy, out m); var i = X.XFixesGetCursorImage(d);
                if (i != null) { for (int k = 0; k < i->Width * i->Height && !seen; k++) seen = (i->Pixels[k] >> 24 & 255) > 20; X.XFree((IntPtr)i); } return new PixelPoint(x, y);
            }); showing = seen; return at;
        }

        // ---- Windows

        readonly Dictionary<string, ulong> atoms = new Dictionary<string, ulong>();
        ulong Atom(string n) { ulong a; if (!atoms.TryGetValue(n, out a)) atoms[n] = a = X.XInternAtom(d, n, 0); return a; }

        byte[] Read(ulong w, string name, out int format, long most = 4096)
        {
            ulong type, n, left; IntPtr p; format = 0; byte[] r = null; int f = 0;
            Try(() => { if (X.XGetWindowProperty(d, w, Atom(name), 0, most, 0, 0, out type, out f, out n, out left, out p) != 0 || p == IntPtr.Zero) return; r = new byte[(int)n * (f == 32 ? 8 : f / 8)]; Marshal.Copy(p, r, 0, r.Length); X.XFree(p); }); format = f; return r != null && r.Length > 0 ? r : null;
        }
        ulong[] Numbers(ulong w, string name, long most = 4096) { int f; var b = Read(w, name, out f, most); return b == null || f != 32 ? new ulong[0] : MemoryMarshal.Cast<byte, ulong>(b).ToArray(); }
        string Words(ulong w, string name) { int f; var b = Read(w, name, out f); return b == null || f != 8 ? null : Encoding.UTF8.GetString(b); }

        ulong Active()
        {
            var a = Numbers(root, "_NET_ACTIVE_WINDOW"); ulong w; int revert; X.XGetInputFocus(d, out w, out revert); if (w > 1 && dressed.Contains(w)) return w;   // the window manager doesn't know ours
            if (a.Length > 0 && a[0] != 0) return a[0]; return w <= 1 || w == root ? 0 : w;
        }
        bool Ours(ulong w) { return dressed.Contains(w) || Pid(w) == Environment.ProcessId; }
        int Pid(ulong w) { var p = Numbers(w, "_NET_WM_PID"); return p.Length == 0 ? 0 : (int)p[0]; }

        // The same name as on Windows when the game is a Windows one, so settings and shared things fit together.
        public static string NameOf(string[] command, string program, string kind)
        {
            foreach (var a in command) if (a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { var n = a.Substring(a.LastIndexOfAny(new[] { '\\', '/' }) + 1); return n.Substring(0, n.Length - 4); }
            if (!string.IsNullOrEmpty(program)) return program; kind = kind ?? ""; return kind.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? kind.Substring(0, kind.Length - 4) : kind;
        }
        string NameOf(ulong w)
        {
            int pid = Pid(w); var c = (Words(w, "WM_CLASS") ?? "").Split('\0'); var kind = c.Length > 1 ? c[1] : c[0]; if (pid == 0) return NameOf(new string[0], null, kind);
            try { var all = File.ReadAllText("/proc/" + pid + "/cmdline").Split('\0'); string program = null; try { program = Path.GetFileName(File.ResolveLinkTarget("/proc/" + pid + "/exe", false).FullName); } catch (Exception) { program = Path.GetFileName(all[0]); } if (program != null && (program.StartsWith("wine") || program.StartsWith("python") || program == "java" || program == "bwrap")) program = kind == "" ? program : null; return NameOf(all, program, kind); }
            catch (Exception) { return NameOf(new string[0], null, kind); }   // a sandbox has its own numbers for programs
        }

        ulong lastWindow; string lastName;
        PixelRect Place(ulong w) { X.Attributes a = default(X.Attributes); int x = 0, y = 0; ulong c; if (!Try(() => { X.XGetWindowAttributes(d, w, out a); X.XTranslateCoordinates(d, w, root, 0, 0, out x, out y, out c); })) return default(PixelRect); return new PixelRect(x, y, a.Width, a.Height); }

        public GameWindow Front()
        {
            return Ask(() =>
            {
                KeepUp(); var w = Active(); var g = new GameWindow { Handle = (IntPtr)(long)w, Name = "" }; var r = w == 0 ? default(PixelRect) : Place(w); g.Screen = Monitor(r); if (w == 0) return g;
                if (w != lastWindow) { lastWindow = w; lastName = NameOf(w); } g.Name = lastName; g.Title = Words(w, "_NET_WM_NAME") ?? Words(w, "WM_NAME") ?? "";
                if (Numbers(w, "_NET_WM_WINDOW_TYPE").Contains(Atom("_NET_WM_WINDOW_TYPE_DESKTOP")) || dressed.Contains(w)) return g;
                g.Fullscreen = r.X <= g.Screen.X && r.Y <= g.Screen.Y && r.Right >= g.Screen.Right && r.Bottom >= g.Screen.Bottom; return g;
            });
        }

        // The screen it is on for the most part.
        PixelRect Monitor(PixelRect r)
        {
            var all = new List<PixelRect>(); int n; X.Attributes a; X.XGetWindowAttributes(d, root, out a); var m = X.XRRGetMonitors(d, root, 1, out n); for (int i = 0; m != null && i < n; i++) all.Add(new PixelRect(m[i].X, m[i].Y, m[i].Width, m[i].Height)); if (m != null) X.XRRFreeMonitors(m);
            return all.Count == 0 ? new PixelRect(0, 0, a.Width, a.Height) : all.OrderByDescending(s => { var o = s.Intersect(r); return (long)Math.Max(0, o.Width) * Math.Max(0, o.Height); }).First();
        }

        // ---- Our own windows. The window manager leaves them alone, so they can be above a fullscreen game.

        readonly List<ulong> dressed = new List<ulong>();
        static ulong Handle(Window w) { var h = w.TryGetPlatformHandle(); return h == null ? 0 : (ulong)(long)h.Handle; }

        public void Ready(Window w)
        {
            var h = Handle(w); if (h == 0) return; Ask(() => { if (dressed.Contains(h)) return true; dressed.RemoveAll(x => { X.Attributes a; return !Try(() => X.XGetWindowAttributes(d, x, out a)); }); dressed.Add(h); return Try(() => { var s = new X.SetAttributes { OverrideRedirect = 1 }; X.XChangeWindowAttributes(d, h, 1 << 9, ref s); }); });
        }
        public void Dress(Window w, bool interactive) { var h = Handle(w); if (h == 0) return; Ask(() => Try(() => { if (interactive) { X.XFixesSetWindowShapeRegion(d, h, 2, 0, 0, 0); return; } var none = X.XFixesCreateRegion(d, IntPtr.Zero, 0); X.XFixesSetWindowShapeRegion(d, h, 2, 0, 0, none); X.XFixesDestroyRegion(d, none); })); }
        public void Under(Window w, Window ours) { }
        public bool Showing(IntPtr w) { return true; }
        public void Raise(Window w) { var h = Handle(w); if (h != 0) Ask(() => { if (dressed.Remove(h)) dressed.Add(h); return Try(() => X.XRaiseWindow(d, h)); }); }

        // Window managers bring the game up again when it gets focus; then ours go above it once more, in their own order.
        void KeepUp()
        {
            if (dressed.Count == 0) return; ulong r, p; ulong* c; uint n; if (X.XQueryTree(d, root, out r, out p, out c, out n) == 0 || c == null) return; bool under = false, seen = false;
            for (uint i = 0; i < n; i++) if (dressed.Contains(c[i])) seen = true; else if (seen && c[i] != shield) { X.Attributes a = default(X.Attributes); var w = c[i]; if (Try(() => X.XGetWindowAttributes(d, w, out a)) && a.MapState == 2 && a.OverrideRedirect == 0) under = true; }
            X.XFree((IntPtr)c); if (under) foreach (var w in dressed.ToArray()) Try(() => X.XRaiseWindow(d, w));
        }

        public void ShowShield(PixelRect s, bool hide) { Ask(() => { X.XDefineCursor(d, shield, hide ? blank : 0); X.XMoveResizeWindow(d, shield, s.X, s.Y, (uint)s.Width, (uint)s.Height); X.XMapWindow(d, shield); X.XRaiseWindow(d, shield); foreach (var w in dressed.ToArray()) Try(() => X.XRaiseWindow(d, w)); return X.XSync(d, 0); }); }
        public void HideShield() { Post(() => X.XUnmapWindow(d, shield)); }

        public void Focus(IntPtr window) { var w = (ulong)(long)window; if (w != 0) Ask(() => { if (dressed.Contains(w)) { X.Attributes a = default(X.Attributes); for (int i = 0; i < 20 && Try(() => X.XGetWindowAttributes(d, w, out a)) && a.MapState != 2; i++) Thread.Sleep(10); return Try(() => X.XSetInputFocus(d, w, 2, 0)); } return Activate(w); }); }
        void Tell(ulong w, ulong what) { var e = new X.Event { Type = 33, Window = w, MessageType = what, Format = 32 }; e.Values[0] = 2; X.XSendEvent(d, root, 0, 0x180000, ref e); X.XSync(d, 0); }
        bool Activate(ulong w)
        {
            if (Numbers(root, "_NET_SUPPORTED").Contains(Atom("_NET_ACTIVE_WINDOW"))) Tell(w, Atom("_NET_ACTIVE_WINDOW"));
            return Try(() => { ulong f; int r; X.XGetInputFocus(d, out f, out r); if (f <= 1 || dressed.Contains(f)) X.XSetInputFocus(d, w, 2, 0); });
        }
        ulong WindowOf(string game) { return Numbers(root, "_NET_CLIENT_LIST").Append(Active()).FirstOrDefault(x => x != 0 && string.Equals(NameOf(x), game, StringComparison.OrdinalIgnoreCase)); }
        public bool Bring(string game) { return Ask(() => { var w = WindowOf(game); return w != 0 && Activate(w); }); }
        public byte[] Icon(string game) { var all = Ask(() => { var w = WindowOf(game); return w == 0 ? new ulong[0] : Numbers(w, "_NET_WM_ICON", 1 << 20); }); return ProgramIcons.FromList(all); }

        // ---- Pictures of the screen. The game's own picture is taken where the desktop keeps one, so nothing of ours is in it.

        public Shot Capture(PixelRect a, IntPtr[] without)
        {
            return Ask(() =>
            {
                var s = new Shot { W = a.Width, H = a.Height, Pixels = new byte[a.Width * a.Height * 4] }; X.Attributes all; X.XGetWindowAttributes(d, root, out all); var screen = new PixelRect(0, 0, all.Width, all.Height); var w = Active(); if (dressed.Contains(w)) w = 0;
                if (w != 0) for (int i = 0; i < 20; i++) { ulong r, up = 0; ulong* c; uint n; var of = w; if (!Try(() => { X.XQueryTree(d, of, out r, out up, out c, out n); if (c != null) X.XFree((IntPtr)c); }) || up == root || up == 0) break; w = up; }   // its frame
                var at = w == 0 ? default(PixelRect) : Place(w); var part = at.Intersect(a); bool whole = part == a.Intersect(screen);
                if (!whole || without.Length == 0) Copy(root, a.Intersect(screen), a.Intersect(screen).Position, s, a); if (without.Length == 0 || w == 0 || part.Width < 1 || part.Height < 1) return s;
                bool kept = X.XGetSelectionOwner(d, Atom("_NET_WM_CM_S0")) != 0; bool mine = Try(() => X.XCompositeRedirectWindow(d, w, 0)); if (!kept) Thread.Sleep(80); ulong map = 0;
                try { if (!Try(() => map = X.XCompositeNameWindowPixmap(d, w)) || !Copy(map, new PixelRect(part.X - at.X, part.Y - at.Y, part.Width, part.Height), part.Position, s, a)) Copy(root, part, part.Position, s, a); }
                finally { if (map != 0) Try(() => X.XFreePixmap(d, map)); if (mine) Try(() => X.XCompositeUnredirectWindow(d, w, 0)); }
                return s;
            });
        }

        bool Copy(ulong from, PixelRect r, PixelPoint at, Shot to, PixelRect area)
        {
            if (r.Width < 1 || r.Height < 1) return false; X.Image* i = null; if (!Try(() => i = X.XGetImage(d, from, r.X, r.Y, (uint)r.Width, (uint)r.Height, ulong.MaxValue, 2)) || i == null) return false;
            try { if (i->Bits != 32 || i->ByteOrder != 0) return false; for (int y = 0; y < r.Height; y++) Marshal.Copy((IntPtr)(i->Data + (long)y * i->Line), to.Pixels, ((at.Y - area.Y + y) * area.Width + at.X - area.X) * 4, r.Width * 4); return true; }
            finally { X.XDestroyImage(i); }
        }

        // Without this, see-through windows are black.
        public string Warning { get { return Ask(() => X.XGetSelectionOwner(d, Atom("_NET_WM_CM_S0"))) == 0 && Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") == null ? "Your desktop has its transparency effects (compositing) turned off, so chat will have a black background. You can turn them on in your desktop's settings." : null; } }

        // ---- What the desktop itself does

        public ISecretStore Secrets(string folder) { return new PrivateFile(Path.Combine(folder, "login.dat")); }
        public bool ReducedMotion { get { return (Tool.Run("gsettings", 1500, "get", "org.gnome.desktop.interface", "enable-animations") ?? "").Trim() == "false"; } }
        public Sound[] Sounds(string game) { return Desk.Sounds(game); }
        public void SetSound(string id, double level, bool muted) { Desk.SetSound(id, level, muted); }
        public bool? Mic() { return Desk.Mic(); }
        public void SetMic(bool muted) { Desk.SetMic(muted); }
        public bool Media(string what, string player) { return Desk.Media(what, player); }
        public Song[] Songs() { return Desk.Songs(); }
        public bool Hears { get { return false; } }
        public Hearing Hear(string player) { return null; }
        public bool Switching { get { return !wayland && (Ask(() => Held) & 8) != 0; } }
        public Load Load(IntPtr window) { return Desk.Load(); }
        public Player Play(string file, bool video) { return new GstPlayer().Start(file, video); }
        public void Chime() { ThreadPool.QueueUserWorkItem(_ => Desk.Chime()); }
        public void Recycle(string file) { Desk.Recycle(file); }
        public string ReadText(Shot s) { return Desk.ReadText(s); }
    }
}
