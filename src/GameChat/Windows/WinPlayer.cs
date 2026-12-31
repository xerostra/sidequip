using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace GameChat.Windows
{
    // The media engine that comes with Windows, the same one its browser used.
    [SupportedOSPlatform("windows")]
    internal unsafe class WinPlayer : Player
    {
        [DllImport("mfplat.dll")] static extern int MFStartup(int version, int how);
        [DllImport("mfplat.dll")] static extern int MFShutdown();
        [DllImport("mfplat.dll")] static extern int MFCreateAttributes(out IStore a, int n);
        [ComImport, Guid("B44392DA-499B-446B-A4CB-005FEAD0E6D5")] class Factory { }
        [ComImport, Guid("4D645ACE-26AA-4688-9BE1-DF3516990B93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IFactory { void CreateInstance(int how, IStore a, out IEngine e); }
        [ComImport, Guid("2CD2D921-C447-44A7-A13C-4ADABFC247E3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IStore { void a(); void b(); void c(); void d(); void e(); void f(); void g(); void h(); void i(); void j(); void k(); void l(); void m(); void n(); void o(); void p(); void q(); void r(); void SetUINT32(ref Guid k, int v); void t(); void u(); void v(); void w(); void x(); void SetUnknown(ref Guid k, [MarshalAs(UnmanagedType.IUnknown)] object v); }
        [ComImport, Guid("FEE7C112-E776-42B5-9BBF-0048524E2BD5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface INotify { [PreserveSig] int EventNotify(int what, IntPtr a, int b); }
        [ComImport, Guid("98A1B0BB-03EB-4935-AE7C-93C1FA0E1C93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEngine
        {
            void GetError(); void SetErrorCode(); void SetSourceElements(); void SetSource([MarshalAs(UnmanagedType.BStr)] string url); void GetCurrentSource(); void GetNetworkState(); void GetPreload(); void SetPreload(); void GetBuffered(); void Load(); void CanPlayType(); [PreserveSig] short GetReadyState(); [PreserveSig] int IsSeeking();
            [PreserveSig] double GetCurrentTime(); void SetCurrentTime(double to); [PreserveSig] double GetStartTime(); [PreserveSig] double GetDuration(); void IsPaused(); void a(); void b(); void c(); void d(); void e(); void f(); [PreserveSig] int IsEnded(); void GetAutoPlay(); void SetAutoPlay(int on); void g(); void h();
            void Play(); void Pause(); void i(); void j(); void k(); void l(); [PreserveSig] int HasVideo(); [PreserveSig] int HasAudio(); void GetNativeVideoSize(out int w, out int h); void m(); void Shutdown(); void TransferVideoFrame([MarshalAs(UnmanagedType.IUnknown)] object to, IntPtr from, ref Box at, ref int border); [PreserveSig] int OnVideoStreamTick(out long at);
        }
        [StructLayout(LayoutKind.Sequential)] struct Box { public int L, T, R, B; }
        [ComImport, Guid("CACAF262-9370-4615-A13B-9F5539DA4C0A")] class Imaging { }
        [ComImport, Guid("EC5EC8A9-C395-4314-9C77-54D7A935FF70"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IImaging { void a(); void b(); void c(); void d(); void e(); void f(); void g(); void h(); void i(); void j(); void k(); void l(); void m(); void n(); void CreateBitmap(int w, int h, ref Guid format, int cache, out IPicture p); }
        [ComImport, Guid("00000121-A8F2-4877-BA0A-FD2B6645FB94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IPicture { void a(); void b(); void c(); void d(); void CopyPixels(IntPtr area, int line, int size, byte* to); }

        [ClassInterface(ClassInterfaceType.None)] class Told : INotify { public volatile bool Failed; public int Why; public int EventNotify(int what, IntPtr a, int b) { if (what == 5) { Why = b; Failed = true; } return 0; } }

        readonly Told told = new Told(); IEngine engine; IPicture paper; int black = 255 << 24; bool up, video; int w, h;

        protected override void Open(string file, bool video)
        {
            this.video = video; Marshal.ThrowExceptionForHR(MFStartup(0x20070, 0)); up = true; IStore a; Marshal.ThrowExceptionForHR(MFCreateAttributes(out a, 2));
            var who = new Guid("C60381B8-83A4-41F8-A3D0-DE05076849A9"); a.SetUnknown(ref who, told); var kind = new Guid("5066893C-8CF9-42BC-8B8A-472212E52726"); a.SetUINT32(ref kind, 87);
            ((IFactory)new Factory()).CreateInstance(0, a, out engine); engine.SetAutoPlay(1); engine.SetSource(file);
        }

        protected override void Look()
        {
            if (told.Failed) throw new Exception(told.Why == unchecked((int)0xC00D36FA) ? "No speakers or headphones found" : "This PC can't play this kind of file"); ended = engine.IsEnded() != 0; Now(engine.GetCurrentTime(), engine.GetDuration()); long t; if (!video || engine.GetReadyState() < 2 || engine.OnVideoStreamTick(out t) != 0) return;
            if (paper == null)
            {
                if (engine.HasVideo() == 0) { video = false; return; } engine.GetNativeVideoSize(out w, out h); if (w < 1 || h < 1) return; double by = Math.Min(1, 1280.0 / Math.Max(w, h)); w = Math.Max(2, (int)(w * by)); h = Math.Max(2, (int)(h * by));
                var format = new Guid("6FDDC324-4E03-4BFE-B185-3D77768DC910"); ((IImaging)new Imaging()).CreateBitmap(w, h, ref format, 2, out paper);
            }
            var all = new Box { R = w, B = h }; engine.TransferVideoFrame(paper, IntPtr.Zero, ref all, ref black); var f = new byte[w * h * 4]; fixed (byte* p = f) paper.CopyPixels(IntPtr.Zero, w * 4, f.Length, p); Show(f, w, h);
        }
        protected override void Set(bool on) { if (on) engine.Pause(); else engine.Play(); }
        protected override void Jump(double to) { engine.SetCurrentTime(to); }
        protected override void End() { if (engine != null) { engine.Shutdown(); Marshal.FinalReleaseComObject(engine); engine = null; } if (paper != null) { Marshal.FinalReleaseComObject(paper); paper = null; } if (up) MFShutdown(); }
    }
}
