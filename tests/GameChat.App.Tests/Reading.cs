// Text the way games show it: small, over scenery, with shadows.
using System; using System.Diagnostics; using System.Linq; using System.Runtime.InteropServices; using GameChat;
static class Reading {
  static Shot Hud(string words, int seed, float size, SkiaSharp.SKColor ink, bool shadow, string font) {
    using (var b = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(420, (int)(size * 2.2), SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Opaque))) using (var c = new SkiaSharp.SKCanvas(b)) {
      var r = new Random(seed); c.Clear(new SkiaSharp.SKColor(70, 95, 70)); using (var p = new SkiaSharp.SKPaint { IsAntialias = true }) for (int i = 0; i < 60; i++) { p.Color = new SkiaSharp.SKColor((byte)r.Next(20, 190), (byte)r.Next(40, 190), (byte)r.Next(20, 170), 160); c.DrawCircle(r.Next(420), r.Next(70), r.Next(4, 30), p); }
      using (var f = new SkiaSharp.SKFont(SkiaSharp.SKTypeface.FromFamilyName(font), size)) using (var p = new SkiaSharp.SKPaint { IsAntialias = true }) { if (shadow) { p.Color = new SkiaSharp.SKColor(0, 0, 0, 200); c.DrawText(words, 13.5f, size * 1.5f + 1.5f, f, p); } p.Color = ink; c.DrawText(words, 12, size * 1.5f, f, p); }
      c.Flush(); var s = new Shot { W = b.Width, H = b.Height, Pixels = new byte[b.Width * b.Height * 4] }; Marshal.Copy(b.GetPixels(), s.Pixels, 0, s.Pixels.Length); return s; } }
  public static void Run(Func<Shot, string> read) {
    var all = new[] { "X: 132 Y: 64 Z: -88", "XYZ: 1204.5 / 71.0 / -310.2", "N 45.2 W 120.8", "-1520, 338", "Lat 12.4 Lon 67.9" }; int right = 0, n = 0, digits = 0; Func<string, string> bare = s => new string(s.Where(c => char.IsDigit(c) || c == '-').ToArray()); var w = Stopwatch.StartNew();
    foreach (var t in all) foreach (var size in new[] { 13f, 18f, 26f }) foreach (var ink in new[] { SkiaSharp.SKColors.White, new SkiaSharp.SKColor(255, 220, 90) }) { var got = Hud(t, n, size, ink, n % 3 != 0, n % 2 == 0 ? "Segoe UI" : "Consolas").Words(read); if (got == null) { Console.WriteLine("SKIPPED  no text reader here"); return; } n++; if (bare(got) == bare(t)) right++; else { digits++; Console.WriteLine("      misread " + t + " (" + size + ") as " + got); } }
    Console.WriteLine("      " + right + " of " + n + " read right, " + w.ElapsedMilliseconds / n + " ms each"); T.Check("coordinates over scenery are mostly read right", right >= n * 7 / 10, right + " of " + n); T.Check("nothing is made up where there are no words", Coords.Digits(Hud("", 5, 18, SkiaSharp.SKColors.White, false, "Segoe UI").Words(read)) == 0);
  }
}
