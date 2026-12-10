using System.Text.Json.Serialization;
using Vsd.Compiler.Components;

namespace Vsd.Compiler;

/// <summary>One generated file (solution component XML/JSON, Power Pages YAML, plugin config row, ...).</summary>
public sealed record GeneratedArtifact(string Target, string Path, string Content, string ContentType = "application/json");

public sealed record CompilationResult(
    bool Success,
    IReadOnlyList<DefinitionIssue> Issues,
    IReadOnlyList<GeneratedArtifact> Artifacts,
    [property: JsonIgnore] IReadOnlyList<DeploymentComponent>? Components = null)
{
    /// <summary>Component counts per target and kind, e.g. dataverse/table: 4.</summary>
    public IReadOnlyDictionary<string, int> Summary =>
        (Components ?? []).GroupBy(c => $"{c.Target}/{c.Kind}").OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count());
}

public enum IssueSeverity { Error, Warning, Info }

/// <summary>A validation finding. Path is a JSON-pointer-like location, e.g. journey.steps[review].formId.</summary>
public sealed record DefinitionIssue(IssueSeverity Severity, string Code, string Path, string Message);
