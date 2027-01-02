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
        public string Game = "", File;
        public Message Message;
        public string Kind;   // null for a message, otherwise one of Widget.Kinds
        public int At = -1;       // a clock's reminder or a reset, in minutes since midnight
        public bool Plain;        // a clock without how long you have been playing
        public int Day = -1; public bool Utc;   // a reset on one day of the week, and in world time
        public bool Hide;         // only there while the chat is open
        public double Fade = 1;   // how solid all of it is
        public double Back = 1;   // and how solid the background behind it: 0 is none
        public string Form = "box"; public bool Hollow; public double Thick = 4, Turn, Wide = 120, Tall = 90;   // a shape, its color is Ink
        public string Up, Down;   // keys that work it while playing: count up and down, or start and pause
        public string Visual;   // what moves along with the music: null = bars, "wave" or "off"
        public string Paper, Ink;   // a note's own colors, or null for the usual ones
        public int Count, Goal; public double Length, Before; public DateTime? Started; public readonly List<Item> Items = new List<Item>(); public readonly List<Part> Parts = new List<Part>();
        public double X = 1, Y = 0, Scale = 1;   // place as a part of the free screen, like Spot
        public int Layer;         // what lies over what: higher is in front
        // Shapes and pictures of your own lie under the rest, unless you choose otherwise.
        public bool Below { get { return Kind == "shape" || Kind == null && Message.Name == null; } }
        public bool Locked;       // can't be moved or resized by accident
        public string Twin;       // shared with its copies in other layouts
        public string Group; public double GroupX, GroupY, GroupW, GroupH, InX, InY;   // who it moves together with: where the whole group is, how big, and where in it this one is

        // As it was before changes that may be undone.
        public Pin Copy() { return new Pin { Message = new Message() }.Set(this); }
        public Pin Set(Pin o)
        {
            Game = o.Game; File = o.File; Kind = o.Kind; At = o.At; Plain = o.Plain; Day = o.Day; Utc = o.Utc; Count = o.Count; Goal = o.Goal; Length = o.Length; Before = o.Before; Started = o.Started; Paper = o.Paper; Ink = o.Ink; Form = o.Form; Hollow = o.Hollow; Thick = o.Thick; Turn = o.Turn; Message.Text = o.Message.Text;
            Items.Clear(); foreach (var i in o.Items) Items.Add(new Item { Text = i.Text, Done = i.Done }); Parts.Clear(); foreach (var x in o.Parts) Parts.Add(x.Copy()); return Look(o);
        }
        public Pin Look(Pin o) { Visual = o.Visual; X = o.X; Y = o.Y; Scale = o.Scale; Layer = o.Layer; Locked = o.Locked; Group = o.Group; GroupX = o.GroupX; GroupY = o.GroupY; GroupW = o.GroupW; GroupH = o.GroupH; InX = o.InX; InY = o.InY; Fade = o.Fade; Back = o.Back; Wide = o.Wide; Tall = o.Tall; Hide = o.Hide; Up = o.Up; Down = o.Down; foreach (var x in Parts) { var was = o.Parts.FirstOrDefault(y => y.Id == x.Id); if (was != null) x.Key = was.Key; } return this; }
        public IEnumerable<string> Keys { get { return new[] { Up, Down }.Concat(Parts.Select(x => x.Key)).Where(k => k != null); } }
        public void Lose(string key) { if (Up == key) Up = null; if (Down == key) Down = null; foreach (var x in Parts) if (x.Key == key) x.Key = null; }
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
            var j = MiniJson.Read(File.ReadAllText(Index)); object list;
            if (!j.ContainsKey("pins")) { File.Copy(Index, Index + ".damaged-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true); return; }   // never lose it by saving over it
             j.TryGetValue("pins", out list);
            foreach (var p in (list as object[] ?? new object[0]).OfType<Json>())
            {
                var pin = new Pin { Game = Str(p, "game") ?? "", X = Part(p, "x"), Y = Part(p, "y"), Scale = Math.Max(.3, Math.Min(6, Num(p, "scale"))), Message = new Message { Name = Str(p, "name"), Text = Str(p, "text") ?? "", Old = true } };
                var file = Str(p, "file"); if (file != null) pin.File = Path.GetFileName(file);
                if (Str(p, "url") != null || file != null) pin.Message.Picture = new Picture { Url = Str(p, "url"), Name = Str(p, "picture") ?? "", W = Num(p, "w"), H = Num(p, "h") };
                if (p.ContainsKey("fade")) pin.Fade = Math.Max(.15, Math.Min(1, Num(p, "fade")));
                if (p.ContainsKey("back")) pin.Back = Part(p, "back");
                pin.Layer = (int)Math.Max(-1e6, Math.Min(1e6, Num(p, "layer"))); object locked; pin.Locked = p.TryGetValue("locked", out locked) && locked is bool && (bool)locked;
                pin.Twin = Str(p, "twin"); pin.Group = Str(p, "group"); if (pin.Group != null) { pin.GroupX = Part(p, "groupx"); pin.GroupY = Part(p, "groupy"); pin.GroupW = Math.Max(0, Math.Min(20000, Num(p, "groupw"))); pin.GroupH = Math.Max(0, Math.Min(20000, Num(p, "grouph"))); pin.InX = Part(p, "inx"); pin.InY = Part(p, "iny"); }
                var kind = Str(p, "kind"); if (kind != null)
                {
                    if (!Widget.Kinds.Contains(kind) && kind != "plan") continue;   // from a newer version
                    pin.Kind = kind; pin.Hide = Widget.Quiet(kind); pin.At = p.ContainsKey("at") ? (int)Math.Max(-1, Math.Min(1439, Num(p, "at"))) : -1; pin.Day = p.ContainsKey("day") ? (int)Math.Max(-1, Math.Min(6, Num(p, "day"))) : -1; object utc; pin.Utc = p.TryGetValue("utc", out utc) && utc is bool && (bool)utc; pin.Plain = p.TryGetValue("plain", out utc) && utc is bool && (bool)utc; pin.Paper = Widget.Color(Str(p, "paper")); pin.Ink = Widget.Color(Str(p, "ink")); pin.Form = Widget.Forms.FirstOrDefault(x => x == Str(p, "form")) ?? "box"; if (kind == "shape") { pin.Hollow = p.TryGetValue("hollow", out utc) && utc is bool && (bool)utc; pin.Thick = Math.Max(1, Math.Min(60, Num(p, "thick"))); pin.Turn = Math.Max(0, Math.Min(360, Num(p, "turn"))); pin.Wide = Math.Max(6, Math.Min(8000, Num(p, "wide"))); pin.Tall = Math.Max(6, Math.Min(8000, Num(p, "tall"))); } pin.Visual = new[] { "wave", "off" }.FirstOrDefault(x => x == Str(p, "visual")); pin.Up = Key(p, "up"); pin.Down = Key(p, "down"); pin.Count = Whole(p, "count", 0); pin.Goal = Whole(p, "goal", 1); pin.Length = Whole(p, "length", 0); pin.Before = Math.Max(0, Math.Min(1e6, Num(p, "before")));
                    DateTime t; if (DateTime.TryParse(Str(p, "started"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out t)) pin.Started = t.ToUniversalTime();
                    object items; p.TryGetValue("items", out items); foreach (var i in (items as object[] ?? new object[0]).OfType<Json>().Take(50)) { object done; i.TryGetValue("done", out done); pin.Items.Add(new Item { Text = Str(i, "text") ?? "", Done = done is bool && (bool)done }); }
                    object parts; p.TryGetValue("parts", out parts); foreach (var x in (parts as object[] ?? new object[0]).OfType<Json>().Take(Own.Parts))
                    {
                        object big, steps; x.TryGetValue("big", out big); x.TryGetValue("steps", out steps); var part = new Part { Id = Str(x, "id"), Type = Str(x, "type"), Text = Widget.Clean(Str(x, "text")), Of = Str(x, "of"), Key = Key(x, "key"), Big = big is bool && (bool)big, Count = Whole(x, "count", 0), Most = Whole(x, "most", 0) };
                        foreach (var s in (steps as object[] ?? new object[0]).OfType<Json>().Take(Own.Parts)) { object set; s.TryGetValue("set", out set); part.Steps.Add(new Step { Of = Str(s, "of"), Set = set is bool && (bool)set, By = Whole(s, "by", -Widget.Most) }); } pin.Parts.Add(part);
                    }
                    Own.Tidy(pin);
                }
                object hide; if (p.TryGetValue("hide", out hide) && hide is bool) pin.Hide = (bool)hide;
                all.Add(pin);
            }
        }

        static string Str(Json j, string k) { object v; return j.TryGetValue(k, out v) ? v as string : null; }
        static string Key(Json j, string k) { var s = Str(j, k); s = s == null ? null : Hotkey.Read(s); return s == "" ? null : s; }
        static double Num(Json j, string k) { object v; return !j.TryGetValue(k, out v) ? 0 : v is int ? (int)v : v is double ? (double)v : 0; }
        static int Whole(Json j, string k, int least) { return (int)Math.Max(least, Math.Min(Widget.Most, Num(j, k))); }
        static double Part(Json j, string k) { return Math.Max(0, Math.Min(1, Num(j, k))); }

        // Those of one layout: that of a program, or "" for the shared one. Plans with friends are in all of them.
        public Pin[] For(string layout) { lock (gate) return all.Where(p => p.Kind == "plan" || In(p, layout)).ToArray(); }
        static bool In(Pin p, string layout) { return string.Equals(p.Game, layout, StringComparison.OrdinalIgnoreCase); }
        Pin[] Only(string layout) { return For(layout).Where(p => p.Kind != "plan").ToArray(); }

        // Copies what is in the shared layout into that of a program. Those that are already there stay as they are.
        public void Fork(string layout, Func<Pin, bool> but = null)
        {
            var groups = new Dictionary<string, string>(); var there = Only(layout);
            foreach (var p in Only("")) if ((but == null || !but(p)) && !there.Any(o => Same(o, p)))
            {
                if (p.Twin == null) p.Twin = Guid.NewGuid().ToString("N"); var c = p.Copy(); c.Twin = p.Twin; c.Game = layout; c.Message = new Message { Name = p.Message.Name, Text = p.Message.Text, Picture = p.Message.Picture, Old = true };
                if (c.Group != null) { string g; if (!groups.TryGetValue(c.Group, out g)) groups[c.Group] = g = Guid.NewGuid().ToString("N"); c.Group = g; }
                if (c.File != null) { var from = Path.Combine(folder, c.File); c.File = null; if (File.Exists(from)) { var name = Guid.NewGuid().ToString("N") + ".img"; File.Copy(from, Path.Combine(folder, name)); c.File = name; } }
                lock (gate) all.Add(c);
            }
            Save();
        }
        // The same widget in two layouts, or one of which a second would show the same.
        public static bool Same(Pin a, Pin b) { return a.Twin != null && a.Twin == b.Twin || a.Kind == b.Kind && Widget.Single(a.Kind); }
        // A program's layout becomes the shared one, along with what was only there.
        public void Merge(string layout)
        {
            var own = Only(layout); foreach (var p in Only("").Where(p => own.Any(o => Same(o, p))).ToArray()) Remove(p);
            foreach (var p in own) p.Game = ""; foreach (var p in own) Settle(p); Save();
        }
        public void Drop(string layout) { foreach (var p in Only(layout)) Remove(p); }
        public Pin[] All { get { lock (gate) return all.ToArray(); } }
        public void Add(Pin p) { lock (gate) all.Add(p); Save(); }
        // A key does one thing per layout: the widget that got it last keeps it.
        public void Settle(Pin p) { foreach (var o in For(p.Game)) if (o != p) foreach (var k in p.Keys) o.Lose(k); }
        // The one used last goes last.
        public void Touch(Pin p) { lock (gate) if (!p.Below && all.Remove(p)) all.Add(p); Save(); }
        public void Remove(Pin p) { lock (gate) { all.Remove(p); var left = p.Group == null ? new Pin[0] : all.Where(o => o.Group == p.Group).ToArray(); if (left.Length == 1) left[0].Group = null; } Save(); if (p.File != null) try { File.Delete(Path.Combine(folder, p.File)); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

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
                var list = all.Select(p => { var j = new Json { { "game", p.Game }, { "x", p.X }, { "y", p.Y }, { "scale", p.Scale }, { "name", p.Message.Name }, { "text", p.Message.Text }, { "file", p.File }, { "hide", p.Hide }, { "fade", p.Fade } }; if (p.Back != 1) j["back"] = p.Back; if (p.Layer != 0) j["layer"] = p.Layer; if (p.Locked) j["locked"] = true; if (p.Twin != null) j["twin"] = p.Twin; if (p.Group != null) { j["group"] = p.Group; j["groupx"] = p.GroupX; j["groupy"] = p.GroupY; j["groupw"] = p.GroupW; j["grouph"] = p.GroupH; j["inx"] = p.InX; j["iny"] = p.InY; } if (p.Kind != null)
                    {
                        j["kind"] = p.Kind; if (p.Kind == "shape") { j["form"] = p.Form; j["hollow"] = p.Hollow; j["thick"] = p.Thick; j["turn"] = p.Turn; j["wide"] = p.Wide; j["tall"] = p.Tall; } if (p.Plain) j["plain"] = true; if (p.Visual != null) j["visual"] = p.Visual; if (p.Paper != null) j["paper"] = p.Paper; if (p.Ink != null) j["ink"] = p.Ink; j["at"] = p.At; j["day"] = p.Day; j["utc"] = p.Utc; j["up"] = p.Up; j["down"] = p.Down; j["count"] = p.Count; j["goal"] = p.Goal; j["length"] = p.Length; j["before"] = p.Before; j["started"] = p.Started == null ? null : p.Started.Value.ToString("o", System.Globalization.CultureInfo.InvariantCulture);
                        j["items"] = p.Items.Select(i => new Json { { "text", i.Text }, { "done", i.Done } }).ToArray();
                        if (p.Kind == "own") j["parts"] = p.Parts.Select(x => new Json { { "id", x.Id }, { "type", x.Type }, { "text", x.Text }, { "of", x.Of }, { "key", x.Key }, { "big", x.Big }, { "count", x.Count }, { "most", x.Most }, { "steps", x.Steps.Select(s => new Json { { "of", s.Of }, { "set", s.Set }, { "by", s.By } }).ToArray() } }).ToArray();
                    }
                    var c = p.Message.Picture; if (c != null) { j["url"] = c.Url; j["picture"] = c.Name; j["w"] = c.W; j["h"] = c.H; } return j; }).ToArray();
                File.WriteAllText(Index + ".new", MiniJson.Write(new Json { { "pins", list } })); File.Move(Index + ".new", Index, true);
            }
        }
    }
}
