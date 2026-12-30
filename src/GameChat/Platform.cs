using System;
using Avalonia;
using Avalonia.Controls;

namespace GameChat
{
    public class GameWindow { public IntPtr Handle; public string Name; public PixelRect Screen; public bool Fullscreen, Exclusive; }

    // Everything that differs between Windows, Linux and macOS. Events may come from any thread.
    public interface IPlatform
    {
        ISecretStore Secrets(string folder);
        bool ReducedMotion { get; }
        GameWindow Front();

        event Action KeyPressed;
        bool ClaimKey(string key);
        void ReleaseKey();
        string KeyLabel(string key);

        // Typing while the game stays the active window.
        event Action<string> Typed;
        event Action<EditKey, bool, bool> Edited;   // key, shift, ctrl
        event Action<bool> Finishing;               // Enter (true), or Esc or the chat key (false), went down
        event Action Finished;                      // and up again: safe to close
        bool StartCatching(string key, GameWindow game);
        void StopCatching();

        void ShowShield(PixelRect screen, bool hideCursor);   // keeps clicks away from the game
        void HideShield();
        void Dress(Window overlay, bool interactive);         // click-through unless interactive
        void Raise(Window overlay);
        void Focus(IntPtr window);
        bool Bring(string game);                              // its window to the front, if it is running
    }
}
