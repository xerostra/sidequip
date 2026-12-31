using System;
using System.Runtime.InteropServices;

namespace GameChat.Mac
{
    // The parts of macOS we use. Everything here comes with the system.
    internal static unsafe class M
    {
        const string F = "/System/Library/Frameworks/", CG = F + "CoreGraphics.framework/CoreGraphics", CF = F + "CoreFoundation.framework/CoreFoundation", AS = F + "ApplicationServices.framework/ApplicationServices", Carbon = F + "Carbon.framework/Carbon", Audio = F + "CoreAudio.framework/CoreAudio", Obj = "/usr/lib/libobjc.A.dylib", Sys = "/usr/lib/libSystem.dylib";

        [StructLayout(LayoutKind.Sequential)] public struct Point { public double X, Y; public Point(double x, double y) { X = x; Y = y; } }
        [StructLayout(LayoutKind.Sequential)] public struct Rect { public double X, Y, W, H; }

        // ---- Keys and mouse
        [DllImport(CG)] public static extern IntPtr CGEventTapCreate(uint where, uint place, uint options, ulong what, delegate* unmanaged[Cdecl]<IntPtr, uint, IntPtr, IntPtr, IntPtr> f, IntPtr info);
        [DllImport(CG)] public static extern void CGEventTapEnable(IntPtr tap, byte on);
        [DllImport(CG)] public static extern long CGEventGetIntegerValueField(IntPtr e, uint field);
        [DllImport(CG)] public static extern ulong CGEventGetFlags(IntPtr e);
        [DllImport(CG)] public static extern Point CGEventGetLocation(IntPtr e);
        [DllImport(CG)] public static extern IntPtr CGEventCreate(IntPtr source);
        [DllImport(CG)] public static extern byte CGEventSourceKeyState(int state, ushort code);
        [DllImport(CG)] public static extern ulong CGEventSourceFlagsState(int state);
        [DllImport(CG)] public static extern int CGAssociateMouseAndMouseCursorPosition(int on);
        [DllImport(CG)] public static extern int CGWarpMouseCursorPosition(Point p);
        [DllImport(CG)] public static extern int CGCursorIsVisible();
        [DllImport(AS)] public static extern byte AXIsProcessTrustedWithOptions(IntPtr options);
        [DllImport(AS)] public static extern byte AXIsProcessTrusted();

        // ---- Screens and windows
        [DllImport(CG)] public static extern int CGGetActiveDisplayList(uint most, uint[] all, out uint n);
        [DllImport(CG)] public static extern Rect CGDisplayBounds(uint display);
        [DllImport(CG)] public static extern IntPtr CGWindowListCopyWindowInfo(uint what, uint window);
        [DllImport(CG)] public static extern byte CGRectMakeWithDictionaryRepresentation(IntPtr d, out Rect r);
        [DllImport(CG)] public static extern byte CGPreflightScreenCaptureAccess();
        [DllImport(CG)] public static extern byte CGRequestScreenCaptureAccess();

        // ---- Core Foundation
        [StructLayout(LayoutKind.Sequential)] public struct SourceContext { public IntPtr Version, Info, Retain, Release, Describe, Equal, Hash, Schedule, Cancel; public delegate* unmanaged[Cdecl]<IntPtr, void> Perform; }
        [DllImport(CF)] public static extern IntPtr CFRunLoopGetCurrent();
        [DllImport(CF)] public static extern IntPtr CFMachPortCreateRunLoopSource(IntPtr allocator, IntPtr port, IntPtr order);
        [DllImport(CF)] public static extern IntPtr CFRunLoopSourceCreate(IntPtr allocator, IntPtr order, ref SourceContext c);
        [DllImport(CF)] public static extern void CFRunLoopAddSource(IntPtr loop, IntPtr source, IntPtr mode);
        [DllImport(CF)] public static extern void CFRunLoopSourceSignal(IntPtr source);
        [DllImport(CF)] public static extern void CFRunLoopWakeUp(IntPtr loop);
        [DllImport(CF)] public static extern int CFRunLoopRunInMode(IntPtr mode, double seconds, byte once);
        [DllImport(CF)] public static extern void CFRelease(IntPtr o);
        [DllImport(CF)] public static extern IntPtr CFArrayGetCount(IntPtr a);
        [DllImport(CF)] public static extern IntPtr CFArrayGetValueAtIndex(IntPtr a, IntPtr i);
        [DllImport(CF)] public static extern IntPtr CFDictionaryGetValue(IntPtr d, IntPtr key);
        [DllImport(CF)] public static extern byte CFNumberGetValue(IntPtr n, IntPtr type, out long value);
        [DllImport(CF)] public static extern IntPtr CFDataGetBytePtr(IntPtr d);
        [DllImport(CF)] public static extern IntPtr CFDataGetLength(IntPtr d);
        [DllImport(CF, CharSet = CharSet.Unicode)] static extern IntPtr CFStringCreateWithCharacters(IntPtr allocator, string s, IntPtr length);
        public static IntPtr Text(string s) { return CFStringCreateWithCharacters(IntPtr.Zero, s, (IntPtr)s.Length); }   // also an NSString; release it

        // ---- Keyboard layouts. Only on the main thread.
        [DllImport(Carbon)] public static extern IntPtr TISCopyCurrentKeyboardLayoutInputSource();
        [DllImport(Carbon)] public static extern IntPtr TISGetInputSourceProperty(IntPtr source, IntPtr key);
        [DllImport(Carbon)] public static extern int UCKeyTranslate(byte* layout, ushort code, ushort action, uint with, uint keyboard, uint options, ref uint accent, UIntPtr most, out UIntPtr n, char* text);
        [DllImport(Carbon)] public static extern byte LMGetKbdType();
        [DllImport(Carbon)] public static extern uint KBGetLayoutType(short keyboard);

        // ---- Sound
        [StructLayout(LayoutKind.Sequential)] public struct Address { public uint What, Side, Element; }
        [DllImport(Audio)] public static extern byte AudioObjectHasProperty(uint o, ref Address a);
        [DllImport(Audio)] public static extern int AudioObjectIsPropertySettable(uint o, ref Address a, out byte can);
        [DllImport(Audio)] public static extern int AudioObjectGetPropertyData(uint o, ref Address a, uint size, IntPtr more, ref uint n, void* into);
        [DllImport(Audio)] public static extern int AudioObjectSetPropertyData(uint o, ref Address a, uint size, IntPtr more, uint n, void* from);

        // ---- How busy the Mac is
        [DllImport(Sys)] public static extern uint mach_host_self();
        [DllImport(Sys)] public static extern int host_statistics(uint host, int what, uint[] into, ref uint n);
        [DllImport(Sys)] public static extern int host_statistics64(uint host, int what, uint[] into, ref uint n);
        [DllImport(Sys)] public static extern int sysctlbyname(string name, out long value, ref UIntPtr size, IntPtr set, UIntPtr setSize);

        // ---- Objective-C. One way of calling for each shape of arguments.
        [DllImport(Obj)] public static extern IntPtr objc_getClass(string name);
        [DllImport(Obj)] static extern IntPtr sel_registerName(string name);
        [DllImport(Obj)] public static extern IntPtr objc_autoreleasePoolPush();
        [DllImport(Obj)] public static extern void objc_autoreleasePoolPop(IntPtr pool);
        [DllImport(Obj, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr o, IntPtr s);
        [DllImport(Obj, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr o, IntPtr s, IntPtr a);
        [DllImport(Obj, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr o, IntPtr s, IntPtr a, IntPtr b);
        [DllImport(Obj, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr o, IntPtr s, IntPtr a, IntPtr b, IntPtr c);
        [DllImport(Obj, EntryPoint = "objc_msgSend")] static extern byte SendYes(IntPtr o, IntPtr s);
        [DllImport(Obj, EntryPoint = "objc_msgSend")] static extern byte SendYes(IntPtr o, IntPtr s, IntPtr a);
        [DllImport(Obj, EntryPoint = "objc_msgSend")] static extern byte SendYes(IntPtr o, IntPtr s, IntPtr a, IntPtr b);
        [DllImport(Obj, EntryPoint = "objc_msgSend")] static extern byte SendYes(IntPtr o, IntPtr s, IntPtr a, IntPtr b, IntPtr c);
        [DllImport(Obj, EntryPoint = "objc_msgSend")] static extern int SendInt(IntPtr o, IntPtr s);
        [DllImport(Obj, EntryPoint = "objc_msgSend")] static extern void SendFlag(IntPtr o, IntPtr s, byte on);
        static IntPtr S(string n) { return sel_registerName(n); }
        public static IntPtr Class(string n) { return objc_getClass(n); }
        public static IntPtr Call(IntPtr o, string s) { return Send(o, S(s)); }
        public static IntPtr Call(IntPtr o, string s, IntPtr a) { return Send(o, S(s), a); }
        public static IntPtr Call(IntPtr o, string s, IntPtr a, IntPtr b) { return Send(o, S(s), a, b); }
        public static IntPtr Call(IntPtr o, string s, IntPtr a, IntPtr b, IntPtr c) { return Send(o, S(s), a, b, c); }
        public static bool Yes(IntPtr o, string s) { return SendYes(o, S(s)) != 0; }
        public static bool Yes(IntPtr o, string s, IntPtr a) { return SendYes(o, S(s), a) != 0; }
        public static bool Yes(IntPtr o, string s, IntPtr a, IntPtr b) { return SendYes(o, S(s), a, b) != 0; }
        public static bool Yes(IntPtr o, string s, IntPtr a, IntPtr b, IntPtr c) { return SendYes(o, S(s), a, b, c) != 0; }
        public static int Int(IntPtr o, string s) { return SendInt(o, S(s)); }
        public static void Flag(IntPtr o, string s, bool on) { SendFlag(o, S(s), on ? (byte)1 : (byte)0); }
        public static string Said(IntPtr s) { return s == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(Call(s, "UTF8String")); }

        // Things the system hands out are only thrown away inside one of these.
        public static T Pool<T>(Func<T> f) { var p = objc_autoreleasePoolPush(); try { return f(); } finally { objc_autoreleasePoolPop(p); } }
    }
}
