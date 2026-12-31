using System;
using System.Collections.Generic;
using System.Linq;

namespace GameChat
{
    // A picture, or the still of a video. Url belongs to the chat service; only Fetch can turn it into bytes.
    public class Picture { public string Url, Name; public bool Video; public double W, H; public byte[] Data; public string Mime; }   // Data: known already, such as a snip

    public class Message
    {
        public volatile string Id;   // null until the server has it
        public string Name;          // null = a notice from the app
        public string From;          // the account that wrote it; unlike the name, nobody else can have it
        public string Text = "";
        public bool Own;             // written by you; names alone can be copied
        public bool Old;             // history from before the chat was opened
        public Picture Picture;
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
    public interface ITransport
    {
        event Action<Message> Received;
        void Send(string text, Picture picture = null, DateTime? plan = null, string to = null);   // with a time, the text is what to do together; with a name, only that person gets it
        void Share(Bundle b);             // with the whole room; says itself when something went wrong
        string[] People { get; }          // who you can whisper to
        string[] Ignored { get; }         // who you never want to hear from
        string Ignore(string who, bool on);   // a name or an account; the account, or null when there is nobody like that
        string NameOf(string account);
        byte[] Fetch(Picture p, bool full);   // blocking; throws when it can't be loaded. Otherwise a smaller copy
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
        public event Action<Message> Received;
        public string[] People { get { return new[] { "Rin", "Rin Two", "Mika" }.Except(ignored).ToArray(); } }
        readonly List<string> ignored = new List<string>(); public string[] Ignored { get { return ignored.ToArray(); } } public string NameOf(string account) { return account; }
        public string Ignore(string who, bool on) { var id = (on ? People : Ignored).FirstOrDefault(n => string.Equals(n, who, StringComparison.OrdinalIgnoreCase)); if (id != null) if (on) ignored.Add(id); else ignored.Remove(id); return id; }
        public void Hear(Message m) { if (m.From == null) m.From = m.Name; if (!ignored.Contains(m.From) && Received != null) Received(m); }
        public void Send(string text, Picture picture = null, DateTime? plan = null, string to = null) { var m = new Message { Whisper = to, Id = Guid.NewGuid().ToString(), Name = "Me", Own = true, Text = Emoji.Expand(text), Picture = picture }; if (plan != null) Widget.Tell(m, m.Text, plan.Value); if (Received != null) Received(m); }
        public void Share(Bundle b) { foreach (var p in b.Posts) if (p.Open != null) p.Picture = p.Open(); var m = new Message { Id = Guid.NewGuid().ToString(), Name = "Me", Own = true }; Bundle.Tell(m, b); if (Received != null) Received(m); }
        public string Room { get { return "local"; } }
        public byte[] Fetch(Picture p, bool full) { if (p.Data != null) return p.Data; throw new Exception("no pictures here"); }
        public string Self { get { return "Me"; } }
        public string Hint { get { return "Type a message"; } }
    }
}
