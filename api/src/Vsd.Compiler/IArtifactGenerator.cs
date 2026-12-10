using Vsd.Domain.Definition;

namespace Vsd.Compiler;

/// <summary>
/// A compiler back end. Each target (Dataverse solution, Power Pages site, runtime config) is one generator.
/// Generators must be pure: same definition in, same artifacts out. Deployment happens elsewhere.
/// </summary>
public interface IArtifactGenerator
{
    /// <summary>Short key, e.g. "dataverse", "powerpages".</summary>
    string Target { get; }

    IEnumerable<GeneratedArtifact> Generate(ServiceDefinition definition);
}
