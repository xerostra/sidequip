using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace GameChat
{
    // Usually a game, but people can make their own and rename or remove any of them.
    public class Section { public string Id, Name, Game = ""; public readonly List<string> Tabs = new List<string>(); public string Current = ""; }   // Current: the tab new things go to

    public class Entry { public string Id, Section, Tab = "", Text = "", From, File; public DateTime When; public bool Done; public double W, H; }

    // Pictures and notes for one person. Pictures are ordinary files in <folder>\<section>\<tab>, so they are useful without this app too.
    public class Gallery
    {
        public const string General = "general";
        static readonly string[] kinds = { ".png", ".jpg", ".jpeg", ".webp", ".gif" };
        public readonly string Folder; public readonly List<Section> Sections = new List<Section>(); public readonly List<Entry> Entries = new List<Entry>();
        public event Action Changed;
        string Index { get { return Path.Combine(Folder, "gallery.json"); } }

        public Gallery(string folder) { Folder = folder; Load(); }

        void Load()
        {
            if (File.Exists(Index))
            {
                var j = MiniJson.Read(File.ReadAllText(Index));
                // Never write over a list that couldn't be read. The pictures are found again below.
                if (!j.ContainsKey("sections")) File.Move(Index, Index + ".damaged-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true);
                foreach (var s in Items(j, "sections"))
                {
                    var x = new Section { Id = Str(s, "id"), Name = Str(s, "name") ?? "Untitled", Game = Str(s, "game") ?? "", Current = Str(s, "current") ?? "" }; if (x.Id == null || Sections.Any(y => y.Id == x.Id)) continue;
                    object tabs; if (s.TryGetValue("tabs", out tabs) && tabs is object[]) x.Tabs.AddRange(((object[])tabs).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)); Sections.Add(x);
                }
                foreach (var e in Items(j, "entries"))
                {
                    DateTime when; DateTime.TryParse(Str(e, "when"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out when); object done; e.TryGetValue("done", out done);
                    var x = new Entry { Id = Str(e, "id") ?? Guid.NewGuid().ToString("N"), Section = Str(e, "section"), Tab = Str(e, "tab") ?? "", Text = Str(e, "text") ?? "", From = Str(e, "from"), File = Str(e, "file"), When = when, Done = done is bool && (bool)done, W = Num(e, "w"), H = Num(e, "h") };
                    if (x.File != null && PathOf(x) == null) x.File = null;
                    if (Find(x.Section) == null) x.Section = General; Entries.Add(x);
                }
            }
            if (Find(General) == null) Sections.Insert(0, new Section { Id = General, Name = "General" });
            foreach (var e in Entries) { var s = Find(e.Section); if (e.Tab != "" && !s.Tabs.Contains(e.Tab, StringComparer.OrdinalIgnoreCase)) s.Tabs.Add(e.Tab); }
            Adopt();
        }

        // Pictures that people put into the folders themselves join the gallery.
        void Adopt()
        {
            if (!Directory.Exists(Folder)) return;
            var known = new HashSet<string>(Entries.Where(e => e.File != null).Select(e => PathOf(e)), StringComparer.OrdinalIgnoreCase);
            foreach (var a in Directory.GetDirectories(Folder))
                foreach (var dir in new[] { a }.Concat(Directory.GetDirectories(a)))
                    foreach (var f in Directory.GetFiles(dir).Where(f => kinds.Contains(Path.GetExtension(f).ToLowerInvariant()) && !known.Contains(Path.GetFullPath(f))))
                    {
                        var name = Path.GetFileName(a); var s = Sections.FirstOrDefault(x => string.Equals(Safe(x.Name), name, StringComparison.OrdinalIgnoreCase)); if (s == null) Sections.Add(s = new Section { Id = Guid.NewGuid().ToString("N"), Name = name });
                        var sub = dir == a ? "" : Path.GetFileName(dir); var tab = s.Tabs.FirstOrDefault(t => string.Equals(Safe(t), sub, StringComparison.OrdinalIgnoreCase)); if (tab == null) { tab = sub; if (sub != "") s.Tabs.Add(sub); }
                        Entries.Add(new Entry { Id = Guid.NewGuid().ToString("N"), Section = s.Id, Tab = tab, Text = Regex.Replace(Path.GetFileNameWithoutExtension(f), @"^\d{4}-\d\d-\d\d \d\d-\d\d-\d\d ?", ""), File = Path.GetRelativePath(Folder, f), When = File.GetLastWriteTimeUtc(f) });
                    }
        }

        static string Str(Json j, string k) { object v; return j.TryGetValue(k, out v) ? v as string : null; }
        static double Num(Json j, string k) { object v; return !j.TryGetValue(k, out v) ? 0 : v is int ? (int)v : v is double ? (double)v : 0; }
        static IEnumerable<Json> Items(Json j, string k) { object v; j.TryGetValue(k, out v); return (v as object[] ?? new object[0]).OfType<Json>(); }

        public void Save()
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Index + ".new", MiniJson.Write(new Json {
                { "sections", Sections.Select(s => new Json { { "id", s.Id }, { "name", s.Name }, { "game", s.Game }, { "tabs", s.Tabs }, { "current", s.Current } }).ToArray() },
                { "entries", Entries.Select(e => new Json { { "id", e.Id }, { "section", e.Section }, { "tab", e.Tab }, { "text", e.Text }, { "from", e.From }, { "file", e.File }, { "when", e.When.ToString("o", CultureInfo.InvariantCulture) }, { "done", e.Done }, { "w", e.W }, { "h", e.H } }).ToArray() } }));
            File.Move(Index + ".new", Index, true);
            if (Changed != null) Changed();
        }

        // ---- Sections and tabs

        public Section Find(string id) { return Sections.FirstOrDefault(s => s.Id == id); }

        // The section for a game, made on first use. No game means General.
        public Section For(string game, string name)
        {
            if (string.IsNullOrEmpty(game)) return Find(General);
            var s = Sections.FirstOrDefault(x => string.Equals(x.Game, game, StringComparison.OrdinalIgnoreCase));
            if (s == null) Sections.Add(s = new Section { Id = Guid.NewGuid().ToString("N"), Name = Clean(name) == "" ? game : Clean(name), Game = game });
            return s;
        }

        // Where something a friend shared belongs here: the same game, or a section with the same name.
        public Section Match(string game, string name)
        {
            if (game != "") return For(game, name); name = Clean(name); if (name == "") return Find(General);
            var s = Sections.FirstOrDefault(x => x.Game == "" && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)); if (s == null) Sections.Add(s = new Section { Id = Guid.NewGuid().ToString("N"), Name = name }); return s;
        }
        public string MatchTab(Section s, string name) { name = Clean(name); if (name == "") return ""; AddTab(s, name); return s.Tabs.First(t => string.Equals(t, name, StringComparison.OrdinalIgnoreCase)); }

        // The very same picture, or a note with the same words.
        public bool Has(Section s, string text, byte[] picture)
        {
            if (picture == null) return In(s, null).Any(e => e.File == null && e.Text == (text ?? "").Trim());
            return In(s, null).Select(PathOf).Any(p => { try { return p != null && File.Exists(p) && new FileInfo(p).Length == picture.Length && File.ReadAllBytes(p).AsSpan().SequenceEqual(picture); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; } });
        }

        public Section AddSection(string name) { var s = new Section { Id = Guid.NewGuid().ToString("N"), Name = Clean(name) }; if (s.Name == "") return null; Sections.Add(s); Save(); return s; }
        public void Rename(Section s, string name) { name = Clean(name); if (name == "" || name == s.Name) return; s.Name = name; foreach (var e in In(s, null).ToArray()) Settle(e); Save(); }
        // What was inside moves to General; nothing is deleted.
        public void Remove(Section s) { if (s.Id == General) return; foreach (var e in In(s, null).ToArray()) { e.Section = General; e.Tab = ""; Settle(e); } Sections.Remove(s); Save(); }
        public void Shift(Section s, int by) { Shift(Sections, s, by); Save(); }

        public bool AddTab(Section s, string name) { name = Clean(name); if (name == "" || s.Tabs.Contains(name, StringComparer.OrdinalIgnoreCase)) return false; s.Tabs.Add(name); Save(); return true; }
        public bool RenameTab(Section s, string tab, string name)
        {
            name = Clean(name); int i = s.Tabs.IndexOf(tab); if (i < 0 || name == "" || name != tab && s.Tabs.Any(t => t != tab && string.Equals(t, name, StringComparison.OrdinalIgnoreCase))) return false;
            var inside = In(s, tab).ToArray(); s.Tabs[i] = name; if (s.Current == tab) s.Current = name; foreach (var e in inside) { e.Tab = name; Settle(e); } Save(); return true;
        }
        // What was inside stays in the section, without a tab.
        public void RemoveTab(Section s, string tab) { foreach (var e in In(s, tab).ToArray()) { e.Tab = ""; Settle(e); } s.Tabs.Remove(tab); if (s.Current == tab) s.Current = ""; Save(); }
        public void ShiftTab(Section s, string tab, int by) { Shift(s.Tabs, tab, by); Save(); }
        static void Shift<T>(List<T> l, T x, int by) { int i = l.IndexOf(x), to = i + by; if (i < 0 || to < 0 || to >= l.Count) return; l.RemoveAt(i); l.Insert(to, x); }

        // ---- What's inside

        IEnumerable<Entry> In(Section s, string tab) { return Entries.Where(e => (s == null || e.Section == s.Id) && (tab == null || e.Tab == tab)); }

        // Newest first. No section: everything. Null tab: all tabs, "" = without a tab. Every word has to match somewhere.
        public Entry[] Look(Section s, string tab, string search, bool hideDone)
        {
            var words = (search ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return In(s, tab).Where(e => !(hideDone && e.Done)).Where(e => { var all = e.Text + "\n" + e.Tab + "\n" + e.From + "\n" + Find(e.Section).Name; return words.All(w => all.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0); }).OrderByDescending(e => e.When).ToArray();
        }

        public Entry Add(Section s, string tab, string text, byte[] picture, double w, double h, string from)
        {
            var e = new Entry { Id = Guid.NewGuid().ToString("N"), Section = s.Id, Tab = s.Tabs.Contains(tab ?? "") ? tab : "", Text = (text ?? "").Trim(), From = from, When = DateTime.UtcNow, W = w, H = h };
            if (picture != null)
            {
                var dir = Place(e); Directory.CreateDirectory(dir); var path = Free(dir, Safe((e.When.ToLocalTime().ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture) + " " + e.Text).Trim()), Kind(picture), null);
                File.WriteAllBytes(path, picture); e.File = Path.GetRelativePath(Folder, path);
            }
            Entries.Add(e); Save(); return e;
        }

        public void Move(Entry e, Section s, string tab) { e.Section = s.Id; e.Tab = s.Tabs.Contains(tab ?? "") ? tab : ""; Settle(e); Save(); }
        // Only takes it off the list, so it can be put back. The caller decides what happens to PathOf(e).
        public void Take(Entry e) { Entries.Remove(e); Save(); }
        public void PutBack(Entry e) { if (Find(e.Section) == null) e.Section = General; if (!Find(e.Section).Tabs.Contains(e.Tab)) e.Tab = ""; Entries.Add(e); Save(); }

        // Null for a note, or when the list points outside the gallery.
        public string PathOf(Entry e)
        {
            if (e.File == null) return null;
            var root = Path.GetFullPath(Folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar; string p; try { p = Path.GetFullPath(Path.Combine(root, e.File)); } catch (ArgumentException) { return null; }
            return p.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? p : null;
        }

        string Place(Entry e) { var d = Path.Combine(Folder, Safe(Find(e.Section).Name)); return e.Tab == "" ? d : Path.Combine(d, Safe(e.Tab)); }

        // Keeps the file in the folder that matches its section and tab. If it can't move now, it simply stays where it is.
        void Settle(Entry e)
        {
            var from = PathOf(e); if (from == null || !File.Exists(from)) return;
            var dir = Place(e); if (string.Equals(Path.GetDirectoryName(from), Path.GetFullPath(dir), StringComparison.Ordinal)) return;
            try { Directory.CreateDirectory(dir); var to = Free(dir, Path.GetFileNameWithoutExtension(from), Path.GetExtension(from), from); File.Move(from, to); e.File = Path.GetRelativePath(Folder, to); Tidy(Path.GetDirectoryName(from)); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // Removes folders that became empty, never the gallery itself.
        void Tidy(string dir) { var root = Path.GetFullPath(Folder).TrimEnd(Path.DirectorySeparatorChar); while (dir.Length > root.Length && !Directory.EnumerateFileSystemEntries(dir).Any()) { Directory.Delete(dir); dir = Path.GetDirectoryName(dir); } }

        static string Free(string dir, string name, string kind, string self) { for (int i = 1; ; i++) { var p = Path.Combine(dir, name + (i == 1 ? "" : " (" + i + ")") + kind); if (!File.Exists(p) || string.Equals(p, self, StringComparison.OrdinalIgnoreCase)) return p; } }
        static string Kind(byte[] b) { return b.Length > 12 && b[0] == 0xFF && b[1] == 0xD8 ? ".jpg" : b.Length > 12 && b[0] == 'G' && b[1] == 'I' ? ".gif" : b.Length > 12 && b[0] == 'R' && b[8] == 'W' ? ".webp" : ".png"; }
        static string Clean(string s) { s = Regex.Replace(s ?? "", @"[\p{Cc}\p{Cf}]+", " ").Trim(); return s.Length > 60 ? s.Substring(0, 60).Trim() : s; }

        // A name every system accepts for a file or folder.
        public static string Safe(string s)
        {
            s = Regex.Replace(s, @"[\s\p{Cc}\p{Cf}<>:""/\\|?*]+", " "); if (s.Length > 70) s = s.Substring(0, char.IsHighSurrogate(s[69]) ? 69 : 70); s = s.Trim(' ', '.');
            return s == "" ? "Untitled" : Regex.IsMatch(s, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase) ? "_" + s : s;
        }
    }
}
