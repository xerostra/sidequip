using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace GameChat
{
    // JSON as plain dictionaries and arrays, so odd server replies never throw on a missing or mistyped field.
    static class MiniJson
    {
        public static string Write(object o) { return JsonSerializer.Serialize(o); }

        public static Dictionary<string, object> Read(string s)
        {
            try { using (var d = JsonDocument.Parse(s)) return Convert(d.RootElement) as Dictionary<string, object> ?? new Dictionary<string, object>(); }
            catch (JsonException) { return new Dictionary<string, object>(); }
        }

        static object Convert(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object: var d = new Dictionary<string, object>(); foreach (var p in e.EnumerateObject()) d[p.Name] = Convert(p.Value); return d;
                case JsonValueKind.Array: return e.EnumerateArray().Select(Convert).ToArray();
                case JsonValueKind.String: return e.GetString();
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.Number: int i; return e.TryGetInt32(out i) ? (object)i : e.GetDouble();
                default: return null;
            }
        }
    }
}
