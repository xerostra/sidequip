using System;
using System.Runtime.InteropServices;

namespace GameChat.Linux
{
    // The parts of X11 that are used here, as the X headers describe them.
    internal static unsafe class X
    {
        const string X11 = "libX11.so.6", Xi = "libXi.so.6", Test = "libXtst.so.6", Fixes = "libXfixes.so.3", Randr = "libXrandr.so.2", Comp = "libXcomposite.so.1";

        [StructLayout(LayoutKind.Explicit, Size = 192)] public struct Event
        {
            [FieldOffset(0)] public int Type; [FieldOffset(8)] public ulong Serial; [FieldOffset(24)] public IntPtr Display; [FieldOffset(32)] public ulong Window;
            [FieldOffset(40)] public ulong Root; [FieldOffset(40)] public ulong Atom; [FieldOffset(64)] public int X; [FieldOffset(68)] public int Y; [FieldOffset(80)] public uint State; [FieldOffset(84)] public uint Key; [FieldOffset(88)] public int Same;   // key events
            [FieldOffset(32)] public int Extension; [FieldOffset(36)] public int What; [FieldOffset(48)] public byte* Data;                 // XInput events
            [FieldOffset(40)] public ulong MessageType; [FieldOffset(48)] public int Format; [FieldOffset(56)] public fixed long Values[5];  // messages to the window manager
        }
        [StructLayout(LayoutKind.Sequential)] public struct ErrorEvent { public int Type; public IntPtr Display; public ulong Resource, Serial; public byte Code, Request, Minor; }
        [StructLayout(LayoutKind.Sequential)] public struct Attributes
        {
            public int X, Y, Width, Height, Border, Depth; public IntPtr Visual; public ulong Root; public int Class, BitGravity, WinGravity, BackingStore; public ulong Planes, Pixel; public int SaveUnder; public ulong Colormap; public int MapInstalled, MapState; public long AllMasks, YourMask, NoPropagate; public int OverrideRedirect; public IntPtr Screen;
        }
        [StructLayout(LayoutKind.Sequential)] public struct SetAttributes
        {
            public ulong BackPixmap, BackPixel, BorderPixmap, BorderPixel; public int BitGravity, WinGravity, BackingStore; public ulong Planes, Pixel; public int SaveUnder; public long EventMask, NoPropagate; public int OverrideRedirect; public ulong Colormap, Cursor;
        }
        [StructLayout(LayoutKind.Sequential)] public struct Image { public int Width, Height, XOffset, Format; public byte* Data; public int ByteOrder, BitmapUnit, BitOrder, Pad, Depth, Line, Bits; }
        [StructLayout(LayoutKind.Sequential)] public struct Device { public int Id; public IntPtr Name; public int Use, Attachment, Enabled, Classes; public IntPtr** Class; }
        [StructLayout(LayoutKind.Sequential)] public struct Axis { public int Type, Source, Number; public ulong Label; public double Min, Max, Value; public int Resolution, Mode; }
        [StructLayout(LayoutKind.Sequential)] public struct Mask { public int Device, Length; public byte* Bits; }
        [StructLayout(LayoutKind.Sequential)] public struct Monitor { public ulong Name; public int Primary, Automatic, Outputs, X, Y, Width, Height, MmWidth, MmHeight; public IntPtr Ids; }
        [StructLayout(LayoutKind.Sequential)] public struct CursorImage { public short X, Y; public ushort Width, Height, HotX, HotY; public ulong Serial; public ulong* Pixels; }
        public delegate int OnError(IntPtr display, ref ErrorEvent e);

        [DllImport(X11)] public static extern int XInitThreads();
        [DllImport(X11)] public static extern IntPtr XOpenDisplay(string name);
        [DllImport(X11)] public static extern ulong XDefaultRootWindow(IntPtr d);
        [DllImport(X11)] public static extern int XConnectionNumber(IntPtr d);
        [DllImport(X11)] public static extern int XRefreshKeyboardMapping(ref Event e);
        [DllImport(X11)] public static extern int XPending(IntPtr d);
        [DllImport(X11)] public static extern int XNextEvent(IntPtr d, out Event e);
        [DllImport(X11)] public static extern int XSync(IntPtr d, int discard);
        [DllImport(X11)] public static extern int XFlush(IntPtr d);
        [DllImport(X11)] public static extern int XGetEventData(IntPtr d, ref Event e);
        [DllImport(X11)] public static extern void XFreeEventData(IntPtr d, ref Event e);
        [DllImport(X11)] public static extern IntPtr XSetErrorHandler(IntPtr h);
        [DllImport(X11)] public static extern int XFree(IntPtr p);
        [DllImport(X11)] public static extern ulong XInternAtom(IntPtr d, string name, int only);
        [DllImport(X11)] public static extern int XGetWindowProperty(IntPtr d, ulong w, ulong p, long offset, long length, int delete, ulong type, out ulong realType, out int format, out ulong n, out ulong left, out IntPtr data);
        [DllImport(X11)] public static extern int XGetWindowAttributes(IntPtr d, ulong w, out Attributes a);
        [DllImport(X11)] public static extern int XChangeWindowAttributes(IntPtr d, ulong w, ulong mask, ref SetAttributes a);
        [DllImport(X11)] public static extern int XTranslateCoordinates(IntPtr d, ulong from, ulong to, int x, int y, out int rx, out int ry, out ulong child);
        [DllImport(X11)] public static extern int XQueryTree(IntPtr d, ulong w, out ulong root, out ulong parent, out ulong* children, out uint n);
        [DllImport(X11)] public static extern int XQueryPointer(IntPtr d, ulong w, out ulong root, out ulong child, out int x, out int y, out int wx, out int wy, out uint mask);
        [DllImport(X11)] public static extern int XGetInputFocus(IntPtr d, out ulong w, out int revert);
        [DllImport(X11)] public static extern int XSetInputFocus(IntPtr d, ulong w, int revert, ulong time);
        [DllImport(X11)] public static extern int XSendEvent(IntPtr d, ulong w, int propagate, long mask, ref Event e);
        [DllImport(X11)] public static extern ulong XCreateWindow(IntPtr d, ulong parent, int x, int y, uint w, uint h, uint border, int depth, uint cls, IntPtr visual, ulong mask, ref SetAttributes a);
        [DllImport(X11)] public static extern ulong XCreateSimpleWindow(IntPtr d, ulong parent, int x, int y, uint w, uint h, uint border, ulong ink, ulong back);
        [DllImport(X11)] public static extern int XSelectInput(IntPtr d, ulong w, long mask);
        [DllImport(X11)] public static extern int XMapWindow(IntPtr d, ulong w);
        [DllImport(X11)] public static extern int XUnmapWindow(IntPtr d, ulong w);
        [DllImport(X11)] public static extern int XRaiseWindow(IntPtr d, ulong w);
        [DllImport(X11)] public static extern int XMoveResizeWindow(IntPtr d, ulong w, int x, int y, uint width, uint height);
        [DllImport(X11)] public static extern int XDefineCursor(IntPtr d, ulong w, ulong cursor);
        [DllImport(X11)] public static extern ulong XCreateBitmapFromData(IntPtr d, ulong w, byte[] data, uint width, uint height);
        [DllImport(X11)] public static extern ulong XCreatePixmapCursor(IntPtr d, ulong source, ulong mask, short[] ink, short[] back, uint x, uint y);
        [DllImport(X11)] public static extern Image* XGetImage(IntPtr d, ulong w, int x, int y, uint width, uint height, ulong planes, int format);
        [DllImport(X11)] public static extern int XDestroyImage(Image* i);
        [DllImport(X11)] public static extern int XFreePixmap(IntPtr d, ulong p);
        [DllImport(X11)] public static extern ulong XGetSelectionOwner(IntPtr d, ulong atom);
        [DllImport(X11)] public static extern int XGrabKey(IntPtr d, int code, uint mods, ulong w, int owner, int pointer, int keyboard);
        [DllImport(X11)] public static extern int XUngrabKey(IntPtr d, int code, uint mods, ulong w);
        [DllImport(X11)] public static extern int XGrabKeyboard(IntPtr d, ulong w, int owner, int pointer, int keyboard, ulong time);
        [DllImport(X11)] public static extern int XUngrabKeyboard(IntPtr d, ulong time);
        [DllImport(X11)] public static extern int XQueryKeymap(IntPtr d, byte[] keys);
        [DllImport(X11)] public static extern ulong XkbKeycodeToKeysym(IntPtr d, byte code, int group, int level);
        [DllImport(X11)] public static extern uint XkbKeysymToModifiers(IntPtr d, ulong sym);
        [DllImport(X11)] public static extern int XkbSetDetectableAutoRepeat(IntPtr d, int on, out int can);
        [DllImport(X11)] public static extern int XkbGetState(IntPtr d, uint device, byte[] state);
        [DllImport(X11)] public static extern int XQueryExtension(IntPtr d, string name, out int opcode, out int ev, out int error);
        [DllImport(X11)] public static extern IntPtr XSetLocaleModifiers(string m);
        [DllImport(X11)] public static extern IntPtr XOpenIM(IntPtr d, IntPtr db, IntPtr name, IntPtr cls);
        [DllImport(X11)] public static extern IntPtr XCreateIC(IntPtr im, string a, IntPtr style, string b, ulong window, IntPtr end);
        [DllImport(X11)] public static extern void XSetICFocus(IntPtr ic);
        [DllImport(X11)] public static extern IntPtr Xutf8ResetIC(IntPtr ic);
        [DllImport(X11)] public static extern int XCheckTypedWindowEvent(IntPtr d, ulong w, int type, out Event e);
        [DllImport(X11)] public static extern int XFilterEvent(ref Event e, ulong w);
        [DllImport(X11)] public static extern int Xutf8LookupString(IntPtr ic, ref Event e, byte[] buffer, int size, out ulong sym, out int status);

        [DllImport(Xi)] public static extern int XIQueryVersion(IntPtr d, ref int major, ref int minor);
        [DllImport(Xi)] public static extern Device* XIQueryDevice(IntPtr d, int id, out int n);
        [DllImport(Xi)] public static extern void XIFreeDeviceInfo(Device* p);
        [DllImport(Xi)] public static extern int XIGrabDevice(IntPtr d, int id, ulong w, ulong time, ulong cursor, int mode, int paired, int owner, ref Mask m);
        [DllImport(Xi)] public static extern int XIUngrabDevice(IntPtr d, int id, ulong time);
        [DllImport(Xi)] public static extern int XISelectEvents(IntPtr d, ulong w, ref Mask m, int n);

        [DllImport(Test)] public static extern int XTestFakeKeyEvent(IntPtr d, uint code, int down, ulong delay);
        [DllImport(Test)] public static extern int XTestFakeButtonEvent(IntPtr d, uint button, int down, ulong delay);
        [DllImport(Test)] public static extern int XTestFakeRelativeMotionEvent(IntPtr d, int x, int y, ulong delay);
        [DllImport(Fixes)] public static extern int XFixesQueryExtension(IntPtr d, out int ev, out int error);
        [DllImport(X11)] public static extern int XWarpPointer(IntPtr d, ulong from, ulong to, int x, int y, uint w, uint h, int toX, int toY);
        [DllImport(Fixes)] public static extern void XFixesHideCursor(IntPtr d, ulong w);
        [DllImport(Fixes)] public static extern void XFixesShowCursor(IntPtr d, ulong w);
        [DllImport(Fixes)] public static extern int XFixesQueryVersion(IntPtr d, ref int major, ref int minor);
        [DllImport(Fixes)] public static extern ulong XFixesCreateRegion(IntPtr d, IntPtr rects, int n);
        [DllImport(Fixes)] public static extern void XFixesDestroyRegion(IntPtr d, ulong r);
        [DllImport(Fixes)] public static extern void XFixesSetWindowShapeRegion(IntPtr d, ulong w, int kind, int x, int y, ulong r);
        [DllImport(Fixes)] public static extern CursorImage* XFixesGetCursorImage(IntPtr d);
        [DllImport(Randr)] public static extern Monitor* XRRGetMonitors(IntPtr d, ulong w, int active, out int n);
        [DllImport(Randr)] public static extern void XRRFreeMonitors(Monitor* m);
        [DllImport(Comp)] public static extern int XCompositeQueryExtension(IntPtr d, out int ev, out int error);
        [DllImport(Comp)] public static extern int XCompositeQueryVersion(IntPtr d, ref int major, ref int minor);
        [DllImport(Comp)] public static extern void XCompositeRedirectWindow(IntPtr d, ulong w, int how);
        [DllImport(Comp)] public static extern void XCompositeUnredirectWindow(IntPtr d, ulong w, int how);
        [DllImport(Comp)] public static extern ulong XCompositeNameWindowPixmap(IntPtr d, ulong w);

        [StructLayout(LayoutKind.Sequential)] public struct Poll { public int File; public short Want, Got; }
        [DllImport("libc")] public static extern int poll([In, Out] Poll[] p, ulong n, int ms);
        [DllImport("libc")] public static extern int pipe(int[] both);
        [DllImport("libc")] public static extern long read(int f, byte[] b, ulong n);
        [DllImport("libc")] public static extern long write(int f, byte[] b, ulong n);
        [DllImport("libc")] public static extern IntPtr setlocale(int what, string name);
    }
}
