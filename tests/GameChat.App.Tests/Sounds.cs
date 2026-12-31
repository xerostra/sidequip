// Volume checks. They never change yours: the real mixer is only read, or set for this test's own silent sound.
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Reflection; using System.Runtime.InteropServices; using System.Threading; using GameChat; using GameChat.Windows;

// The real platform with a made-up mixer.
public class Quiet : DispatchProxy
{
  IPlatform real; public readonly List<string> Set = new List<string>(); public Sound[] All; public bool Full;   // as if a fullscreen game were in front
  public static IPlatform Over(IPlatform real, out Quiet q) { var p = Create<IPlatform, Quiet>(); q = (Quiet)(object)p; q.real = real; return p; }
  protected override object Invoke(MethodInfo m, object[] a)
  {
    if (m.Name == "Sounds") lock (Set) return All.Select(s => new Sound { Id = s.Id, Name = s.Name, Level = s.Level, Muted = s.Muted, Game = s.Game, Playing = true }).ToArray();
    if (m.Name == "SetSound") { lock (Set) { var s = All.First(x => x.Id == (string)a[0]); s.Level = (double)a[1]; s.Muted = (bool)a[2]; Set.Add(s.Id); } return null; }
    var r = m.Invoke(real, a); if (Full && r is GameWindow g) g.Fullscreen = true; return r;
  }
}

static class RealMixer {
  [DllImport("winmm.dll")] static extern bool PlaySound(IntPtr wav, IntPtr m, int flags);
  public static void Run() {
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
