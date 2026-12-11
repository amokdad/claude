using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;
using Microsoft.Xrm.Sdk.Metadata;
using Vsd.Compiler;
using Vsd.Compiler.Components;
using Vsd.Compiler.Deployment;
using Vsd.Dataverse;
using Vsd.Domain.Definition;
using Vsd.Infrastructure.Deployment.Dataverse;
using Vsd.Compiler.Generators.Runtime;

namespace Vsd.Tests.Deployment;

public class DataverseTargetTests
{
    private static readonly DeploymentEnvironmentInfo Env = new("dv", "Dataverse", "dataverse", null, false);

    private static IReadOnlyList<DeploymentComponent> Components() =>
        new ServiceCompiler(Vsd.Compiler.DependencyInjection.AllGenerators()).Compile(DefinitionJson.Parse(TestPaths.TradeLicenseRenewal)).Components!;

    private static PlannedChange Create(DeploymentComponent c) => new(ChangeAction.Create, c.Target, c.Kind, c.Key, c.DisplayName, []);

    private sealed class FakeExecutor : IDataverseRequestExecutor
    {
        public List<OrganizationRequest> Sent { get; } = [];
        public Func<OrganizationRequest, OrganizationResponse>? Handler { get; init; }
        public Task<OrganizationResponse> ExecuteAsync(OrganizationRequest request, CancellationToken ct)
        {
            Sent.Add(request);
            return Task.FromResult(Handler?.Invoke(request) ?? new OrganizationResponse());
        }
    }

    private sealed class FakeConnector(params string[] tables) : IDataverseConnector
    {
        public bool IsConfigured => true;
        public Task<DataverseIdentity> WhoAmIAsync(CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<DataverseTableInfo>> ListTablesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DataverseTableInfo>>(tables.Select(t => new DataverseTableInfo(t, t, true)).ToList());
        public Task<CatalogMetadata> ReadMetadataAsync(MetadataImportOptions options, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<OrgDirectory> ReadOrgAsync(CancellationToken ct = default) => throw new NotImplementedException();
    }

    [Fact]
    public void Table_maps_to_create_entity_with_bilingual_labels_and_solution()
    {
        var table = Components().Single(c => c.Kind == "table" && c.Key == "vsd_licenserenewal");
        var req = Assert.IsType<CreateEntityRequest>(Assert.Single(DataverseMetadataMapper.Map(Create(table), table, "TradeLicenseRenewal")));
        Assert.Equal("vsd_licenserenewal", req.Entity.SchemaName);
        Assert.Equal(OwnershipTypes.UserOwned, req.Entity.OwnershipType);
        Assert.Contains(req.Entity.DisplayName.LocalizedLabels, l => l.LanguageCode == 1025 && l.Label == "تجديد الرخصة");
        Assert.Equal("vsd_name", req.PrimaryAttribute.SchemaName);
        Assert.True(req.HasNotes);
        Assert.Equal("TradeLicenseRenewal", req["SolutionUniqueName"]);
    }

    [Fact]
    public void Columns_map_by_type_and_primary_name_is_updated()
    {
        var cols = Components().Where(c => c.Kind == "column").ToDictionary(c => c.Key);
        OrganizationRequest One(string key) => Assert.Single(DataverseMetadataMapper.Map(Create(cols[key]), cols[key], "s"));

        var choice = Assert.IsType<CreateAttributeRequest>(One("vsd_licenserenewal.vsd_renewalperiod"));
        var picklist = Assert.IsType<PicklistAttributeMetadata>(choice.Attribute);
        Assert.True(picklist.OptionSet.IsGlobal);
        Assert.Equal("vsd_renewalperiod", picklist.OptionSet.Name);

        var date = Assert.IsType<CreateAttributeRequest>(One("vsd_inspection.vsd_visitdate"));
        Assert.Equal(DateTimeFormat.DateOnly, Assert.IsType<DateTimeAttributeMetadata>(date.Attribute).Format);
        Assert.Equal(AttributeRequiredLevel.ApplicationRequired, date.Attribute.RequiredLevel.Value);

        Assert.IsType<FileAttributeMetadata>(Assert.IsType<CreateAttributeRequest>(One("vsd_licenserenewal.vsd_tenancycontract")).Attribute);

        var primary = Assert.IsType<UpdateAttributeRequest>(One("vsd_licenserenewal.vsd_name"));
        Assert.Equal("REN-{DATETIMEUTC:yyyy}-{SEQNUM:6}", Assert.IsType<StringAttributeMetadata>(primary.Attribute).AutoNumberFormat);

        // Lookups are created by their relationship.
        Assert.Empty(DataverseMetadataMapper.Map(Create(cols["vsd_licenserenewal.vsd_licenseid"]), cols["vsd_licenserenewal.vsd_licenseid"], "s"));
    }

    [Fact]
    public void Relationships_create_lookup_and_choices_create_option_sets()
    {
        var all = Components();
        var rel = all.Single(c => c.Kind == "relationship" && c.Key == "vsd_account_licenserenewal");
        var req = Assert.IsType<CreateOneToManyRequest>(Assert.Single(DataverseMetadataMapper.Map(Create(rel), rel, "s")));
        Assert.Equal("account", req.OneToManyRelationship.ReferencedEntity);
        Assert.Equal("vsd_licenserenewal", req.OneToManyRelationship.ReferencingEntity);
        Assert.Equal("vsd_accountid", req.Lookup.SchemaName);

        var oneToMany = all.Single(c => c.Kind == "relationship" && c.Key == "vsd_licenserenewal_inspection");
        var r2 = Assert.IsType<CreateOneToManyRequest>(Assert.Single(DataverseMetadataMapper.Map(Create(oneToMany), oneToMany, "s")));
        Assert.Equal("vsd_licenserenewalid", r2.Lookup.SchemaName);

        var choice = all.Single(c => c.Kind == "choice" && c.Key == "vsd_renewalperiod");
        var set = Assert.IsType<CreateOptionSetRequest>(Assert.Single(DataverseMetadataMapper.Map(Create(choice), choice, "s")));
        Assert.Equal(3, set.OptionSet is OptionSetMetadata o ? o.Options.Count : 0);
    }

    [Fact]
    public async Task Apply_sends_requests_with_solution_and_publishes()
    {
        var exec = new FakeExecutor
        {
            Handler = r => r is RetrieveMultipleRequest
                ? new RetrieveMultipleResponse { Results = { ["EntityCollection"] = new EntityCollection([new Entity("publisher", Guid.NewGuid())]) } }
                : new OrganizationResponse(),
        };
        var target = new DataverseDeploymentTarget(_ => new FakeConnector(), _ => exec);
        var desired = Components();
        Assert.True(((IDeploymentTarget)target).CanApply("column"));
        Assert.False(((IDeploymentTarget)target).CanApply("webPage"));

        await target.BeginAsync(Env, desired, default);
        var table = desired.Single(c => c.Kind == "table" && c.Key == "vsd_inspection");
        await target.ApplyAsync(Env, Create(table), table, default);
        var envVar = desired.Single(c => c.Kind == "environmentVariable" && c.Key.EndsWith("_activeversion"));
        await target.ApplyAsync(Env, Create(envVar), envVar, default);
        await target.CompleteAsync(Env, default);

        Assert.Equal("TradeLicenseRenewal", Assert.Single(exec.Sent.OfType<CreateEntityRequest>())["SolutionUniqueName"]);
        Assert.Contains(exec.Sent, r => r is UpdateRequest u && u.Target.LogicalName == "environmentvariabledefinition"); // env var exists -> update
        Assert.Contains(exec.Sent, r => r is PublishXmlRequest p && p.ParameterXml.Contains("<entity>vsd_licenserenewal</entity>"));
    }

    [Fact]
    public async Task Existing_relationship_is_kept_instead_of_created_again()
    {
        var exec = new FakeExecutor
        {
            Handler = r => r switch
            {
                RetrieveMultipleRequest => new RetrieveMultipleResponse { Results = { ["EntityCollection"] = new EntityCollection([new Entity("publisher", Guid.NewGuid())]) } },
                RetrieveRelationshipRequest => new RetrieveRelationshipResponse { Results = { ["RelationshipMetadata"] = new OneToManyRelationshipMetadata() } },
                _ => new OrganizationResponse(),
            },
        };
        var target = new DataverseDeploymentTarget(_ => new FakeConnector(), _ => exec);
        var desired = Components();
        await target.BeginAsync(Env, desired, default);
        var rel = desired.First(c => c.Kind == "relationship" && DataverseMetadataMapper.Map(Create(c), c, "s").Any(r => r is CreateOneToManyRequest));
        await target.ApplyAsync(Env, Create(rel), rel, default);

        Assert.Contains(exec.Sent, r => r is RetrieveRelationshipRequest);
        Assert.DoesNotContain(exec.Sent, r => r is CreateOneToManyRequest);
    }

    /// <summary>
    /// A small in-memory Dataverse: metadata and rows exist once created, creating them twice fails, text values longer
    /// than their column's max length are rejected (with the SDK's defaults when none was sent), and a Power Pages site
    /// with a Home page and a Published state is seeded.
    /// </summary>
    private sealed class FakeEnvironment : IDataverseRequestExecutor
    {
        public static readonly Guid Site = Guid.NewGuid();
        private readonly HashSet<string> _metadata = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<AttributeMetadata>> _columns = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<Entity> _rows = [];
        public List<OrganizationRequest> Sent { get; } = [];

        /// <summary>Makes a request fail, e.g. a publish whose connection drops.</summary>
        public Func<OrganizationRequest, Exception?> Fail { get; init; } = _ => null;

        public FakeEnvironment()
        {
            _rows.Add(new Entity("publisher", Guid.NewGuid()) { ["customizationprefix"] = "vsd" });
            _rows.Add(new Entity("businessunit", Guid.NewGuid()) { ["name"] = "root" });
            var home = Guid.NewGuid();
            Component(home, "Home", 2, new System.Text.Json.Nodes.JsonObject { ["isroot"] = true, ["partialurl"] = "/", ["title"] = "Home" });
            Component(Guid.NewGuid(), "Home", 2, new System.Text.Json.Nodes.JsonObject { ["isroot"] = false, ["partialurl"] = "/", ["rootwebpageid"] = home.ToString() }, Guid.NewGuid());
            Component(Guid.NewGuid(), "Published", 1, new System.Text.Json.Nodes.JsonObject { ["isdefault"] = true });
            Component(AuthenticatedRole, "Authenticated Users", 11, new System.Text.Json.Nodes.JsonObject { ["authenticatedusersrole"] = true });
            Component(AnonymousRole, "Anonymous Users", 11, new System.Text.Json.Nodes.JsonObject { ["anonymoususersrole"] = true });
        }

        public static readonly Guid AuthenticatedRole = Guid.NewGuid(), AnonymousRole = Guid.NewGuid();

        /// <summary>Adds a row as if it already existed (system tables such as sdkmessage).</summary>
        public Guid Seed(Entity row)
        {
            if (row.Id == Guid.Empty) row.Id = Guid.NewGuid();
            _rows.Add(row);
            return row.Id;
        }

        public IEnumerable<Entity> Rows(string table) => _rows.Where(r => r.LogicalName == table);

        /// <summary>Content of the created Power Pages components of one type, by name.</summary>
        public Dictionary<string, System.Text.Json.Nodes.JsonObject> Components(int type) => _rows
            .Where(r => r.LogicalName == "powerpagecomponent" && r.GetAttributeValue<OptionSetValue>("powerpagecomponenttype")?.Value == type)
            .GroupBy(r => r.GetAttributeValue<string>("name")).ToDictionary(g => g.Key,
                g => (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(g.Last().GetAttributeValue<string>("content"))!);

        private void Component(Guid id, string name, int type, System.Text.Json.Nodes.JsonObject content, Guid? language = null)
        {
            var e = new Entity("powerpagecomponent", id)
            {
                ["name"] = name,
                ["powerpagecomponenttype"] = new OptionSetValue(type),
                ["powerpagesiteid"] = new EntityReference("powerpagesite", Site),
                ["content"] = content.ToJsonString(),
            };
            if (language is { } l) e["powerpagesitelanguageid"] = new EntityReference("powerpagesitelanguage", l);
            _rows.Add(e);
        }

        public Task<OrganizationResponse> ExecuteAsync(OrganizationRequest request, CancellationToken ct)
        {
            Sent.Add(request);
            if (Fail(request) is { } failure) throw failure;
            OrganizationResponse response = request switch
            {
                CreateEntityRequest e => AddTable(e),
                CreateAttributeRequest a => AddColumn(a.EntityName, a.Attribute),
                UpdateAttributeRequest u => UpdateColumn(u.EntityName, u.Attribute),
                CreateOptionSetRequest o => Add("choice:" + o.OptionSet.Name),
                CreateOneToManyRequest r => AddLookup(r),
                CreateManyToManyRequest m => Add("relationship:" + m.ManyToManyRelationship.SchemaName),
                // Column reads of a table this fake didn't create (bound tables such as account) find it with no custom columns.
                RetrieveEntityRequest { EntityFilters: var f } e when f.HasFlag(EntityFilters.Attributes) && !_metadata.Contains("table:" + e.LogicalName)
                    => new RetrieveEntityResponse { Results = { ["EntityMetadata"] = Table(e.LogicalName) } },
                RetrieveEntityRequest e => Get(new RetrieveEntityResponse(), "table:" + e.LogicalName, "EntityMetadata", Table(e.LogicalName)),
                RetrieveAttributeRequest a => Get(new RetrieveAttributeResponse(), $"column:{a.EntityLogicalName}.{a.LogicalName}", "AttributeMetadata", new StringAttributeMetadata()),
                RetrieveOptionSetRequest o => Get(new RetrieveOptionSetResponse(), "choice:" + o.Name, "OptionSetMetadata", new OptionSetMetadata()),
                RetrieveRelationshipRequest r => Get(new RetrieveRelationshipResponse(), "relationship:" + r.Name, "RelationshipMetadata", new OneToManyRelationshipMetadata()),
                CreateRequest c => AddRow(c.Target),
                UpdateRequest u => Check(u.Target, new OrganizationResponse()),
                RetrieveMultipleRequest q => Query((QueryExpression)q.Query),
                _ => new OrganizationResponse(),
            };
            return Task.FromResult(response);
        }

        private OrganizationResponse Add(string key) =>
            _metadata.Add(key) ? new OrganizationResponse() : throw new InvalidOperationException($"{key} is not unique");

        private OrganizationResponse AddTable(CreateEntityRequest e)
        {
            Add("table:" + e.Entity.LogicalName);
            _columns[e.Entity.LogicalName] = [];
            if (e.PrimaryAttribute is { } primary) AddColumn(e.Entity.LogicalName, primary);
            return new OrganizationResponse();
        }

        private OrganizationResponse AddColumn(string table, AttributeMetadata a)
        {
            Add($"column:{table}.{a.LogicalName}");
            if (a is StringAttributeMetadata { MaxLength: null } s) s.MaxLength = 100; // SDK defaults
            if (a is MemoAttributeMetadata { MaxLength: null } m) m.MaxLength = 2000;
            Columns(table).Add(a);
            return new OrganizationResponse();
        }

        private OrganizationResponse AddLookup(CreateOneToManyRequest r)
        {
            Add("relationship:" + r.OneToManyRelationship.SchemaName);
            return AddColumn(r.OneToManyRelationship.ReferencingEntity, r.Lookup);
        }

        private OrganizationResponse UpdateColumn(string table, AttributeMetadata a)
        {
            var existing = Columns(table).FirstOrDefault(c => c.LogicalName == a.LogicalName);
            if (existing is StringAttributeMetadata s && a is StringAttributeMetadata { MaxLength: { } sl }) s.MaxLength = sl;
            if (existing is MemoAttributeMetadata m && a is MemoAttributeMetadata { MaxLength: { } ml }) m.MaxLength = ml;
            return new OrganizationResponse();
        }

        private List<AttributeMetadata> Columns(string table) =>
            _columns.TryGetValue(table, out var list) ? list : _columns[table] = [];

        private EntityMetadata Table(string name)
        {
            var metadata = new EntityMetadata { LogicalName = name };
            typeof(EntityMetadata).GetProperty(nameof(EntityMetadata.Attributes))!.SetValue(metadata, Columns(name).ToArray());
            return metadata;
        }

        private OrganizationResponse Get(OrganizationResponse response, string key, string result, object metadata)
        {
            if (!_metadata.Contains(key)) throw new InvalidOperationException($"{key} not found");
            response.Results[result] = metadata;
            return response;
        }

        private OrganizationResponse AddRow(Entity row)
        {
            Check<object?>(row, null);
            if (row.Id == Guid.Empty) row.Id = Guid.NewGuid();
            _rows.Add(row);
            return new CreateResponse { Results = { ["id"] = row.Id } };
        }

        /// <summary>Rejects a text value longer than its column, like Dataverse's validation.</summary>
        private T Check<T>(Entity row, T result)
        {
            if (!_columns.TryGetValue(row.LogicalName, out var columns)) return result;
            foreach (var (name, value) in row.Attributes)
            {
                if (value is not string text) continue;
                var max = columns.FirstOrDefault(c => c.LogicalName == name) switch
                {
                    StringAttributeMetadata s => s.MaxLength,
                    MemoAttributeMetadata m => m.MaxLength,
                    _ => null,
                };
                if (max is { } limit && text.Length > limit)
                    throw new InvalidOperationException($"The length of the '{name}' attribute of the '{row.LogicalName}' entity exceeded the maximum allowed length of '{limit}'.");
            }
            return result;
        }

        private static object? Plain(object? value) => value switch
        {
            OptionSetValue o => o.Value,
            EntityReference r => r.Id,
            _ => value,
        };

        private RetrieveMultipleResponse Query(QueryExpression q)
        {
            var hits = _rows.Where(r => r.LogicalName == q.EntityName && q.Criteria.Conditions.All(c =>
                c.Operator != Microsoft.Xrm.Sdk.Query.ConditionOperator.Equal
                || Equals(Plain(r.Attributes.TryGetValue(c.AttributeName, out var v) ? v : null)?.ToString(), Plain(c.Values.FirstOrDefault())?.ToString())));
            return new RetrieveMultipleResponse { Results = { ["EntityCollection"] = new EntityCollection(hits.ToList()) } };
        }
    }

    private static readonly Type[] CreateKinds =
        [typeof(CreateEntityRequest), typeof(CreateAttributeRequest), typeof(CreateOptionSetRequest), typeof(CreateOneToManyRequest), typeof(CreateManyToManyRequest), typeof(CreateRequest)];

    [Fact]
    public async Task Whole_deploy_runs_twice_and_creates_nothing_the_second_time()
    {
        var env = new FakeEnvironment();
        var log = new List<string>();
        var target = new DataverseDeploymentTarget(_ => new FakeConnector(), _ => env)
        {
            Options = _ => new DataverseEnvironmentOptions { PowerPagesSiteId = FakeEnvironment.Site, PowerPagesSiteName = "test site" },
            Progress = m => { log.Add(m); return Task.CompletedTask; },
        };
        var desired = Components();
        // Worst case: the second run plans everything as new again (nothing was recorded, nothing read back).
        var plan = DeploymentPlanner.Plan("svc", "1.2.0", "Dataverse", desired, [], LiveState.Unknown);
        var byId = desired.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());

        async Task RunAsync()
        {
            await target.BeginAsync(Env, desired, default);
            foreach (var change in DeploymentPlanner.ApplyOrder(plan, desired).Where(c => ((IDeploymentTarget)target).CanApply(c.Kind)))
                await target.ApplyAsync(Env, change, byId.GetValueOrDefault(change.Id), default);
            await target.CompleteAsync(Env, default);
        }

        await RunAsync();
        Assert.DoesNotContain(log, l => l.StartsWith("Could not", StringComparison.Ordinal) || l.StartsWith("No Home", StringComparison.Ordinal));
        Assert.Contains(env.Sent, r => r is CreateEntityRequest);
        Assert.Contains(env.Sent, r => r is CreateOneToManyRequest);
        Assert.Contains(env.Sent, r => r is CreateRequest c && c.Target.LogicalName == "vsd_serviceconfig");
        Assert.Contains(env.Sent, r => r is CreateRequest c && c.Target.LogicalName == "systemform");
        Assert.Contains(env.Sent, r => r is CreateRequest c && c.Target.LogicalName == "powerpagecomponent"
            && c.Target.GetAttributeValue<OptionSetValue>("powerpagecomponenttype").Value == 15);
        Assert.Contains(log, l => l.StartsWith("Page /", StringComparison.Ordinal));
        Assert.Contains(env.Sent, r => r is CreateRequest c && c.Target.LogicalName == "savedquery");
        Assert.Contains(env.Sent, r => r is CreateRequest c && c.Target.LogicalName == "sitemap");
        Assert.Contains(env.Sent, r => r is CreateRequest c && c.Target.LogicalName == "appmodule");
        Assert.Contains(env.Sent, r => r is AddAppComponentsRequest);
        Assert.Contains(env.Sent, r => r is PublishXmlRequest p && p.ParameterXml.Contains("<appmodule>{"));
        var firstRun = env.Sent.Count;

        await RunAsync(); // must not fail with "is not unique"
        Assert.DoesNotContain(env.Sent.Skip(firstRun), r => CreateKinds.Contains(r.GetType()));
    }

    private static async Task<(FakeEnvironment Env, List<string> Log)> DeployAsync(IReadOnlyList<DeploymentComponent> desired)
    {
        var env = new FakeEnvironment();
        var log = new List<string>();
        var target = new DataverseDeploymentTarget(_ => new FakeConnector(), _ => env)
        {
            Options = _ => new DataverseEnvironmentOptions { PowerPagesSiteId = FakeEnvironment.Site },
            Progress = m => { log.Add(m); return Task.CompletedTask; },
        };
        var plan = DeploymentPlanner.Plan("svc", "1.0.0", "Dataverse", desired, [], LiveState.Unknown);
        var byId = desired.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
        await target.BeginAsync(Env, desired, default);
        foreach (var change in DeploymentPlanner.ApplyOrder(plan, desired).Where(c => ((IDeploymentTarget)target).CanApply(c.Kind)))
            await target.ApplyAsync(Env, change, byId.GetValueOrDefault(change.Id), default);
        await target.CompleteAsync(Env, default);
        return (env, log);
    }

    /// <summary>The sample with no external roles and only its start step on the portal, like Contact Us.</summary>
    private static IReadOnlyList<DeploymentComponent> PublicFormComponents()
    {
        var def = DefinitionJson.Parse(TestPaths.TradeLicenseRenewal);
        foreach (var role in def.Org.Roles) { role.WebRoles = null; role.TablePermissions = null; }
        foreach (var step in def.Journey.Steps.Where(s => s.Id != def.Journey.StartStepId && s.Channel == Channel.Portal))
            step.Channel = Channel.Backoffice;
        return new ServiceCompiler(Vsd.Compiler.DependencyInjection.AllGenerators()).Compile(def).Components!;
    }

    [Fact]
    public async Task Public_request_form_lets_anonymous_visitors_submit()
    {
        var desired = PublicFormComponents();
        var form = desired.Single(c => c.Target == "powerpages" && c.Kind is "basicForm" or "multistepForm" && c.Key.EndsWith("renewal-application", StringComparison.Ordinal));
        Assert.True((bool?)form.Spec["allowAnonymous"]);

        var (env, log) = await DeployAsync(desired);

        var permission = env.Components(18)["tradeLicenseRenewal - submit"];
        var roles = permission["adx_entitypermission_webrole"]!.AsArray().Select(r => (string?)r).ToList();
        Assert.Contains(FakeEnvironment.AnonymousRole.ToString(), roles);
        Assert.Contains(FakeEnvironment.AuthenticatedRole.ToString(), roles);
        Assert.Contains(log, l => l.Contains("to everyone, signed in or not", StringComparison.Ordinal));
        Assert.DoesNotContain(env.Components(10).Keys, k => k.Contains("renewal-application", StringComparison.Ordinal) || k.Contains("submit", StringComparison.Ordinal));
        Assert.False((bool?)env.Components(15)[(string)form.Spec["name"]!]["hidecaptcha"]);
    }

    [Fact]
    public async Task Applicants_get_my_requests_a_read_only_request_page_and_can_resubmit()
    {
        var desired = Components();
        var (env, log) = await DeployAsync(desired);

        var pages = env.Components(2);
        var mine = (string?)pages["My requests"]["copy"];
        Assert.Contains("{% fetchxml vsdMine %}", mine);
        Assert.Contains("<condition attribute=\"vsd_applicantid\" operator=\"eq\" value=\"{{ user.id }}\" />", mine);
        Assert.Contains("/trade-license-renewal-request?id={{ r.id }}", mine);
        Assert.Contains("/trade-license-renewal-info?id=", mine); // "Request info" waits for the applicant

        var details = (string?)pages["Request details"]["copy"];
        Assert.Contains("entities['vsd_licenserenewal'][vsdId]", details);
        Assert.Contains("vsdReq.vsd_renewalperiod.label", details); // choices show their label
        Assert.Contains("'/_api/annotations'", details);            // comments and attachments
        Assert.DoesNotContain("{{{", details);
        Assert.True((bool?)pages["Request details"]["hiddenfromsitemap"]);

        var info = (string?)pages["Request info"]["copy"];
        Assert.Contains("{% entityform name: 'trade-license-renewal-additional-info' %}", info);
        Assert.Contains("getElementById('vsd_applicantaction')", info);
        Assert.Contains("var step = 'info';", info);

        var forms = env.Components(15);
        Assert.Equal("id", (string?)forms["trade-license-renewal-additional-info"]["recordidquerystringparametername"]);
        Assert.Equal(100000001, (int?)forms["trade-license-renewal-additional-info"]["mode"]); // edit the existing request
        Assert.True((bool?)forms["trade-license-renewal-renewal-application"]["associatecurrentportaluser"]);
        Assert.Equal("vsd_applicantid", (string?)forms["trade-license-renewal-renewal-application"]["targetentityportaluserlookupattribute"]);
        Assert.Contains("/trade-license-renewal-my-requests", (string?)forms["trade-license-renewal-renewal-application"]["successmessage"]);
        Assert.Contains(log, l => l.Contains("/trade-license-renewal-my-requests on the portal shows the applicant's requests", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Back_office_gets_the_inbox_form_with_its_action_panel_teams_and_queues()
    {
        var (env, log) = await DeployAsync(Components());

        var resource = Assert.Single(env.Rows("webresource"));
        Assert.Equal("vsd_/workitem/actions.html", resource.GetAttributeValue<string>("name"));
        var html = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(resource.GetAttributeValue<string>("content")));
        Assert.Contains("vsd_workitems(", html);
        var form = env.Rows("systemform").Single(f => f.GetAttributeValue<string>("objecttypecode") == "vsd_workitem");
        Assert.Contains("<Url>vsd_/workitem/actions.html</Url>", form.GetAttributeValue<string>("formxml"));
        Assert.Contains(resource.Id.ToString("B").ToUpperInvariant(), form.GetAttributeValue<string>("formxml"));
        Assert.Contains(env.Rows("savedquery"), v => v.GetAttributeValue<string>("name") == "My work items");

        Assert.Contains(env.Rows("team"), t => t.GetAttributeValue<string>("name") == "Inspectors");
        Assert.Contains(env.Rows("queue"), q => q.GetAttributeValue<string>("name") == "Inspectors");
        Assert.Contains(log, l => l.StartsWith("WARNING: team \"Licensing managers\" is bound", StringComparison.Ordinal));
        Assert.Contains(env.Sent, r => r is UpdateEntityRequest u && u.Entity.LogicalName == "vsd_workitem" && u.Entity.IsValidForQueue?.Value == true);
    }

    [Fact]
    public async Task Missing_signing_key_is_created_and_a_strong_name_key_pair_is_valid()
    {
        var key = RuntimeAssemblyBuilder.CreateKeyPair();
        Assert.True(key.Length > 1000);
        Assert.Equal(0x07, key[0]); // PRIVATEKEYBLOB, as sn -k writes
        Assert.Null(RuntimeAssemblyBuilder.FindRepositoryRoot(Path.GetTempPath()));
        Assert.NotNull(RuntimeAssemblyBuilder.FindRepositoryRoot()); // tests run inside the checkout
        Assert.False(RuntimeAssemblyBuilder.IsSigned(typeof(DataverseTargetTests).Assembly.Location));
        Assert.True(RuntimeAssemblyBuilder.IsSigned(typeof(object).Assembly.Location));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Signed_in_pages_send_anonymous_visitors_to_sign_in()
    {
        var desired = Components();
        Assert.DoesNotContain(desired, c => (bool?)c.Spec["allowAnonymous"] == true);

        var (env, log) = await DeployAsync(desired);

        var rules = env.Components(10);
        Assert.NotEmpty(rules);
        Assert.All(rules.Values, r =>
        {
            Assert.Equal(2, (int?)r["right"]);
            Assert.Equal(new[] { FakeEnvironment.AuthenticatedRole.ToString() }, r["adx_webpageaccesscontrolrule_webrole"]!.AsArray().Select(x => (string?)x));
        });
        Assert.Contains(log, l => l.Contains("to signed-in users", StringComparison.Ordinal));
    }

    [Fact]
    public void Step_page_urls_carry_the_whole_service_url()
    {
        DeploymentComponent Page(string service) => new("powerpages", "webPage", $"/{service}/submit/", "Submit request",
            new System.Text.Json.Nodes.JsonObject { ["parent"] = $"/{service}/", ["partialUrl"] = "submit" });
        // "contact-us" and "contact-request" both start with "contact": their pages must not collide.
        Assert.Equal("contact-us", DataversePortalPublisher.ServiceUrl(Page("contact-us"), "contact-us-submit-form"));
        Assert.Equal("contact-request", DataversePortalPublisher.ServiceUrl(Page("contact-request"), "contact-request-submit-form"));
    }

    [Fact]
    public async Task Workflow_engine_installs_once_with_a_step_per_case_table()
    {
        var env = new FakeEnvironment();
        foreach (var message in new[] { "Create", "Update" })
        {
            var id = env.Seed(new Entity("sdkmessage") { ["name"] = message });
            foreach (var table in new[] { "vsd_workflowinstance", "vsd_workitem", "vsd_actionrequest", "vsd_serviceconfig", "vsd_contactrequestcase" })
                env.Seed(new Entity("sdkmessagefilter") { ["sdkmessageid"] = new EntityReference("sdkmessage", id), ["primaryobjecttypecode"] = table });
        }
        var log = new List<string>();
        var installer = new DataverseRuntimeInstaller(env, "contactrequest", m => { log.Add(m); return Task.CompletedTask; });
        var signed = typeof(object).Assembly.Location; // any strong-named assembly stands in for the plug-ins
        DataverseRuntimeInstaller.ServiceCase[] services = [new("contactRequest", "vsd_contactrequestcase")];

        await installer.InstallAsync(signed, services, default);

        Assert.Single(env.Rows("pluginassembly"));
        Assert.Equal(DataverseRuntimeInstaller.PluginTypes.Count, env.Rows("plugintype").Count());
        var steps = env.Rows("sdkmessageprocessingstep").ToList();
        Assert.Equal(6, steps.Count);
        Assert.Equal("vsd_applicantaction", steps.Single(s => s.GetAttributeValue<string>("name") == "VSD: contactRequest applicant action").GetAttributeValue<string>("filteringattributes"));
        var caseStep = steps.Single(s => s.GetAttributeValue<string>("name") == "VSD: new contactRequest case");
        Assert.Equal(40, caseStep.GetAttributeValue<OptionSetValue>("stage").Value);
        Assert.Equal("vsd_outcome,vsd_decision,vsd_claim", steps.Single(s => s.GetAttributeValue<string>("name") == "VSD: work item action").GetAttributeValue<string>("filteringattributes"));
        Assert.Single(env.Rows("customapi"));
        Assert.Single(env.Rows("customapirequestparameter"));
        Assert.Single(env.Rows("customapiresponseproperty"));
        Assert.Contains(log, l => l.StartsWith("Workflow engine ready", StringComparison.Ordinal));
        Assert.DoesNotContain(log, l => l.StartsWith("Could not", StringComparison.Ordinal));

        var sent = env.Sent.Count;
        await installer.InstallAsync(signed, services, default); // second run: nothing new, nothing re-uploaded
        Assert.DoesNotContain(env.Sent.Skip(sent), r => r is CreateRequest or UpdateRequest);
    }

    [Fact]
    public async Task Runtime_flows_install_off_until_a_connection_is_chosen_and_a_second_run_creates_nothing()
    {
        var env = new FakeEnvironment();
        var log = new List<string>();
        var flows = new DataverseRuntimeFlows(env, "contactrequest", m => { log.Add(m); return Task.CompletedTask; });

        await flows.InstallAsync(default);

        Assert.Equal(2, env.Rows("connectionreference").Count());
        Assert.All(env.Rows("connectionreference"), r => Assert.False(r.Contains("connectionid")));
        var rows = env.Rows("workflow").ToList();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(5, r.GetAttributeValue<OptionSetValue>("category").Value));
        var timers = System.Text.Json.Nodes.JsonNode.Parse(rows.Single(r => r.Id == DataverseRuntimeFlows.TimersFlowId).GetAttributeValue<string>("clientdata"))!;
        Assert.Equal("vsd_runtime_dataverse", (string?)timers["properties"]!["connectionReferences"]!["shared_commondataserviceforapps"]!["connection"]!["connectionReferenceLogicalName"]);
        Assert.Equal("vsd_ProcessDueTimers", (string?)timers["properties"]!["definition"]!["actions"]!["Process_due_timers"]!["inputs"]!["parameters"]!["actionName"]);
        Assert.Single(env.Rows("environmentvariabledefinition"), r => r.GetAttributeValue<string>("schemaname") == "vsd_smswebhookurl");
        Assert.Equal(2, log.Count(l => l.Contains("is installed but off", StringComparison.Ordinal)));
        Assert.DoesNotContain(env.Sent, r => r is UpdateRequest u && u.Target.LogicalName == "workflow");

        var sent = env.Sent.Count;
        await flows.InstallAsync(default);
        Assert.DoesNotContain(env.Sent.Skip(sent), r => r is CreateRequest);
    }

    [Fact]
    public async Task Runtime_flows_reuse_an_existing_connection_and_turn_on()
    {
        var env = new FakeEnvironment();
        env.Seed(new Entity("connectionreference") { ["connectionreferencelogicalname"] = "cr_dataverse", ["connectionreferencedisplayname"] = "Dataverse",
            ["connectorid"] = "/providers/Microsoft.PowerApps/apis/shared_commondataserviceforapps", ["connectionid"] = "conn-dv" });
        env.Seed(new Entity("connectionreference") { ["connectionreferencelogicalname"] = "cr_outlook", ["connectionreferencedisplayname"] = "Outlook",
            ["connectorid"] = "/providers/Microsoft.PowerApps/apis/shared_office365", ["connectionid"] = "conn-o365" });
        var log = new List<string>();

        await new DataverseRuntimeFlows(env, null, m => { log.Add(m); return Task.CompletedTask; }).InstallAsync(default);

        Assert.Equal("conn-dv", env.Rows("connectionreference").Single(r => r.GetAttributeValue<string>("connectionreferencelogicalname") == "vsd_runtime_dataverse").GetAttributeValue<string>("connectionid"));
        Assert.Equal("conn-o365", env.Rows("connectionreference").Single(r => r.GetAttributeValue<string>("connectionreferencelogicalname") == "vsd_runtime_outlook").GetAttributeValue<string>("connectionid"));
        var turnedOn = env.Sent.OfType<UpdateRequest>().Where(u => u.Target.LogicalName == "workflow" && u.Target.GetAttributeValue<OptionSetValue>("statecode")?.Value == 1).Select(u => u.Target.Id).ToList();
        Assert.Equal([DataverseRuntimeFlows.TimersFlowId, DataverseRuntimeFlows.NotificationsFlowId], turnedOn);
        Assert.DoesNotContain(log, l => l.Contains("is installed but off", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Runtime_flows_skip_a_connection_the_app_user_may_not_use()
    {
        var env = new FakeEnvironment
        {
            Fail = r => r is CreateRequest c && c.Target.LogicalName == "connectionreference" && c.Target.Contains("connectionid")
                ? new InvalidOperationException("Request failed with: 403 and error: {\"error\":{\"code\":\"ConnectionAuthorizationFailed\"}}")
                : null,
        };
        env.Seed(new Entity("connectionreference") { ["connectionreferencelogicalname"] = "cr_dataverse", ["connectionreferencedisplayname"] = "Someone's",
            ["connectorid"] = "/providers/Microsoft.PowerApps/apis/shared_commondataserviceforapps", ["connectionid"] = "conn-theirs" });
        var log = new List<string>();

        await new DataverseRuntimeFlows(env, null, m => { log.Add(m); return Task.CompletedTask; }).InstallAsync(default);

        var mine = env.Rows("connectionreference").Single(r => r.GetAttributeValue<string>("connectionreferencelogicalname") == "vsd_runtime_dataverse");
        Assert.False(mine.Contains("connectionid"));
        Assert.Equal(2, env.Rows("workflow").Count());
        Assert.Equal(2, log.Count(l => l.Contains("is installed but off", StringComparison.Ordinal)));
    }

    [Fact]
    public void Notification_flow_sends_the_prepared_email_and_marks_the_request()
    {
        var def = DataverseRuntimeFlows.NotificationsDefinition();
        var trigger = def["triggers"]!["When_an_action_request_is_added"]!["inputs"]!["parameters"]!;
        Assert.Equal("vsd_actionrequest", (string?)trigger["subscriptionRequest/entityname"]);
        Assert.Equal("vsd_type eq 'notify'", (string?)trigger["subscriptionRequest/filterexpression"]);
        var deliver = def["actions"]!["Deliver"]!["actions"]!;
        Assert.Equal("SendEmailV2", (string?)deliver["If_there_is_an_email"]!["actions"]!["Send_an_email"]!["inputs"]!["host"]!["operationId"]);
        Assert.Equal("succeeded", (string?)def["actions"]!["Mark_succeeded"]!["inputs"]!["parameters"]!["item/vsd_status"]);
        Assert.Equal("failed", (string?)def["actions"]!["Mark_failed"]!["inputs"]!["parameters"]!["item/vsd_status"]);
        Assert.True(DataverseRuntimeFlows.SameJson(DataverseRuntimeFlows.ClientData(DataverseRuntimeFlows.Flows[1]), DataverseRuntimeFlows.ClientData(DataverseRuntimeFlows.Flows[1])));
    }

    [Fact]
    public async Task Unsigned_or_missing_engine_is_skipped_with_a_hint()
    {
        var env = new FakeEnvironment();
        var log = new List<string>();
        var installer = new DataverseRuntimeInstaller(env, null, m => { log.Add(m); return Task.CompletedTask; });
        await installer.InstallAsync(null, [], default);
        await installer.InstallAsync(typeof(DataverseTargetTests).Assembly.Location, [], default); // the test assembly isn't signed
        Assert.Equal(2, log.Count(l => l.StartsWith("WARNING: workflow engine not installed", StringComparison.Ordinal)));
        Assert.DoesNotContain(env.Sent, r => r is CreateRequest);
    }

    [Fact]
    public void Case_tables_come_from_the_service_config_rows()
    {
        var cases = DataverseDeploymentTarget.ServiceCases(Components());
        var only = Assert.Single(cases);
        Assert.Equal("tradeLicenseRenewal", only.ServiceKey);
        Assert.Equal("vsd_licenserenewal", only.CaseTable);
    }

    [Fact]
    public async Task Dropped_publish_connection_still_publishes_the_portal()
    {
        var env = new FakeEnvironment
        {
            Fail = r => r is PublishXmlRequest or PublishAllXmlRequest
                ? new HttpRequestException("An error occurred while sending the request.", new IOException("The response ended prematurely."))
                : null,
        };
        var log = new List<string>();
        var target = new DataverseDeploymentTarget(_ => new FakeConnector(), _ => env)
        {
            Options = _ => new DataverseEnvironmentOptions { PowerPagesSiteId = FakeEnvironment.Site },
            Progress = m => { log.Add(m); return Task.CompletedTask; },
        };
        var desired = Components();
        var plan = DeploymentPlanner.Plan("svc", "1.2.0", "Dataverse", desired, [], LiveState.Unknown);
        var byId = desired.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
        await target.BeginAsync(Env, desired, default);
        foreach (var change in DeploymentPlanner.ApplyOrder(plan, desired).Where(c => ((IDeploymentTarget)target).CanApply(c.Kind)))
            await target.ApplyAsync(Env, change, byId.GetValueOrDefault(change.Id), default);

        await target.CompleteAsync(Env, default); // must not throw

        Assert.Contains(log, l => l.StartsWith("The connection dropped while publishing", StringComparison.Ordinal));
        Assert.Contains(env.Sent, r => r is CreateRequest c && c.Target.LogicalName == "powerpagecomponent");
    }

    [Fact]
    public void Publish_covers_the_service_tables_only()
    {
        var tables = DataverseDeploymentTarget.PublishTables(Components());
        Assert.Contains("vsd_licenserenewal", tables);
        Assert.DoesNotContain(tables, t => t.StartsWith("vsd_serviceconfig", StringComparison.Ordinal) || t == "vsd_workflowinstance");
        Assert.Contains("vsd_workitem", tables); // the staff inbox form is on it
        var id = Guid.Parse("11111111-1111-1111-1111-111111111111");
        Assert.Equal("<importexportxml><entities><entity>a</entity><entity>b</entity></entities><webresources /><sitemaps><sitemap>{11111111-1111-1111-1111-111111111111}</sitemap></sitemaps><appmodules /></importexportxml>",
            DataverseAppPublisher.PublishXml(["a", "b"], [id], []));
    }

    [Fact]
    public void App_xml_keeps_known_columns_and_non_empty_groups()
    {
        var fetch = DataverseAppPublisher.FilterFetchXml(
            "<fetch><entity name=\"t\"><attribute name=\"a\" /><attribute name=\"missing\" /><order attribute=\"createdon\" descending=\"true\" /><filter type=\"and\"><condition attribute=\"missing\" operator=\"eq\" value=\"1\" /></filter></entity></fetch>",
            ["a", "createdon"]);
        Assert.DoesNotContain("missing", fetch);
        Assert.Contains("<attribute name=\"a\" />", fetch);

        var sitemap = DataverseAppPublisher.SitemapXml((System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(
            "{\"areas\":[{\"id\":\"service\",\"title\":{\"en\":\"Contact Us\"},\"groups\":[{\"id\":\"cases\",\"title\":{\"en\":\"Requests\"},\"subAreas\":[{\"table\":\"vsd_contactuscase\"}]},{\"id\":\"work\",\"subAreas\":[]}]}]}")!);
        Assert.Contains("<SubArea Id=\"sub_vsd_contactuscase\" Entity=\"vsd_contactuscase\" />", sitemap);
        Assert.DoesNotContain("Id=\"work\"", sitemap);
        Assert.Contains("<grid", DataverseAppPublisher.LayoutXml("t", ["a"]));
    }

    [Fact]
    public void Compiled_column_lengths_reach_dataverse()
    {
        // Runtime specs hold maxLength as a CLR int; it used to fall back to the 2000 / 100 defaults.
        var desired = Components();
        var definition = desired.Single(c => c.Kind == "column" && c.Key == "vsd_serviceconfig.vsd_definition");
        var memo = Assert.IsType<CreateAttributeRequest>(Assert.Single(DataverseMetadataMapper.Map(Create(definition), definition, "s")));
        Assert.Equal(RuntimePlatform.MaxMemo, Assert.IsType<MemoAttributeMetadata>(memo.Attribute).MaxLength);

        var version = desired.Single(c => c.Kind == "column" && c.Key == "vsd_serviceconfig.vsd_serviceversion");
        var update = new PlannedChange(ChangeAction.Update, version.Target, version.Kind, version.Key, version.DisplayName, [new PropertyChange("maxLength", "100", "50")]);
        var text = Assert.IsType<UpdateAttributeRequest>(Assert.Single(DataverseMetadataMapper.Map(update, version, "s")));
        Assert.Equal(50, Assert.IsType<StringAttributeMetadata>(text.Attribute).MaxLength);
    }

    [Fact]
    public async Task Config_row_is_created_then_updated_by_service_and_version()
    {
        Entity? stored = null;
        var exec = new FakeExecutor
        {
            Handler = r => r is RetrieveMultipleRequest
                ? new RetrieveMultipleResponse { Results = { ["EntityCollection"] = new EntityCollection(stored is null ? [] : [new Entity("vsd_serviceconfig", stored.Id)]) } }
                : new OrganizationResponse(),
        };
        var target = new DataverseDeploymentTarget(_ => new FakeConnector(), _ => exec);
        var desired = Components();
        Assert.True(((IDeploymentTarget)target).CanApply("configRecord"));
        var record = desired.Single(c => c.Kind == "configRecord");
        Assert.Contains("table:vsd_serviceconfig", record.DependsOn!);

        await target.BeginAsync(Env, desired, default);
        await target.ApplyAsync(Env, Create(record), record, default);
        var create = Assert.IsType<CreateRequest>(exec.Sent.Last());
        Assert.Equal("vsd_serviceconfig", create.Target.LogicalName);
        Assert.Equal("tradeLicenseRenewal", create.Target["vsd_servicekey"]);
        Assert.Equal("1.2.0", create.Target["vsd_serviceversion"]);
        Assert.Equal("vsd_serviceversion", create.Target["vsd_caseversioncolumn"]);
        Assert.False(create.Target.Contains("vsd_retainonremoval"));
        Assert.Equal("tradeLicenseRenewal", DefinitionJson.Parse((string)create.Target["vsd_definition"]).Metadata.Id);

        stored = new Entity("vsd_serviceconfig", Guid.NewGuid());
        await target.ApplyAsync(Env, Create(record), record, default);
        Assert.Equal(stored.Id, Assert.IsType<UpdateRequest>(exec.Sent.Last()).Target.Id);
    }

    [Fact]
    public void Runtime_tables_ship_with_every_service_and_match_the_config_row()
    {
        var all = Components();
        var tables = all.Where(c => c.Kind == "table").Select(c => c.Key).ToHashSet();
        foreach (var t in new[] { "vsd_serviceconfig", "vsd_workflowinstance", "vsd_workitem", "vsd_auditlog", "vsd_actionrequest", "vsd_runtimecounter" })
            Assert.Contains(t, tables);
        Assert.DoesNotContain(all, c => c.Kind == "configTable");

        // Every column the config row writes exists on vsd_serviceconfig.
        var columns = all.Where(c => c.Kind == "column" && c.Key.StartsWith("vsd_serviceconfig.")).Select(c => c.Key["vsd_serviceconfig.".Length..]).ToHashSet();
        var row = Vsd.Compiler.Generators.Runtime.RuntimePlatform.ToColumns(all.Single(c => c.Kind == "configRecord"));
        Assert.All(row.Keys.Where(k => k != "vsd_name"), k => Assert.Contains(k, columns));
        var definition = all.Single(c => c.Key == "vsd_serviceconfig.vsd_definition");
        Assert.Equal(1_048_576, (int)definition.Spec["maxLength"]!);

        // createRecord with relateToCase gets the vsd_workflowinstanceid lookup the runtime sets.
        Assert.Contains(all, c => c.Kind == "relationship" && c.Key == "vsd_workflowinstance_vsd_licenserenewal");
        Assert.Contains(all, c => c.Kind == "relationship" && c.Key == "vsd_workflowinstance_vsd_workitem");
    }

    [Fact]
    public async Task Live_state_reads_columns_as_partial_specs_for_drift()
    {
        var exec = new FakeExecutor
        {
            Handler = r => r switch
            {
                RetrieveEntityRequest e when e.LogicalName == "vsd_violation" => new RetrieveEntityResponse
                {
                    Results = { ["EntityMetadata"] = Entity("vsd_violation", new StringAttributeMetadata { LogicalName = "vsd_code", MaxLength = 400 }) },
                },
                RetrieveEntityRequest e => new RetrieveEntityResponse { Results = { ["EntityMetadata"] = Entity(e.LogicalName) } },
                RetrieveAllOptionSetsRequest => new RetrieveAllOptionSetsResponse { Results = { ["OptionSetMetadata"] = Array.Empty<OptionSetMetadataBase>() } },
                _ => new OrganizationResponse(),
            },
        };
        var desired = Components();
        var target = new DataverseDeploymentTarget(_ => new FakeConnector("vsd_violation", "account"), _ => exec);
        var live = await target.ReadStateAsync(Env, desired, default);

        var code = live.Components["column:vsd_violation.vsd_code"];
        Assert.True(code.Partial);
        Assert.Equal(400, (int)code.Spec!["maxLength"]!);

        // Deployed with length 50 last time; someone changed it to 400 in the environment.
        var plan = DeploymentPlanner.Plan("svc", "1.2.0", "Dataverse", desired, desired, live);
        Assert.Contains(plan.Warnings, w => w.Code == "drift" && w.Key == "vsd_violation.vsd_code" && w.Message.Contains("maxLength"));
        Assert.Contains(plan.Changes, c => c.Action == ChangeAction.Update && c.Key == "vsd_violation.vsd_code");
        Assert.Contains(plan.Changes, c => c.Action == ChangeAction.Create && c.Key == "vsd_licenserenewal"); // table missing
    }

    private static EntityMetadata Entity(string name, params AttributeMetadata[] attributes)
    {
        var e = new EntityMetadata { LogicalName = name };
        typeof(EntityMetadata).GetProperty(nameof(EntityMetadata.Attributes))!.SetValue(e, attributes);
        return e;
    }
}

public class PortalPublisherTests
{
    [Fact]
    public void Form_xml_has_one_row_per_known_column()
    {
        var xml = Vsd.Infrastructure.Deployment.Dataverse.DataversePortalPublisher.FormXml(
            [new("main", "Details", [new("vsd_email", "Email"), new("vsd_message", "Message", ReadOnly: true), new("vsd_unknown", "Gone")])],
            new Dictionary<string, string> { ["vsd_email"] = "String", ["vsd_message"] = "Memo" });
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        var controls = doc.Descendants("control").ToList();
        Assert.Equal(["vsd_email", "vsd_message"], controls.Select(c => (string)c.Attribute("datafieldname")!));
        Assert.Equal("{E0DECE4B-6FC8-4a8f-A065-082708572369}", (string)controls[1].Attribute("classid")!);
        Assert.Equal("true", (string)controls[1].Attribute("disabled")!);
    }
}
