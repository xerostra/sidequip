// Volume checks. They never change yours: the real mixer is only read, or set for this test's own silent sound.
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Reflection; using System.Runtime.InteropServices; using System.Threading; using GameChat; using GameChat.Windows;

// The real platform with a made-up mixer.
public class Quiet : DispatchProxy
{
  IPlatform real; public readonly List<string> Set = new List<string>(); public Sound[] All; public bool? Muted = false; public Hearing Heard; public readonly List<string> Pressed = new List<string>(); public bool Full, Seen; public string Real = ""; public string Reads; public GameWindow InFront; public bool Gone;   // as if a fullscreen game were in front
  public static IPlatform Over(IPlatform real, out Quiet q) { var p = Create<IPlatform, Quiet>(); q = (Quiet)(object)p; q.real = real; return p; }
  protected override object Invoke(MethodInfo m, object[] a)
  {
    if (m.Name == "Sounds") lock (Set) return All.Select(s => new Sound { Id = s.Id, Name = s.Name, Level = s.Level, Muted = s.Muted, Game = s.Game, Playing = true }).ToArray();
    if (m.Name == "SetSound") { lock (Set) { var s = All.First(x => x.Id == (string)a[0]); s.Level = (double)a[1]; s.Muted = (bool)a[2]; Set.Add(s.Id); } return null; }
    if (m.Name == "Hear") { Heard = new Hearing(); var t = new float[4096]; for (int i = 0; i < t.Length; i++) t[i] = (float)Math.Sin(2 * Math.PI * 440 * i / Hearing.Rate) * .2f; var mine = Heard; new Thread(() => { while (!mine.Ended) { mine.Put(t, 1470); Thread.Sleep(33); } }) { IsBackground = true }.Start(); return Heard; } if (m.Name == "get_Hears") return true; if (m.Name == "Mic") return Muted; if (m.Name == "SetMic") { Muted = (bool)a[0]; return null; } if (m.Name == "Media") { lock (Pressed) Pressed.Add(a[0] + ":" + a[1]); return true; } if (m.Name == "Songs") return new[] { new Song { Id = "web", Player = "Chrome", Title = "Some video" }, new Song { Id = "spot", Player = "Spotify", Title = "Night Drive", Artist = "Rin", Playing = true, Length = 214, Was = 83 } }; if (m.Name == "Load") return new Load { Frames = 60, Graphics = .5, Processor = .25, Memory = 8, MemoryAll = 16 }; if (m.Name == "Chime") return null;
    if (InFront != null && m.Name == "Front") return InFront; if (InFront != null && m.Name == "Showing") return !Gone; if (Reads != null && m.Name == "ReadText") return Reads; if (Reads != null && m.Name == "Capture") { var s = (Avalonia.PixelRect)a[0]; var x = new byte[s.Width * s.Height * 4]; for (int i = 0; i < x.Length; i++) x[i] = (byte)(i % 251); return new Shot { Pixels = x, W = s.Width, H = s.Height }; }
    if (OperatingSystem.IsWindows() && m.Name == "HidePointer") { Real += "hide "; return true; } if (OperatingSystem.IsWindows() && m.Name == "ShowPointer") { Real += "show " + a[0]; return null; }   // the one of this PC is in use
    var r = m.Invoke(real, a); if (Seen && m.Name == "MouseAt") a[0] = true; if (Full && r is GameWindow g) g.Fullscreen = true; return r;
  }
}

static unsafe class RealMixer {
  [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern bool PlaySoundW(IntPtr wav, IntPtr module, int how);
  // Plays a tone nobody can hear, and listens only to this program.
  public static void Listening() {
    int n = 44100; var wav = (byte*)NativeMemory.AllocZeroed((nuint)(44 + n * 2)); new ReadOnlySpan<byte>(System.Text.Encoding.ASCII.GetBytes("RIFF....WAVEfmt ")).CopyTo(new Span<byte>(wav, 16)); *(int*)(wav + 4) = 36 + n * 2; *(int*)(wav + 16) = 16; *(short*)(wav + 20) = 1; *(short*)(wav + 22) = 1; *(int*)(wav + 24) = n; *(int*)(wav + 28) = n * 2; *(short*)(wav + 32) = 2; *(short*)(wav + 34) = 16; new ReadOnlySpan<byte>(System.Text.Encoding.ASCII.GetBytes("data")).CopyTo(new Span<byte>(wav + 36, 4)); *(int*)(wav + 40) = n * 2; for (int i = 0; i < n; i++) ((short*)(wav + 44))[i] = (short)(90 * Math.Sin(2 * Math.PI * 1000 * i / n));
    if (!PlaySoundW((IntPtr)wav, IntPtr.Zero, 0xF /* from memory, again and again */)) { Console.WriteLine("SKIPPED  no sound device"); return; }
    try {
      var w = Stopwatch.StartNew(); using (var h = Listener.Hear((uint)Environment.ProcessId)) { Console.WriteLine("note: listening took " + w.ElapsedMilliseconds + " ms to start"); if (h == null) { T.Check("Windows lets it listen along with one program", false); return; }
        var sp = new Spectrum(); var b = new float[Spectrum.Size]; bool any = false; var cost = Process.GetCurrentProcess().TotalProcessorTime; w.Restart(); while (w.ElapsedMilliseconds < 2000) { Thread.Sleep(33); any = h.Read(b); sp.Take(b, any); } Console.WriteLine("note: listening and working it out takes " + Math.Round((Process.GetCurrentProcess().TotalProcessorTime - cost).TotalMilliseconds / w.Elapsed.TotalSeconds, 1) + " ms of processor a second");
        int top = Array.IndexOf(sp.Level, sp.Level.Max()); double tone = 45 * Math.Pow(14000 / 45.0, (top + .5) / Spectrum.Bars); T.Check("it hears what one program plays, as it is", any && sp.Level[top] > .6 && tone > 800 && tone < 1250, any + " " + tone + " " + string.Concat(sp.Level.Select(x => (int)(x * 9))));
        PlaySoundW(IntPtr.Zero, IntPtr.Zero, 0); Thread.Sleep(500); for (int i = 0; i < 60; i++) sp.Take(b, h.Read(b)); T.Check("and nothing of the others once that is quiet", sp.Flat, string.Concat(sp.Level.Select(x => (int)(x * 9)))); }
    } finally { PlaySoundW(IntPtr.Zero, IntPtr.Zero, 0); NativeMemory.Free(wav); }
  }
  [DllImport("d3d11.dll")] static extern int D3D11CreateDeviceAndSwapChain(IntPtr adapter, int driver, IntPtr sw, int flags, IntPtr levels, int n, int sdk, byte* how, out IntPtr chain, out IntPtr device, IntPtr level, IntPtr context);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowExW(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p); [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
  // Draws into a window that is never shown, and compares the count with what Windows reports.
  static void Drawn() {
    var h = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 64, 64, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); var d = stackalloc byte[72]; new Span<byte>(d, 72).Clear(); int* i = (int*)d; i[0] = i[1] = 64; i[4] = 28; i[7] = 1; i[9] = 0x20; i[10] = 1; *(IntPtr*)(d + 48) = h; i[14] = 1;
    IntPtr chain, device; int e = D3D11CreateDeviceAndSwapChain(IntPtr.Zero, 5 /* drawn by the processor */, IntPtr.Zero, 0, IntPtr.Zero, 0, 7, d, out chain, out device, IntPtr.Zero, IntPtr.Zero); if (e != 0) { DestroyWindow(h); Console.WriteLine("SKIPPED  no DirectX: " + e.ToString("X")); return; }
    var present = (delegate* unmanaged[Stdcall]<IntPtr, int, int, int>)(*(void***)chain)[8]; var me = (uint)Environment.ProcessId; Frames.Of(me); double? got = null; int n = 0; var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < 4000) { present(chain, 0, 0); n++; Thread.Sleep(12); if (n % 20 == 0) got = Frames.Of(me) ?? got; }
    double real = n / w.Elapsed.TotalSeconds; Marshal.Release(chain); Marshal.Release(device); DestroyWindow(h); T.Check("frames per second match what was drawn", got != null && Math.Abs(got.Value - real) < real * .15, got + " instead of " + real); Console.WriteLine("note: " + Math.Round(real) + " drawn, " + (got == null ? "none" : Math.Round(got.Value).ToString()) + " counted"); T.Check("another program's frames aren't mixed in", Frames.Of(4) == null);
  }

  [DllImport("winmm.dll")] static extern bool PlaySound(IntPtr wav, IntPtr m, int flags);
  public static void Run() {
    var g = Stopwatch.StartNew(); Meter.Read(IntPtr.Zero); long first = g.ElapsedMilliseconds; Thread.Sleep(1100); var cost = Process.GetCurrentProcess().TotalProcessorTime; g.Restart(); var load = Meter.Read(IntPtr.Zero); long next = g.ElapsedMilliseconds; cost = Process.GetCurrentProcess().TotalProcessorTime - cost;
    T.Check("processor, graphics and memory are measured", load.Processor >= 0 && load.Processor <= 1 && load.Memory > 0 && load.Memory < load.MemoryAll && (load.Graphics == null || load.Graphics >= 0 && load.Graphics <= 1), load.Processor + " " + load.Graphics + " " + load.Memory); Console.WriteLine("note: graphics " + (load.Graphics == null ? "unknown" : Math.Round(load.Graphics.Value * 100) + "%") + ", first look " + first + " ms, next " + next + " ms, " + cost.TotalMilliseconds + " ms of processor; microphone " + (Mixer.Mic() == null ? "none" : "found") + "; frames " + (load.FramesRefused ? "refused" : "allowed"));
    if (load.FramesRefused) Console.WriteLine("SKIPPED  frames, this account may not listen"); else Drawn();
    Frames.Stop();
    g.Restart(); var songs = Playing.All(); Console.WriteLine("note: " + songs.Length + " players open, " + songs.Count(x => x.Title != "") + " with a title, asked in " + g.ElapsedMilliseconds + " ms");
    var ours = songs.Where(x => x.Title.StartsWith("Quiet Test Song")).ToArray(); if (ours.Length == 2) { bool ok = Playing.Tell(ours[1].Id, "playpause"); Thread.Sleep(600); var then = Playing.All(); T.Check("pausing reaches that player only", ok && !then.First(x => x.Id == ours[1].Id).Playing && then.First(x => x.Id == ours[0].Id).Playing, ok + " " + string.Join(",", then.Select(x => x.Playing))); T.Check("the one still playing is shown", Song.Pick(then.Where(x => x.Title.StartsWith("Quiet")).ToArray(), null).Id == ours[0].Id); }   // only ever the test's own silent players
    T.Check("a player that is gone is noticed", !Playing.Tell("nobody", "next")); foreach (var x in new[] { "Spotify.exe=Spotify", "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify=Spotify", "Chrome=Chrome", "MSEdge=Edge", "308046B0AF4A39CB=Firefox", "Some.Company.Tunes_abc!App.Tunes=Tunes", "C:\\x\\Player One.exe=Player One", "0123456789ABCDEF=Player", "Chrome#1=Chrome" }) { var f = x.Split('='); T.Check("player name: " + f[0], Song.Named(f[0]) == f[1], Song.Named(f[0])); }
    g.Restart(); Playing.All(); T.Check("asking for the song again is quick", g.ElapsedMilliseconds < 500, g.ElapsedMilliseconds + "");
    var w = Stopwatch.StartNew(); var all = Mixer.List("no such game"); w.Stop(); if (all.Length == 0) { Console.WriteLine("SKIPPED  no sound device"); return; }
    T.Check("the mixer can be read", all[0].Id == "" && all.All(s => s.Level >= 0 && s.Level <= 1 && s.Name != ""), string.Join(", ", all.Select(s => s.Level))); Console.WriteLine("note: " + all.Length + " sliders in " + w.ElapsedMilliseconds + " ms");
    int n = 8000 * 8; var ms = new MemoryStream(); var b = new BinaryWriter(ms); b.Write("RIFF"u8); b.Write(36 + n * 2); b.Write("WAVEfmt "u8); b.Write(16); b.Write((short)1); b.Write((short)1); b.Write(8000); b.Write(16000); b.Write((short)2); b.Write((short)16); b.Write("data"u8); b.Write(n * 2); b.Write(new byte[n * 2]);
    var mem = Marshal.AllocHGlobal((int)ms.Length); Marshal.Copy(ms.ToArray(), 0, mem, (int)ms.Length); PlaySound(mem, IntPtr.Zero, 4 | 1);   // silence, from memory, in the background
    try
    {
      var me = Process.GetCurrentProcess().ProcessName; Func<Sound> own = () => Mixer.List(me).FirstOrDefault(s => s.Id == me); Sound mine = null; for (int i = 0; i < 60 && (mine = own()) == null; i++) Thread.Sleep(50);
      if (mine == null) { T.Check("a program making sound is in the mixer", false); return; }
      T.Check("the game is found by name and comes first", mine.Game && mine.Name == "This game" && Mixer.List(me)[1].Id == me); var others = string.Join(" ", Mixer.List("").Where(s => s.Id != me).Select(s => s.Id + s.Level + s.Muted));
      Mixer.Set(me, .4, true); var after = own(); T.Check("its slider moves and mutes", Math.Abs(after.Level - .4) < .005 && after.Muted, after.Level + " " + after.Muted); T.Check("and nobody else's", string.Join(" ", Mixer.List("").Where(s => s.Id != me).Select(s => s.Id + s.Level + s.Muted)) == others);
      Mixer.Set(me, mine.Level, mine.Muted); T.Check("back as it was", Math.Abs(own().Level - mine.Level) < .005 && own().Muted == mine.Muted);
    }
    finally { PlaySound(IntPtr.Zero, IntPtr.Zero, 0); Marshal.FreeHGlobal(mem); }
  }
}
