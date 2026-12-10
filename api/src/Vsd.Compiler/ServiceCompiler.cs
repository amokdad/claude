using Vsd.Compiler.Validation;
using Vsd.Domain.Definition;

namespace Vsd.Compiler;

public sealed class ServiceCompiler(IEnumerable<IArtifactGenerator> generators)
{
    public IReadOnlyList<string> Targets => generators.Select(g => g.Target).ToList();

    /// <summary>Validates, then runs every generator (or only <paramref name="targets"/>). Generators do not run if validation has errors.</summary>
    public CompilationResult Compile(ServiceDefinition definition, IReadOnlyCollection<string>? targets = null)
    {
        var issues = DefinitionValidator.Validate(definition).ToList();
        if (issues.Any(i => i.Severity == IssueSeverity.Error))
            return new CompilationResult(false, issues, [], []);

        // Case table and owned columns implied by the forms (a service designed from scratch has no data model yet).
        definition = ImplicitDataModel.Complete(definition);

        var outputs = generators
            .Where(g => targets is null || targets.Count == 0 || targets.Contains(g.Target, StringComparer.OrdinalIgnoreCase))
            .Select(g => g.Compile(definition))
            .ToList();

        issues.AddRange(outputs.SelectMany(o => o.Issues));
        return new CompilationResult(
            true,
            issues,
            outputs.SelectMany(o => o.Artifacts).ToList(),
            outputs.SelectMany(o => o.Components).ToList());
    }
}
