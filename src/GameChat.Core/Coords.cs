using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace GameChat
{
    // Where you are in a game, read off the screen from the place the player marked.
    public static class Coords
    {
        // What the reader saw, as one short line. "" when there is nothing useful in it.
        public static string Tidy(string read)
        {
            var s = Regex.Replace(read ?? "", @"[\p{Cc}\p{Cf}\s]+", " ").Trim();
            s = Regex.Replace(s, @"(?<=\d[.,]?)[oO\u00F8\u00D8](?![\p{L}])|(?<![\p{L}])[oO\u00F8\u00D8](?=[.,]?\d)|(?<=\d)[\u00F8\u00D8]", "0"); s = Regex.Replace(s, @"(?<=\d)[lI|](?=\d)", "1"); s = Regex.Replace(s, @"[\u2010-\u2015\u2212](?=\s?\d)", "-");   // easily mixed up
            s = Regex.Replace(s, @"^[^\p{L}\d+\-(\[]+|[^\p{L}\d)\]%\u00B0]+$", ""); if (s.Length > 80) s = s.Substring(0, 80).Trim();
            return s.Count(char.IsLetterOrDigit) < 2 ? "" : s;
        }

        // Of several readings of the same picture: the one whose numbers another one agrees with, otherwise the one with the most numbers.
        public static string Best(params string[] all)
        {
            Func<string, string> bare = s => new string(s.Where(c => char.IsDigit(c) || c == '-').ToArray());
            return all.OrderByDescending(a => Digits(a) == 0 ? 0 : all.Count(b => bare(b) == bare(a))).ThenByDescending(Digits).ThenByDescending(a => a.Length).First();
        }
        public static int Digits(string s) { return s.Count(char.IsDigit); }

        // The words stay first, so it reads like "cave, 2 vents X 120 Y -8".
        public static string With(string words, string coords) { words = (words ?? "").Trim(); return coords == "" || words.EndsWith(coords) ? words : words == "" ? coords : words + " " + coords; }
    }
}
