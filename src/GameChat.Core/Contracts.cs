using System;
using System.Collections.Generic;

namespace GameChat
{
    // A picture, or the still of a video. Url belongs to the chat service; only Fetch can turn it into bytes.
    public class Picture { public string Url, Name; public bool Video; public double W, H; public byte[] Data; public string Mime; }   // Data: known already, such as a snip

    public class Message
    {
        public volatile string Id;   // null until the server has it
        public string Name;          // null = a notice from the app
        public string Text = "";
        public bool Own;             // written by you; names alone can be copied
        public bool Old;             // history from before the chat was opened
        public Picture Picture;
        public string Whisper;       // the other person, when only the two of you can see it
        public string Plan; public DateTime At;   // something to do together, and when (UTC)
    }

    // A chat service. Events may be raised from any thread.
    public interface ITransport
    {
        event Action<Message> Received;
        void Send(string text, Picture picture = null, DateTime? plan = null, string to = null);   // with a time, the text is what to do together; with a name, only that person gets it
        string[] People { get; }          // who you can whisper to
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
        public string[] People { get { return new[] { "Rin", "Rin Two", "Mika" }; } }
        public void Hear(Message m) { if (Received != null) Received(m); }
        public void Send(string text, Picture picture = null, DateTime? plan = null, string to = null) { var m = new Message { Whisper = to, Id = Guid.NewGuid().ToString(), Name = "Me", Own = true, Text = Emoji.Expand(text), Picture = picture }; if (plan != null) Widget.Tell(m, m.Text, plan.Value); if (Received != null) Received(m); }
        public string Room { get { return "local"; } }
        public byte[] Fetch(Picture p, bool full) { if (p.Data != null) return p.Data; throw new Exception("no pictures here"); }
        public string Self { get { return "Me"; } }
        public string Hint { get { return "Type a message"; } }
    }
}
