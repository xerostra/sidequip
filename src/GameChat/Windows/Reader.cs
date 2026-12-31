using System;
using System.Runtime.InteropServices;

namespace GameChat.Windows
{
    // The text reader that comes with Windows. Nothing leaves the PC.
    internal static unsafe class Reader
    {
        static readonly object gate = new object(); static IntPtr engine; static bool none;

        static int Two(IntPtr o, int place, IntPtr a, out IntPtr r) { IntPtr x; int e = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)(*(void***)o)[place])(o, a, &x); r = x; return e; }

        // Null when Windows has no reader for any of your languages.
        public static string Read(Shot s)
        {
            lock (gate)
            {
                if (none) return null;
                if (engine == IntPtr.Zero)
                {
                    var f = Playing.Factory("Windows.Media.Ocr.OcrEngine", "5bffa85a-3384-3540-9940-699120d428a8"); try { engine = Playing.Get(f, 10); } finally { Playing.Free(f); }
                    if (engine == IntPtr.Zero) { none = true; return null; }
                }
                IntPtr make = IntPtr.Zero, buffer = IntPtr.Zero, raw = IntPtr.Zero, maps = IntPtr.Zero, map = IntPtr.Zero, later, found = IntPtr.Zero;
                try
                {
                    make = Playing.Factory("Windows.Storage.Streams.Buffer", "71af914d-c10f-484b-bc50-14bc623b3a27");
                    Playing.Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)(*(void***)make)[6])(make, (uint)s.Pixels.Length, &buffer)); Playing.Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)(*(void***)buffer)[8])(buffer, (uint)s.Pixels.Length));
                    var bytes = new Guid("905a0fef-bc53-11df-8c49-001e4fc686da"); Playing.Check(Marshal.QueryInterface(buffer, in bytes, out raw)); byte* to; Playing.Check(((delegate* unmanaged[Stdcall]<IntPtr, byte**, int>)(*(void***)raw)[3])(raw, &to)); Marshal.Copy(s.Pixels, 0, (IntPtr)to, s.Pixels.Length);
                    maps = Playing.Factory("Windows.Graphics.Imaging.SoftwareBitmap", "df0385db-672f-4a9d-806e-c2442f343e86"); Playing.Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, int, int, IntPtr*, int>)(*(void***)maps)[9])(maps, buffer, 87 /* blue, green, red, alpha */, s.W, s.H, &map));
                    Playing.Check(Two(engine, 6, map, out later)); found = Playing.Answer(later); return found == IntPtr.Zero ? "" : Playing.Text(found, 8);
                }
                finally { Playing.Free(found); Playing.Free(map); Playing.Free(maps); Playing.Free(raw); Playing.Free(buffer); Playing.Free(make); }
            }
        }
    }
}
