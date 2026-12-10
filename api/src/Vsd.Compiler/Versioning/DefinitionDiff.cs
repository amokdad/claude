using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Vsd.Compiler.Components;
using Vsd.Domain.Definition;

namespace Vsd.Compiler.Versioning;

[JsonConverter(typeof(JsonStringEnumConverter<DiffKind>))]
public enum DiffKind { Added, Removed, Changed }

/// <summary>One difference between two versions, e.g. step "noc" added, form field "license.number" changed.</summary>
public sealed record DefinitionChange(string Area, string Id, DiffKind Change, string? Label, IReadOnlyList<string> Properties);

/// <summary>Human-level comparison of two service definitions, by stable ids (not by position).</summary>
public static class DefinitionDiff
{
    private static readonly (string Area, string Path)[] Collections =
    [
        ("step", "journey.steps"),
        ("transition", "journey.transitions"),
        ("status", "journey.statusModel"),
        ("form", "forms"),
        ("assignment", "assignmentStrategies"),
        ("approval", "approvalPolicies"),
        ("slaPolicy", "sla.policies"),
        ("calendar", "sla.calendars"),
        ("action", "actions"),
        ("fee", "fees"),
        ("variable", "variables"),
        ("role", "org.roles"),
        ("team", "org.teams"),
        ("businessUnit", "org.businessUnits"),
        ("choice", "data.choices"),
    ];

    public static IReadOnlyList<DefinitionChange> Compare(ServiceDefinition from, ServiceDefinition to)
    {
        var a = Node(from);
        var b = Node(to);
        var result = new List<DefinitionChange>();

        foreach (var (area, path) in Collections)
            CompareCollection(result, area, Select(a, path), Select(b, path), "id", ignore: area == "form" ? new[] { "sections" } : Array.Empty<string>());

        // Form fields, keyed form.field, so a label change on one field shows as one entry.
        CompareCollection(result, "field", Fields(a), Fields(b), "key", ignore: []);

        // Tables and their columns.
        CompareCollection(result, "table", Select(a, "data.tables"), Select(b, "data.tables"), "logicalName", ignore: ["columns", "relationships"]);
        CompareCollection(result, "column", Columns(a), Columns(b), "key", ignore: []);

        // Metadata as one item.
        if (!ComponentJson.SameSpec(a["metadata"], b["metadata"]))
            result.Add(new("metadata", "metadata", DiffKind.Changed, null, ChangedProps(a["metadata"] as JsonObject, b["metadata"] as JsonObject, [])));

        return result;
    }

    private static JsonObject Node(ServiceDefinition d) => JsonNode.Parse(DefinitionJson.Write(d)) as JsonObject ?? new JsonObject();

    private static JsonArray Select(JsonObject root, string path)
    {
        JsonNode? n = root;
        foreach (var part in path.Split('.')) n = n?[part];
        return n as JsonArray ?? new JsonArray();
    }

    private static JsonArray Fields(JsonObject root) => new(Select(root, "forms").OfType<JsonObject>()
        .SelectMany(f => (f["sections"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
            .SelectMany(s => (s["fields"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
                .Select(fl => (JsonNode?)WithKey(fl, $"{(string?)f["id"]}.{(string?)fl["id"]}"))))
        .ToArray());

    private static JsonArray Columns(JsonObject root) => new(Select(root, "data.tables").OfType<JsonObject>()
        .SelectMany(t => (t["columns"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
            .Select(c => (JsonNode?)WithKey(c, $"{(string?)t["logicalName"]}.{(string?)c["logicalName"]}")))
        .ToArray());

    private static JsonObject WithKey(JsonObject item, string key)
    {
        var copy = (JsonObject)item.DeepClone();
        copy["key"] = key;
        return copy;
    }

    private static void CompareCollection(List<DefinitionChange> result, string area, JsonArray from, JsonArray to, string idProp, string[] ignore)
    {
        static Dictionary<string, JsonObject> ById(JsonArray arr, string idProp) => arr.OfType<JsonObject>()
            .Where(o => o[idProp] is not null).GroupBy(o => (string?)o[idProp] ?? "").ToDictionary(g => g.Key, g => g.First());
        var a = ById(from, idProp);
        var b = ById(to, idProp);

        foreach (var (id, item) in b.Where(kv => !a.ContainsKey(kv.Key)))
            result.Add(new(area, id, DiffKind.Added, Label(item), []));
        foreach (var (id, item) in a.Where(kv => !b.ContainsKey(kv.Key)))
            result.Add(new(area, id, DiffKind.Removed, Label(item), []));
        foreach (var (id, item) in b.Where(kv => a.ContainsKey(kv.Key)))
        {
            var props = ChangedProps(a[id], item, ignore);
            if (props.Count > 0) result.Add(new(area, id, DiffKind.Changed, Label(item), props));
        }
    }

    private static IReadOnlyList<string> ChangedProps(JsonObject? a, JsonObject? b, string[] ignore)
    {
        var keys = (a?.Select(p => p.Key) ?? Enumerable.Empty<string>()).Union(b?.Select(p => p.Key) ?? Enumerable.Empty<string>())
            .Where(k => !ignore.Contains(k) && k != "position" && k != "key").Order(StringComparer.Ordinal);
        return keys.Where(k => !ComponentJson.SameSpec(a?[k], b?[k])).ToList();
    }

    private static string? Label(JsonObject item) =>
        (string?)(item["name"] as JsonObject)?["en"] ?? (string?)(item["label"] as JsonObject)?["en"]
        ?? (string?)(item["displayName"] as JsonObject)?["en"] ?? (item["name"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null);
}
