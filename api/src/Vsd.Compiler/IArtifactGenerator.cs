using Vsd.Compiler.Components;
using Vsd.Domain.Definition;

namespace Vsd.Compiler;

/// <summary>
/// A compiler back end. Each target (Dataverse schema, model-driven app, Power Pages site, ALM settings,
/// runtime config) is one generator. Generators must be pure: same definition in, same output out.
/// Deployment happens elsewhere (see <see cref="Deployment.DeploymentPlanner"/>).
/// </summary>
public interface IArtifactGenerator
{
    /// <summary>Short key, e.g. "dataverse", "powerpages".</summary>
    string Target { get; }

    IEnumerable<GeneratedArtifact> Generate(ServiceDefinition definition);

    /// <summary>Full output: deployable components (for plan/diff), files, and generator warnings.</summary>
    GeneratorOutput Compile(ServiceDefinition definition) => new([], Generate(definition).ToList(), []);
}

public sealed record GeneratorOutput(
    IReadOnlyList<DeploymentComponent> Components,
    IReadOnlyList<GeneratedArtifact> Artifacts,
    IReadOnlyList<DefinitionIssue> Issues);
