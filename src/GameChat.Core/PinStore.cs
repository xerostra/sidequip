using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace GameChat
{
    // Something one player keeps on their own screen. Nobody else sees it.
    public class Pin
    {
        public string Room = "", Game = "", File;
        public Message Message;
        public double X = 1, Y = 0, Scale = 1;   // place as a part of the free screen, like Spot
    }

    // Pins and their pictures, saved on this PC so they survive restarts and never depend on the server.
    public class PinStore
    {
        readonly string folder; readonly List<Pin> all = new List<Pin>(); readonly object gate = new object();
        string Index { get { return Path.Combine(folder, "pins.json"); } }

        public PinStore(string folder)
        {
            this.folder = folder;
            if (!File.Exists(Index)) return;
            var j = MiniJson.Read(File.ReadAllText(Index)); object list; j.TryGetValue("pins", out list);
            foreach (var p in (list as object[] ?? new object[0]).OfType<Json>())
            {
                var pin = new Pin { Room = Str(p, "room") ?? "", Game = Str(p, "game") ?? "", X = Part(p, "x"), Y = Part(p, "y"), Scale = Math.Max(.3, Math.Min(6, Num(p, "scale"))), Message = new Message { Name = Str(p, "name"), Text = Str(p, "text") ?? "", Old = true } };
                var file = Str(p, "file"); if (file != null) pin.File = Path.GetFileName(file);
                if (Str(p, "url") != null || file != null) pin.Message.Picture = new Picture { Url = Str(p, "url"), Name = Str(p, "picture") ?? "", W = Num(p, "w"), H = Num(p, "h") };
                all.Add(pin);
            }
        }

        static string Str(Json j, string k) { object v; return j.TryGetValue(k, out v) ? v as string : null; }
        static double Num(Json j, string k) { object v; return !j.TryGetValue(k, out v) ? 0 : v is int ? (int)v : v is double ? (double)v : 0; }
        static double Part(Json j, string k) { return Math.Max(0, Math.Min(1, Num(j, k))); }

        public Pin[] For(string room, string game) { lock (gate) return all.Where(p => p.Room == (room ?? "") && string.Equals(p.Game, game, StringComparison.OrdinalIgnoreCase)).ToArray(); }
        public void Add(Pin p) { lock (gate) all.Add(p); Save(); }
        public void Remove(Pin p) { lock (gate) all.Remove(p); if (p.File != null) File.Delete(Path.Combine(folder, p.File)); Save(); }

        // The saved picture, or null when it still has to be downloaded.
        public byte[] Picture(Pin p) { var f = p.File == null ? null : Path.Combine(folder, p.File); return f != null && File.Exists(f) ? File.ReadAllBytes(f) : null; }

        public void Keep(Pin p, byte[] picture)
        {
            lock (gate) if (!all.Contains(p)) return;   // removed while it was loading
            Directory.CreateDirectory(folder); var name = Guid.NewGuid().ToString("N") + ".img"; File.WriteAllBytes(Path.Combine(folder, name), picture); p.File = name; Save();
        }

        public void Save()
        {
            lock (gate)
            {
                Directory.CreateDirectory(folder);
                var list = all.Select(p => { var j = new Json { { "room", p.Room }, { "game", p.Game }, { "x", p.X }, { "y", p.Y }, { "scale", p.Scale }, { "name", p.Message.Name }, { "text", p.Message.Text }, { "file", p.File } }; var c = p.Message.Picture; if (c != null) { j["url"] = c.Url; j["picture"] = c.Name; j["w"] = c.W; j["h"] = c.H; } return j; }).ToArray();
                File.WriteAllText(Index + ".new", MiniJson.Write(new Json { { "pins", list } })); File.Move(Index + ".new", Index, true);
            }
        }
    }
}
