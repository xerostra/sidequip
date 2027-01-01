using System;
using System.Collections.Generic;
using System.Linq;

namespace GameChat
{
    // A picture, or the still of a video. Url belongs to the chat service; only Fetch can turn it into bytes.
    public class Picture { public string Url, Name; public bool Video; public double W, H; public byte[] Data; public string Mime; }   // Data: known already, such as a snip

    // A video or a sound someone sent. Said is what they wrote with it.
    public class Clip
    {
        public string Url, Name = "", Said = "", Mime = ""; public bool Video; public double Length; public byte[] Data;   // Length in seconds, 0 when it isn't known
        static readonly string[] kinds = { "video/mp4", ".mp4", "video/quicktime", ".mov", "video/webm", ".webm", "video/x-matroska", ".mkv", "audio/ogg", ".ogg", "audio/opus", ".ogg", "audio/mpeg", ".mp3", "audio/mp3", ".mp3", "audio/mp4", ".m4a", "audio/x-m4a", ".m4a", "audio/aac", ".aac", "audio/wav", ".wav", "audio/x-wav", ".wav", "audio/wave", ".wav", "audio/flac", ".flac", "audio/x-flac", ".flac", "audio/webm", ".webm" };
        // Never the ending of the sent name, so nothing else can be passed off as a video.
        public string Ending { get { var m = (Mime ?? "").Split(';')[0].Trim().ToLowerInvariant(); int i = Array.IndexOf(kinds, m); return i >= 0 ? kinds[i + 1] : Video ? ".mp4" : ".ogg"; } }
    }

    public class Message
    {
        public volatile string Id;   // null until the server has it
        public string Name;          // null = a notice from the app
        public string From;          // the account that wrote it; unlike the name, nobody else can have it
        public string Text = "";
        public bool Own;             // written by you; names alone can be copied
        public bool Old;             // history from before the chat was opened
        public Picture Picture;
        public Clip Clip;            // Picture is then its still, if it has one
        public string Whisper;       // the other person, when only the two of you can see it
        public string Plan; public DateTime At;   // something to do together, and when (UTC)
        public Bundle Bundle;        // things from a gallery, to keep
    }

    // One picture or note out of someone's gallery. Open gets the picture when it is about to be sent.
    public class Post { public string Text = "", Tab = ""; public Picture Picture; public Func<Picture> Open; }

    // Things from one section of a gallery, shared with the room.
    public class Bundle
    {
        public const int Most = 100;   // at once
        public string Game = "", Section = ""; public List<Post> Posts = new List<Post>();   // no section: the general one
        public string Where { get { var tabs = Posts.Select(p => p.Tab).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(); return (Section == "" ? "the gallery" : Section) + (tabs.Length == 1 && tabs[0] != "" ? ", " + tabs[0] : ""); } }

        // One thing looks like any other message. Several are one message, with the first picture.
        public static void Tell(Message m, Bundle b)
        {
            m.Bundle = b; m.Text = b.Posts.Count == 1 ? b.Posts[0].Text : "Shared " + b.Posts.Count + " things from " + b.Where; m.Picture = b.Posts.Select(p => p.Picture).FirstOrDefault(p => p != null);
        }
    }

    // A chat service. Events may be raised from any thread.
    // Asked: you are invited, by From, and not in it yet.
    public class RoomInfo { public string Id, Name, From; public bool Open, Encrypted, Asked; public bool Usable { get { return !Asked && !Encrypted; } } }

    public interface ITransport
    {
        event Action<Message> Received;
        event Action Moved;               // to another room: what was said in the last one no longer belongs on the screen
        RoomInfo[] Rooms { get; }         // all you are in or invited to
        string Main { get; }              // the room for every program without one of its own
        void Follow(string room);         // be in this room now; null, or one you aren't in: the main one
        string RoomName { get; }          // null when it isn't known
        void Send(string text, Picture picture = null, DateTime? plan = null, string to = null);   // with a time, the text is what to do together; with a name, only that person gets it
        void Share(Bundle b);             // with the whole room; says itself when something went wrong
        string[] People { get; }          // who you can whisper to
        string[] Ignored { get; }         // who you never want to hear from
        string Ignore(string who, bool on);   // a name or an account; the account, or null when there is nobody like that
        string NameOf(string account);
        byte[] Fetch(Picture p, bool full);   // blocking; throws when it can't be loaded. Otherwise a smaller copy
        byte[] Fetch(Clip c);             // blocking; throws when it can't be loaded
        string Room { get; }              // null when not in one
        string Self { get; }              // your own display name
        string Hint { get; }              // shown in the empty text box
    }

    // Keeps the login safe using whatever the system offers (DPAPI, Keychain, Secret Service).
    public interface ISecretStore
    {
        string Load();             // null when nothing is saved
        void Save(string secret);  // null deletes it
    }

    // For tests: shows your own messages only, nothing leaves the PC.
    public class LocalEcho : ITransport
    {
        public event Action<Message> Received; public event Action Moved;
        static readonly RoomInfo[] rooms = { new RoomInfo { Id = "local", Name = "Friends" }, new RoomInfo { Id = "cave", Name = "Cave crew" } }; string room = "local";
        public RoomInfo[] Rooms { get { return rooms; } } public string Main { get { return "local"; } } public string RoomName { get { return room == "local" ? null : "Cave crew"; } }
        public void Follow(string to) { if (!rooms.Any(r => r.Id == to)) to = Main; if (to == room) return; room = to; if (Moved != null) Moved(); }
        public string[] People { get { return new[] { "Rin", "Rin Two", "Mika" }.Except(ignored).ToArray(); } }
        readonly List<string> ignored = new List<string>(); public string[] Ignored { get { return ignored.ToArray(); } } public string NameOf(string account) { return account; }
        public string Ignore(string who, bool on) { var id = (on ? People : Ignored).FirstOrDefault(n => string.Equals(n, who, StringComparison.OrdinalIgnoreCase)); if (id != null) if (on) ignored.Add(id); else ignored.Remove(id); return id; }
        public void Hear(Message m) { if (m.From == null) m.From = m.Name; if (!ignored.Contains(m.From) && Received != null) Received(m); }
        public void Send(string text, Picture picture = null, DateTime? plan = null, string to = null) { var m = new Message { Whisper = to, Id = Guid.NewGuid().ToString(), Name = "Me", Own = true, Text = Emoji.Expand(text), Picture = picture }; if (plan != null) Widget.Tell(m, m.Text, plan.Value); if (Received != null) Received(m); }
        public void Share(Bundle b) { foreach (var p in b.Posts) if (p.Open != null) p.Picture = p.Open(); var m = new Message { Id = Guid.NewGuid().ToString(), Name = "Me", Own = true }; Bundle.Tell(m, b); if (Received != null) Received(m); }
        public string Room { get { return room; } }
        public byte[] Fetch(Picture p, bool full) { if (p.Data != null) return p.Data; throw new Exception("no pictures here"); }
        public byte[] Fetch(Clip c) { if (c.Data != null) return c.Data; throw new Exception("nothing to play here"); }
        public string Self { get { return "Me"; } }
        public string Hint { get { return "Type a message"; } }
    }
}
