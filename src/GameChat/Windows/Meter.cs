using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace GameChat.Windows
{
    // How busy the PC is. Windows itself counts all of this; the game isn't opened or changed.
    internal static class Meter
    {
        [StructLayout(LayoutKind.Sequential)] struct MEMORY { public int size, load; public ulong all, free, a, b, c, d, e; }
        [StructLayout(LayoutKind.Sequential)] struct ITEM { public IntPtr name; public uint status; public double value; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORY m);
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQueryW(string source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")] static extern int PdhGetFormattedCounterArrayW(IntPtr counter, int format, ref int size, out int count, IntPtr items);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        static readonly object gate = new object(); static long idle0, all0; static IntPtr query, gpu;

        public static Load Read(IntPtr window)
        {
            lock (gate)
            {
                var l = new Load(); long idle, kernel, user;
                if (GetSystemTimes(out idle, out kernel, out user)) { long all = kernel + user; if (all0 != 0 && all > all0) l.Processor = Math.Max(0, Math.Min(1, 1 - (double)(idle - idle0) / (all - all0))); idle0 = idle; all0 = all; }
                var m = new MEMORY { size = Marshal.SizeOf<MEMORY>() }; if (GlobalMemoryStatusEx(ref m)) { l.Memory = (m.all - m.free) / 1073741824.0; l.MemoryAll = m.all / 1073741824.0; }
                l.Graphics = Graphics(); uint pid; GetWindowThreadProcessId(window, out pid); l.Frames = Frames.Of(pid); l.FramesRefused = Frames.Refused; return l;
            }
        }

        // The busiest part of the busiest card, the same way Task Manager counts it.
        static double? Graphics()
        {
            if (query == IntPtr.Zero) { if (PdhOpenQueryW(null, IntPtr.Zero, out query) != 0) return null; if (PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out gpu) != 0) gpu = IntPtr.Zero; }
            if (gpu == IntPtr.Zero || PdhCollectQueryData(query) != 0) return null;
            int size = 0, count; if (PdhGetFormattedCounterArrayW(gpu, 0x8200 /* not cut off at 100 */, ref size, out count, IntPtr.Zero) != unchecked((int)0x800007D2) || size == 0) return null;
            var mem = Marshal.AllocHGlobal(size);
            try
            {
                if (PdhGetFormattedCounterArrayW(gpu, 0x8200, ref size, out count, mem) != 0) return null; var parts = new Dictionary<string, double>(); int each = Marshal.SizeOf<ITEM>();
                for (int i = 0; i < count; i++) { var x = Marshal.PtrToStructure<ITEM>(mem + i * each); if (x.status > 1 || !(x.value > 0)) continue; var n = Regex.Replace(Marshal.PtrToStringUni(x.name), @"^pid_\d+_", ""); double v; parts.TryGetValue(n, out v); parts[n] = v + x.value; }
                return Math.Min(1, parts.Count == 0 ? 0 : parts.Values.Max() / 100);
            }
            finally { Marshal.FreeHGlobal(mem); }
        }
    }

    // Frames per second: Windows tells whoever listens each time a program shows a frame. Listening needs the right to it, and stops when nobody asked for a while.
    internal static unsafe class Frames
    {
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int StartTraceW(out ulong handle, string name, byte* how);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int ControlTraceW(ulong handle, string name, byte* how, int what);
        [DllImport("advapi32.dll")] static extern int EnableTraceEx2(ulong handle, ref Guid provider, int what, byte level, ulong any, ulong all, int wait, IntPtr more);
        [DllImport("advapi32.dll", SetLastError = true)] static extern ulong OpenTraceW(byte* log);
        [DllImport("advapi32.dll")] static extern int ProcessTrace(ref ulong handle, int n, IntPtr from, IntPtr to);
        [DllImport("advapi32.dll")] static extern int CloseTrace(ulong handle);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void Heard(byte* record);

        const string Name = "Game chat frames"; static Guid dxgi = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"), d3d9 = new Guid("783ACA0A-790E-4D7F-8451-AA850511C6B9");
        static readonly object gate = new object(); static readonly Queue<long> shown = new Queue<long>(); static readonly Heard heard = OnFrame; static bool on, hooked; static volatile uint watched; static DateTime asked; static Timer rest;
        public static bool Refused;

        public static double? Of(uint pid)
        {
            lock (gate)
            {
                asked = DateTime.UtcNow; if (pid != watched) { watched = pid; shown.Clear(); } if (!on && !Refused) Start(); if (!on || shown.Count < 3) return null;
                var a = shown.ToArray(); long now = DateTime.UtcNow.ToFileTimeUtc(), last = a[a.Length - 1]; if (now - last > 25000000) return null;   // they come in once a second
                var recent = a.Where(t => t > last - 10000000).ToArray(); return recent.Length < 2 ? (double?)null : (recent.Length - 1) * 1e7 / Math.Max(1, last - recent[0]);
            }
        }

        static void Props(byte* p) { new Span<byte>(p, 512).Clear(); *(int*)p = 512; *(int*)(p + 40) = 1; *(int*)(p + 44) = 0x20000; *(int*)(p + 48) = 64; *(int*)(p + 64) = 0x100 /* live, no file */; *(int*)(p + 68) = 1; *(int*)(p + 116) = 120; }

        static void Start()
        {
            byte* p = stackalloc byte[512]; ulong session; Props(p); int e = StartTraceW(out session, Name, p);
            if (e == 183) { Props(p); ControlTraceW(0, Name, p, 1); Props(p); e = StartTraceW(out session, Name, p); }   // left over from a crash
            if (e != 0) { Refused = true; return; }
            if (EnableTraceEx2(session, ref dxgi, 1, 4, 0, 0, 0, IntPtr.Zero) != 0) { Props(p); ControlTraceW(session, null, p, 1); Refused = true; return; } EnableTraceEx2(session, ref d3d9, 1, 4, 0, 0, 0, IntPtr.Zero);
            byte* log = stackalloc byte[448]; new Span<byte>(log, 448).Clear(); var name = Marshal.StringToHGlobalUni(Name); *(IntPtr*)(log + 8) = name; *(uint*)(log + 28) = 0x10000100; *(IntPtr*)(log + 424) = Marshal.GetFunctionPointerForDelegate(heard);
            ulong reader = OpenTraceW(log); Marshal.FreeHGlobal(name); if (reader == ulong.MaxValue) { Props(p); ControlTraceW(session, null, p, 1); Refused = true; return; }
            on = true; if (!hooked) { hooked = true; AppDomain.CurrentDomain.ProcessExit += delegate { Stop(); }; rest = new Timer(_ => { if (DateTime.UtcNow - asked > TimeSpan.FromSeconds(10)) Stop(); }, null, 5000, 5000); }
            new Thread(() => { var r = reader; ProcessTrace(ref r, 1, IntPtr.Zero, IntPtr.Zero); CloseTrace(r); }) { IsBackground = true, Name = "frames" }.Start();
        }

        public static void Stop() { lock (gate) { if (!on) return; on = false; shown.Clear(); byte* p = stackalloc byte[512]; Props(p); ControlTraceW(0, Name, p, 1); } }

        // Only which program and when. 42 and 55 are DXGI showing a frame, 1 is the older Direct3D 9.
        static void OnFrame(byte* r)
        {
            if (*(uint*)(r + 12) != watched) return; int id = *(ushort*)(r + 40); var who = *(Guid*)(r + 24); if (!(who == dxgi && (id == 42 || id == 55) || who == d3d9 && id == 1)) return;
            lock (gate) { shown.Enqueue(*(long*)(r + 16)); while (shown.Count > 2000) shown.Dequeue(); }
        }
    }
}
