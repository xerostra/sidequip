using Avalonia.VisualTree;
using System.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Path = Avalonia.Controls.Shapes.Path;

namespace GameChat
{
    // The pieces the chat, pins and gallery share, so they always look like one thing.
    public static class Style
    {
        // What is at a place, by how things are laid out now. Avalonia's own answer comes from the last picture it drew, which is old when a game leaves little time for drawing.
        public static Visual At(Visual top, Point p)
        {
            if (!top.IsVisible || top.Opacity <= 0) return null; var i = top as Avalonia.Input.InputElement; if (i != null && !i.IsHitTestVisible) return null; bool on = new Rect(top.Bounds.Size).Contains(p); if (!on && top.ClipToBounds) return null;
            foreach (var c in top.GetVisualChildren().OrderBy(v => v.ZIndex).Reverse()) { var q = top.TranslatePoint(p, c); var hit = q == null ? null : At(c, q.Value); if (hit != null) return hit; }
            if (!on) return null; var b = top as Border; var l = top as Panel; return b != null ? b.Background != null || b.BorderBrush != null ? top : null : l != null ? l.Background != null ? top : null : top is Decorator || top is Avalonia.Controls.Presenters.ContentPresenter || top is Avalonia.Controls.Primitives.TemplatedControl ? null : top;
        }

        // Our own typefaces come along with the app. Everything else is looked up among the installed ones, so a theme still can't name a file.
        static readonly string[] ours = { "Hanken Grotesk", "Gabarito" }; static readonly Dictionary<string, FontFamily> fonts = new Dictionary<string, FontFamily>();
        public static string FontName(string names) { return string.Join(", ", names.Split(',').Select(n => n.Trim()).Select(n => ours.Contains(n) ? "avares://GameChat/Assets/Fonts#" + n : n)); }
        public static FontFamily Font(string names) { FontFamily f; if (!fonts.TryGetValue(names, out f)) { if (fonts.Count > 200) fonts.Clear(); fonts[names] = f = new FontFamily(FontName(names)); } return f; }
        public static FontFamily Title(Theme t) { return Font(t.Big ?? t.Font); }

        // The app's own colors, for what doesn't follow a theme. Neutral on purpose: color belongs to people and their notes.
        public const string Ink = "#17181B", Paper = "#F4F4F2", Raised = "#2A2C31", Faint = "#A9ACB3", Warm = "#FFD91A";

        public static bool Soft(Theme t) { return t.PanelEdge == null && t.Corner >= 8; }   // filled shapes instead of outlines

        // A layer on top of the background that suits light and dark themes alike.
        public static IBrush Tint(Theme t, double how) { var c = Color.Parse(t.Text); return new SolidColorBrush(new Color((byte)(255 * how), c.R, c.G, c.B)).ToImmutable(); }

        // Dark or light, whichever reads better on this color.
        public static IBrush On(string color) { var c = Color.Parse(color); return ChatView.Paint(.299 * c.R + .587 * c.G + .114 * c.B > 140 ? Ink : Paper); }

        public static string ColorOf(Theme t, string name) { int h = 0; foreach (char c in name) h = (h * 31 + c) & 0xFFFFFF; return t.People[h % t.People.Length]; }

        public static CornerRadius Round(Theme t, double most) { return new CornerRadius(Math.Min(t.Corner, most)); }

        // Someone's, or a game's, first letter on their color.
        public static Border Face(string name, string color, double size, bool round)
        {
            name = (name ?? "").Trim(); var first = name == "" ? "?" : StringInfo.GetNextTextElement(name).ToUpperInvariant();
            return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(round ? size / 2 : size * .3), Background = ChatView.Paint(color), Child = new TextBlock { Text = first, FontSize = size * .56, FontWeight = FontWeight.Bold, Foreground = On(color), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        }

        // Drawn on a 16 by 16 grid.
        static readonly Dictionary<string, string> icons = new Dictionary<string, string> {
            { "paste", "M5.5,3 H4 A1.5,1.5 0 0 0 2.5,4.5 V12.5 A1.5,1.5 0 0 0 4,14 H12 A1.5,1.5 0 0 0 13.5,12.5 V4.5 A1.5,1.5 0 0 0 12,3 H10.5 M6,1.5 H10 V4.5 H6 Z" },
            { "snip", "M4,9.6 A2,2 0 0 1 6,11.6 A2,2 0 0 1 4,13.6 A2,2 0 0 1 2,11.6 A2,2 0 0 1 4,9.6 L5.2,10 L11.5,1.8 M12,9.6 A2,2 0 0 0 10,11.6 A2,2 0 0 0 12,13.6 A2,2 0 0 0 14,11.6 A2,2 0 0 0 12,9.6 L10.8,10 L4.5,1.8" },
            { "gallery", "M3.5,2.5 H12.5 A1.5,1.5 0 0 1 14,4 V12 A1.5,1.5 0 0 1 12.5,13.5 H3.5 A1.5,1.5 0 0 1 2,12 V4 A1.5,1.5 0 0 1 3.5,2.5 Z M2.3,11.5 L6,7.8 L9,10.8 L10.8,9 L13.7,11.7 M11.2,5.8 A.6,.6 0 1 1 10,5.8 A.6,.6 0 1 1 11.2,5.8" },
            { "copy", "M6,5.5 H12 A1.5,1.5 0 0 1 13.5,7 V12.5 A1.5,1.5 0 0 1 12,14 H7 A1.5,1.5 0 0 1 5.5,12.5 V6 M3.5,10.5 A1,1 0 0 1 2.5,9.5 V3.5 A1.5,1.5 0 0 1 4,2 H9.5 A1,1 0 0 1 10.5,3" },
            { "pin", "M5.5,2 H10.5 M6.2,2 V6.5 L4,9.5 H12 L9.8,6.5 V2 M8,9.5 V14" },
            { "save", "M4.5,2 H11.5 A1,1 0 0 1 12.5,3 V14 L8,10.8 L3.5,14 V3 A1,1 0 0 1 4.5,2 Z" },
            { "window", "M3.5,2.5 H12.5 A1.5,1.5 0 0 1 14,4 V12 A1.5,1.5 0 0 1 12.5,13.5 H3.5 A1.5,1.5 0 0 1 2,12 V4 A1.5,1.5 0 0 1 3.5,2.5 Z M2,6 H14" }, { "close", "M4,4 L12,12 M12,4 L4,12" }, { "bars", "M2.5,13.5 V9 M6.2,13.5 V4 M9.8,13.5 V7 M13.5,13.5 V2.5" }, { "plus", "M8,3 V13 M3,8 H13" }, { "box", "M3,3.5 H13 V12.5 H3 Z" }, { "circle", "M14,8 A6,6 0 1 1 2,8 A6,6 0 1 1 14,8 Z" }, { "triangle", "M8,2.5 L14,13 H2 Z" }, { "star", "M8,1.8 L9.9,6 L14.4,6.5 L11,9.5 L12,14 L8,11.7 L4,14 L5,9.5 L1.6,6.5 L6.1,6 Z" }, { "line", "M2.5,13.5 L13.5,2.5" }, { "arrow", "M2.5,8 H13.5 M9.5,4 L13.5,8 L9.5,12" }, { "front", "M8,13.5 V6 M4.5,9.3 L8,5.8 L11.5,9.3 M3,2.5 H13" }, { "back", "M8,2.5 V10 M4.5,6.7 L8,10.2 L11.5,6.7 M3,13.5 H13" }, { "lock", "M3.5,7.5 H12.5 V14 H3.5 Z M5.2,7.5 V5 A2.8,2.8 0 0 1 10.8,5 V7.5" }, { "group", "M2,2 H9.5 V9.5 H2 Z M6.5,12 V14 H14 V6.5 H12" }, { "minus", "M3,3 M3,8 H13 M13,13" }, { "play", "M4.5,3 L12.5,8 L4.5,13 Z" }, { "pause", "M5,3 V13 M11,3 V13" }, { "speaker", "M2.5,6 H5 L8.5,3 V13 L5,10 H2.5 Z M10.8,5.8 A3,3 0 0 1 10.8,10.2 M12.4,3.8 A5.5,5.5 0 0 1 12.4,12.2" }, { "muted", "M2.5,6 H5 L8.5,3 V13 L5,10 H2.5 Z M11,6.2 L14.5,9.8 M14.5,6.2 L11,9.8" }, { "mic", "M8,2 A2.2,2.2 0 0 1 10.2,4.2 V7.6 A2.2,2.2 0 0 1 5.8,7.6 V4.2 A2.2,2.2 0 0 1 8,2 M3.6,7.5 A4.4,4.4 0 0 0 12.4,7.5 M8,12 V14.2" }, { "micoff", "M8,2 A2.2,2.2 0 0 1 10.2,4.2 V7.6 A2.2,2.2 0 0 1 5.8,7.6 V4.2 A2.2,2.2 0 0 1 8,2 M3.6,7.5 A4.4,4.4 0 0 0 12.4,7.5 M8,12 V14.2 M2.5,2.5 L13.5,13.5" }, { "next", "M3.5,3.5 L10,8 L3.5,12.5 Z M12.5,3.5 V12.5" }, { "previous", "M12.5,3.5 L6,8 L12.5,12.5 Z M3.5,3.5 V12.5" }, { "fade", "M14,8 A6,6 0 1 1 2,8 A6,6 0 1 1 14,8 M8,2 V14 M10.5,2.8 V13.2 M12.9,4.8 V11.2" }, { "whisper", "M3.5,2.5 H12.5 A1.5,1.5 0 0 1 14,4 V9.5 A1.5,1.5 0 0 1 12.5,11 H7.5 L4.5,13.8 V11 H3.5 A1.5,1.5 0 0 1 2,9.5 V4 A1.5,1.5 0 0 1 3.5,2.5 Z M5.5,6.8 H5.6 M8,6.8 H8.1 M10.5,6.8 H10.6" }, { "check", "M3,8.5 L6.5,12 L13,4.5" },
            { "note", "M3,3.5 A1,1 0 0 1 4,2.5 H12 A1,1 0 0 1 13,3.5 V9.5 L9,13.5 H4 A1,1 0 0 1 3,12.5 Z M9,13.3 V9.5 H12.8" },
            { "tidy", "M2.5,4.5 H8 A2,2 0 0 1 10,2.5 A2,2 0 0 1 12,4.5 H13.5 M12,4.5 A2,2 0 0 1 10,6.5 A2,2 0 0 1 8,4.5 M2.5,11.5 H4 A2,2 0 0 1 6,9.5 A2,2 0 0 1 8,11.5 H13.5 M8,11.5 A2,2 0 0 1 6,13.5 A2,2 0 0 1 4,11.5" },
            { "ignore", "M8,2.5 A5.5,5.5 0 1 1 7.99,2.5 Z M4.1,4.1 L11.9,11.9" }, { "bin", "M2.5,4 H13.5 M6,4 V2.5 H10 V4 M4,4 L4.7,13.5 H11.3 L12,4" }, { "edit", "M3,13 L3.6,10.2 L10.8,3 L13,5.2 L5.8,12.4 Z" },
            { "me", "M10.8,5 A2.8,2.8 0 1 1 5.2,5 A2.8,2.8 0 1 1 10.8,5 M2.8,14 C3.2,8.8 12.8,8.8 13.2,14" },
            { "us", "M8.3,5.2 A2.4,2.4 0 1 1 3.5,5.2 A2.4,2.4 0 1 1 8.3,5.2 M1.5,13.5 C1.8,8.8 10,8.8 10.3,13.5 M10.3,3 A2.4,2.4 0 0 1 10.6,7.6 M12,9.8 C13.6,10.4 14.4,11.7 14.5,13.5" } };

        static readonly Dictionary<string, Geometry> shapes = new Dictionary<string, Geometry>();
        static Geometry Drawn(string name) { Geometry g; if (!shapes.TryGetValue(name, out g)) shapes[name] = g = Geometry.Parse(icons[name]); return g; }
        static readonly Pen thin = new Pen(Brushes.Black, .01);   // Bounds alone forgets a straight line
        // The same, as large as fits a box of this size and in the middle of it.
        public static Geometry Shape(string name, double box = 16)
        {
            var b = Drawn(name).GetRenderBounds(thin); double by = box / Math.Max(b.Width, b.Height); var g = Geometry.Parse(icons[name]);
            g.Transform = new MatrixTransform(Avalonia.Matrix.CreateTranslation(-b.Center.X, -b.Center.Y) * Avalonia.Matrix.CreateScale(by, by) * Avalonia.Matrix.CreateTranslation(box / 2, box / 2)); return g;
        }

        public static Path Icon(string name, IBrush ink, double size)
        {
            var i = new Path { Name = name, Stroke = ink, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center }; Resize(i, size); return i;
        }
        // The drawing and the room it takes go together, or it hangs over what is next to it.
        public static void Resize(Path i, double size)
        {
            double box = 2 * Math.Round(size * .43);   // even, so it is exactly in the middle of a button
            if (i.Width == box) return; i.Data = Shape(i.Name, box); i.StrokeThickness = Math.Max(1.2, size * .1); i.Width = i.Height = box;
        }

        // Something you opened arrives with a small, quick pop.
        public static void Pop(Control c)
        {
            if (ChatView.Still) return;
            c.Transitions = null; c.RenderTransformOrigin = RelativePoint.Center; c.RenderTransform = TransformOperations.Parse("scale(0.97)");
            c.Transitions = new Transitions { new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(170), Easing = new BackEaseOut() } };
            Dispatcher.UIThread.Post(() => c.RenderTransform = TransformOperations.Parse("scale(1)"), DispatcherPriority.Background);
        }
    }
}
