using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace GameChat
{
    // JSON as plain dictionaries and arrays, so odd server replies never throw on a missing or mistyped field.
    public static class MiniJson
    {
        public static string Write(object o) { return JsonSerializer.Serialize(o); }

        public static Dictionary<string, object> Read(string s)
        {
            try { using (var d = JsonDocument.Parse(s, new JsonDocumentOptions { MaxDepth = 100000 })) return Convert(d.RootElement, 0) as Dictionary<string, object> ?? new Dictionary<string, object>(); }
            catch (JsonException) { return new Dictionary<string, object>(); }
        }

        // Half of a surrogate pair is legal JSON but not legal text.
        static string Text(System.Func<string> read) { try { return read(); } catch (System.InvalidOperationException) { return "\uFFFD"; } }

        // Anything nested absurdly deep is dropped, so one odd message can't make the others unreadable.
        static object Convert(JsonElement e, int depth)
        {
            if (depth > 60) return null;
            switch (e.ValueKind)
            {
                case JsonValueKind.Object: var d = new Dictionary<string, object>(); foreach (var p in e.EnumerateObject()) { var q = p; d[Text(() => q.Name)] = Convert(p.Value, depth + 1); } return d;
                case JsonValueKind.Array: return e.EnumerateArray().Select(x => Convert(x, depth + 1)).ToArray();
                case JsonValueKind.String: return Text(e.GetString);
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.Number: int i; return e.TryGetInt32(out i) ? (object)i : double.IsFinite(e.GetDouble()) ? e.GetDouble() : 0;
                default: return null;
            }
        }
    }
}
