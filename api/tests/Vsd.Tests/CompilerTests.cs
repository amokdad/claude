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
    public void Publish_checks_warn_about_missing_statuses_variables_choices_and_empty_subprocesses()
    {
        var clean = DefinitionValidator.Validate(Sample());
        Assert.DoesNotContain(clean, i => i.Code is "noStatuses" or "unknownVariable" or "unknownChoice" or "emptySubProcess");

        var def = Sample();
        def.Journey.StatusModel = [];
        foreach (var s in def.Journey.Steps) s.Status = null;
        def.Variables.RemoveAll(v => v.Id == "region");
        def.Data.Choices.Clear();
        def.SubProcesses = [new SubProcess
        {
            Id = "inspection",
            Name = new LocalizedText { En = "Inspection" },
            Journey = new Journey
            {
                StartStepId = "start",
                Steps = [new Step { Id = "start", Type = StepType.Start }, new Step { Id = "end", Type = StepType.End }],
                Transitions = [new Transition { Id = "t", From = "start", To = "end" }],
            },
        }];

        var issues = DefinitionValidator.Validate(def);

        Assert.Contains(issues, i => i.Code == "noStatuses" && i.Severity == IssueSeverity.Warning);
        Assert.Contains(issues, i => i.Code == "unknownVariable" && i.Message.Contains("var.region"));
        Assert.Contains(issues, i => i.Code == "unknownChoice" && i.Message.Contains("vsd_renewalperiod"));
        Assert.Contains(issues, i => i.Code == "emptySubProcess" && i.Path == "subProcesses[inspection]");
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
