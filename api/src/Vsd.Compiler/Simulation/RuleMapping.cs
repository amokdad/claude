using System.Text.Json;
using System.Text.Json.Nodes;
using Vsd.Compiler.Simulation.Rules;
using Vsd.Domain.Definition;

namespace Vsd.Compiler.Simulation;

/// <summary>Maps the generated definition model and JSON values into the portable rules model.</summary>
public static class RuleMapping
{
    public static RuleCondition? ToRule(Condition? c)
    {
        if (c is null) return null;
        var rule = new RuleCondition
        {
            Op = Camel(c.Op.ToString()),
            Left = c.Left,
            Operator = c.Operator is { } o ? Camel(o.ToString()) : null,
            RightRef = c.RightRef,
            Expression = c.Expression,
            Description = c.Description,
            Conditions = c.Conditions?.Select(ToRule).Where(x => x is not null).Select(x => x!).ToList(),
        };
        var right = FromJson(c.Right);
        // Right may also be written as { "ref": "path" }.
        if (c.Right is JsonElement { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty("ref", out var r) && r.ValueKind == JsonValueKind.String)
        {
            rule.RightRef ??= r.GetString();
            right = null;
        }
        rule.Right = right;
        return rule;
    }

    /// <summary>JsonElement / JsonNode / CLR value → normalized rule value.</summary>
    public static object? FromJson(object? value) => value switch
    {
        null => null,
        JsonElement e => FromElement(e),
        JsonNode n => FromNode(n),
        _ => RuleValues.Normalize(value),
    };

    public static object? FromElement(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number => e.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Array => e.EnumerateArray().Select(FromElement).ToList(),
        JsonValueKind.Object => e.GetRawText(),
        _ => null,
    };

    public static object? FromNode(JsonNode? n) => n switch
    {
        null => null,
        JsonArray a => a.Select(FromNode).ToList(),
        JsonObject o => o.ToJsonString(),
        JsonValue v => FromElement(v.Deserialize<JsonElement>()),
        _ => null,
    };

    public static string Camel(string s) => string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s[1..];
}
