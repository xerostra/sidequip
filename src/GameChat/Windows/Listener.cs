using System;
using System.Runtime.InteropServices;
using System.Threading;

#pragma warning disable CA1416   // this folder only runs on Windows
namespace GameChat.Windows
{
    // Listens along with what one program plays, which Windows 10 and later can give by itself. Older ones give everything together.
    internal static unsafe class Listener
    {
        [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDone { void Done(IAnswer a); }
        [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAnswer { void Get(out int error, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAgile { }
        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IClient { [PreserveSig] int Initialize(int share, uint flags, long buffer, long period, void* format, IntPtr session); void b(); void c(); void d(); void e(); void f(); void g(); void Start(); void Stop(); void j(); void SetEventHandle(IntPtr h); void GetService(ref Guid what, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ICapture { [PreserveSig] int GetBuffer(out float* data, out int frames, out int flags, long* at, long* clock); void ReleaseBuffer(int frames); void GetNextPacketSize(out int frames); }
        [DllImport("mmdevapi.dll", CharSet = CharSet.Unicode)] static extern int ActivateAudioInterfaceAsync(string device, ref Guid what, void* how, IDone done, out IAnswer answer);

        class Waiting : IDone, IAgile { public readonly ManualResetEventSlim Ready = new ManualResetEventSlim(); public void Done(IAnswer a) { Ready.Set(); } }

        static IClient Program(uint pid)
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return null;
            int* about = stackalloc int[3]; about[0] = 1; about[1] = (int)pid; about[2] = 0 /* with the programs it started */; byte* how = stackalloc byte[24]; new Span<byte>(how, 24).Clear(); *(short*)how = 65; *(int*)(how + 8) = 12; *(void**)(how + 16) = about;
            var id = typeof(IClient).GUID; var w = new Waiting(); IAnswer a; if (ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref id, how, w, out a) < 0 || !w.Ready.Wait(3000)) return null; int error; object o; a.Get(out error, out o); return error < 0 ? null : (IClient)o;
        }

        // pid 0 = everything that plays. Null when it can't.
        public static Hearing Hear(uint pid)
        {
            var h = new Hearing(); bool works = false; using (var begun = new ManualResetEventSlim())
            {
                new Thread(() =>
                {
                    IClient c = null; object got = null; var more = new AutoResetEvent(false);
                    try
                    {
                        // Two channels of floats; Windows converts whatever it really is.
                        byte* f = stackalloc byte[18]; *(short*)f = 3; *(short*)(f + 2) = 2; *(int*)(f + 4) = Hearing.Rate; *(int*)(f + 8) = Hearing.Rate * 8; *(short*)(f + 12) = 8; *(short*)(f + 14) = 32; *(short*)(f + 16) = 0;
                        c = pid == 0 ? Mixer.Speakers<IClient>() : Program(pid); if (c == null || c.Initialize(0, 0x88060000 /* what is played, told when there is more, converted */, 2000000, 0, f, IntPtr.Zero) < 0) return;
                        c.SetEventHandle(more.SafeWaitHandle.DangerousGetHandle()); var id = typeof(ICapture).GUID; c.GetService(ref id, out got); var from = (ICapture)got; c.Start(); works = true; begun.Set(); var mono = new float[8192];
                        while (!h.Ended)
                        {
                            more.WaitOne(100);
                            while (!h.Ended) { int n; from.GetNextPacketSize(out n); if (n == 0) break; float* d; int flags; if (from.GetBuffer(out d, out n, out flags, null, null) != 0) break; int k = Math.Min(n, mono.Length); for (int i = 0; i < k; i++) mono[i] = (flags & 2) != 0 ? 0 : (d[i * 2] + d[i * 2 + 1]) / 2; h.Put(mono, k); from.ReleaseBuffer(n); }
                        }
                        c.Stop();
                    }
                    catch (Exception e) when (e is COMException || e is InvalidCastException || e is DllNotFoundException || e is EntryPointNotFoundException || e is NotImplementedException) { }   // unplugged, or a Windows that can't
                    finally { h.Ended = true; if (got != null) Marshal.ReleaseComObject(got); if (c != null) Marshal.ReleaseComObject(c); more.Dispose(); try { begun.Set(); } catch (ObjectDisposedException) { } }
                }) { IsBackground = true, Name = "Listening along" }.Start();
                begun.Wait(5000);
            }
            if (!works) h.Dispose(); return works ? h : null;
        }

        // The song list and the volume mixer name programs differently: "SpotifyAB.SpotifyMusic_x!Spotify" is "Spotify" there.
        public static Hearing Player(string player) { uint pid = Mixer.ProcessOf(player + " " + Song.Named(player)); return pid != 0 ? Hear(pid) ?? Hear(0) : Hear(0); }
    }
}
