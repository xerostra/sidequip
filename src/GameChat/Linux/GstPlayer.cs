using System;
using System.Runtime.InteropServices;

namespace GameChat.Linux
{
    // GStreamer, which GNOME and KDE desktops come with.
    internal unsafe class GstPlayer : Player
    {
        const string G = "libgstreamer-1.0.so.0", App = "libgstapp-1.0.so.0", O = "libgobject-2.0.so.0";
        [DllImport(G)] static extern int gst_init_check(IntPtr argc, IntPtr argv, IntPtr error);
        [DllImport(G)] static extern IntPtr gst_element_factory_make(string kind, string name);
        [DllImport(G)] static extern IntPtr gst_parse_bin_from_description(string what, int ghost, IntPtr error);
        [DllImport(G)] static extern IntPtr gst_bin_get_by_name(IntPtr bin, string name);
        [DllImport(G)] static extern IntPtr gst_filename_to_uri(string file, IntPtr error);
        [DllImport(G)] static extern int gst_element_set_state(IntPtr e, int state);
        [DllImport(G)] static extern int gst_element_query_position(IntPtr e, int format, out long at);
        [DllImport(G)] static extern int gst_element_query_duration(IntPtr e, int format, out long length);
        [DllImport(G)] static extern int gst_element_seek_simple(IntPtr e, int format, int how, long to);
        [DllImport(G)] static extern IntPtr gst_event_new_step(int format, ulong many, double rate, int flush, int within);
        [DllImport(G)] static extern int gst_element_send_event(IntPtr e, IntPtr what);
        [DllImport(G)] static extern IntPtr gst_element_get_bus(IntPtr e);
        [DllImport(G)] static extern IntPtr gst_bus_pop_filtered(IntPtr bus, int kinds);
        [DllImport(G)] static extern void gst_mini_object_unref(IntPtr o);
        [DllImport(G)] static extern void gst_object_unref(IntPtr o);
        [DllImport(G)] static extern IntPtr gst_sample_get_caps(IntPtr s);
        [DllImport(G)] static extern IntPtr gst_sample_get_buffer(IntPtr s);
        [DllImport(G)] static extern IntPtr gst_caps_get_structure(IntPtr c, uint i);
        [DllImport(G)] static extern int gst_structure_get_int(IntPtr s, string name, out int value);
        [DllImport(G)] static extern UIntPtr gst_buffer_extract(IntPtr b, UIntPtr from, byte* to, UIntPtr size);
        [DllImport(App)] static extern IntPtr gst_app_sink_try_pull_sample(IntPtr sink, ulong wait);
        [DllImport(App)] static extern IntPtr gst_app_sink_try_pull_preroll(IntPtr sink, ulong wait);
        [DllImport(O)] static extern void g_object_set_property(IntPtr o, string name, ref Value v);
        [DllImport(O)] static extern IntPtr g_value_init(ref Value v, IntPtr type);
        [DllImport(O)] static extern void g_value_set_object(ref Value v, IntPtr o);
        [DllImport(O)] static extern void g_value_set_string(ref Value v, IntPtr s);
        [DllImport("libglib-2.0.so.0")] static extern void g_free(IntPtr p);
        [StructLayout(LayoutKind.Sequential)] struct Value { public IntPtr Type; public long A, B; }
        const int Time = 3; const long Second = 1000000000;

        IntPtr play, bus, sink; bool shown, stale; long last; DateTime since = DateTime.UtcNow;

        void Put(string name, IntPtr v, bool text) { var x = new Value(); g_value_init(ref x, (IntPtr)((text ? 16 : 20) << 2)); if (text) g_value_set_string(ref x, v); else g_value_set_object(ref x, v); g_object_set_property(play, name, ref x); }

        protected override void Open(string file, bool video)
        {
            if (gst_init_check(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) == 0 || (play = gst_element_factory_make("playbin", null)) == IntPtr.Zero) throw new Exception("This PC has nothing to play it with");
            bus = gst_element_get_bus(play); var uri = gst_filename_to_uri(file, IntPtr.Zero); Put("uri", uri, true); g_free(uri);
            // Phones record sideways and only note down which way is up.
            var way = gst_element_factory_make("videoflip", null); if (way != IntPtr.Zero) gst_object_unref(way);
            var pictures = gst_parse_bin_from_description(video ? (way != IntPtr.Zero ? "videoflip video-direction=auto ! " : "") + "videoconvert ! videoscale ! appsink name=out max-buffers=2 drop=true caps=video/x-raw,format=BGRA,pixel-aspect-ratio=1/1,width=[1,1280],height=[1,1280]" : "fakesink sync=true", 1, IntPtr.Zero);
            if (pictures == IntPtr.Zero) throw new Exception("This PC has nothing to play it with"); if (video) sink = gst_bin_get_by_name(pictures, "out"); Put("video-sink", pictures, false); gst_element_set_state(play, 4);
        }

        protected override void Look()
        {
            var m = gst_bus_pop_filtered(bus, 2); if (m != IntPtr.Zero) { gst_mini_object_unref(m); throw new Exception("This PC can't play this kind of file"); }
            m = gst_bus_pop_filtered(bus, 1); if (m != IntPtr.Zero) { gst_mini_object_unref(m); ended = true; }
            long at, length; if (gst_element_query_position(play, Time, out at) == 0) at = 0; if (gst_element_query_duration(play, Time, out length) == 0) length = 0; if (at != last || paused) { last = at; since = DateTime.UtcNow; } else if (length > 0 && at > length - Second / 5 && DateTime.UtcNow - since > TimeSpan.FromSeconds(.4)) ended = true;   // some sound outputs never say that they are done
            Now(ended && length > 0 ? (double)length / Second : (double)at / Second, (double)length / Second);
            if (sink == IntPtr.Zero) return; var s = gst_app_sink_try_pull_sample(sink, 0); if (s == IntPtr.Zero && (paused || !shown) /* after moving a paused one, the new picture takes a moment */) s = gst_app_sink_try_pull_preroll(sink, 0); if (s == IntPtr.Zero) return;
            if (stale) { stale = false; if (paused) { gst_mini_object_unref(s); gst_element_send_event(sink, gst_event_new_step(4, 2, 1, 1, 0)); return; } }   // after a jump, some decoders first hand out a picture from before it
            int w, h; var c = gst_caps_get_structure(gst_sample_get_caps(s), 0); if (gst_structure_get_int(c, "width", out w) != 0 && gst_structure_get_int(c, "height", out h) != 0 && w > 0 && h > 0 && w <= 1280 && h <= 1280) { var f = new byte[w * h * 4]; fixed (byte* p = f) gst_buffer_extract(gst_sample_get_buffer(s), UIntPtr.Zero, p, (UIntPtr)f.Length); shown = true; Show(f, w, h); }
            gst_mini_object_unref(s);
        }
        protected override void Set(bool on) { gst_element_set_state(play, on ? 3 : 4); }
        protected override void Jump(double to) { gst_element_seek_simple(play, Time, 1 | 4 /* right away, to the nearest whole picture */, (long)(to * Second)); shown = false; stale = true; }
        protected override void End() { if (sink != IntPtr.Zero) gst_object_unref(sink); if (bus != IntPtr.Zero) gst_object_unref(bus); if (play != IntPtr.Zero) { gst_element_set_state(play, 1); gst_object_unref(play); } sink = bus = play = IntPtr.Zero; }
    }
}
