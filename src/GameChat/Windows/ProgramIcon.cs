using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using Microsoft.Win32;

#pragma warning disable CA1416   // this folder only runs on Windows
namespace GameChat.Windows
{
    // The picture a program has in Explorer.
    internal static class ProgramIcon
    {
        [StructLayout(LayoutKind.Sequential)] struct ICONINFO { public int icon, x, y; public IntPtr mask, color; }
        [StructLayout(LayoutKind.Sequential)] struct HEADER { public int size, w, h; public short planes, bits; public int compression, length, x, y, used, important; }
        [DllImport("user32.dll", EntryPoint = "PrivateExtractIconsW", CharSet = CharSet.Unicode)] static extern uint PrivateExtractIcons(string file, int index, int w, int h, out IntPtr icon, out uint id, uint n, uint flags);
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr icon, out ICONINFO i);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr w);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr w, IntPtr dc);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint first, uint lines, byte[] into, ref HEADER h, uint use);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int rights, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr p, int flags, StringBuilder s, ref int n);

        // Null without one.
        public static byte[] Of(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase)) return null;   // that one only holds the windows of store apps
            return Files(name).Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).Select(Read).FirstOrDefault(p => p != null);
        }

        // Where it is: as it runs now, or as Windows remembers it from before.
        static IEnumerable<string> Files(string name)
        {
            var exe = name + ".exe";
            foreach (var p in Process.GetProcessesByName(name)) using (p)
            {
                string at = null; var h = OpenProcess(0x1000 /* only its file name, which even protected games allow */, false, p.Id); if (h == IntPtr.Zero) continue;
                try { var b = new StringBuilder(1024); int n = 1024; if (QueryFullProcessImageName(h, 0, b, ref n)) at = b.ToString(); } finally { CloseHandle(h); }
                if (at != null) yield return at;
            }
            foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                var at = Ask(root, @"Software\Microsoft\Windows\CurrentVersion\App Paths\" + exe, k => new[] { k.GetValue("") as string }).FirstOrDefault(); if (!string.IsNullOrEmpty(at)) yield return at.Trim('"');
            }
            foreach (var v in Ask(Registry.CurrentUser, @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache", k => k.GetValueNames()))
            {
                int end = v.LastIndexOf(".exe.", StringComparison.OrdinalIgnoreCase); if (end < 0) continue; var at = v.Substring(0, end + 4); if (at.EndsWith("\\" + exe, StringComparison.OrdinalIgnoreCase)) yield return at;
            }
        }
        static string[] Ask(RegistryKey root, string path, Func<RegistryKey, string[]> what) { try { using (var k = root.OpenSubKey(path)) return k == null ? new string[0] : what(k); } catch (Exception e) when (e is SecurityException || e is UnauthorizedAccessException || e is IOException) { return new string[0]; } }

        static byte[] Read(string file)
        {
            const int S = 64; IntPtr icon; uint id; uint n = PrivateExtractIcons(file, 0, S, S, out icon, out id, 1, 0); if (n == 0 || n == uint.MaxValue || icon == IntPtr.Zero) return null;
            ICONINFO i; if (!GetIconInfo(icon, out i)) { DestroyIcon(icon); return null; }
            var dc = GetDC(IntPtr.Zero);
            try
            {
                var p = i.color == IntPtr.Zero ? null : Bits(dc, i.color, S); if (p == null) return null;
                // Old icons have no see-through pixels of their own, only a mask.
                bool solid = true; for (int k = 3; k < p.Length; k += 4) if (p[k] != 0) { solid = false; break; }
                if (solid) { var m = Bits(dc, i.mask, S); for (int k = 0; k < p.Length; k += 4) p[k + 3] = m != null && m[k] != 0 ? (byte)0 : (byte)255; }
                return ProgramIcons.Png(S, S, p);
            }
            finally { ReleaseDC(IntPtr.Zero, dc); if (i.color != IntPtr.Zero) DeleteObject(i.color); DeleteObject(i.mask); DestroyIcon(icon); }
        }
        static byte[] Bits(IntPtr dc, IntPtr bitmap, int s) { var h = new HEADER { size = 40, w = s, h = -s, planes = 1, bits = 32 }; var b = new byte[s * s * 4]; return GetDIBits(dc, bitmap, 0, (uint)s, b, ref h, 0) == s ? b : null; }
    }
}
