using Vsd.Compiler.Validation;
using Vsd.Domain.Definition;

namespace Vsd.Compiler;

public sealed class ServiceCompiler(IEnumerable<IArtifactGenerator> generators)
{
    public IReadOnlyList<string> Targets => generators.Select(g => g.Target).ToList();

    /// <summary>Validates, then runs every generator (or only <paramref name="targets"/>). Generators do not run if validation has errors.</summary>
    public CompilationResult Compile(ServiceDefinition definition, IReadOnlyCollection<string>? targets = null)
    {
        var issues = DefinitionValidator.Validate(definition);
        if (issues.Any(i => i.Severity == IssueSeverity.Error))
            return new CompilationResult(false, issues, []);

        var artifacts = generators
            .Where(g => targets is null || targets.Count == 0 || targets.Contains(g.Target, StringComparer.OrdinalIgnoreCase))
            .SelectMany(g => g.Generate(definition))
            .ToList();
        return new CompilationResult(true, issues, artifacts);
    }
}
