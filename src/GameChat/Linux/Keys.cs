using System;
using System.Collections.Generic;
using System.Linq;

namespace GameChat.Linux
{
    // Which key is which. Everything else in the app knows keys by their Windows numbers.
    internal class Keys
    {
        readonly IntPtr d; readonly Dictionary<int, int> to = new Dictionary<int, int>(), back = new Dictionary<int, int>();
        // Keys that go by where they are, whatever is printed on them. These codes are the same on all of today's Linux systems.
        static readonly Dictionary<int, int> places = new Dictionary<int, int> { { 49, 0xC0 }, { 51, 0xDC }, { 94, 0xE2 }, { 20, 0xBD }, { 21, 0xBB }, { 59, 0xBC }, { 60, 0xBE }, { 61, 0xBF }, { 79, 0x67 }, { 80, 0x68 }, { 81, 0x69 }, { 83, 0x64 }, { 84, 0x65 }, { 85, 0x66 }, { 87, 0x61 }, { 88, 0x62 }, { 89, 0x63 }, { 90, 0x60 }, { 91, 0x6E }, { 63, 0x6A }, { 86, 0x6B }, { 82, 0x6D }, { 106, 0x6F } };
        static readonly Dictionary<ulong, int> syms = new Dictionary<ulong, int> { { 0xff08, 0x08 }, { 0xff09, 0x09 }, { 0xfe20, 0x09 }, { 0xff0d, 0x0D }, { 0xff8d, 0x0D }, { 0xff1b, 0x1B }, { 0xffff, 0x2E }, { 0xff50, 0x24 }, { 0xff51, 0x25 }, { 0xff52, 0x26 }, { 0xff53, 0x27 }, { 0xff54, 0x28 }, { 0xff55, 0x21 }, { 0xff56, 0x22 }, { 0xff57, 0x23 }, { 0xff63, 0x2D }, { 0xff13, 0x13 }, { 0xff14, 0x91 }, { 0xff61, 0x2C }, { 0xffe1, 0xA0 }, { 0xffe2, 0xA1 }, { 0xffe3, 0xA2 }, { 0xffe4, 0xA3 }, { 0xffe5, 0x14 }, { 0xffe9, 0xA4 }, { 0xffea, 0xA5 }, { 0xfe03, 0xA5 }, { 0xffeb, 0x5B }, { 0xffec, 0x5C }, { 0xffe7, 0x5B }, { 0xffe8, 0x5C } };
        const string rows = "QWERTYUIOP", home = "ASDFGHJKL", low = "ZXCVBNM";

        public Keys(IntPtr d) { this.d = d; Read(); }

        // Again after someone changed their layout.
        public void Read()
        {
            to.Clear(); back.Clear();
            for (int c = 8; c < 256; c++) { int v = Find(c); to[c] = v; if (!back.ContainsKey(v)) back[v] = c; }
        }

        int Find(int c)
        {
            int v; if (places.TryGetValue(c, out v)) return v; ulong s = X.XkbKeycodeToKeysym(d, (byte)c, 0, 0); if (syms.TryGetValue(s, out v)) return v;
            if (s >= 0xffbe && s <= 0xffd5) return 0x70 + (int)(s - 0xffbe); if (s >= 0x1008ff00 && s <= 0x1008ffff) return 0xAF;   // media keys
            if (c >= 191 && c <= 202) return 0x7C + c - 191; if (c >= 10 && c <= 19) return c == 19 ? '0' : '1' + c - 10;   // F13 to F24, and the digits
            for (int g = 0; g < 4; g++) { s = X.XkbKeycodeToKeysym(d, (byte)c, g, 0); if (s >= 'a' && s <= 'z') return (int)s - 32; }
            if (c >= 24 && c <= 33) return rows[c - 24]; if (c >= 38 && c <= 46) return home[c - 38]; if (c >= 52 && c <= 58) return low[c - 52];   // a layout without our letters, such as Greek alone
            return 0x100 + c;
        }

        public int From(uint code) { int v; return to.TryGetValue((int)code, out v) ? v : 0x100 + (int)code; }
        public int Code(int vk) { int c; return back.TryGetValue(vk, out c) ? c : 0; }

        // On the number pad, without NumLock, are the arrows and so on.
        public static int Pad(int vk) { switch (vk) { case 0x67: return 0x24; case 0x68: return 0x26; case 0x69: return 0x21; case 0x64: return 0x25; case 0x66: return 0x27; case 0x61: return 0x23; case 0x62: return 0x28; case 0x63: return 0x22; case 0x60: return 0x2D; case 0x6E: return 0x2E; } return vk; }

        public static readonly Dictionary<string, int> Names = Hotkey.Names.Concat(new[] { "Oem3", "Oem5", "Oem8", "Oem102" }).ToDictionary(n => n, Typing.CodeOf, StringComparer.OrdinalIgnoreCase);

        public string Label(string name)
        {
            int vk; if (!Names.TryGetValue(name, out vk)) return name; if (!name.StartsWith("Oem", StringComparison.OrdinalIgnoreCase)) return name == "Scroll" ? "Scroll Lock" : name;
            ulong s = X.XkbKeycodeToKeysym(d, (byte)Code(vk), 0, 0); var c = s > 32 && s < 256 ? ((char)s).ToString() : s == 0xfe50 ? "`" : s == 0xfe52 ? "^" : s == 0xfe51 ? "\u00B4" : null; return c == null ? name : c == "`" ? "` (above Tab)" : c;
        }
    }
}
