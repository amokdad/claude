using Vsd.Dataverse;
using Vsd.Domain.Definition;

namespace Vsd.Tests.Dataverse;

public class DriftDetectorTests
{
    private static ServiceDefinition Sample() => DefinitionJson.Parse(TestPaths.TradeLicenseRenewal);

    private static IReadOnlyList<DriftItem> Detect(ServiceDefinition def) =>
        DriftDetector.Detect(def, SampleDataverseConnector.Metadata, SampleDataverseConnector.Org);

    [Fact]
    public void Sample_against_sample_environment_has_only_the_expiry_date_drift()
    {
        var items = Detect(Sample());

        Assert.DoesNotContain(items, i => i.Severity == DriftDetector.Error);
        var warning = Assert.Single(items, i => i.Severity == DriftDetector.Warning);
        Assert.Equal("columnTypeChanged", warning.Code);
        Assert.Equal("vsd_tradelicense.vsd_expirydate", warning.Target);
        Assert.Equal("date", warning.Expected);
        Assert.Equal("datetime", warning.Actual);
    }

    [Fact]
    public void Owned_roles_report_what_deploy_will_create()
    {
        var items = Detect(Sample());
        Assert.Contains(items, i => i.Code == "securityRoleCreated" && i.Message.Contains("Licensing reviewer"));
        Assert.Contains(items, i => i.Code == "webRoleCreated" && i.Message.Contains("License applicant"));
    }

    [Fact]
    public void Missing_bound_column_is_an_error()
    {
        var def = Sample();
        def.Data.Tables.Single(t => t.LogicalName == "vsd_tradelicense").Columns.Add(
            new DataColumn { LogicalName = "vsd_doesnotexist", Type = ColumnType.String, Mode = BindingMode.Bound });

        Assert.Contains(Detect(def), i => i.Code == "boundColumnMissing" && i.Target == "vsd_tradelicense.vsd_doesnotexist");
    }

    [Fact]
    public void Owned_table_that_collides_with_a_system_table_is_an_error()
    {
        var def = Sample();
        def.Data.Tables.Single(t => t.LogicalName == "account").Mode = BindingMode.Owned;

        Assert.Contains(Detect(def), i => i.Code == "ownedCollision" && i.Target == "account");
    }

    [Fact]
    public void Owned_column_with_a_different_existing_type_is_an_error()
    {
        var def = Sample();
        def.Data.Tables.Single(t => t.LogicalName == "vsd_tradelicense").Columns.Add(
            new DataColumn { LogicalName = "vsd_activity", Type = ColumnType.String, Mode = BindingMode.Owned });

        Assert.Contains(Detect(def), i => i.Code == "ownedTypeConflict" && i.Actual == "choice");
    }

    [Fact]
    public void Status_mapping_to_a_missing_option_value_is_an_error()
    {
        var def = Sample();
        def.Data.StatusMappings.Add(new StatusMapping { StatusId = "completed", Table = "vsd_tradelicense", Mode = BindingMode.Bound, Value = 999 });
        def.Data.StatusMappings.Add(new StatusMapping { StatusId = "nope", Table = "vsd_tradelicense", Mode = BindingMode.Bound, Value = 1 });

        var items = Detect(def);
        Assert.Contains(items, i => i.Code == "statusValueMissing");
        Assert.Contains(items, i => i.Code == "statusUnknown");
    }

    [Fact]
    public void Owned_status_option_that_already_exists_is_reused()
    {
        var def = Sample();
        def.Data.StatusMappings.Add(new StatusMapping
        {
            StatusId = "rejected", Table = "vsd_tradelicense", Mode = BindingMode.Owned, Label = new LocalizedText { En = "Suspended" },
        });

        Assert.Contains(Detect(def), i => i.Code == "statusOptionExists" && i.Severity == DriftDetector.Info);
    }

    [Fact]
    public void Bound_team_and_security_role_missing_are_errors()
    {
        var def = Sample();
        def.Org.Teams.Add(new Team { Id = "ghost", Name = "Ghost team", Type = TeamType.Owner, Mode = BindingMode.Bound });
        def.Org.Roles.Single(r => r.Id == "manager").DataverseSecurityRoles.Add("No such role");

        var items = Detect(def);
        Assert.Contains(items, i => i.Code == "boundTeamMissing" && i.Target == "ghost");
        Assert.Contains(items, i => i.Code == "securityRoleMissing" && i.Target == "manager");
    }

    [Fact]
    public void Owned_team_that_already_exists_suggests_binding()
    {
        var def = Sample();
        def.Org.Teams.Single(t => t.Id == "teamReviewersNorth").Mode = BindingMode.Owned;

        Assert.Contains(Detect(def), i => i.Code == "ownedTeamExists");
    }
}
