using System;
using System.IO;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace GameChat
{
    public static class Pictures
    {
        // Checks the real size before unpacking, so a tiny file can't claim gigabytes of memory.
        public static Bitmap Decode(byte[] data)
        {
            using (var codec = SKCodec.Create(new SKMemoryStream(data)))
            {
                if (codec == null) throw new Exception("not a picture");
                long w = codec.Info.Width, h = codec.Info.Height;
                if (w < 1 || h < 1 || w * h > 40000000) throw new Exception("the picture is too big");
                using (var s = new MemoryStream(data)) return w > 900 ? Bitmap.DecodeToWidth(s, 900) : new Bitmap(s);
            }
        }
    }
}
