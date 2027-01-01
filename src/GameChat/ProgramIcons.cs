using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace GameChat
{
    // The icons of the programs in the list. They are kept, so a program still has its own while it isn't running.
    public class ProgramIcons
    {
        readonly string folder; readonly Func<string, byte[]> find; readonly Dictionary<string, Task<Bitmap>> known = new Dictionary<string, Task<Bitmap>>(StringComparer.OrdinalIgnoreCase);
        public ProgramIcons(string folder, Func<string, byte[]> find) { this.folder = folder; this.find = find; }

        // Null when there is none. Only on the interface's thread.
        public Task<Bitmap> Of(string name) { Task<Bitmap> t; if (!known.TryGetValue(name, out t)) known[name] = t = Task.Run(() => Load(name)); return t; }

        // It is running now, so look once more if there was nothing before. True when that is worth drawing again.
        public bool Seen(string name) { Task<Bitmap> t; if (!known.TryGetValue(name, out t) || !t.IsCompleted || t.Result != null) return false; known.Remove(name); return true; }

        string PathOf(string name) { var n = Uri.EscapeDataString(name.ToLowerInvariant()); return Path.Combine(folder, (n.Length > 120 ? n.Substring(0, 120) : n) + ".png"); }

        // A missing icon is never worth an error: the first letter does too.
        Bitmap Load(string name)
        {
            var file = PathOf(name);
            try { if (File.Exists(file)) return new Bitmap(file); } catch (Exception) { }
            try
            {
                var png = find(name); if (png == null) return null; var b = new Bitmap(new MemoryStream(png));
                try { Directory.CreateDirectory(folder); File.WriteAllBytes(file, png); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
                return b;
            }
            catch (Exception) { return null; }
        }

        // The icon, or until it is there the first letter on a color.
        public Control Face(string name, double size)
        {
            var hold = new Border { Width = size, Height = size }; var t = Of(name); if (t.IsCompleted) { Show(hold, name, t.Result); return hold; }
            Show(hold, name, null); Fill(hold, name, t); return hold;
        }
        static async void Fill(Border hold, string name, Task<Bitmap> t) { var b = await t; if (b != null) Show(hold, name, b); }
        static void Show(Border hold, string name, Bitmap b)
        {
            if (b == null) { var f = Style.Face(name, Style.Raised, hold.Width, false); ((TextBlock)f.Child).FontSize = hold.Width * .48; hold.Child = f; return; }
            var i = new Image { Source = b, Stretch = Stretch.Uniform }; RenderOptions.SetBitmapInterpolationMode(i, BitmapInterpolationMode.HighQuality); hold.Child = i;
        }

        // From blue, green, red and how solid, the way systems give them.
        public static byte[] Png(int w, int h, byte[] pixels)
        {
            var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try { using (var i = SKImage.FromPixelCopy(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Unpremul), pin.AddrOfPinnedObject(), w * 4)) using (var d = i.Encode(SKEncodedImageFormat.Png, 100)) return d.ToArray(); } finally { pin.Free(); }
        }

        // Of several sizes the smallest that is still sharp, otherwise the biggest.
        public static int Best(IList<int> sizes) { int best = -1; for (int i = 0; i < sizes.Count; i++) if (best < 0 || (sizes[best] < 64 ? sizes[i] > sizes[best] : sizes[i] >= 64 && sizes[i] < sizes[best])) best = i; return best; }

        // A Linux window has its icons in one long list: width, height, pixels, and then the next.
        public static byte[] FromList(ulong[] all)
        {
            var at = new List<int>(); var sizes = new List<int>();
            for (int i = 0; i + 2 < all.Length;) { ulong w = all[i], h = all[i + 1]; if (w == 0 || h == 0 || w > 1024 || h > 1024 || (ulong)(all.Length - i - 2) < w * h) break; at.Add(i); sizes.Add((int)Math.Min(w, h)); i += 2 + (int)(w * h); }
            int b = Best(sizes); if (b < 0) return null; int s = at[b], W = (int)all[s], H = (int)all[s + 1]; var p = new byte[W * H * 4];
            for (int i = 0; i < W * H; i++) { var c = all[s + 2 + i]; p[i * 4] = (byte)c; p[i * 4 + 1] = (byte)(c >> 8); p[i * 4 + 2] = (byte)(c >> 16); p[i * 4 + 3] = (byte)(c >> 24); } return Png(W, H, p);
        }
    }
}
