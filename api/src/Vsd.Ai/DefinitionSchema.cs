using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Vsd.Ai;

public sealed record SchemaError(string Path, string Message);

/// <summary>
/// The service definition JSON Schema (embedded from /schema) and a validator for the draft-07 keywords it uses:
/// type, required, properties, additionalProperties, $ref (#/definitions), items, enum, const, pattern,
/// minItems, uniqueItems, minimum, maximum. A schema change that adds another keyword fails a test.
/// </summary>
public sealed class DefinitionSchema
{
    public static readonly HashSet<string> SupportedKeywords =
    [
        "$schema", "$id", "title", "description", "default", "format", "examples", "$comment",
        "type", "required", "properties", "additionalProperties", "$ref", "definitions", "items",
        "enum", "const", "pattern", "minItems", "uniqueItems", "minimum", "maximum",
    ];

    private static readonly Lazy<DefinitionSchema> Instance = new(() => new DefinitionSchema(LoadEmbedded()));
    private readonly Dictionary<string, Regex> _patterns = new();

    public static DefinitionSchema Default => Instance.Value;

    public DefinitionSchema(string schemaJson)
    {
        Text = schemaJson;
        Root = JsonNode.Parse(schemaJson)!.AsObject();
        Minified = Root.ToJsonString();
    }

    public string Text { get; }
    public string Minified { get; }
    public JsonObject Root { get; }

    private static string LoadEmbedded()
    {
        using var s = typeof(DefinitionSchema).Assembly.GetManifestResourceStream("Vsd.Ai.service-definition.schema.json")
            ?? throw new InvalidOperationException("Embedded schema missing.");
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    public IReadOnlyList<SchemaError> Validate(JsonNode? document, int max = 40)
    {
        var errors = new List<SchemaError>();
        Check(document, Root, "", errors, max);
        return errors;
    }

    private void Check(JsonNode? node, JsonNode? schemaNode, string path, List<SchemaError> errors, int max)
    {
        if (errors.Count >= max || schemaNode is not JsonObject schema) return;
        void Fail(string msg) { if (errors.Count < max) errors.Add(new SchemaError(path.Length == 0 ? "/" : path, msg)); }

        if (schema["$ref"] is JsonValue refValue)
        {
            var target = ResolveRef(refValue.GetValue<string>());
            Check(node, target, path, errors, max);
            return; // draft-07: siblings of $ref are ignored
        }

        if (schema["type"] is { } typeNode)
        {
            var types = typeNode is JsonArray ta ? ta.Select(t => t!.GetValue<string>()).ToArray() : [typeNode.GetValue<string>()];
            if (!types.Any(t => IsType(node, t)))
            {
                Fail($"must be {string.Join(" or ", types)}, not {Describe(node)}.");
                return;
            }
        }
        if (schema["const"] is { } c && !JsonNode.DeepEquals(node, c)) Fail($"must be {c.ToJsonString()}.");
        if (schema["enum"] is JsonArray e && !e.Any(v => JsonNode.DeepEquals(v, node)))
            Fail($"must be one of {string.Join(", ", e.Select(v => v?.ToJsonString()))}.");

        switch (node)
        {
            case JsonObject obj:
                foreach (var req in schema["required"] as JsonArray ?? [])
                {
                    var name = req!.GetValue<string>();
                    if (!obj.ContainsKey(name)) Fail($"is missing required property '{name}'.");
                }
                var props = schema["properties"] as JsonObject;
                var additional = schema["additionalProperties"];
                foreach (var (key, value) in obj)
                {
                    var childPath = $"{path}/{Escape(key)}";
                    if (props is not null && props.TryGetPropertyValue(key, out var propSchema))
                        Check(value, propSchema, childPath, errors, max);
                    else if (additional is JsonValue av && av.TryGetValue<bool>(out var allowed) && !allowed)
                    {
                        if (errors.Count < max) errors.Add(new SchemaError(childPath, $"'{key}' is not an allowed property here."));
                    }
                    else if (additional is JsonObject)
                        Check(value, additional, childPath, errors, max);
                }
                break;
            case JsonArray arr:
                if (schema["minItems"] is JsonValue mi && arr.Count < mi.GetValue<int>()) Fail($"needs at least {mi.GetValue<int>()} item(s).");
                if (schema["uniqueItems"] is JsonValue ui && ui.GetValue<bool>())
                {
                    for (var i = 0; i < arr.Count; i++)
                        for (var j = i + 1; j < arr.Count; j++)
                            if (JsonNode.DeepEquals(arr[i], arr[j])) { Fail("items must be unique."); i = arr.Count; break; }
                }
                if (schema["items"] is JsonObject itemSchema)
                    for (var i = 0; i < arr.Count; i++)
                        Check(arr[i], itemSchema, $"{path}/{i}", errors, max);
                break;
            case JsonValue v when v.TryGetValue<string>(out var s):
                if (schema["pattern"] is JsonValue p)
                {
                    var pattern = p.GetValue<string>();
                    if (!_patterns.TryGetValue(pattern, out var rx)) _patterns[pattern] = rx = new Regex(pattern, RegexOptions.ECMAScript | RegexOptions.CultureInvariant);
                    if (!rx.IsMatch(s)) Fail($"'{s}' does not match {pattern}.");
                }
                break;
            case JsonValue v when TryNumber(v, out var d):
                if (schema["minimum"] is JsonValue min && d < min.GetValue<double>()) Fail($"must be at least {min}.");
                if (schema["maximum"] is JsonValue maxv && d > maxv.GetValue<double>()) Fail($"must be at most {maxv}.");
                break;
        }
    }

    private JsonNode ResolveRef(string reference)
    {
        if (!reference.StartsWith("#/", StringComparison.Ordinal)) throw new InvalidOperationException($"Unsupported $ref '{reference}'.");
        JsonNode? node = Root;
        foreach (var seg in reference[2..].Split('/')) node = node?[seg.Replace("~1", "/").Replace("~0", "~")];
        return node ?? throw new InvalidOperationException($"Unresolved $ref '{reference}'.");
    }

    private static bool IsType(JsonNode? node, string type) => type switch
    {
        "null" => node is null,
        "object" => node is JsonObject,
        "array" => node is JsonArray,
        "string" => node is JsonValue v && v.TryGetValue<string>(out _),
        "boolean" => node is JsonValue v && v.TryGetValue<bool>(out _),
        "number" => node is JsonValue v && TryNumber(v, out _),
        "integer" => node is JsonValue v && TryNumber(v, out var d) && Math.Floor(d) == d,
        _ => true,
    };

    private static bool TryNumber(JsonValue v, out double d)
    {
        if (v.TryGetValue<string>(out _) || v.TryGetValue<bool>(out _)) { d = 0; return false; }
        return v.TryGetValue(out d) || (v.TryGetValue<decimal>(out var m) && (d = (double)m) == d) || (v.TryGetValue<long>(out var l) && (d = l) == d) || (v.TryGetValue<int>(out var i) && (d = i) == d);
    }

    private static string Describe(JsonNode? node) => node switch
    {
        null => "null",
        JsonObject => "an object",
        JsonArray => "an array",
        JsonValue v when v.TryGetValue<string>(out _) => "a string",
        JsonValue v when v.TryGetValue<bool>(out _) => "a boolean",
        _ => "a number",
    };

    private static string Escape(string key) => key.Replace("~", "~0").Replace("/", "~1");
}
