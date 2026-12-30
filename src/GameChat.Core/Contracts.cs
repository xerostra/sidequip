using System;

namespace GameChat
{
    // A chat service. Received may be raised from any thread.
    public interface ITransport
    {
        event Action<string, string, bool> Received;   // name (null = notice from the app), text, is old history
        void Send(string text);
        string Self { get; }   // your own display name
        string Hint { get; }   // shown in the empty text box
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
        public event Action<string, string, bool> Received;
        public void Send(string text) { if (Received != null) Received("Me", Emoji.Expand(text), false); }
        public string Self { get { return "Me"; } }
        public string Hint { get { return "Type a message"; } }
    }
}
