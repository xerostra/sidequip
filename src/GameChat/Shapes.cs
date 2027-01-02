using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace GameChat
{
    // A plain shape, as large as its box. Turned, it still fills the box, so a line goes from corner to corner.
    public class Figure : Control
    {
        public string Form = "box"; public bool Hollow; public double Thick = 4, Turn; public IBrush Ink;
        public static bool Open(string form) { return form == "line" || form == "arrow" || form == "cross"; }   // only lines, so there is nothing to fill

        static Point[][] Lines(string form)
        {
            switch (form)
            {
                case "triangle": return new[] { new[] { new Point(.5, 0), new Point(1, 1), new Point(0, 1) } };
                case "star": return new[] { Enumerable.Range(0, 10).Select(i => { double a = Math.PI * i / 5, r = i % 2 == 0 ? .5 : .2; return new Point(.5 + r * Math.Sin(a), .5 - r * Math.Cos(a)); }).ToArray() };
                case "line": return new[] { new[] { new Point(0, .5), new Point(1, .5) } };
                case "arrow": return new[] { new[] { new Point(0, .5), new Point(1, .5) }, new[] { new Point(.7, .2), new Point(1, .5), new Point(.7, .8) } };
                case "cross": return new[] { new[] { new Point(0, .5), new Point(1, .5) }, new[] { new Point(.5, 0), new Point(.5, 1) } };
                default: return new[] { new[] { new Point(0, 0), new Point(1, 0), new Point(1, 1), new Point(0, 1) } };
            }
        }

        public override void Render(DrawingContext c)
        {
            bool open = Open(Form), line = open || Hollow; double w = Bounds.Width, h = Bounds.Height, thick = Math.Min(Thick, Math.Max(1, open ? Math.Max(w, h) : Math.Min(w, h) / 2));
            double ix = line ? Math.Min(thick, w) / 2 : 0, iy = line ? Math.Min(thick, h) / 2 : 0; w -= 2 * ix; h -= 2 * iy; var pen = line ? new Pen(Ink, thick, null, PenLineCap.Round, Form == "box" && Turn % 90 == 0 ? PenLineJoin.Miter : PenLineJoin.Round) : null; var fill = line ? null : Ink;
            if (Form == "circle") { c.DrawEllipse(fill, pen, new Point(ix + w / 2, iy + h / 2), w / 2, h / 2); return; }
            double a = Turn * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a); var all = Lines(Form).Select(f => f.Select(p => new Point((p.X - .5) * cos - (p.Y - .5) * sin, (p.X - .5) * sin + (p.Y - .5) * cos)).ToArray()).ToArray();
            double x0 = all.Min(f => f.Min(p => p.X)), x1 = all.Max(f => f.Max(p => p.X)), y0 = all.Min(f => f.Min(p => p.Y)), y1 = all.Max(f => f.Max(p => p.Y));
            Func<Point, Point> put = p => new Point(ix + (x1 - x0 < 1e-6 ? w / 2 : (p.X - x0) / (x1 - x0) * w), iy + (y1 - y0 < 1e-6 ? h / 2 : (p.Y - y0) / (y1 - y0) * h));
            var g = new StreamGeometry(); using (var d = g.Open()) foreach (var f in all) { d.BeginFigure(put(f[0]), !open); foreach (var p in f.Skip(1)) d.LineTo(put(p)); d.EndFigure(!open); } c.DrawGeometry(fill, pen, g);
        }
    }
}
