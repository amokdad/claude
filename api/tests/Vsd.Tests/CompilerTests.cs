using Vsd.Compiler;
using Vsd.Compiler.Generators.Dataverse;
using Vsd.Compiler.Generators.PowerPages;
using Vsd.Compiler.Validation;
using Vsd.Domain.Definition;

namespace Vsd.Tests;

public class CompilerTests
{
    private static ServiceDefinition Sample() => DefinitionJson.Parse(TestPaths.TradeLicenseRenewal);

    [Fact]
    public void Sample_has_no_validation_errors()
    {
        var issues = DefinitionValidator.Validate(Sample());
        Assert.DoesNotContain(issues, i => i.Severity == IssueSeverity.Error);
    }

    [Fact]
    public void Broken_reference_is_reported()
    {
        var def = Sample();
        def.Journey.Steps.First(s => s.Id == "review").FormId = "doesNotExist";
        def.Journey.Transitions.Add(new Transition { Id = "bad", From = "review", To = "nowhere" });

        var issues = DefinitionValidator.Validate(def);

        Assert.Contains(issues, i => i.Code == "unknownRef" && i.Path.Contains("formId"));
        Assert.Contains(issues, i => i.Code == "unknownRef" && i.Path.Contains("[bad].to"));
    }

    [Fact]
    public void Compiler_runs_all_generators()
    {
        var compiler = new ServiceCompiler([new DataverseGenerator(), new PowerPagesGenerator()]);
        var result = compiler.Compile(Sample());

        Assert.True(result.Success);
        Assert.Contains(result.Artifacts, a => a.Target == "dataverse" && a.Path.EndsWith("schema-plan.json"));
        Assert.Contains(result.Artifacts, a => a.Target == "powerpages" && a.Path.EndsWith("security.json"));
        Assert.Contains(result.Artifacts, a => a.Content.Contains("License applicant"));
    }

    [Fact]
    public void Compiler_filters_targets()
    {
        var compiler = new ServiceCompiler([new DataverseGenerator(), new PowerPagesGenerator()]);
        var result = compiler.Compile(Sample(), ["powerpages"]);
        Assert.All(result.Artifacts, a => Assert.Equal("powerpages", a.Target));
    }
}
