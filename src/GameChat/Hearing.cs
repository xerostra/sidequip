using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace GameChat
{
    // The last moment of what one program plays. It is only looked at, never kept or sent anywhere.
    public class Hearing : IDisposable
    {
        public const int Rate = 44100; readonly float[] ring = new float[8192]; int at; DateTime last; readonly object gate = new object();
        public volatile bool Ended; public event Action Ending;

        public void Put(float[] mono, int n) { lock (gate) { for (int i = 0; i < n; i++) { ring[at] = mono[i]; at = (at + 1) % ring.Length; } last = DateTime.UtcNow; } }
        // False when it has been quiet: systems send nothing at all then.
        public bool Read(float[] into)
        {
            lock (gate) { if (DateTime.UtcNow - last > TimeSpan.FromMilliseconds(120)) { Array.Clear(into); return false; } for (int i = 0, from = at - into.Length + ring.Length; i < into.Length; i++) into[i] = ring[(from + i) % ring.Length]; return true; }
        }
        public void Dispose() { Ended = true; if (Ending != null) Ending(); }
    }

    // What the picture is drawn from: how loud each part of the sound is, from low to high, and the shape of its wave.
    public class Spectrum
    {
        public const int Bars = 32, Points = 128, Size = 2048;
        public readonly double[] Level = new double[Bars], Cap = new double[Bars], Wave = new double[Points];
        readonly double[] re = new double[Size], im = new double[Size]; readonly int[] still = new int[Bars]; double loud = .004, tall = .02;
        static readonly int[] edges = Enumerable.Range(0, Bars + 1).Select(i => (int)Math.Round(45 * Math.Pow(14000 / 45.0, i / (double)Bars) * Size / Hearing.Rate)).ToArray();

        public bool Flat { get { return Level.All(x => x < .004) && Cap.All(x => x < .004) && Wave.All(x => Math.Abs(x) < .004); } }

        public void Take(float[] s, bool heard)
        {
            for (int i = 0; i < Size; i++) { re[i] = heard ? s[i] * (.5 - .5 * Math.Cos(2 * Math.PI * i / (Size - 1))) : 0; im[i] = 0; } if (heard) Fourier(re, im);
            var now = new double[Bars]; double most = 0;
            for (int b = 0; b < Bars; b++)
            {
                int from = Math.Max(1, edges[b]), to = Math.Max(from + 1, edges[b + 1]); double m = 0; for (int k = from; k < to; k++) m = Math.Max(m, Math.Sqrt(re[k] * re[k] + im[k] * im[k]));
                now[b] = m * Math.Sqrt((from + to) / 2.0) / Size; most = Math.Max(most, now[b]);   // high notes carry less, so they count for more
            }
            // Measured against how loud it has been lately, so it also moves when a player is turned down.
            loud = Math.Max(.002, Math.Max(most, loud * .995)); double peak = heard ? s.Max(x => Math.Abs(x)) : 0; tall = Math.Max(.01, Math.Max(peak, tall * .99));
            for (int b = 0; b < Bars; b++)
            {
                double v = now[b] <= 0 ? 0 : Math.Max(0, Math.Min(1, 1 + 20 * Math.Log10(now[b] / loud) / 34)); Level[b] = v > Level[b] ? Level[b] + (v - Level[b]) * .7 : Math.Max(v, Level[b] - .055);
                if (Level[b] >= Cap[b]) { Cap[b] = Level[b]; still[b] = 9; } else if (still[b] > 0) still[b]--; else Cap[b] = Math.Max(Level[b], Cap[b] - .025);
            }
            // It starts where the sound goes up through the middle, or the line would jump about.
            int start = 0; if (heard) for (int i = 1; i < Size / 2; i++) if (s[i - 1] < 0 && s[i] >= 0) { start = i; break; }
            for (int i = 0; i < Points; i++) { double v = heard ? s[start + i * 6] / tall * .9 : 0; Wave[i] += (v - Wave[i]) * (heard ? .8 : .3); }
        }

        static void Fourier(double[] re, double[] im)
        {
            int n = re.Length; for (int i = 1, j = 0; i < n; i++) { int bit = n >> 1; for (; (j & bit) != 0; bit >>= 1) j ^= bit; j ^= bit; if (i < j) { var t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; } }
            for (int len = 2; len <= n; len <<= 1)
            {
                double a = -2 * Math.PI / len, wr = Math.Cos(a), wi = Math.Sin(a);
                for (int i = 0; i < n; i += len) { double cr = 1, ci = 0; for (int k = 0; k < len / 2; k++) { int p = i + k, q = p + len / 2; double xr = re[q] * cr - im[q] * ci, xi = re[q] * ci + im[q] * cr; re[q] = re[p] - xr; im[q] = im[p] - xi; re[p] += xr; im[p] += xi; double t = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = t; } }
            }
        }
    }

    // The bars with their falling caps, or the wave, as music players used to show them.
    public class Visual0 : Control
    {
        public Spectrum From; public string Style0 = "bars"; public IBrush Ink, Top, Edge;   // Edge: around it, when there is no card behind it
        public override void Render(DrawingContext c)
        {
            if (From == null) return; double w = Bounds.Width, h = Bounds.Height;
            if (Style0 == "wave")
            {
                var g = new StreamGeometry(); using (var d = g.Open()) { for (int i = 0; i < Spectrum.Points; i++) { var p = new Point(1 + (w - 2) * i / (Spectrum.Points - 1), h / 2 - From.Wave[i] * (h / 2 - 1)); if (i == 0) d.BeginFigure(p, false); else d.LineTo(p); } d.EndFigure(false); }
                if (Edge != null) c.DrawGeometry(null, new Pen(Edge, 4, null, PenLineCap.Round, PenLineJoin.Round), g); c.DrawGeometry(null, new Pen(Top, 1.6, null, PenLineCap.Round, PenLineJoin.Round), g); return;
            }
            double step = (w + 2) / Spectrum.Bars, wide = step - 2;
            for (int i = 0; i < Spectrum.Bars; i++) { double x = i * step, tall = Math.Max(1.5, From.Level[i] * (h - 4)), cap = h - 1.5 - From.Cap[i] * (h - 4); if (Edge != null) { double up = From.Cap[i] > .01 ? Math.Max(0, cap - 2) : h - tall; c.DrawRectangle(Edge, null, new Rect(x - 1, up - 1, wide + 2, h - up + 2)); } c.DrawRectangle(Ink, null, new Rect(x, h - tall, wide, tall), 1, 1); if (From.Cap[i] > .01) c.DrawRectangle(Top, null, new Rect(x, Math.Max(0, cap - 2), wide, 1.5)); }
        }
    }

    // A line that fills up, as wide as whatever it is in.
    public class FillLine : Control
    {
        double part; public IBrush Back, Front, Edge; public double Part { get { return part; } set { value = Math.Max(0, Math.Min(1, value)); if (part == value) return; part = value; InvalidateVisual(); } }
        public override void Render(DrawingContext c) { double r = Bounds.Height / 2, w = Bounds.Width; if (Edge != null) c.DrawRectangle(Edge, null, new Rect(Bounds.Size).Inflate(1), r + 1, r + 1); c.DrawRectangle(Back, null, new Rect(Bounds.Size), r, r); if (part > 0) c.DrawRectangle(Front, null, new Rect(0, 0, Math.Min(w, Math.Max(Bounds.Height, w * part)), Bounds.Height), r, r); }
    }
}
