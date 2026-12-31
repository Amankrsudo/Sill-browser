// JSON reading and writing. .NET Framework's JavaScriptSerializer is not part of modern .NET, so this
// gives the same shapes it did: objects are Dictionary<string, object>, lists are object[],
// and numbers are int, long, decimal or double.
using System.Collections.Generic;
using System.Text.Json;

static class Js
{
    static readonly JsonDocumentOptions Loose = new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    public static string Write(object value) { return JsonSerializer.Serialize(value); }

    public static T Read<T>(string text) { return JsonSerializer.Deserialize<T>(text); }

    // any JSON; throws when the text is not JSON
    public static object Tree(string text)
    {
        using (JsonDocument doc = JsonDocument.Parse(text, Loose)) return Value(doc.RootElement);
    }

    static object Value(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                Dictionary<string, object> map = new Dictionary<string, object>();
                foreach (JsonProperty p in e.EnumerateObject()) map[p.Name] = Value(p.Value);
                return map;
            case JsonValueKind.Array:
                List<object> list = new List<object>();
                foreach (JsonElement item in e.EnumerateArray()) list.Add(Value(item));
                return list.ToArray();
            case JsonValueKind.String: return e.GetString();
            case JsonValueKind.True: return true;
            case JsonValueKind.False: return false;
            case JsonValueKind.Number:
                int i; long l; decimal m;
                if (e.TryGetInt32(out i)) return i;
                if (e.TryGetInt64(out l)) return l;
                if (e.TryGetDecimal(out m)) return m;
                return e.GetDouble();
            default: return null;
        }
    }
}
