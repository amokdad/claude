using System.Text.Json.Nodes;
using Vsd.Compiler;
using Vsd.Compiler.Components;
using Vsd.Compiler.Deployment;
using Vsd.Domain.Definition;

namespace Vsd.Tests.Deployment;

public class PlannerTests
{
    private static IReadOnlyList<DeploymentComponent> Components(Action<ServiceDefinition>? change = null)
    {
        var def = DefinitionJson.Parse(TestPaths.TradeLicenseRenewal);
        change?.Invoke(def);
        return new ServiceCompiler(DependencyInjection.AllGenerators()).Compile(def).Components!;
    }

    private static LiveState Live(IEnumerable<DeploymentComponent> components) =>
        new(components.ToDictionary(c => c.Id, c => new LiveComponent(c.Kind, c.Key, c.Spec)), new HashSet<string> { "*" });

    [Fact]
    public void First_deploy_creates_owned_and_references_bound()
    {
        var desired = Components();
        var bound = desired.Where(c => c.IsBound);
        var plan = DeploymentPlanner.Plan("svc", "1.2.0", "Dev", desired, [], Live(bound));
        Assert.Equal(desired.Count(c => !c.IsBound), plan.Summary.Create);
        Assert.All(plan.Changes.Where(c => c.Action == ChangeAction.Reference), c => Assert.Contains(desired, d => d.Id == c.Id && d.IsBound));
        Assert.True(plan.CanDeploy);
        Assert.False(plan.RequiresAcknowledgement);
    }

    [Fact]
    public void Missing_bound_table_blocks()
    {
        var desired = Components();
        var live = Live(desired.Where(c => c.IsBound && c.Key != "account"));
        var plan = DeploymentPlanner.Plan("svc", "1.2.0", "Dev", desired, [], live);
        Assert.Contains(plan.Warnings, w => w.Severity == PlanSeverity.Blocking && w.Code == "boundMissing" && w.Key == "account");
        Assert.False(plan.CanDeploy);
    }

    [Fact]
    public void Redeploying_the_same_design_changes_nothing()
    {
        var desired = Components();
        var plan = DeploymentPlanner.Plan("svc", "1.2.0", "Dev", desired, desired, Live(desired));
        Assert.False(plan.Summary.HasChanges);
        Assert.Empty(plan.Warnings);
    }

    [Fact]
    public void Changed_column_is_an_update_with_property_diff()
    {
        var before = Components();
        var after = Components(d => d.Data.Tables.First(t => t.LogicalName == "vsd_violation").Columns.First(c => c.LogicalName == "vsd_code").MaxLength = 80);
        var plan = DeploymentPlanner.Plan("svc", "1.2.1", "Dev", after, before, Live(before));
        var change = Assert.Single(plan.Changes, c => c.Action == ChangeAction.Update && c.Kind == "column");
        Assert.Equal("vsd_violation.vsd_code", change.Key);
        Assert.Equal(new PropertyChange("maxLength", "50", "80"), Assert.Single(change.Changes));
    }

    [Fact]
    public void Wider_live_column_not_deployed_by_us_is_kept()
    {
        var desired = Components();
        var wider = Components(d => d.Data.Tables.First(t => t.LogicalName == "vsd_violation").Columns.First(c => c.LogicalName == "vsd_code").MaxLength = 100);
        var plan = DeploymentPlanner.Plan("svc", "1.2.1", "Dev", desired, [], Live(wider));
        Assert.DoesNotContain(plan.Warnings, w => w.Code == "columnShrink");
        Assert.Contains(plan.Changes, c => c.Key == "vsd_violation.vsd_code" && c.Action == ChangeAction.NoChange);
    }

    [Fact]
    public void Wider_runtime_platform_column_is_never_shrunk()
    {
        var desired = Components();
        var hash = desired.Single(c => c.Kind == "column" && c.Key == "vsd_serviceconfig.vsd_definitionhash");
        var wide = (System.Text.Json.Nodes.JsonObject)hash.Spec.DeepClone();
        wide["maxLength"] = 100;
        var deployed = desired.Select(c => c == hash ? c with { Spec = wide } : c).ToList();
        var plan = DeploymentPlanner.Plan("svc", "1.2.1", "Dev", desired, deployed, Live(deployed));
        Assert.DoesNotContain(plan.Warnings, w => w.Code == "columnShrink");
        Assert.Contains(plan.Changes, c => c.Key == hash.Key && c.Action == ChangeAction.NoChange);
    }

    [Fact]
    public void Kept_wider_runtime_column_is_not_reported_as_drift()
    {
        var desired = Components();
        var hash = desired.Single(c => c.Kind == "column" && c.Key == "vsd_serviceconfig.vsd_definitionhash");
        var wide = (System.Text.Json.Nodes.JsonObject)hash.Spec.DeepClone();
        wide["maxLength"] = 100;
        var live = desired.Select(c => c == hash ? c with { Spec = wide } : c).ToList();
        var plan = DeploymentPlanner.Plan("svc", "1.2.1", "Dev", desired, desired, Live(live));
        Assert.DoesNotContain(plan.Warnings, w => w.Key == hash.Key);
        Assert.Equal(0, plan.Summary.Drifted);
    }

    [Fact]
    public void Column_type_change_blocks_and_shrink_warns()
    {
        var before = Components();
        var typeChange = Components(d => d.Data.Tables.First(t => t.LogicalName == "vsd_licenserenewal").Columns.First(c => c.LogicalName == "vsd_employees").Type = ColumnType.Decimal);
        var plan = DeploymentPlanner.Plan("svc", "1.3.0", "Dev", typeChange, before, Live(before));
        Assert.Contains(plan.Warnings, w => w.Code == "columnTypeChange" && w.Severity == PlanSeverity.Blocking);

        var shrink = Components(d => d.Data.Tables.First(t => t.LogicalName == "vsd_violation").Columns.First(c => c.LogicalName == "vsd_code").MaxLength = 10);
        plan = DeploymentPlanner.Plan("svc", "1.3.0", "Dev", shrink, before, Live(before));
        Assert.Contains(plan.Warnings, w => w.Code == "columnShrink" && w.Severity == PlanSeverity.Warning);
    }

    [Fact]
    public void Drift_is_detected_when_environment_differs_from_last_deploy()
    {
        var desired = Components();
        var live = desired.ToDictionary(c => c.Id, c => new LiveComponent(c.Kind, c.Key, c.Spec));
        var col = desired.First(c => c.Key == "vsd_violation.vsd_code");
        var edited = (JsonObject)col.Spec.DeepClone();
        edited["maxLength"] = 500;
        live[col.Id] = new LiveComponent(col.Kind, col.Key, edited);
        var removed = desired.First(c => c.Kind == "view");
        live.Remove(removed.Id);

        var plan = DeploymentPlanner.Plan("svc", "1.2.0", "Dev", desired, desired, new LiveState(live, new HashSet<string> { "*" }));

        Assert.Equal(2, plan.Summary.Drifted);
        Assert.Contains(plan.Warnings, w => w.Code == "drift" && w.Key == col.Key && w.Message.Contains("maxLength"));
        Assert.Contains(plan.Warnings, w => w.Code == "driftDeleted" && w.Key == removed.Key);
        Assert.Contains(plan.Changes, c => c.Action == ChangeAction.Update && c.Key == col.Key);
        Assert.Contains(plan.Changes, c => c.Action == ChangeAction.Create && c.Key == removed.Key);
        Assert.True(plan.RequiresAcknowledgement);
    }

    [Fact]
    public void New_version_retains_runtime_rows_of_old_version_and_warns_on_data_loss()
    {
        var v1 = Components();
        var v2 = Components(d =>
        {
            d.Versioning.Version = "1.3.0";
            d.Data.Tables.RemoveAll(t => t.LogicalName == "vsd_violation");
        });
        var plan = DeploymentPlanner.Plan("svc", "1.3.0", "Dev", v2, v1, Live(v1));

        Assert.Contains(plan.Changes, c => c.Action == ChangeAction.Retain && c.Key.Contains("@1.2.0"));
        Assert.DoesNotContain(plan.Changes, c => c.Action == ChangeAction.Delete && c.Kind == "configRecord");
        Assert.Contains(plan.Changes, c => c.Action == ChangeAction.Create && c.Key.Contains("@1.3.0"));
        Assert.Contains(plan.Changes, c => c.Action == ChangeAction.Delete && c.Kind == "table" && c.Key == "vsd_violation");
        Assert.Contains(plan.Warnings, w => w.Code == "dataLoss" && w.Key == "vsd_violation");
    }

    [Fact]
    public void Apply_order_puts_dependencies_first()
    {
        var desired = Components();
        var plan = DeploymentPlanner.Plan("svc", "1.2.0", "Dev", desired, [], Live(desired.Where(c => c.IsBound)));
        var order = DeploymentPlanner.ApplyOrder(plan, desired).Select(c => c.Id).ToList();
        int At(string id) => order.IndexOf(id);
        Assert.True(At("table:vsd_licenserenewal") < At("column:vsd_licenserenewal.vsd_name"));
        Assert.True(At("choice:vsd_renewalperiod") < At("column:vsd_licenserenewal.vsd_renewalperiod"));
        Assert.True(At("webRole:License applicant") < At("tablePermission:Renewals - own account"));
        Assert.True(At("tablePermission:Renewals - own account") < At("tablePermission:Renewal notes"));
    }
}
