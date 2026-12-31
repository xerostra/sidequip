using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace GameChat.Windows
{
    // The songs Windows knows about, the same as in its own volume pop-up, whichever player or web page they come from.
    internal static unsafe class Playing
    {
        [DllImport("combase.dll")] static extern int RoInitialize(int kind);
        [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr name, ref Guid what, out IntPtr factory);
        [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int length, out IntPtr text);
        [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr text);
        [DllImport("combase.dll")] static extern IntPtr WindowsGetStringRawBuffer(IntPtr text, out int length);

        static readonly object gate = new object(); static IntPtr manager;

        // The numbers are places in Windows.Media.Control's interfaces, as listed in Windows' own description of them.
        internal static IntPtr Get(IntPtr o, int place) { IntPtr r; Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)(*(void***)o)[place])(o, &r)); return r; }
        static int Number(IntPtr o, int place) { int r; Check(((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)(*(void***)o)[place])(o, &r)); return r; }
        static long Big(IntPtr o, int place) { long r; Check(((delegate* unmanaged[Stdcall]<IntPtr, long*, int>)(*(void***)o)[place])(o, &r)); return r; }
        // Players only tell where they are now and then, so Windows also keeps when that was.
        static void Times(IntPtr player, IntPtr state, Song s)
        {
            IntPtr line = IntPtr.Zero, rate = IntPtr.Zero;
            try
            {
                line = Get(player, 8); if (line == IntPtr.Zero) return; double from = Big(line, 6) / 1e7, length = Big(line, 7) / 1e7 - from; if (length < 1 || length > 360000) return; s.Was = Big(line, 10) / 1e7 - from; s.Length = length;
                var now = DateTime.UtcNow; long told = Big(line, 11); var at = told > 0 && told < now.ToFileTimeUtc() ? DateTime.FromFileTimeUtc(told) : now; s.Seen = now - at < TimeSpan.FromDays(1) ? at : now;
                if (state != IntPtr.Zero && (rate = Get(state, 10)) != IntPtr.Zero) { double r; Check(((delegate* unmanaged[Stdcall]<IntPtr, double*, int>)(*(void***)rate)[6])(rate, &r)); if (r > 0 && r <= 16) s.Rate = r; }
            }
            catch (Exception) { s.Length = 0; } finally { Free(rate); Free(line); }
        }
        internal static string Text(IntPtr o, int place) { var h = Get(o, place); if (h == IntPtr.Zero) return ""; int n; var p = WindowsGetStringRawBuffer(h, out n); var s = Marshal.PtrToStringUni(p, n); WindowsDeleteString(h); return s; }
        internal static void Check(int e) { if (e < 0) Marshal.ThrowExceptionForHR(e); }
        internal static void Free(IntPtr o) { if (o != IntPtr.Zero) Marshal.Release(o); }

        // Waits a little for an answer that comes later. Zero when it doesn't.
        internal static IntPtr Answer(IntPtr later)
        {
            var id = new Guid("00000036-0000-0000-C000-000000000046"); IntPtr info = IntPtr.Zero;
            try { Check(Marshal.QueryInterface(later, in id, out info)); int state = 0; for (int i = 0; i < 150 && (state = Number(info, 7)) == 0; i++) Thread.Sleep(10); return state == 1 ? Get(later, 8) : IntPtr.Zero; }
            finally { Free(info); Free(later); }
        }

        internal static IntPtr Factory(string name, string what)
        {
            RoInitialize(1); var id = new Guid(what); IntPtr text, factory; Check(WindowsCreateString(name, name.Length, out text)); int e = RoGetActivationFactory(text, ref id, out factory); WindowsDeleteString(text); Check(e); return factory;
        }

        static bool Ready()
        {
            if (manager != IntPtr.Zero) return true; var factory = Factory("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager", "2050c4ee-11a0-57de-aed7-c97c70338245"); try { manager = Answer(Get(factory, 6)); } finally { Free(factory); } return manager != IntPtr.Zero;
        }

        // Every open player. True from the visitor means it found what it was looking for.
        static void Each(Func<string, IntPtr, bool> visit)
        {
            if (!Ready()) return; var list = Get(manager, 7); if (list == IntPtr.Zero) return; var seen = new Dictionary<string, int>();
            try
            {
                int n = Math.Min(8, Number(list, 7));
                for (int i = 0; i < n; i++)
                {
                    IntPtr player; if (((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)(*(void***)list)[6])(list, i, &player) < 0 || player == IntPtr.Zero) continue;
                    try { var id = Text(player, 6); int k; seen.TryGetValue(id, out k); seen[id] = k + 1; if (visit(k == 0 ? id : id + "#" + k, player)) return; } catch (Exception) { } finally { Free(player); }   // it just closed
                }
            }
            finally { Free(list); }
        }

        // The one Windows itself would show comes first.
        public static Song[] All()
        {
            lock (gate)
            {
                var all = new List<Song>(); string front = null; if (!Ready()) return new Song[0]; var now = Get(manager, 6); if (now != IntPtr.Zero) try { front = Text(now, 6); } finally { Free(now); }
                Each((id, player) =>
                {
                    IntPtr about = IntPtr.Zero, state = IntPtr.Zero;
                    try { state = Get(player, 9); var s = new Song { Id = id, Player = Song.Named(id), Playing = state != IntPtr.Zero && Number(state, 7) == 4 }; Times(player, state, s); about = Answer(Get(player, 7)); if (about != IntPtr.Zero) { s.Title = Tidy(Text(about, 6)); s.Artist = Tidy(Text(about, 9)); } all.Add(s); }
                    finally { Free(state); Free(about); } return false;
                });
                return all.OrderBy(s => s.Id != front).ToArray();
            }
        }

        // Asks that player only. False when it is gone or doesn't do that.
        public static bool Tell(string id, string what)
        {
            lock (gate) { bool done = false; Each((x, player) => { if (x != id) return false; done = ((long)Answer(Get(player, what == "next" ? 16 : what == "previous" ? 17 : 20)) & 0xFF) != 0; return true; }); return done; }
        }

        static string Tidy(string s) { s = Regex.Replace(s ?? "", @"[\p{Cc}\p{Cf}]+", " ").Trim(); return s.Length > 120 ? s.Substring(0, 120) : s; }
    }
}
