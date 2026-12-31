using System;
using System.Collections.Concurrent;
using System.Threading;

namespace GameChat
{
    // Plays one video or sound with what the system can already play. A thread of its own does the work, so a slow file never holds up the chat.
    public abstract class Player : IDisposable
    {
        readonly ConcurrentQueue<Action> work = new ConcurrentQueue<Action>(); readonly object gate = new object(); readonly ManualResetEventSlim gone = new ManualResetEventSlim(); volatile bool end; protected volatile bool paused, ended; volatile string trouble;
        double at, length; byte[] frame; int wide, high; bool fresh;

        protected abstract void Open(string file, bool video);
        protected abstract void Look();                 // tells Now, and sets ended
        protected abstract void Set(bool paused);
        protected abstract void Jump(double seconds);
        protected abstract void End();

        // Has to be called once, after making it.
        public Player Start(string file, bool video)
        {
            new Thread(() =>
            {
                try { Open(file, video); while (!end) { Action a; while (work.TryDequeue(out a)) a(); Look(); Thread.Sleep(paused || !video ? 30 : 8); } }
                catch (Exception e) { trouble = e is DllNotFoundException || e is EntryPointNotFoundException ? "This PC has nothing to play it with" : e.Message; }
                finally { try { End(); } catch (Exception) { } gone.Set(); }
            }) { IsBackground = true, Name = "player" }.Start(); return this;
        }

        protected void Now(double at, double length) { lock (gate) { this.at = double.IsFinite(at) ? Math.Max(0, at) : 0; this.length = double.IsFinite(length) && length > 0 ? length : 0; } }
        // Blue, green, red and nothing, four bytes for each dot.
        protected void Show(byte[] f, int w, int h) { lock (gate) { frame = f; wide = w; high = h; fresh = true; } }

        public double At { get { lock (gate) return at; } }
        public double Length { get { lock (gate) return length; } }   // 0 while it isn't known
        public bool Paused { get { return paused; } }
        public bool Ended { get { return ended; } }
        public string Trouble { get { return trouble; } }
        // The newest picture, once.
        public bool Take(out byte[] f, out int w, out int h) { lock (gate) { f = frame; w = wide; h = high; bool r = fresh; fresh = false; return r; } }

        public void Pause(bool on) { paused = on; work.Enqueue(() => { if (!on && ended) { ended = false; Jump(0); } Set(on); }); }
        public void Seek(double to) { work.Enqueue(() => { ended = false; Jump(Math.Max(0, to)); if (!paused) Set(false); }); }
        // Waits until the file is let go.
        public void Dispose() { end = true; gone.Wait(4000); }
    }
}
