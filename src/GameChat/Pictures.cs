using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace GameChat
{
    // The pixels of a part of the screen, 4 bytes each (blue, green, red, unused).
    public class Shot
    {
        public byte[] Pixels; public int W, H;

        // Games can refuse to be captured; the result is then one flat color.
        public bool Empty { get { var p = MemoryMarshal.Cast<byte, uint>(Pixels); for (int i = 0; i < p.Length; i += 97) if ((p[i] & 0xFFFFFF) != (p[0] & 0xFFFFFF)) return false; return true; } }

        public Bitmap ToBitmap() { var h = GCHandle.Alloc(Pixels, GCHandleType.Pinned); try { return new Bitmap(PixelFormats.Bgr32, AlphaFormat.Opaque, h.AddrOfPinnedObject(), new PixelSize(W, H), new Vector(96, 96), W * 4); } finally { h.Free(); } }

        // The same frame with something of ours on top.
        public Shot With(IEnumerable<Layer> layers)
        {
            var s = new Shot { W = W, H = H, Pixels = (byte[])Pixels.Clone() };
            foreach (var l in layers)
                for (int y = Math.Max(0, -l.Y); y < l.H && y + l.Y < H; y++)
                    for (int x = Math.Max(0, -l.X); x < l.W && x + l.X < W; x++)
                    {
                        int f = (y * l.W + x) * 4, t = ((y + l.Y) * W + x + l.X) * 4, clear = 255 - l.Pixels[f + 3]; if (clear == 255) continue;
                        for (int c = 0; c < 3; c++) s.Pixels[t + c] = (byte)Math.Min(255, l.Pixels[f + c] + s.Pixels[t + c] * clear / 255);
                    }
            return s;
        }

        public Shot Part(PixelRect r)
        {
            r = r.Intersect(new PixelRect(0, 0, W, H)); var s = new Shot { W = r.Width, H = r.Height, Pixels = new byte[r.Width * r.Height * 4] };
            for (int y = 0; y < r.Height; y++) Buffer.BlockCopy(Pixels, ((r.Y + y) * W + r.X) * 4, s.Pixels, y * r.Width * 4, r.Width * 4); return s;
        }

        // Another piece of the screen underneath, on a dark band, so friends can check what was read from it.
        public Shot Under(Shot below)
        {
            const int gap = 8; int w = Math.Max(W, below.W + 2 * gap); var s = new Shot { W = w, H = H + below.H + 2 * gap, Pixels = new byte[w * (H + below.H + 2 * gap) * 4] };
            for (int i = 0; i < s.Pixels.Length; i += 4) { s.Pixels[i] = 0x1B; s.Pixels[i + 1] = 0x18; s.Pixels[i + 2] = 0x17; s.Pixels[i + 3] = 255; }
            for (int y = 0; y < H; y++) Buffer.BlockCopy(Pixels, y * W * 4, s.Pixels, (y * w + (w - W) / 2) * 4, W * 4);
            for (int y = 0; y < below.H; y++) Buffer.BlockCopy(below.Pixels, y * below.W * 4, s.Pixels, ((H + gap + y) * w + gap) * 4, below.W * 4);
            return s;
        }

        // Ready for a text reader, which likes big letters with room around them. 0 keeps the colors, 1 makes white letters black on white, 2 bright letters of any color.
        public Shot ForReading(int way)
        {
            int by = Math.Max(1, Math.Min(4, 160 / Math.Max(1, H))); while (by > 1 && W * by > 4000) by--; const int edge = 24; int w = W * by + 2 * edge, h = H * by + 2 * edge;
            using (var small = new SKBitmap(new SKImageInfo(W, H, SKColorType.Bgra8888, SKAlphaType.Opaque))) using (var big = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque)))
            {
                Marshal.Copy(Pixels, 0, small.GetPixels(), Pixels.Length);
                using (var c = new SKCanvas(big)) using (var image = SKImage.FromBitmap(small)) { c.Clear(small.GetPixel(0, 0)); c.DrawImage(image, new SKRect(edge, edge, w - edge, h - edge), new SKSamplingOptions(SKCubicResampler.Mitchell)); }
                var s = new Shot { W = w, H = h, Pixels = new byte[w * h * 4] }; for (int y = 0; y < h; y++) Marshal.Copy(big.GetPixels() + y * big.RowBytes, s.Pixels, y * w * 4, w * 4); var p = s.Pixels;
                if (way == 0) { for (int i = 3; i < p.Length; i += 4) p[i] = 255; return s; }
                // The darkest of the three colors is high for white letters and low for grass, sky and earth; the brightest one also finds yellow or red letters.
                Func<int, int> light = i => way == 1 ? Math.Min(p[i], Math.Min(p[i + 1], p[i + 2])) : Math.Max(p[i], Math.Max(p[i + 1], p[i + 2])); var count = new int[256]; for (int i = 0; i < p.Length; i += 4) count[light(i)]++;
                int top = 255, seen = 0; while (top > 1 && (seen += count[top]) < p.Length / 4 / 100) top--; double cut = top * .8, soft = Math.Max(1, top * .2);
                for (int i = 0; i < p.Length; i += 4) { double v = light(i); p[i] = p[i + 1] = p[i + 2] = (byte)(255 - 255 * Math.Max(0, Math.Min(1, (v - cut) / soft + .5))); p[i + 3] = 255; } return s;
            }
        }

        // The words in it, tidied up. "" when there are none, null when this system has no reader.
        public string Words(Func<Shot, string> read)
        {
            var a = read(ForReading(0)); if (a == null) return null; return Coords.Best(Coords.Tidy(a), Coords.Tidy(read(ForReading(1))), Coords.Tidy(read(ForReading(2))));
        }

        public Picture Crop(PixelRect r, string name)
        {
            r = r.Intersect(new PixelRect(0, 0, W, H));
            using (var b = new SKBitmap(new SKImageInfo(r.Width, r.Height, SKColorType.Bgra8888, SKAlphaType.Opaque)))
            {
                for (int y = 0; y < r.Height; y++) Marshal.Copy(Pixels, ((r.Y + y) * W + r.X) * 4, b.GetPixels() + y * b.RowBytes, r.Width * 4);
                return Pictures.Encode(b, name);
            }
        }
    }

    // One of our windows as pixels: blue, green, red, alpha, already multiplied by the alpha.
    public class Layer
    {
        public int X, Y, W, H; public byte[] Pixels;
        public static Layer Of(Avalonia.Controls.Control c, PixelPoint at, double scale)
        {
            int w = (int)Math.Ceiling(c.Bounds.Width * scale), h = (int)Math.Ceiling(c.Bounds.Height * scale); if (w < 1 || h < 1) return new Layer { Pixels = new byte[0] };
            using (var b = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96 * scale, 96 * scale)))
            {
                b.Render(c); var p = new byte[w * h * 4]; var g = GCHandle.Alloc(p, GCHandleType.Pinned); try { b.CopyPixels(new PixelRect(0, 0, w, h), g.AddrOfPinnedObject(), p.Length, w * 4); } finally { g.Free(); }
                if (b.Format == PixelFormats.Rgba8888) for (int i = 0; i < p.Length; i += 4) { var t = p[i]; p[i] = p[i + 2]; p[i + 2] = t; }
                return new Layer { X = at.X, Y = at.Y, W = w, H = h, Pixels = p };
            }
        }
    }

    // Shrinks pictures by blending, not by leaving out dots.
    public class Smooth : Avalonia.Controls.Image { public Smooth() { Avalonia.Media.RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.MediumQuality); } }

    public static class Pictures
    {
        // The formats people really send. Anything else never reaches the decoders.
        static bool Known(byte[] b)
        {
            Func<int, string, bool> at = (i, t) => { if (b.Length < i + t.Length) return false; for (int k = 0; k < t.Length; k++) if (b[i + k] != t[k]) return false; return true; };
            return b.Length > 20 && (at(0, "\u0089PNG") || at(0, "\u00FF\u00D8\u00FF") || at(0, "GIF8") || at(0, "RIFF") && at(8, "WEBP"));
        }

        // From the gallery folder, where anything can be put.
        public static byte[] Read(string path) { if (new FileInfo(path).Length > 60000000) throw new Exception("the picture is too big"); return File.ReadAllBytes(path); }

        // Checks the real size before unpacking, so a tiny file can't claim gigabytes of memory. Max is the width; tall ones get at most twice that in height.
        public static Bitmap Decode(byte[] data, int max = 900)
        {
            if (!Known(data)) throw new Exception("not a picture");
            using (var codec = SKCodec.Create(new SKMemoryStream(data)))
            {
                if (codec == null) throw new Exception("not a picture");
                long w = codec.Info.Width, h = codec.Info.Height;
                if (w < 1 || h < 1 || w * h > 40000000) throw new Exception("the picture is too big");
                long to = Math.Min(w, max); if (h * to / w > max * 2) to = Math.Max(1, max * 2 * w / h);
                using (var s = new MemoryStream(data)) return to < w ? Bitmap.DecodeToWidth(s, (int)to) : new Bitmap(s);
            }
        }

        // Out of the gallery, for others. Only our own kind goes out as it is: photos can hold where they were taken.
        public static Picture ForFriends(string path)
        {
            var b = Read(path); if (b.Length < 4000000 && b.Length > 24 && b[0] == 0x89) { int w = b[16] << 24 | b[17] << 16 | b[18] << 8 | b[19], h = b[20] << 24 | b[21] << 16 | b[22] << 8 | b[23]; if (Known(b)) return new Picture { Data = b, Mime = "image/png", Name = "picture.png", W = w, H = h }; }
            using (var d = Decode(b, 2560)) return From(d, "picture");
        }

        // Sharp when small, which keeps item text readable; compressed when it would be slow to send.
        public static Picture Encode(SKBitmap b, string name)
        {
            using (var image = SKImage.FromBitmap(b))
            {
                var d = image.Encode(SKEncodedImageFormat.Png, 100); bool png = d.Size < 2000000;
                if (!png) { d.Dispose(); d = image.Encode(SKEncodedImageFormat.Jpeg, 90); }
                using (d) return new Picture { Data = d.ToArray(), Mime = png ? "image/png" : "image/jpeg", Name = name + (png ? ".png" : ".jpg"), W = b.Width, H = b.Height };
            }
        }

        public static Picture From(Bitmap b, string name)
        {
            var s = new MemoryStream(); b.Save(s, new PngBitmapEncoderOptions());
            using (var k = SKBitmap.Decode(s.ToArray())) return Encode(k, name);
        }
    }
}
