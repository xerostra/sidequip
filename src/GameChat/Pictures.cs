using System;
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

    public static class Pictures
    {
        // Checks the real size before unpacking, so a tiny file can't claim gigabytes of memory.
        public static Bitmap Decode(byte[] data, int max = 900)
        {
            using (var codec = SKCodec.Create(new SKMemoryStream(data)))
            {
                if (codec == null) throw new Exception("not a picture");
                long w = codec.Info.Width, h = codec.Info.Height;
                if (w < 1 || h < 1 || w * h > 40000000) throw new Exception("the picture is too big");
                using (var s = new MemoryStream(data)) return w > max ? Bitmap.DecodeToWidth(s, max) : new Bitmap(s);
            }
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
