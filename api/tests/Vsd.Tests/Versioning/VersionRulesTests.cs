using Vsd.Compiler.Versioning;
using Vsd.Domain.Definition;
using Vsd.Domain.Services;

namespace Vsd.Tests.Versioning;

public class VersionRulesTests
{
    private static ServiceDefinition Sample() => DefinitionJson.Parse(TestPaths.TradeLicenseRenewal);

    [Theory]
    [InlineData(VersionStatus.Draft, VersionStatus.InReview, true)]
    [InlineData(VersionStatus.Draft, VersionStatus.Published, false)]
    [InlineData(VersionStatus.Approved, VersionStatus.Published, true)]
    [InlineData(VersionStatus.Published, VersionStatus.Draft, false)]
    [InlineData(VersionStatus.Published, VersionStatus.Retired, true)]
    [InlineData(VersionStatus.Retired, VersionStatus.Published, false)]
    public void Lifecycle_transitions(VersionStatus from, VersionStatus to, bool allowed) =>
        Assert.Equal(allowed, VersionRules.CanTransition(from, to));

    [Theory]
    [InlineData("1.2.0", "1.3.0")]
    [InlineData("2.9.4", "2.10.0")]
    [InlineData("1.0.0-beta", "1.1.0")]
    public void Next_minor(string from, string expected) => Assert.Equal(expected, VersionRules.NextMinor(from));

    [Fact]
    public void Migrating_in_flight_cases_needs_mapping_for_removed_steps()
    {
        var old = Sample();
        var next = Sample();
        next.Versioning.Version = "1.3.0";
        next.Versioning.InFlightPolicy = InFlightPolicy.MigrateAtNextStep;
        // Remove the "info" step and reroute its transitions to "review".
        next.Journey.Steps.RemoveAll(s => s.Id == "info");
        next.Journey.Transitions.RemoveAll(t => t.From == "info");
        foreach (var t in next.Journey.Transitions.Where(t => t.To == "info")) t.To = "rejected";

        var issues = VersionRules.PublishChecks(next, old);
        Assert.Contains(issues, i => i.Code == "stepMappingMissing" && i.Path.Contains("[info]"));

        next.Versioning.StepMapping = [new StepMapping { FromStepId = "info", ToStepId = "review" }];
        Assert.DoesNotContain(VersionRules.PublishChecks(next, old), i => i.Code.StartsWith("stepMapping"));

        next.Versioning.InFlightPolicy = InFlightPolicy.FinishOnOriginal;
        next.Versioning.StepMapping = null!;
        Assert.DoesNotContain(VersionRules.PublishChecks(next, old), i => i.Code.StartsWith("stepMapping"));
    }

    [Fact]
    public void Diff_reports_added_removed_and_changed_items_by_id()
    {
        var a = Sample();
        var b = Sample();
        b.Journey.Steps.First(s => s.Id == "review").SlaPolicyId = null!;
        b.Fees.RemoveAll(f => f.Id == "highRiskSurcharge");
        b.Forms[0].Sections[0].Fields[0].Label = new LocalizedText { En = "Changed", Ar = "تغيير" };
        b.Data.Tables.First(t => t.LogicalName == "vsd_violation").Columns.Add(new DataColumn { LogicalName = "vsd_new", Type = ColumnType.String, Mode = BindingMode.Owned });

        var diff = DefinitionDiff.Compare(a, b);

        Assert.Contains(diff, d => d.Area == "step" && d.Id == "review" && d.Change == DiffKind.Changed && d.Properties.Contains("slaPolicyId"));
        Assert.Contains(diff, d => d.Area == "fee" && d.Id == "highRiskSurcharge" && d.Change == DiffKind.Removed);
        Assert.Contains(diff, d => d.Area == "field" && d.Change == DiffKind.Changed && d.Properties.Contains("label"));
        Assert.Contains(diff, d => d.Area == "column" && d.Id == "vsd_violation.vsd_new" && d.Change == DiffKind.Added);
        Assert.DoesNotContain(diff, d => d.Area == "form" && d.Change == DiffKind.Changed); // field edits are reported per field
        Assert.Empty(DefinitionDiff.Compare(a, Sample()));
    }
}
