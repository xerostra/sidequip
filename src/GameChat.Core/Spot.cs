using System;

namespace GameChat
{
    public struct Box { public double X, Y, W, H; }

    // Where the chat sits and how big it is. Kept as parts of the screen, so it still fits after a resolution change.
    public class Spot
    {
        public const double Edge = 16;
        public double X = 0, Y = 0.72;     // 0 = left/top, 1 = right/bottom
        public double Width, Height;       // part of the screen; 0 = follows the text size
        public int TextSize = 18;

        public Spot Copy() { return (Spot)MemberwiseClone(); }
        public double MinWidth { get { return TextSize * 14; } }
        public double MinHeight { get { return TextSize * 6; } }

        static double Clamp(double v, double min, double max) { return Math.Max(min, Math.Min(Math.Max(min, max), v)); }

        public Box On(double screenW, double screenH)
        {
            var b = new Box();
            b.W = Clamp(Width > 0 ? Width * screenW : TextSize * 29, Math.Min(MinWidth, screenW - 2 * Edge), screenW - 2 * Edge);
            b.H = Clamp(Height > 0 ? Height * screenH : TextSize * 18, Math.Min(MinHeight, screenH - 2 * Edge), screenH - 2 * Edge);
            b.X = Edge + X * (screenW - b.W - 2 * Edge); b.Y = Edge + Y * (screenH - b.H - 2 * Edge);
            return b;
        }

        public void Move(double x, double y, double screenW, double screenH)
        {
            var b = On(screenW, screenH); double w = screenW - b.W - 2 * Edge, h = screenH - b.H - 2 * Edge;
            X = w < 1 ? 0 : Clamp((x - Edge) / w, 0, 1); Y = h < 1 ? 0 : Clamp((y - Edge) / h, 0, 1);
        }

        // Moves the given sides by dx, dy (-1 = left/top side, 1 = right/bottom side); the opposite sides stay put.
        public void Resize(Box from, int sideX, int sideY, double dx, double dy, double screenW, double screenH)
        {
            double l = from.X, t = from.Y, r = from.X + from.W, b = from.Y + from.H;
            if (sideX < 0) l = Clamp(l + dx, Edge, r - MinWidth); if (sideX > 0) r = Clamp(r + dx, l + MinWidth, screenW - Edge);
            if (sideY < 0) t = Clamp(t + dy, Edge, b - MinHeight); if (sideY > 0) b = Clamp(b + dy, t + MinHeight, screenH - Edge);
            if (sideX != 0) Width = Math.Min(1, (r - l) / screenW); if (sideY != 0) Height = Math.Min(1, (b - t) / screenH);
            Move(l, t, screenW, screenH);
        }
    }
}
