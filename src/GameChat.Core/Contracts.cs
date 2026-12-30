using System;
using System.Collections.Generic;

namespace GameChat
{
    // A picture, or the still of a video. Url belongs to the chat service; only Fetch can turn it into bytes.
    public class Picture { public string Url, Name; public bool Video; public double W, H; }

    public class Message
    {
        public volatile string Id;   // null until the server has it
        public string Name;          // null = a notice from the app
        public string Text = "";
        public bool Old;             // history from before the chat was opened
        public Picture Picture;
    }

    // A chat service. Events may be raised from any thread.
    public interface ITransport
    {
        event Action<Message> Received;
        event Action<Message[]> Pinned;   // everything pinned now, newest last
        void Send(string text);
        void TogglePin(Message m);        // blocking; throws with a readable reason
        byte[] Fetch(Picture p);          // blocking; throws when it can't be loaded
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
        readonly List<Message> pins = new List<Message>();
        public event Action<Message> Received;
        public event Action<Message[]> Pinned;
        public void Send(string text) { if (Received != null) Received(new Message { Id = Guid.NewGuid().ToString(), Name = "Me", Text = Emoji.Expand(text) }); }
        public void TogglePin(Message m) { if (!pins.Remove(m)) pins.Add(m); if (Pinned != null) Pinned(pins.ToArray()); }
        public byte[] Fetch(Picture p) { throw new Exception("no pictures here"); }
        public string Self { get { return "Me"; } }
        public string Hint { get { return "Type a message"; } }
    }
}
