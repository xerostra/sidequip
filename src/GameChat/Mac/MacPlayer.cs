using System;
using System.Runtime.InteropServices;

namespace GameChat.Mac
{
    // AVFoundation, which comes with every Mac.
    internal unsafe class MacPlayer : Player
    {
        const string Obj = "/usr/lib/libobjc.A.dylib", CV = "/System/Library/Frameworks/CoreVideo.framework/CoreVideo", AV = "/System/Library/Frameworks/AVFoundation.framework/AVFoundation";
        [StructLayout(LayoutKind.Sequential)] struct When { public long Value; public int Scale; public uint Flags; public long Epoch; public double Seconds { get { return (Flags & 1) == 0 || Scale == 0 || (Flags & 28) != 0 ? 0 : (double)Value / Scale; } } }
        [StructLayout(LayoutKind.Sequential)] struct Turn { public double A, B, C, D, X, Y; }
        [DllImport(Obj)] static extern IntPtr sel_registerName(string name);
        // Intel Macs hand back big things in another way.
        [DllImport(Obj, EntryPoint = "objc_msgSend")] static extern When AskWhen(IntPtr o, IntPtr s);
        [DllImport(Obj, EntryPoint = "objc_msgSend_stret")] static extern void AskWhenOld(out When r, IntPtr o, IntPtr s);
        [DllImport(Obj, EntryPoint = "objc_msgSend")] static extern Turn AskTurn(IntPtr o, IntPtr s);
        [DllImport(Obj, EntryPoint = "objc_msgSend_stret")] static extern void AskTurnOld(out Turn r, IntPtr o, IntPtr s);
        [DllImport(Obj, EntryPoint = "objc_msgSend")] static extern void TellWhen(IntPtr o, IntPtr s, When a);
        [DllImport(Obj, EntryPoint = "objc_msgSend")] static extern byte Fresh(IntPtr o, IntPtr s, When a);
        [DllImport(Obj, EntryPoint = "objc_msgSend")] static extern IntPtr Copy(IntPtr o, IntPtr s, When a, IntPtr shown);
        [DllImport(CV)] static extern int CVPixelBufferLockBaseAddress(IntPtr b, ulong how);
        [DllImport(CV)] static extern int CVPixelBufferUnlockBaseAddress(IntPtr b, ulong how);
        [DllImport(CV)] static extern byte* CVPixelBufferGetBaseAddress(IntPtr b);
        [DllImport(CV)] static extern UIntPtr CVPixelBufferGetBytesPerRow(IntPtr b);
        [DllImport(CV)] static extern UIntPtr CVPixelBufferGetWidth(IntPtr b);
        [DllImport(CV)] static extern UIntPtr CVPixelBufferGetHeight(IntPtr b);
        [DllImport(CV)] static extern void CVPixelBufferRelease(IntPtr b);
        [DllImport("/usr/lib/libSystem.dylib")] static extern IntPtr dlopen(string path, int how);
        static readonly bool old = RuntimeInformation.ProcessArchitecture == Architecture.X64;
        static When Asked(IntPtr o, string s) { When r; if (!old) return AskWhen(o, sel_registerName(s)); AskWhenOld(out r, o, sel_registerName(s)); return r; }

        IntPtr player, item, output; int turn = -1; DateTime jumping;

        protected override void Open(string file, bool video)
        {
            M.Pool(() =>
            {
                dlopen(AV, 1); dlopen(CV, 1); var path = M.Text(file); var url = M.Call(M.Class("NSURL"), "fileURLWithPath:", path); M.CFRelease(path); item = M.Call(M.Call(M.Class("AVPlayerItem"), "playerItemWithURL:", url), "retain");
                if (video)
                {
                    var key = M.Text("PixelFormatType"); var kind = M.Call(M.Class("NSNumber"), "numberWithInt:", (IntPtr)0x42475241); var how = M.Call(M.Class("NSDictionary"), "dictionaryWithObject:forKey:", kind, key); M.CFRelease(key);
                    output = M.Call(M.Call(M.Class("AVPlayerItemVideoOutput"), "alloc"), "initWithPixelBufferAttributes:", how); M.Call(item, "addOutput:", output);
                }
                player = M.Call(M.Call(M.Class("AVPlayer"), "alloc"), "initWithPlayerItem:", item); M.Call(player, "play"); return 0;
            });
        }

        protected override void Look()
        {
            M.Pool(() =>
            {
                if ((long)M.Call(item, "status") == 2) throw new Exception("This Mac can't play this kind of file");
                var now = Asked(player, "currentTime"); double length = Asked(item, "duration").Seconds; Now(now.Seconds, length); bool done = length > 0 && now.Seconds >= length - .03;
                // Jumping back takes a moment. Until then it still stands at its end, and stops again when told to play.
                if (DateTime.UtcNow < jumping) { if (!paused) M.Call(player, "play"); } else if (done) ended = true;
                if (output == IntPtr.Zero || Fresh(output, sel_registerName("hasNewPixelBufferForItemTime:"), now) == 0) return 0;
                var b = Copy(output, sel_registerName("copyPixelBufferForItemTime:itemTimeForDisplay:"), now, IntPtr.Zero); if (b == IntPtr.Zero) return 0; if (turn < 0) turn = Way();
                try { CVPixelBufferLockBaseAddress(b, 1); try { Draw(CVPixelBufferGetBaseAddress(b), (int)CVPixelBufferGetWidth(b), (int)CVPixelBufferGetHeight(b), (int)CVPixelBufferGetBytesPerRow(b)); } finally { CVPixelBufferUnlockBaseAddress(b, 1); } } finally { CVPixelBufferRelease(b); }
                return 0;
            });
        }

        // Phones record sideways and only note down which way is up. Quarter turns to the right.
        int Way()
        {
            var name = M.Text("vide"); var all = M.Call(M.Call(item, "asset"), "tracksWithMediaType:", name); M.CFRelease(name); if ((long)M.Call(all, "count") == 0) return 0; var o = M.Call(all, "objectAtIndex:", IntPtr.Zero); Turn t; if (old) AskTurnOld(out t, o, sel_registerName("preferredTransform")); else t = AskTurn(o, sel_registerName("preferredTransform"));
            return t.B > .5 ? 1 : t.A < -.5 ? 2 : t.B < -.5 ? 3 : 0;
        }

        void Draw(byte* from, int w, int h, int line)
        {
            if (from == null || w < 1 || h < 1) return; int step = Math.Max(1, (Math.Max(w, h) + 1279) / 1280), a = w / step, b = h / step; bool side = turn % 2 == 1; int tw = side ? b : a, th = side ? a : b; if (tw < 1 || th < 1) return; var f = new byte[tw * th * 4];
            fixed (byte* p = f) { var to = (int*)p; for (int y = 0; y < th; y++) for (int x = 0; x < tw; x++) { int sx = turn == 0 ? x : turn == 1 ? y : turn == 2 ? a - 1 - x : a - 1 - y, sy = turn == 0 ? y : turn == 1 ? b - 1 - x : turn == 2 ? b - 1 - y : x; to[y * tw + x] = *(int*)(from + (long)sy * step * line + sx * step * 4); } } Show(f, tw, th);
        }
        protected override void Set(bool on) { M.Call(player, on ? "pause" : "play"); }
        protected override void Jump(double to) { jumping = DateTime.UtcNow.AddSeconds(.7); TellWhen(player, sel_registerName("seekToTime:"), new When { Value = (long)(to * 600), Scale = 600, Flags = 1 }); }
        protected override void End() { if (player == IntPtr.Zero) return; M.Call(player, "pause"); if (output != IntPtr.Zero) { M.Call(item, "removeOutput:", output); M.Call(output, "release"); } M.Call(player, "release"); M.Call(item, "release"); player = item = output = IntPtr.Zero; }
    }
}
