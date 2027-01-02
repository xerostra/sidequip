using System;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;

namespace GameChat
{
    public class GameWindow { public bool Passing; /* only on the way to another program, such as the taskbar or Alt+Tab */ public IntPtr Handle; public string Name, Title; public PixelRect Screen; public bool Fullscreen, Exclusive; }

    // One slider of the system's volume mixer. Id "" is everything together.
    public class Sound { public string Id, Name; public double Level; public bool Muted, Game, Playing; }

    // How busy the PC is, from 0 to 1, and memory in GB. Null when it isn't known.
    public class Load { public double? Processor, Graphics, Frames; public double Memory, MemoryAll; public bool FramesRefused, NoFrames; }

    public class Song
    {
        public string Id, Player = "", Title = "", Artist = ""; public bool Playing;
        // In seconds: how long it is, 0 when the player doesn't say, and how far it was at that moment.
        public double Length, Was, Rate = 1; public DateTime Seen = DateTime.UtcNow;
        public double At(DateTime now) { return Math.Max(0, Math.Min(Length, Was + (Playing ? Math.Max(0, (now - Seen).TotalSeconds) * Rate : 0))); }
        // Some players only tell whole seconds. A little off isn't a jump, so the bar keeps going smoothly.
        public void Follow(Song old, DateTime now) { if (old != null && old.Id == Id && old.Title == Title && old.Artist == Artist && old.Length == Length && old.Playing && Playing && old.Rate == Rate && Math.Abs(old.At(now) - At(now)) < 1.5) { Was = old.Was; Seen = old.Seen; } }
        static readonly string[] known = { "spotify", "Spotify", "chrome", "Chrome", "msedge", "Edge", "microsoftedge", "Edge", "firefox", "Firefox", "308046B0AF4A39CB", "Firefox", "brave", "Brave", "opera", "Opera", "vivaldi", "Vivaldi", "zunemusic", "Media Player", "applemusic", "Apple Music", "vlc", "VLC", "tidal", "TIDAL", "deezer", "Deezer", "foobar2000", "foobar2000", "musicbee", "MusicBee" };
        // Systems only know a technical name, such as "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify".
        public static string Named(string id)
        {
            for (int i = 0; i < known.Length; i += 2) if (id.Contains(known[i], StringComparison.OrdinalIgnoreCase)) return known[i + 1];
            var n = Regex.Replace(id, @"#\d+$", ""); n = n.Substring(n.LastIndexOfAny(new[] { '!', '\\' }) + 1); n = Regex.Replace(n, @"\.exe$", "", RegexOptions.IgnoreCase); n = Regex.Replace(n, @"[\p{Cc}\p{Cf}]+", " ").Trim(); if (n.Contains('.') && !n.Contains(' ')) n = n.Substring(n.LastIndexOf('.') + 1); return n == "" || Regex.IsMatch(n, "^[0-9A-F]{12,}$") ? "Player" : n.Length > 24 ? n.Substring(0, 24) : n;
        }

        // The one you picked while it is open, otherwise one that is playing, otherwise the first.
        public static Song Pick(Song[] all, string picked) { return System.Linq.Enumerable.FirstOrDefault(all, s => s.Id == picked) ?? System.Linq.Enumerable.FirstOrDefault(all, s => s.Playing) ?? System.Linq.Enumerable.FirstOrDefault(all); }
    }

    // Everything that differs between Windows, Linux and macOS. Events may come from any thread.
    public interface IPlatform
    {
        ISecretStore Secrets(string folder);
        bool ReducedMotion { get; }
        string Warning { get; }                                // something about this desktop that spoils the chat, or null
        GameWindow Front();

        event Action KeyPressed, SnipPressed, GalleryPressed, QuickPressed;   // the chat key, with Ctrl, with Shift, and with Alt
        bool ClaimKey(string key);
        void ReleaseKey();
        string KeyLabel(string key);

        // Keys that work widgets while playing. Returns the ones another program already has.
        event Action<string> WidgetKey;
        string[] ClaimKeys(string[] keys);
        // The next key pressed while catching, for choosing one: null for Esc, "" when it can't be used.
        event Action<string> KeyAsked;
        void AskKey(bool on);

        // Typing while the game stays the active window.
        event Action<string> Typed;
        event Action<EditKey, bool, bool> Edited;   // key, shift, ctrl
        event Action<bool> Finishing;               // Enter (true), or Esc or the chat key (false), went down
        event Action Finished;                      // and up again: safe to close
        bool StartCatching(string key, GameWindow game);
        void StopCatching();
        void HoldKeys(bool on);                     // Enter and Esc come through Edited instead of finishing

        // The mouse, while the real pointer stays put. Distances in pixels.
        PixelPoint MouseAt(out bool showing);  // the real pointer, and whether the game shows it
        event Action<int, int> MouseMoved;
        event Action<int, bool> MouseButton;   // 0 left, 1 right; down
        event Action<int> MouseWheel;
        bool StartMouse(IntPtr front);
        void StopMouse();
        bool HidePointer();                                    // the real one, over every program; false when it can't
        void ShowPointer(PixelPoint? at);                      // shows it again, there

        Sound[] Sounds(string game);                           // blocking, a few milliseconds; empty without a sound device
        void SetSound(string id, double level, bool muted);    // blocking
        bool? Mic();                                           // blocking; whether it is muted, null without one
        void SetMic(bool muted);                               // blocking
        bool Media(string what, string player);                // blocking; playpause, next or previous. False when that player doesn't
        Song[] Songs();                                        // blocking; one for each open player
        bool Hears { get; }                                     // whether it can listen along with a player
        Hearing Hear(string player);                           // blocking; null when it can't right now
        Load Load(IntPtr window);                              // blocking; frames are those of this window
        Player Play(string file, bool video);                  // starts by itself
        void Chime();
        void Recycle(string file);                             // to the recycle bin
        Shot Capture(PixelRect area, IntPtr[] without);        // blocking; leaves our own windows out
        string ReadText(Shot s);                               // blocking; the words in a picture, null without a reader
        void ShowShield(PixelRect screen, bool hideCursor);   // keeps clicks away from the game
        void HideShield();
        void Ready(Window overlay);                           // before it shows for the first time
        void Dress(Window overlay, bool interactive);         // click-through unless interactive
        void Raise(Window overlay);
        void Under(Window overlay, Window ours);              // right behind one of our ordinary windows, until it is raised again
        bool Showing(IntPtr window);                           // it still exists and isn't minimized
        bool Switching { get; }                                // in the middle of an Alt+Tab
        void Focus(IntPtr window);
        bool Bring(string game);                              // its window to the front, if it is running
        byte[] Icon(string game);                             // blocking; its icon as a PNG, null when it can't be found
    }
}
