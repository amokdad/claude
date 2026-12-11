using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vsd.Ai;

/// <summary>One JSON Patch (RFC 6902) operation. <see cref="Value"/> is already parsed JSON.</summary>
public sealed record PatchOperation(string Op, string Path, string? From, JsonNode? Value);

public sealed class PatchException(string message) : Exception(message);

/// <summary>
/// RFC 6902 JSON Patch on <see cref="JsonNode"/>, plus one extension that makes model output reliable:
/// an array segment <c>@key</c> selects the element whose <c>"id"</c> (or <c>logicalName</c>, or <c>name</c>) is <c>key</c>
/// (e.g. <c>/journey/steps/@review/name/en</c>), so operations do not depend on array positions.
/// </summary>
public static class DefinitionPatch
{
    public static readonly string[] Ops = ["add", "remove", "replace", "move", "copy", "test"];

    /// <summary>Properties an <c>@key</c> segment matches, in order: ids, then Dataverse logical names (tables, columns), then names (choices).</summary>
    public static readonly string[] KeyProperties = ["id", "logicalName", "name"];

    /// <summary>Applies all operations to a clone of <paramref name="document"/>. Throws <see cref="PatchException"/> naming the failing operation.</summary>
    public static JsonNode Apply(JsonNode document, IReadOnlyList<PatchOperation> operations)
    {
        JsonNode root = document.DeepClone();
        for (var i = 0; i < operations.Count; i++)
        {
            var op = operations[i];
            try
            {
                root = ApplyOne(root, op);
            }
            catch (PatchException ex)
            {
                throw new PatchException($"Operation {i + 1} ({op.Op} {op.Path}): {ex.Message}");
            }
        }
        return root;
    }

    /// <summary>The value at a pointer, or null when it does not resolve.</summary>
    public static JsonNode? TryGet(JsonNode root, string path)
    {
        try
        {
            var segments = Parse(path);
            JsonNode? node = root;
            foreach (var s in segments)
            {
                node = Child(node, s, forWrite: false);
                if (node is null) return null;
            }
            return node;
        }
        catch (PatchException)
        {
            return null;
        }
    }

    /// <summary>Rewrites <c>@id</c> segments to numeric indexes against <paramref name="root"/> (for display); unchanged when it does not resolve.</summary>
    public static string Describe(JsonNode root, string path)
    {
        try
        {
            var segments = Parse(path);
            JsonNode? node = root;
            var parts = new List<string>();
            foreach (var s in segments)
            {
                parts.Add(s);
                if (node is null) continue;
                node = Child(node, s, forWrite: false);
            }
            return string.Join('.', parts.Select(p => p.StartsWith('@') ? $"[{p[1..]}]" : p)).Replace(".[", "[");
        }
        catch (PatchException)
        {
            return path;
        }
    }

    private static JsonNode ApplyOne(JsonNode root, PatchOperation op)
    {
        switch (op.Op)
        {
            case "add":
                return Add(root, op.Path, Need(op));
            case "remove":
                return Remove(root, op.Path, out _);
            case "replace":
            {
                var value = Need(op);
                if (op.Path.Length == 0) return value.DeepClone();
                if (TryGet(root, op.Path) is null && !Exists(root, op.Path))
                    throw new PatchException("the target does not exist (use add).");
                root = Remove(root, op.Path, out _);
                return Add(root, op.Path, value);
            }
            case "move":
            {
                var from = op.From ?? throw new PatchException("'from' is required.");
                if (op.Path.StartsWith(from + "/", StringComparison.Ordinal)) throw new PatchException("cannot move a value into itself.");
                root = Remove(root, from, out var moved);
                return Add(root, op.Path, moved!);
            }
            case "copy":
            {
                var from = op.From ?? throw new PatchException("'from' is required.");
                var value = TryGet(root, from) ?? throw new PatchException($"'from' {from} does not exist.");
                return Add(root, op.Path, value.DeepClone());
            }
            case "test":
            {
                var actual = TryGet(root, op.Path);
                if (!JsonNode.DeepEquals(actual, op.Value)) throw new PatchException("test failed: the value differs.");
                return root;
            }
            default:
                throw new PatchException($"unknown op '{op.Op}'.");
        }
    }

    private static JsonNode Need(PatchOperation op) => op.Value?.DeepClone() ?? throw new PatchException("'value' is required.");

    private static bool Exists(JsonNode root, string path)
    {
        var segments = Parse(path);
        if (segments.Count == 0) return true;
        var parent = Resolve(root, segments.Take(segments.Count - 1));
        return parent switch
        {
            JsonObject o => o.ContainsKey(segments[^1]),
            JsonArray a => Index(a, segments[^1], allowEnd: false) is { } i && i < a.Count,
            _ => false,
        };
    }

    private static JsonNode Add(JsonNode root, string path, JsonNode value)
    {
        var segments = Parse(path);
        if (segments.Count == 0) return value;
        var parent = Resolve(root, segments.Take(segments.Count - 1));
        var last = segments[^1];
        switch (parent)
        {
            case JsonObject o:
                o[last] = value;
                break;
            case JsonArray a:
                var i = Index(a, last, allowEnd: true) ?? throw new PatchException($"no element with id '{last[1..]}'.");
                if (i > a.Count) throw new PatchException($"index {i} is past the end of the array ({a.Count}).");
                if (last.StartsWith('@')) { a.RemoveAt(i); } // add on an @id target replaces that element
                a.Insert(i, value);
                break;
            default:
                throw new PatchException("the parent is not an object or array.");
        }
        return root;
    }

    private static JsonNode Remove(JsonNode root, string path, out JsonNode? removed)
    {
        var segments = Parse(path);
        if (segments.Count == 0) throw new PatchException("cannot remove the whole document.");
        var parent = Resolve(root, segments.Take(segments.Count - 1));
        var last = segments[^1];
        switch (parent)
        {
            case JsonObject o:
                if (!o.TryGetPropertyValue(last, out removed)) throw new PatchException($"property '{last}' does not exist.");
                o.Remove(last);
                return root;
            case JsonArray a:
                var i = Index(a, last, allowEnd: false);
                if (i is null || i >= a.Count) throw new PatchException($"array element '{last}' does not exist.");
                removed = a[i.Value];
                a.RemoveAt(i.Value);
                return root;
            default:
                throw new PatchException("the parent is not an object or array.");
        }
    }

    private static JsonNode Resolve(JsonNode root, IEnumerable<string> segments)
    {
        var node = root;
        var walked = "";
        foreach (var s in segments)
        {
            walked += "/" + s;
            node = Child(node, s, forWrite: true) ?? throw new PatchException($"{walked} does not exist.");
        }
        return node;
    }

    private static JsonNode? Child(JsonNode? node, string segment, bool forWrite) => node switch
    {
        JsonObject o => o.TryGetPropertyValue(segment, out var v) ? v : null,
        JsonArray a => Index(a, segment, allowEnd: false) is { } i && i < a.Count ? a[i] : null,
        _ => forWrite ? throw new PatchException($"'{segment}' is inside a value that is not an object or array.") : null,
    };

    private static int? Index(JsonArray a, string segment, bool allowEnd)
    {
        if (segment == "-") return allowEnd ? a.Count : null;
        if (segment.StartsWith('@'))
        {
            var id = segment[1..];
            foreach (var key in KeyProperties)
                for (var i = 0; i < a.Count; i++)
                    if (a[i] is JsonObject o && o[key] is JsonValue v && v.TryGetValue<string>(out var s) && s == id) return i;
            return null;
        }
        if (int.TryParse(segment, out var n) && n >= 0 && segment == n.ToString()) return n;
        throw new PatchException($"'{segment}' is not an array index, '-' or '@id'.");
    }

    private static List<string> Parse(string path)
    {
        if (path.Length == 0) return [];
        if (path[0] != '/') throw new PatchException($"path '{path}' must start with '/'.");
        return path[1..].Split('/').Select(s => s.Replace("~1", "/").Replace("~0", "~")).ToList();
    }

    /// <summary>Reads the model's operations: <c>value</c> arrives as a JSON-encoded string (strict structured outputs cannot type "any JSON").</summary>
    public static List<PatchOperation> FromModel(JsonNode? operations)
    {
        var list = new List<PatchOperation>();
        if (operations is not JsonArray arr) return list;
        foreach (var item in arr)
        {
            if (item is not JsonObject o) throw new PatchException("each operation must be an object.");
            var op = o["op"]?.GetValue<string>() ?? throw new PatchException("an operation has no 'op'.");
            var path = o["path"]?.GetValue<string>() ?? throw new PatchException($"'{op}' has no 'path'.");
            var from = o["from"] is JsonValue fv && fv.TryGetValue<string>(out var f) && f.Length > 0 ? f : null;
            JsonNode? value = null;
            var raw = o["value"];
            if (raw is JsonValue sv && sv.TryGetValue<string>(out var text))
            {
                try { value = JsonNode.Parse(text); }
                catch (JsonException) { value = JsonValue.Create(text); } // a bare string the model forgot to quote
            }
            else if (raw is not null)
            {
                value = raw.DeepClone(); // JSON mode fallback: the model may send real JSON
            }
            list.Add(new PatchOperation(op, path, from, value));
        }
        return list;
    }
}
