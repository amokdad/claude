using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vsd.Compiler.Components;

/// <summary>
/// One deployable unit produced by a generator: a table, a column, a security role, a web page, an
/// environment variable, a runtime config row... The <see cref="Spec"/> is the desired state. Plans diff
/// specs by (<see cref="Kind"/>, <see cref="Key"/>), so keys must be stable across versions.
/// </summary>
public sealed record DeploymentComponent(
    string Target,
    string Kind,
    string Key,
    string DisplayName,
    JsonObject Spec,
    IReadOnlyList<string>? DependsOn = null)
{
    /// <summary>
    /// Bound components already exist in the environment and are owned elsewhere: the deploy checks they
    /// exist but never creates, changes or deletes them.
    /// </summary>
    public bool IsBound => Spec.TryGetPropertyValue("bound", out var b) && b is JsonValue v && v.TryGetValue<bool>(out var x) && x;

    /// <summary>Identity used by plans and snapshots.</summary>
    public string Id => ComponentId(Kind, Key);

    public string Hash => ComponentJson.Hash(Spec);

    public static string ComponentId(string kind, string key) => $"{kind}:{key}";
}

/// <summary>Canonical JSON helpers for component specs (stable key order, relaxed escaping so Arabic stays readable).</summary>
public static class ComponentJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Serializes with object keys sorted, so equal specs always produce equal strings.</summary>
    public static string Canonical(JsonNode? node) => Sort(node)?.ToJsonString(Options) ?? "null";

    public static string Hash(JsonNode? node)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(Canonical(node)));
        return Convert.ToHexString(bytes)[..16].ToLowerInvariant();
    }

    public static bool SameSpec(JsonNode? a, JsonNode? b) => Canonical(a) == Canonical(b);

    private static JsonNode? Sort(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => KeyValuePair.Create(p.Key, Sort(p.Value)))),
        JsonArray a => new JsonArray(a.Select(Sort).ToArray()),
        null => null,
        _ => node.DeepClone(),
    };

    /// <summary>Builds a JsonObject from an anonymous object or dictionary, dropping nulls.</summary>
    public static JsonObject From(object value)
    {
        var node = JsonSerializer.SerializeToNode(value, FromOptions) as JsonObject
            ?? throw new ArgumentException("Spec must serialize to a JSON object.", nameof(value));
        return node;
    }

    private static readonly JsonSerializerOptions FromOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Write(object value) => JsonSerializer.Serialize(value, Indented);

    public static string WriteComponents(IEnumerable<DeploymentComponent> components) =>
        new JsonArray(components.Select(ToNode).ToArray()).ToJsonString(Indented);

    public static JsonObject ToNode(DeploymentComponent c)
    {
        var o = new JsonObject
        {
            ["target"] = c.Target,
            ["kind"] = c.Kind,
            ["key"] = c.Key,
            ["displayName"] = c.DisplayName,
            ["hash"] = c.Hash,
            ["spec"] = c.Spec.DeepClone(),
        };
        if (c.DependsOn is { Count: > 0 }) o["dependsOn"] = new JsonArray(c.DependsOn.Select(d => (JsonNode?)d).ToArray());
        return o;
    }

    public static DeploymentComponent FromNode(JsonObject o) => new(
        (string?)o["target"] ?? "",
        (string?)o["kind"] ?? "",
        (string?)o["key"] ?? "",
        (string?)o["displayName"] ?? "",
        (o["spec"] as JsonObject)?.DeepClone() as JsonObject ?? new JsonObject(),
        (o["dependsOn"] as JsonArray)?.Select(x => (string?)x ?? "").ToList());

    public static IReadOnlyList<DeploymentComponent> ReadComponents(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        return (JsonNode.Parse(json) as JsonArray ?? new JsonArray()).OfType<JsonObject>().Select(FromNode).ToList();
    }
}
