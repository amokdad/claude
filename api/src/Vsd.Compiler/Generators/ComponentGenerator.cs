using System.Text.Json.Nodes;
using Vsd.Compiler.Components;
using Vsd.Domain.Definition;

namespace Vsd.Compiler.Generators;

/// <summary>
/// Base for generators that describe their output as <see cref="DeploymentComponent"/>s. Files are derived
/// from the components (one JSON file per kind) plus any target-specific extras, so plan and artifacts never disagree.
/// </summary>
public abstract class ComponentGenerator : IArtifactGenerator
{
    public abstract string Target { get; }

    protected abstract void Build(GeneratorContext ctx);

    protected virtual IEnumerable<GeneratedArtifact> ExtraArtifacts(GeneratorContext ctx) => [];

    public GeneratorOutput Compile(ServiceDefinition definition)
    {
        var ctx = new GeneratorContext(Target, definition);
        Build(ctx);
        var artifacts = ctx.Components
            .GroupBy(c => c.Kind)
            .Select(g => new GeneratedArtifact(Target, $"{Target}/{ctx.ServiceKey}/components/{g.Key}.json", ComponentJson.WriteComponents(g)))
            .Concat(ExtraArtifacts(ctx))
            .ToList();
        return new GeneratorOutput(ctx.Components.ToList(), artifacts, ctx.Issues.ToList());
    }

    public IEnumerable<GeneratedArtifact> Generate(ServiceDefinition definition) => Compile(definition).Artifacts;
}

/// <summary>Shared state for one generator run: naming, the component list and warnings.</summary>
public sealed class GeneratorContext(string target, ServiceDefinition definition)
{
    private readonly List<DeploymentComponent> _components = [];
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private readonly List<DefinitionIssue> _issues = [];
    private JsonObject? _definitionNode;

    public string Target { get; } = target;
    public ServiceDefinition Definition { get; } = definition;
    public string ServiceKey => Definition.Metadata.Id;
    public string Version => Definition.Versioning.Version;
    public string Prefix => Naming.Prefix(Definition);
    public string Slug => Naming.Slug(Definition.Metadata.Id);

    public IReadOnlyList<DeploymentComponent> Components => _components;
    public IReadOnlyList<DefinitionIssue> Issues => _issues;

    /// <summary>The definition as a JSON tree, for copying sub-documents (conditions, configs) verbatim.</summary>
    public JsonObject DefinitionNode => _definitionNode ??= (JsonNode.Parse(DefinitionJson.Write(Definition)) as JsonObject) ?? new JsonObject();

    /// <summary>Adds a component unless one with the same kind and key exists. Returns false on duplicates.</summary>
    public bool Add(string kind, string key, string displayName, object spec, params string[] dependsOn)
    {
        if (!_ids.Add(DeploymentComponent.ComponentId(kind, key))) return false;
        var node = spec as JsonObject ?? ComponentJson.From(spec);
        _components.Add(new DeploymentComponent(Target, kind, key, displayName, node, dependsOn.Length == 0 ? null : dependsOn.Distinct().ToList()));
        return true;
    }

    public bool Has(string kind, string key) => _ids.Contains(DeploymentComponent.ComponentId(kind, key));

    public void Warn(string code, string path, string message) =>
        _issues.Add(new DefinitionIssue(IssueSeverity.Warning, code, path, message));

    public void Info(string code, string path, string message) =>
        _issues.Add(new DefinitionIssue(IssueSeverity.Info, code, path, message));

    public static object? Label(LocalizedText? text) => text is null ? null : new { en = text.En, ar = text.Ar };
}

public static class Naming
{
    public static string Prefix(ServiceDefinition def) =>
        string.IsNullOrWhiteSpace(def.Data?.PublisherPrefix) ? "vsd" : def.Data!.PublisherPrefix.Trim().ToLowerInvariant();

    /// <summary>Lower-case letters and digits only, e.g. "tradeLicenseRenewal" -> "tradelicenserenewal".</summary>
    public static string Slug(string value) =>
        new string(value.ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());

    /// <summary>"tradeLicenseRenewal" -> "trade-license-renewal" (URLs, portal names).</summary>
    public static string Kebab(string value)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var ch in value.Trim())
        {
            if (char.IsUpper(ch) && sb.Length > 0 && sb[^1] != '-') sb.Append('-');
            if (char.IsAsciiLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        return sb.ToString().Trim('-');
    }

    /// <summary>"vsd_licenserenewal" -> "Licenserenewal"; used only as a last-resort display name.</summary>
    public static string Humanize(string logicalName)
    {
        var i = logicalName.IndexOf('_');
        var s = i >= 0 ? logicalName[(i + 1)..] : logicalName;
        return s.Length == 0 ? logicalName : char.ToUpperInvariant(s[0]) + s[1..];
    }

    /// <summary>Stable option value for a generated choice: 100000000 + a hash of the id, so reordering keeps values.</summary>
    public static long StableOptionValue(string id, ISet<long> used)
    {
        uint h = 2166136261;
        foreach (var ch in id) { h ^= ch; h *= 16777619; }
        var v = 100_000_000L + h % 900_000;
        while (!used.Add(v)) v++;
        return v;
    }

    /// <summary>Designer case number format ("REN-{yyyy}-{seq:6}") to a Dataverse autonumber format ("REN-{DATETIMEUTC:yyyy}-{SEQNUM:6}").</summary>
    public static string ToAutoNumberFormat(string format) =>
        System.Text.RegularExpressions.Regex.Replace(format, @"\{([^}:]+)(?::([^}]+))?\}", m =>
        {
            var token = m.Groups[1].Value;
            var arg = m.Groups[2].Success ? m.Groups[2].Value : null;
            return token.ToLowerInvariant() switch
            {
                "seq" or "seqnum" => $"{{SEQNUM:{arg ?? "6"}}}",
                "rand" or "randstring" => $"{{RANDSTRING:{arg ?? "6"}}}",
                "datetimeutc" => $"{{DATETIMEUTC:{arg ?? "yyyyMMdd"}}}",
                _ when arg is null && token.All(c => "yMdHhms".Contains(c)) => $"{{DATETIMEUTC:{token}}}",
                _ => m.Value,
            };
        });
}
