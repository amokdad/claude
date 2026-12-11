using System.IO.Compression;
using System.Text.Json.Nodes;
using Vsd.Compiler;
using Vsd.Compiler.Components;
using Vsd.Compiler.Deployment;
using Vsd.Compiler.Generators;
using Vsd.Domain.Definition;

namespace Vsd.Tests.Compiler;

public class GeneratorTests
{
    private static ServiceDefinition Sample() => DefinitionJson.Parse(TestPaths.TradeLicenseRenewal);

    private static CompilationResult CompileSample(ServiceDefinition? def = null) =>
        new ServiceCompiler(DependencyInjection.AllGenerators()).Compile(def ?? Sample());

    private static DeploymentComponent One(CompilationResult r, string kind, string key) =>
        Assert.Single(r.Components!, c => c.Kind == kind && c.Key == key);

    [Fact]
    public void All_targets_produce_components_and_files()
    {
        var r = CompileSample();
        Assert.True(r.Success);
        foreach (var target in new[] { "dataverse", "modeldriven", "powerpages", "alm", "runtime" })
        {
            Assert.Contains(r.Components!, c => c.Target == target);
            Assert.Contains(r.Artifacts, a => a.Target == target);
        }
        // Component keys are unique per kind.
        Assert.Equal(r.Components!.Count, r.Components!.Select(c => c.Id).Distinct().Count());
    }

    [Fact]
    public void Compilation_is_deterministic()
    {
        var a = CompileSample();
        var b = CompileSample();
        Assert.Equal(a.Components!.Select(c => c.Id + c.Hash), b.Components!.Select(c => c.Id + c.Hash));
    }

    [Fact]
    public void Dataverse_schema_has_tables_columns_choices_and_relationships()
    {
        var r = CompileSample();
        var table = One(r, "table", "vsd_licenserenewal");
        Assert.Equal("UserOwned", (string?)table.Spec["ownership"]);
        Assert.Equal("تجديد الرخصة", (string?)table.Spec["displayName"]!["ar"]);

        Assert.True(One(r, "table", "account").IsBound);

        var autoNumber = One(r, "column", "vsd_licenserenewal.vsd_name");
        Assert.Equal("REN-{DATETIMEUTC:yyyy}-{SEQNUM:6}", (string?)autoNumber.Spec["autoNumberFormat"]);

        var choiceCol = One(r, "column", "vsd_licenserenewal.vsd_renewalperiod");
        Assert.Equal("Picklist", (string?)choiceCol.Spec["type"]);
        Assert.Contains("choice:vsd_renewalperiod", choiceCol.DependsOn!);

        var choice = One(r, "choice", "vsd_renewalperiod");
        Assert.Equal(3, choice.Spec["options"]!.AsArray().Count);

        Assert.Equal("DateOnly", (string?)One(r, "column", "vsd_inspection.vsd_visitdate").Spec["format"]);
        Assert.Equal("ManyToOne", (string?)One(r, "relationship", "vsd_account_licenserenewal").Spec["type"]);
        Assert.Contains(r.Components!, c => c.Kind == "relationship" && c.Key == "vsd_tradelicense_vsd_licenserenewal_vsd_licenseid");
    }

    [Fact]
    public void Case_table_gets_version_status_and_step_columns()
    {
        var r = CompileSample();
        Assert.Contains(r.Components!, c => c.Kind == "column" && c.Key == "vsd_licenserenewal.vsd_serviceversion");
        Assert.Contains(r.Components!, c => c.Kind == "column" && c.Key == "vsd_licenserenewal.vsd_currentstepid");
        var status = One(r, "choice", "vsd_tradelicenserenewalstatus");
        Assert.Contains(status.Spec["options"]!.AsArray(), o => (string?)o!["statusId"] == "underReview");
    }

    [Fact]
    public void Missing_auto_number_column_is_generated_from_case_number_format()
    {
        var def = Sample();
        var table = def.Data.Tables.First(t => t.LogicalName == "vsd_licenserenewal");
        table.Columns.First(c => c.LogicalName == "vsd_name").Type = ColumnType.String;
        table.Columns.First(c => c.LogicalName == "vsd_name").AutoNumberFormat = null!;
        var r = CompileSample(def);
        var col = One(r, "column", "vsd_licenserenewal.vsd_requestid");
        Assert.Equal("REN-{DATETIMEUTC:yyyy}-{SEQNUM:6}", (string?)col.Spec["autoNumberFormat"]);
    }

    [Theory]
    [InlineData("REN-{yyyy}-{seq:6}", "REN-{DATETIMEUTC:yyyy}-{SEQNUM:6}")]
    [InlineData("TL{yyMM}{seq}", "TL{DATETIMEUTC:yyMM}{SEQNUM:6}")]
    [InlineData("X-{RANDSTRING:4}", "X-{RANDSTRING:4}")]
    public void Case_number_format_maps_to_dataverse_autonumber(string input, string expected) =>
        Assert.Equal(expected, Naming.ToAutoNumberFormat(input));

    [Fact]
    public void Security_roles_get_table_privileges_and_teams_map_roles()
    {
        var r = CompileSample();
        var reviewer = One(r, "securityRole", "Licensing reviewer");
        Assert.False(reviewer.IsBound);
        var privileges = reviewer.Spec["privileges"]!.AsArray();
        Assert.Contains(privileges, p => (string?)p!["table"] == "vsd_licenserenewal");
        Assert.Contains(privileges, p => (string?)p!["table"] == "vsd_serviceconfig" && (string?)p!["depth"] == "Organization");

        Assert.True(One(r, "securityRole", "Field inspector").IsBound);
        var team = One(r, "team", "teamInspectors");
        Assert.Contains("Field inspector", team.Spec["securityRoles"]!.AsArray().Select(x => (string?)x));
        Assert.Contains(r.Components!, c => c.Kind == "queue" && c.Key == "teamInspectors");
    }

    [Fact]
    public void Model_driven_app_has_sitemap_forms_views_and_bpf()
    {
        var r = CompileSample();
        var app = One(r, "appModule", "vsd_tradelicenserenewal");
        Assert.Contains("vsd_licenserenewal", app.Spec["tables"]!.AsArray().Select(x => (string?)x));
        Assert.Contains(r.Components!, c => c.Kind == "form" && c.Key == "vsd_licenserenewal.reviewForm");
        Assert.Contains(r.Components!, c => c.Kind == "view" && c.Key == "vsd_licenserenewal.mine");
        var open = One(r, "view", "vsd_licenserenewal.open");
        Assert.Contains("operator=\"in\"", (string?)open.Spec["fetchXml"]);

        var bpf = One(r, "bpf", "vsd_tradelicenserenewalbpf");
        var stages = bpf.Spec["stages"]!.AsArray().Select(s => (string?)s!["stepId"]).ToList();
        Assert.Equal("submit", stages[0]);
        Assert.Contains("review", stages);
        Assert.Contains("approve", stages);
        Assert.DoesNotContain("noc", stages); // system step
    }

    [Fact]
    public void Power_pages_has_multistep_form_permissions_dashboard_settings_and_snippets()
    {
        var r = CompileSample();
        var form = One(r, "multistepForm", "trade-license-renewal-renewal-application");
        Assert.Equal(3, form.Spec["steps"]!.AsArray().Count);

        var perm = One(r, "tablePermission", "Renewals - own account");
        Assert.Equal("Account", (string?)perm.Spec["scope"]);
        Assert.Equal(756150002, (int)perm.Spec["scopeValue"]!);
        var parent = One(r, "tablePermission", "Renewal notes");
        Assert.Contains("tablePermission:Renewals - own account", parent.DependsOn!);

        Assert.Contains(r.Components!, c => c.Kind == "webRole" && c.Key == "License applicant");
        Assert.Contains(r.Components!, c => c.Kind == "webPage" && c.Key == "/trade-license-renewal/my-requests/");
        var mine = One(r, "webPage", "/trade-license-renewal/my-requests/");
        Assert.Equal("MyRequests", (string?)mine.Spec["template"]);
        Assert.Equal("vsd_applicantid", (string?)mine.Spec["dashboard"]!["applicantColumn"]);
        var details = One(r, "webPage", "/trade-license-renewal/request/");
        Assert.Equal("RequestDetails", (string?)details.Spec["template"]);
        Assert.Contains(details.Spec["fields"]!.AsArray(), f => (string?)f!["column"] == "vsd_renewalperiod");
        // The "info" step (back with the applicant) opens the request from ?id= and carries the hidden action field.
        var info = One(r, "basicForm", "trade-license-renewal-additional-info");
        Assert.Equal("id", (string?)info.Spec["recordSource"]!["parameter"]);
        Assert.Equal("vsd_applicantaction", (string?)info.Spec["hiddenAction"]);
        Assert.Equal("vsd_applicantid", (string?)form.Spec["associatePortalUser"]);
        Assert.True((bool?)One(r, "webPage", "/trade-license-renewal/info/").Spec["returnsToRequest"]);
        Assert.Equal("true", (string?)One(r, "siteSetting", "Webapi/vsd_licenserenewal/enabled").Spec["value"]);

        var title = One(r, "contentSnippet", "tradeLicenseRenewal/title");
        Assert.Equal("تجديد الرخصة التجارية", (string?)title.Spec["value"]!["ar"]);
    }

    [Fact]
    public void Alm_has_environment_variables_connection_references_and_settings_file()
    {
        var r = CompileSample();
        var active = One(r, "environmentVariable", "vsd_tradelicenserenewal_activeversion");
        Assert.Equal("1.2.0", (string?)active.Spec["defaultValue"]);
        Assert.Contains(r.Components!, c => c.Kind == "environmentVariable" && c.Key == "vsd_municipality_baseurl");
        Assert.Contains(r.Components!, c => c.Kind == "connectionReference" && c.Key == "vsd_nationalid");
        Assert.Contains(r.Components!, c => c.Kind == "connectionReference" && c.Key == "vsd_email");

        var settings = JsonNode.Parse(Assert.Single(r.Artifacts, a => a.Path.EndsWith("deployment-settings.json")).Content)!;
        Assert.NotEmpty(settings["EnvironmentVariables"]!.AsArray());
        Assert.NotEmpty(settings["ConnectionReferences"]!.AsArray());
    }

    [Fact]
    public void Runtime_rows_are_keyed_by_version_and_retained()
    {
        var r = CompileSample();
        var rows = r.Components!.Where(c => c.Kind == "configRecord").ToList();
        Assert.All(rows, c => Assert.Contains("tradeLicenseRenewal@1.2.0", c.Key));
        Assert.All(rows, c => Assert.True((bool)c.Spec["retainOnRemoval"]!));
        var service = Assert.Single(rows);
        Assert.Equal("vsd_serviceconfig/tradeLicenseRenewal@1.2.0/service", service.Key);
        Assert.Equal("tradeLicenseRenewal", (string?)service.Spec["serviceKey"]);
        Assert.Contains("\"journey\"", (string?)service.Spec["definition"]);
        Assert.Equal("FinishOnOriginal", (string?)service.Spec["inFlightPolicy"]);
    }

    [Fact]
    public void Generator_warnings_are_reported()
    {
        var r = CompileSample();
        // vsd_activity is referenced by a lookup but not modelled.
        Assert.Contains(r.Issues, i => i.Code == "lookupTargetUnknown" && i.Message.Contains("vsd_activity"));
        Assert.Contains(r.Issues, i => i.Code == "choiceWithoutOptions");
    }

    [Fact]
    public void Solution_package_contains_solution_files_manifest_and_settings()
    {
        var def = Sample();
        var r = CompileSample(def);
        foreach (var managed in new[] { false, true })
        {
            using var zip = new ZipArchive(new MemoryStream(SolutionPackager.Package(def, r, managed)));
            var names = zip.Entries.Select(e => e.FullName).ToList();
            Assert.Contains("solution/solution.xml", names);
            Assert.Contains("solution/customizations.xml", names);
            Assert.Contains("manifest.json", names);
            Assert.Contains("deployment-settings.json", names);
            Assert.Contains(names, n => n.StartsWith("artifacts/powerpages/"));
            using var reader = new StreamReader(zip.GetEntry("solution/solution.xml")!.Open());
            var xml = reader.ReadToEnd();
            Assert.Contains($"<Managed>{(managed ? 1 : 0)}</Managed>", xml);
            Assert.Contains("<Version>1.2.0.0</Version>", xml);
        }
    }

    [Fact]
    public void Portal_service_without_permissions_gets_applicant_access_and_the_applicant_columns()
    {
        var def = DefinitionJson.Parse(TestPaths.TradeLicenseRenewal);
        foreach (var role in def.Org.Roles) { role.WebRoles = null; role.TablePermissions = null; }
        var r = new ServiceCompiler(Vsd.Compiler.DependencyInjection.AllGenerators()).Compile(def);

        var mine = One(r, "tablePermission", "tradeLicenseRenewal - my requests");
        Assert.Equal("Contact", (string?)mine.Spec["scope"]);
        Assert.Equal("vsd_licenserenewal_applicant", (string?)mine.Spec["relationship"]);
        var notes = One(r, "tablePermission", "tradeLicenseRenewal - request notes");
        Assert.Equal("annotation", (string?)notes.Spec["table"]);
        Assert.Equal("tradeLicenseRenewal - my requests", (string?)notes.Spec["parentPermission"]);
        One(r, "tablePermission", "tradeLicenseRenewal - submit");

        var lookup = One(r, "column", "vsd_licenserenewal.vsd_applicantid");
        Assert.Equal("Lookup", (string?)lookup.Spec["type"]);
        Assert.Equal("contact", (string?)One(r, "relationship", "vsd_licenserenewal_applicant").Spec["referencedTable"]);
        One(r, "column", "vsd_licenserenewal.vsd_applicantaction");
    }

    [Fact]
    public void Back_office_app_has_the_work_item_inbox()
    {
        var r = CompileSample();
        Assert.Equal("vsd_/workitem/actions.html", (string?)One(r, "webResource", "vsd_/workitem/actions.html").Spec["name"]);
        var form = One(r, "form", "vsd_workitem.inbox");
        Assert.Equal("vsd_/workitem/actions.html", (string?)form.Spec["tabs"]![0]!["webResource"]!["name"]);
        Assert.Contains("eq-userid", (string?)One(r, "view", "vsd_workitem.my-work").Spec["fetchXml"]);
        Assert.Contains("eq-userteams", (string?)One(r, "view", "vsd_workitem.team-work").Spec["fetchXml"]);
        Assert.Contains("vsd_claimrequired", (string?)One(r, "view", "vsd_workitem.to-claim").Spec["fetchXml"]);
        var app = r.Components!.Single(c => c.Kind == "appModule");
        Assert.Contains("vsd_workitem", app.Spec["tables"]!.AsArray().Select(t => (string?)t));
        Assert.Contains("form:vsd_workitem.inbox", app.DependsOn!);
    }
}
