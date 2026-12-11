using System.Text.Json.Nodes;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;
using Microsoft.Xrm.Sdk.Query;
using Vsd.Compiler.Components;
using Vsd.Compiler.Deployment;
using Vsd.Compiler.Generators.Runtime;
using Vsd.Dataverse;

namespace Vsd.Infrastructure.Deployment.Dataverse;

/// <summary>
/// Real Dataverse environment. Reads tables (connector), columns and global choices (metadata requests) for plans
/// and drift; applies the solution record, choices, tables, columns, relationships and environment variables
/// directly, upserts the runtime config rows ({prefix}_serviceconfig, keyed by service + version), then publishes.
/// App, forms, views, BPF, security roles and portal content ship with the exported solution (pac import).
/// </summary>
public sealed class DataverseDeploymentTarget(
    Func<string?, IDataverseConnector?> connectors,
    Func<string?, IDataverseRequestExecutor?> executors) : IDeploymentTarget
{
    public DataverseDeploymentTarget(IDataverseEnvironments environments, IDataverseRequestExecutorFactory executors)
        : this(name => environments.Get(name ?? environments.DefaultName ?? ""), executors.For)
    {
        Options = name => environments.GetOptions(name ?? environments.DefaultName ?? "");
        RuntimeAssembly = () => new RuntimeAssemblyBuilder(Progress).EnsureAsync(CancellationToken.None);
    }

    /// <summary>Saved settings per environment (the chosen Power Pages site). Settable for tests.</summary>
    internal Func<string?, DataverseEnvironmentOptions?> Options { get; init; } = _ => null;

    /// <summary>
    /// Path of the signed workflow engine assembly to install, or null to skip. By default it is built and signed on
    /// demand (<see cref="RuntimeAssemblyBuilder"/>); without it (tests) an already built one is looked up. Settable for tests.
    /// </summary>
    internal Func<Task<string?>>? RuntimeAssembly { get; init; }

    /// <summary>Timer and notification cloud flows (<see cref="DataverseRuntimeFlows"/>), installed after the engine.</summary>
    internal bool InstallRuntimeFlows { get; init; } = true;

    private IReadOnlyList<DeploymentComponent> _desired = [];

    /// <summary>Component kinds the target publishes in <see cref="CompleteAsync"/> rather than one by one.</summary>
    public static readonly HashSet<string> PublishedOnComplete =
        ["form", "view", "sitemap", "appModule", "webResource", "team", "queue", "basicForm", "multistepForm", "webRole", "tablePermission", "webPage", "siteSetting", "contentSnippet"];

    /// <summary>Progress lines for the deploy log (set by the deployment service).</summary>
    public Func<string, Task> Progress { get; set; } = _ => Task.CompletedTask;

    private IDataverseRequestExecutor? _executor;

    private static readonly HashSet<string> Applicable = [.. DataverseMetadataMapper.SchemaKinds, "solution", "environmentVariable", "configRecord"];

    private string? _solution;
    private string _prefix = "vsd";

    public string Kind => EnvironmentKinds.Dataverse;

    public bool CanApply(string kind) => Applicable.Contains(kind);

    public async Task<LiveState> ReadStateAsync(DeploymentEnvironmentInfo environment, IReadOnlyCollection<DeploymentComponent> components, CancellationToken ct)
    {
        var connector = connectors(environment.Connection);
        var executor = executors(environment.Connection);
        if (connector is null || !connector.IsConfigured) return LiveState.Unknown;
        var map = new Dictionary<string, LiveComponent>(StringComparer.Ordinal);
        foreach (var t in await connector.ListTablesAsync(ct))
            map[DeploymentComponent.ComponentId("table", t.LogicalName)] = new LiveComponent("table", t.LogicalName, null);

        if (executor is null) return new LiveState(map, new HashSet<string> { "table" });

        // Columns of designed tables that exist: type and length are compared (partial specs).
        var wantedColumns = components.Where(c => c.Kind == "column").Select(c => c.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tables = wantedColumns.Select(k => k.Split('.')[0]).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(t => map.ContainsKey(DeploymentComponent.ComponentId("table", t)));
        foreach (var table in tables)
        {
            var res = (RetrieveEntityResponse)await executor.ExecuteAsync(
                new RetrieveEntityRequest { LogicalName = table, EntityFilters = EntityFilters.Attributes, RetrieveAsIfPublished = true }, ct);
            foreach (var a in res.EntityMetadata.Attributes ?? [])
            {
                var key = $"{table}.{a.LogicalName}";
                if (!wantedColumns.Contains(key)) continue;
                map[DeploymentComponent.ComponentId("column", key)] = new LiveComponent("column", key, ColumnSpec(a), Partial: true);
            }
        }

        var sets = (RetrieveAllOptionSetsResponse)await executor.ExecuteAsync(new RetrieveAllOptionSetsRequest { RetrieveAsIfPublished = true }, ct);
        foreach (var s in sets.OptionSetMetadata ?? [])
            if (s.Name is { } name)
                map[DeploymentComponent.ComponentId("choice", name)] = new LiveComponent("choice", name, null);

        return new LiveState(map, new HashSet<string> { "table", "column", "choice" });
    }

    /// <summary>The readable part of a column spec, in the generator's vocabulary.</summary>
    public static JsonObject ColumnSpec(AttributeMetadata a)
    {
        var spec = new JsonObject
        {
            ["type"] = a switch
            {
                MultiSelectPicklistAttributeMetadata => "MultiSelectPicklist",
                _ => a.AttributeType switch
                {
                    AttributeTypeCode.String => "String",
                    AttributeTypeCode.Memo => "Memo",
                    AttributeTypeCode.Integer => "Integer",
                    AttributeTypeCode.Decimal => "Decimal",
                    AttributeTypeCode.Money => "Money",
                    AttributeTypeCode.Boolean => "Boolean",
                    AttributeTypeCode.DateTime => "DateTime",
                    AttributeTypeCode.Picklist => "Picklist",
                    AttributeTypeCode.Lookup or AttributeTypeCode.Customer or AttributeTypeCode.Owner => "Lookup",
                    _ => a.AttributeTypeName?.Value switch
                    {
                        "FileType" => "File",
                        "ImageType" => "Image",
                        var other => other ?? a.AttributeType?.ToString() ?? "Unknown",
                    },
                },
            },
        };
        if (a is StringAttributeMetadata { MaxLength: { } sl }) spec["maxLength"] = sl;
        if (a is MemoAttributeMetadata { MaxLength: { } ml }) spec["maxLength"] = ml;
        return spec;
    }

    public Task BeginAsync(DeploymentEnvironmentInfo environment, IReadOnlyList<DeploymentComponent> desired, CancellationToken ct)
    {
        _executor = executors(environment.Connection)
            ?? throw new InvalidOperationException($"Dataverse environment '{environment.Connection}' is not configured (Dataverse:Environments).");
        var solution = desired.FirstOrDefault(c => c.Kind == "solution");
        _solution = solution?.Key;
        _prefix = (string?)solution?.Spec["publisherPrefix"] ?? _prefix;
        _desired = desired;
        return Task.CompletedTask;
    }

    public async Task ApplyAsync(DeploymentEnvironmentInfo environment, PlannedChange change, DeploymentComponent? component, CancellationToken ct)
    {
        switch (change.Kind)
        {
            case "solution":
                await ApplySolutionAsync(change, component, ct);
                return;
            case "environmentVariable":
                await ApplyEnvironmentVariableAsync(change, component, ct);
                return;
            case "configRecord":
                await ApplyConfigRecordAsync(change, component, ct);
                return;
        }

        foreach (var request in DataverseMetadataMapper.Map(change, component, _solution))
        {
            if (request is InsertOptionValueRequest insert)
            {
                try { await Executor.ExecuteAsync(insert, ct); }
                catch (Exception) { await Executor.ExecuteAsync(DataverseMetadataMapper.UpdateOption(insert), ct); }
                continue;
            }
            await ExecuteMetadataAsync(request, ct);
        }
    }

    /// <summary>
    /// Creating a table or column can outlast the HTTP request (Dataverse keeps working after the client gives up).
    /// On a transport error or timeout, wait for the component to appear instead of failing, then carry on.
    /// </summary>
    private async Task ExecuteMetadataAsync(OrganizationRequest request, CancellationToken ct)
    {
        if (Probe(request) is { } existing && await ExistsAsync(existing, ct))
        {
            // Every create is safe to run again: an earlier, interrupted deploy may have made the component (the live
            // state does not read relationships at all), and creating it twice fails ("... is not unique").
            await Progress($"{CreatedName(request)} already exists; kept as is.");
            return;
        }

        try
        {
            await Executor.ExecuteAsync(request, ct);
        }
        catch (Exception ex) when (IsTransient(ex) && !ct.IsCancellationRequested && Probe(request) is { } probe)
        {
            var deadline = DateTimeOffset.UtcNow.AddMinutes(10);
            while (DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(TimeSpan.FromSeconds(15), ct);
                try
                {
                    await Executor.ExecuteAsync(probe, ct);
                    return; // it was created after all
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    // not there yet
                }
            }
            throw;
        }
    }

    internal static bool IsTransient(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
            if (e is HttpRequestException or TimeoutException or TaskCanceledException or IOException or System.Net.Sockets.SocketException
                || e.Message.Contains("timed out", StringComparison.OrdinalIgnoreCase)
                || e.Message.Contains("error occurred while sending the request", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    internal static string CreatedName(OrganizationRequest request) => request switch
    {
        CreateEntityRequest e => $"Table {e.Entity.LogicalName}",
        CreateAttributeRequest a => $"Column {a.EntityName}.{a.Attribute.LogicalName}",
        CreateOptionSetRequest o => $"Choice {o.OptionSet.Name}",
        CreateOneToManyRequest r => $"Relationship {r.OneToManyRelationship.SchemaName}",
        CreateManyToManyRequest m => $"Relationship {m.ManyToManyRelationship.SchemaName}",
        _ => request.RequestName,
    };

    /// <summary>True when a metadata read returns the component; a not-found fault (or any read error) means create it.</summary>
    private async Task<bool> ExistsAsync(OrganizationRequest probe, CancellationToken ct)
    {
        try
        {
            var response = await Executor.ExecuteAsync(probe, ct);
            return response.Results.Values.Any(v => v is not null);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>A read that succeeds once the component a create request makes exists.</summary>
    internal static OrganizationRequest? Probe(OrganizationRequest request) => request switch
    {
        CreateEntityRequest e => new RetrieveEntityRequest { LogicalName = e.Entity.LogicalName, EntityFilters = EntityFilters.Entity },
        CreateAttributeRequest a => new RetrieveAttributeRequest { EntityLogicalName = a.EntityName, LogicalName = a.Attribute.LogicalName },
        CreateOptionSetRequest o => new RetrieveOptionSetRequest { Name = o.OptionSet.Name },
        CreateOneToManyRequest r => new RetrieveRelationshipRequest { Name = r.OneToManyRelationship.SchemaName },
        CreateManyToManyRequest m => new RetrieveRelationshipRequest { Name = m.ManyToManyRelationship.SchemaName },
        _ => null,
    };

    private IDataverseRequestExecutor Executor => _executor ?? throw new InvalidOperationException("BeginAsync was not called.");

    /// <summary>
    /// After tables and columns: main forms (back office and the ones the portal renders), publish, then the Power Pages
    /// content on the environment's chosen site, so one Deploy click needs no pac step.
    /// </summary>
    public async Task CompleteAsync(DeploymentEnvironmentInfo environment, CancellationToken ct)
    {
        var publisher = new DataversePortalPublisher(Executor, _solution, Progress);
        var app = new DataverseAppPublisher(Executor, _solution, Progress);
        foreach (var t in _desired.Where(c => c.Kind == "table" && c.Spec["isQueueEnabled"] is JsonValue v && v.TryGetValue<bool>(out var q) && q))
                await app.EnsureQueueEnabledAsync((string?)t.Spec["logicalName"] ?? t.Key, ct);
        await new DataverseOrgPublisher(Executor, Progress).PublishAsync(_desired, ct);
        var webResources = await app.PublishWebResourcesAsync(_desired, ct);
        await publisher.PublishFormsAsync(_desired, ct, webResources);
        await app.PublishAsync(_desired, ct);
        await PublishAsync(app, ct);
        await new DataverseRuntimeInstaller(Executor, _solution, Progress).InstallAsync(
            await (RuntimeAssembly?.Invoke() ?? Task.FromResult(DataverseRuntimeInstaller.FindAssembly())), ServiceCases(_desired), ct);
        if (InstallRuntimeFlows)
        {
            // The flows are an add-on to the deployed service: a refusal here is reported, not a failed deploy.
            try { await new DataverseRuntimeFlows(Executor, _solution, Progress).InstallAsync(ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                await Progress($"Timer and notification flows were not installed: {ex.Message}");
            }
        }
        if (Options(environment.Connection) is { PowerPagesSiteId: { } site } o)
            await publisher.PublishSiteAsync(site, o.PowerPagesSiteName, _desired, ct);
        else if (_desired.Any(c => c.Target == "powerpages"))
            await Progress("No Power Pages site chosen for this environment (Settings): portal content was not published.");
    }

    /// <summary>
    /// Publishes only this service's tables (their forms and views), which is far quicker than PublishAll. Publishing
    /// keeps running in Dataverse when the connection drops (seen after 60 s on a real environment), so a transport
    /// error is logged and the deploy carries on to the portal step instead of failing.
    /// </summary>
    private async Task PublishAsync(DataverseAppPublisher app, CancellationToken ct)
    {
        var tables = PublishTables(_desired);
        await Progress(tables.Count == 0 ? "Publishing customizations..." : $"Publishing {string.Join(", ", tables)}{(app.AppModules.Count > 0 ? " and the app" : "")}...");
        OrganizationRequest publish = tables.Count == 0
            ? new PublishAllXmlRequest()
            : new PublishXmlRequest { ParameterXml = DataverseAppPublisher.PublishXml(tables, app.Sitemaps, app.AppModules, app.WebResources) };
        try
        {
            await Executor.ExecuteAsync(publish, ct);
        }
        catch (Exception ex) when (IsTransient(ex) && !ct.IsCancellationRequested)
        {
            await Progress($"The connection dropped while publishing ({ex.Message}). Dataverse finishes publishing on its own; continuing.");
        }
    }

    /// <summary>Each service's case table, from its runtime config row: records created there start the workflow.</summary>
    internal static List<DataverseRuntimeInstaller.ServiceCase> ServiceCases(IReadOnlyList<DeploymentComponent> desired) =>
        desired.Where(c => c.Kind == "configRecord" && RuntimePlatform.RecordTable(c) == RuntimePlatform.ServiceConfigTable)
            .Select(RuntimePlatform.ToColumns)
            .Select(cols => (Key: cols.GetValueOrDefault("vsd_servicekey") as string, Table: cols.GetValueOrDefault("vsd_casetable") as string,
                Step: cols.GetValueOrDefault("vsd_casestepcolumn") as string))
            .Where(x => !string.IsNullOrEmpty(x.Key) && !string.IsNullOrEmpty(x.Table))
            .Select(x => new DataverseRuntimeInstaller.ServiceCase(x.Key!, x.Table!,
                x.Step is { } step && step.IndexOf('_') > 0 ? step[..step.IndexOf('_')] : "vsd"))
            .DistinctBy(x => x.CaseTable, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Tables this deploy wrote forms for or owns.</summary>
    internal static List<string> PublishTables(IReadOnlyList<DeploymentComponent> desired) =>
        desired.Where(c => (c.Kind == "table" && !c.IsBound && !RuntimePlatform.IsPlatformTable((string?)c.Spec["logicalName"] ?? c.Key))
                           || (c.Kind == "form" && c.Target == "modeldriven") || c.Kind is "basicForm" or "multistepForm")
            .Select(c => c.Kind == "table" ? (string?)c.Spec["logicalName"] ?? c.Key : (string?)c.Spec["table"])
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.Ordinal)
            .ToList();

    private async Task<Entity?> FindAsync(string table, string column, string value, CancellationToken ct, params string[] columns)
    {
        var q = new QueryExpression(table) { ColumnSet = new ColumnSet(columns.Length == 0 ? [column] : columns), TopCount = 1 };
        q.Criteria.AddCondition(column, ConditionOperator.Equal, value);
        var res = (RetrieveMultipleResponse)await Executor.ExecuteAsync(new RetrieveMultipleRequest { Query = q }, ct);
        return res.EntityCollection.Entities.FirstOrDefault();
    }

    private async Task ApplySolutionAsync(PlannedChange change, DeploymentComponent? component, CancellationToken ct)
    {
        if (change.Action == ChangeAction.Delete) return; // solutions are never deleted by a deploy
        var spec = component?.Spec ?? new JsonObject();
        var version = (string?)spec["version"] ?? "1.0.0.0";
        var existing = await FindAsync("solution", "uniquename", change.Key, ct, "solutionid", "uniquename");
        if (existing is not null)
        {
            await Executor.ExecuteAsync(new UpdateRequest { Target = new Entity("solution", existing.Id) { ["version"] = version } }, ct);
            return;
        }
        var prefix = (string?)spec["publisherPrefix"] ?? _prefix;
        var publisher = await FindAsync("publisher", "customizationprefix", prefix, ct, "publisherid")
            ?? throw new InvalidOperationException($"No publisher with prefix '{prefix}' in this environment. Create it first (Settings > Customizations > Publishers).");
        await Executor.ExecuteAsync(new CreateRequest
        {
            Target = new Entity("solution")
            {
                ["uniquename"] = change.Key,
                ["friendlyname"] = (string?)spec["displayName"]?["en"] ?? change.Key,
                ["version"] = version,
                ["description"] = (string?)spec["description"],
                ["publisherid"] = new EntityReference("publisher", publisher.Id),
            },
        }, ct);
    }

    private async Task ApplyEnvironmentVariableAsync(PlannedChange change, DeploymentComponent? component, CancellationToken ct)
    {
        var existing = await FindAsync("environmentvariabledefinition", "schemaname", change.Key, ct, "environmentvariabledefinitionid");
        if (change.Action == ChangeAction.Delete)
        {
            if (existing is not null) await Executor.ExecuteAsync(new DeleteRequest { Target = existing.ToEntityReference() }, ct);
            return;
        }
        var spec = component?.Spec ?? new JsonObject();
        var entity = new Entity("environmentvariabledefinition")
        {
            ["displayname"] = (string?)spec["displayName"]?["en"] ?? change.Key,
            ["description"] = (string?)spec["description"],
            ["defaultvalue"] = (string?)spec["defaultValue"],
            ["type"] = new OptionSetValue((string?)spec["type"] == "Secret" ? 100000005 : 100000000),
        };
        if (existing is not null)
        {
            entity.Id = existing.Id;
            await Executor.ExecuteAsync(new UpdateRequest { Target = entity }, ct);
            return;
        }
        entity["schemaname"] = change.Key;
        var create = new CreateRequest { Target = entity };
        if (_solution is not null) create["SolutionUniqueName"] = _solution;
        await Executor.ExecuteAsync(create, ct);
    }

    /// <summary>
    /// Upserts a runtime config row (matched on vsd_servicekey + vsd_serviceversion). Rows are never deleted: in-flight
    /// cases keep reading the version they started on, and the planner retains older versions' rows.
    /// </summary>
    private async Task ApplyConfigRecordAsync(PlannedChange change, DeploymentComponent? component, CancellationToken ct)
    {
        if (change.Action == ChangeAction.Delete || component is null) return;
        var table = RuntimePlatform.RecordTable(component);
        var columns = RuntimePlatform.ToColumns(component);
        var key = (string?)columns.GetValueOrDefault("vsd_servicekey") ?? "";
        var version = (string?)columns.GetValueOrDefault("vsd_serviceversion") ?? "";

        var q = new QueryExpression(table) { ColumnSet = new ColumnSet($"{table}id"), TopCount = 1 };
        q.Criteria.AddCondition("vsd_servicekey", ConditionOperator.Equal, key);
        q.Criteria.AddCondition("vsd_serviceversion", ConditionOperator.Equal, version);
        var existing = ((RetrieveMultipleResponse)await Executor.ExecuteAsync(new RetrieveMultipleRequest { Query = q }, ct)).EntityCollection.Entities.FirstOrDefault();

        var row = new Entity(table);
        foreach (var (column, value) in columns) row[column] = value is long n ? (int)n : value;
        if (existing is not null)
        {
            row.Id = existing.Id;
            await Executor.ExecuteAsync(new UpdateRequest { Target = row }, ct);
        }
        else
        {
            await Executor.ExecuteAsync(new CreateRequest { Target = row }, ct);
        }
    }
}
