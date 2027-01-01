using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GameChat
{
    // What a press does to one number. Kept as a small change rather than a new total, so two people pressing at once can both count.
    public class Step { public string Of; public bool Set; public int By; }

    // One line of a widget someone put together: text, number, bar or button. The id never changes, whatever it's called or wherever it's moved.
    public class Part
    {
        public string Id, Type, Text = "", Of, Key; public bool Big; public int Count, Most; public readonly List<Step> Steps = new List<Step>();   // Most: 0 for no end. Of: the number a bar follows
        public Part Copy() { var p = new Part { Id = Id, Type = Type, Text = Text, Of = Of, Key = Key, Big = Big, Count = Count, Most = Most }; foreach (var s in Steps) p.Steps.Add(new Step { Of = s.Of, Set = s.Set, By = s.By }); return p; }
    }

    // The rules of widgets people put together themselves.
    public static class Own
    {
        public const int Parts = 10; public static readonly string[] Types = { "text", "number", "bar", "button" };
        public static IEnumerable<Part> Numbers(Pin p) { return p.Parts.Where(x => x.Type == "number"); }
        public static Part Number(Pin p, string id) { return p.Parts.FirstOrDefault(x => x.Id == id && x.Type == "number"); }

        // Says what is in the way, or null when it's there.
        public static string Add(Pin p, string type)
        {
            if (p.Parts.Count >= Parts) return "A widget can have " + Parts + " parts."; var n = Numbers(p).LastOrDefault();
            if (n == null && (type == "bar" || type == "button")) return type == "bar" ? "Add a number first. A bar follows one." : "Add a number first. A button changes one.";
            var x = new Part { Id = Guid.NewGuid().ToString("N").Substring(0, 12), Type = type }; if (type == "bar") { x.Of = n.Id; if (n.Most == 0) n.Most = Math.Max(10, n.Count); } if (type == "button") x.Steps.Add(new Step { Of = n.Id, By = 1 }); p.Parts.Add(x); return null;
        }

        // Bars and buttons are of no use without their number, so they go with it.
        public static void Remove(Pin p, Part x) { p.Parts.Remove(x); Tidy(p); }

        // Nothing points at something that isn't there, and every number is within its limits. Also for what was read from a file.
        public static void Tidy(Pin p)
        {
            var ids = new HashSet<string>(); p.Parts.RemoveAll(x => !Types.Contains(x.Type) || string.IsNullOrEmpty(x.Id) || !ids.Add(x.Id)); if (p.Parts.Count > Parts) p.Parts.RemoveRange(Parts, p.Parts.Count - Parts);
            foreach (var x in p.Parts) { x.Steps.RemoveAll(s => Number(p, s.Of) == null); x.Most = Math.Max(0, Math.Min(Widget.Most, x.Most)); x.Count = Within(x, x.Count); }
            p.Parts.RemoveAll(x => x.Type == "bar" && Number(p, x.Of) == null || x.Type == "button" && x.Steps.Count == 0);
        }

        static int Within(Part x, long n) { return (int)Math.Max(0, Math.Min(x.Most > 0 ? x.Most : Widget.Most, n)); }
        public static void Take(Pin p, IEnumerable<Step> steps) { foreach (var s in steps.ToArray()) { var n = Number(p, s.Of); if (n != null) n.Count = Within(n, s.Set ? s.By : (long)n.Count + s.By); } }

        // What a part does when it's pressed, or its key is.
        public static IEnumerable<Step> Press(Part x) { return x.Type == "number" ? new[] { new Step { Of = x.Id, By = 1 } } : x.Steps.ToArray(); }

        // ---- In words

        static string Called(Part n) { return n.Text == "" ? "Number" : n.Text; }
        public static string Name(Pin p, string id) { var n = Number(p, id); return n == null ? "" : Called(n); }
        static string Say(Pin p, Step s) { return Name(p, s.Of) + (s.Set ? " to " + s.By.ToString("N0") : (s.By < 0 ? " \u2212" : " +") + Math.Abs(s.By).ToString("N0")); }
        public static string Say(Pin p, Part x)
        {
            return x.Type == "text" ? x.Text == "" ? "Empty" : x.Text : x.Type == "number" ? Called(x) + (x.Most > 0 ? ", up to " + x.Most.ToString("N0") : "") : x.Type == "bar" ? "Follows " + Name(p, x.Of) : (x.Text == "" ? "" : x.Text + ": ") + string.Join(", ", x.Steps.Select(s => Say(p, s)));
        }
        public static string Value(Part n) { return n.Count.ToString("N0") + (n.Most > 0 ? " / " + n.Most.ToString("N0") : ""); }

        // ---- From what is typed. Says what is wrong, or null when it's done.

        static bool Whole(string s, out int n) { n = 0; s = (s ?? "").Trim(); return Regex.IsMatch(s, @"^\d{1,9}\z") && int.TryParse(s, out n); }
        public static string SetNow(Part n, string s) { int v; if (!Whole(s, out v)) return "Write a whole number."; n.Count = v; return null; }
        public static string SetMost(Part n, string s, bool must) { int v; if ((s ?? "").Trim() == "" && !must) { n.Most = 0; return null; } if (!Whole(s, out v) || v < 1) return must ? "Write when the bar is full, as a whole number above 0." : "Write a whole number above 0, or leave it empty."; n.Most = v; return null; }
        public static string SetBy(Step t, string s) { int v; if (!Whole(s, out v) || v < 1 && !t.Set) return t.Set ? "Write a whole number." : "Write a whole number above 0."; t.By = !t.Set && t.By < 0 ? -v : v; return null; }
        // Adds, takes away, sets to, and around again.
        public static void Turn(Step t) { if (t.Set) { t.Set = false; t.By = Math.Max(1, t.By); } else if (t.By > 0) t.By = -t.By; else { t.Set = true; t.By = -t.By; } }
    }
}
