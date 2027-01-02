using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

#pragma warning disable CA1416   // this folder only runs on Windows
namespace GameChat.Windows
{
    // Windows' own volume mixer, the same sliders as in its sound settings. Games are only known by their process name.
    internal static class Mixer
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceEnumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDevices { void EnumAudioEndpoints(int flow, int state, out IDeviceList list); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice d); }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDeviceList { void GetCount(out int n); void Item(int i, out IDevice d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDevice { void Activate(ref Guid what, int context, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IManager { void a(); void b(); void GetSessionEnumerator(out ISessions s); }
        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ISessions { void GetCount(out int n); void GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s); }
        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ISession { void GetState(out int s); void b(); void c(); void d(); void e(); void f(); void g(); void h(); void i(); void j(); void k(); [PreserveSig] int GetProcessId(out uint pid); [PreserveSig] int IsSystemSoundsSession(); }
        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ILevel { void SetMasterVolume(float v, ref Guid who); void GetMasterVolume(out float v); void SetMute(int on, ref Guid who); void GetMute(out int on); }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IMaster { void a(); void b(); void c(); void d(); void SetMasterVolumeLevelScalar(float v, ref Guid who); void f(); void GetMasterVolumeLevelScalar(out float v); void h(); void i(); void j(); void k(); void SetMute(int on, ref Guid who); void GetMute(out int on); }
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int rights, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr p, int flags, StringBuilder s, ref int n);

        static T Open<T>(IDevice d) { var id = typeof(T).GUID; object o; d.Activate(ref id, 23, IntPtr.Zero, out o); return (T)o; }
        static void Free(object o) { if (o != null) Marshal.ReleaseComObject(o); }

        static bool Master(Action<IMaster> use, int flow = 0, int role = 0)
        {
            var all = (IDevices)new DeviceEnumerator(); IDevice d = null; IMaster m = null; try { if (all.GetDefaultAudioEndpoint(flow, role, out d) != 0) return false; m = Open<IMaster>(d); use(m); return true; } finally { Free(m); Free(d); Free(all); }
        }

        // Every program that can make sound, on every output: voice chat is often on a headset of its own.
        static void Each(Action<string, uint, bool, ILevel> use)
        {
            var all = (IDevices)new DeviceEnumerator(); IDeviceList list = null;
            try
            {
                all.EnumAudioEndpoints(0, 1, out list); int n; list.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    IDevice d = null; IManager m = null; ISessions s = null;
                    try
                    {
                        list.Item(i, out d); m = Open<IManager>(d); m.GetSessionEnumerator(out s); int k; s.GetCount(out k);
                        for (int j = 0; j < k; j++)
                        {
                            object o = null;
                            try { s.GetSession(j, out o); var c = (ISession)o; int state; uint pid; c.GetState(out state); if (state == 2 || c.IsSystemSoundsSession() == 0 || c.GetProcessId(out pid) < 0 || pid == 0) continue; string name; using (var p = Process.GetProcessById((int)pid)) name = p.ProcessName; use(name, pid, state == 1, (ILevel)o); }
                            catch (Exception e) when (e is COMException || e is ArgumentException || e is InvalidOperationException) { }   // it just ended
                            finally { Free(o); }
                        }
                    }
                    catch (COMException) { }   // unplugged
                    finally { Free(s); Free(m); Free(d); }
                }
            }
            finally { Free(list); Free(all); }
        }

        internal static T Speakers<T>() where T : class { var all = (IDevices)new DeviceEnumerator(); IDevice d = null; try { return all.GetDefaultAudioEndpoint(0, 0, out d) != 0 ? null : Open<T>(d); } finally { Free(d); Free(all); } }

        // The one that makes the sound of a player with this name, if possible one that plays right now. 0 when there is none.
        internal static uint ProcessOf(string player)
        {
            uint found = 0; bool live = false; try { Each((name, pid, playing, l) => { if (name.Length > 2 && player.Contains(name, StringComparison.OrdinalIgnoreCase) && (found == 0 || playing && !live)) { found = pid; live = playing; } }); } catch (COMException) { } return found;
        }

        // First everything together (""), then the game, then whatever is playing.
        public static Sound[] List(string game)
        {
            Sound all = null; try { Master(m => { float v; int on; m.GetMasterVolumeLevelScalar(out v); m.GetMute(out on); all = new Sound { Id = "", Name = "Everything", Level = v, Muted = on != 0, Playing = true }; }); } catch (COMException) { }
            if (all == null) return new Sound[0]; var found = new Dictionary<string, Sound>(StringComparer.OrdinalIgnoreCase);
            try
            {
                Each((name, pid, playing, l) =>
                {
                    Sound s; if (!found.TryGetValue(name, out s)) { float v; int on; l.GetMasterVolume(out v); l.GetMute(out on); bool own = string.Equals(name, game, StringComparison.OrdinalIgnoreCase); found[name] = s = new Sound { Id = name, Name = own ? "This game" : Title(name, pid), Level = v, Muted = on != 0, Game = own }; }
                    s.Playing |= playing;
                });
            }
            catch (COMException) { }
            return new[] { all }.Concat(found.Values.OrderBy(s => !s.Game).ThenBy(s => !s.Playing).ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)).ToArray();
        }

        public static void Set(string id, double level, bool muted)
        {
            var who = Guid.Empty; float v = (float)Math.Max(0, Math.Min(1, level)); int on = muted ? 1 : 0;
            if (id == "") Master(m => { m.SetMasterVolumeLevelScalar(v, ref who); m.SetMute(on, ref who); });
            else Each((name, pid, playing, l) => { if (!string.Equals(name, id, StringComparison.OrdinalIgnoreCase)) return; l.SetMasterVolume(v, ref who); l.SetMute(on, ref who); });
        }

        // Windows can have one microphone for calls and another for the rest. It only counts as muted when both are. Null without one.
        public static bool? Mic() { bool any = false, live = false; foreach (var role in new[] { 0, 2 }) any |= Master(m => { int on; m.GetMute(out on); live |= on == 0; }, 1, role); return any ? !live : (bool?)null; }
        public static void SetMic(bool muted) { var who = Guid.Empty; foreach (var role in new[] { 0, 2 }) Master(m => m.SetMute(muted ? 1 : 0, ref who), 1, role); }

        // "Spotify" instead of a file name, where the program says so.
        static readonly Dictionary<string, string> titles = new Dictionary<string, string>();
        static string Title(string name, uint pid)
        {
            lock (titles)
            {
                string t; if (titles.TryGetValue(name, out t)) return t; t = name;
                var h = OpenProcess(0x1000 /* only its file name */, false, pid);
                if (h != IntPtr.Zero) try { var b = new StringBuilder(1024); int n = 1024; if (QueryFullProcessImageName(h, 0, b, ref n)) { var d = FileVersionInfo.GetVersionInfo(b.ToString()).FileDescription; if (!string.IsNullOrWhiteSpace(d)) t = d.Trim(); } } catch (IOException) { } finally { CloseHandle(h); }
                return titles[name] = t.Length > 40 ? t.Substring(0, 40) : t;
            }
        }
    }
}
