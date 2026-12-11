using System.Reflection;
using System.Security.Cryptography;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;

namespace Vsd.Infrastructure.Deployment.Dataverse;

/// <summary>
/// Installs or upgrades the workflow engine (the signed Vsd.Runtime.Plugins assembly) in a Dataverse environment:
/// the plug-in assembly, its plug-in types, the steps on the runtime tables and on each service's case table, and the
/// vsd_ProcessDueTimers custom API. Everything is found by name first, so a second run changes nothing (the assembly
/// is only uploaded again when its bytes change).
/// </summary>
public sealed class DataverseRuntimeInstaller(IDataverseRequestExecutor executor, string? solution, Func<string, Task> log)
{
    public const string PluginAssembly = "Vsd.Runtime.Plugins";
    public const string DueTimersApi = "vsd_ProcessDueTimers";
    private const string Ns = "Vsd.Runtime.Plugins.";

    /// <summary>A service whose case table starts the workflow when a record is created on it.</summary>
    public sealed record ServiceCase(string ServiceKey, string CaseTable, string Prefix = "vsd");

    private sealed record StepSpec(string Name, string Type, string Message, string Table, bool Async, string? Filtering, string? Configuration);

    internal static IReadOnlyList<string> PluginTypes =>
        ["StartCasePlugin", "CaseCreatedPlugin", "ApplicantActionPlugin", "WorkItemPlugin", "ActionRequestCallbackPlugin", "PublishVersionPlugin", "ProcessDueTimersPlugin"];

    private static IEnumerable<StepSpec> Steps(IEnumerable<ServiceCase> services) =>
    [
        new("VSD: start case", "StartCasePlugin", "Create", "vsd_workflowinstance", false, null, null),
        new("VSD: work item action", "WorkItemPlugin", "Update", "vsd_workitem", false, "vsd_outcome,vsd_decision,vsd_claim", null),
        new("VSD: action request callback", "ActionRequestCallbackPlugin", "Update", "vsd_actionrequest", false, "vsd_status", null),
        new("VSD: publish version", "PublishVersionPlugin", "Update", "vsd_serviceconfig", true, "vsd_status", null),
        .. services.Select(s => new StepSpec($"VSD: new {s.ServiceKey} case", "CaseCreatedPlugin", "Create", s.CaseTable, false, null, s.ServiceKey)),
        .. services.Select(s => new StepSpec($"VSD: {s.ServiceKey} applicant action", "ApplicantActionPlugin", "Update", s.CaseTable, false, $"{s.Prefix}_applicantaction", s.ServiceKey)),
    ];

    /// <summary>Step names the installer manages for these services (tests).</summary>
    internal static IReadOnlyList<string> StepNames(IEnumerable<ServiceCase> services) => Steps(services).Select(s => s.Name).ToList();

    /// <summary>Finds the built plug-in assembly: VSD_RUNTIME_ASSEMBLY, else runtime/Vsd.Runtime.Plugins/bin/{Release|Debug}/net462 above the app.</summary>
    public static string? FindAssembly()
    {
        if (Environment.GetEnvironmentVariable("VSD_RUNTIME_ASSEMBLY") is { Length: > 0 } configured) return File.Exists(configured) ? configured : null;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            foreach (var config in new[] { "Release", "Debug" })
            {
                var path = Path.Combine(dir.FullName, "runtime", PluginAssembly, "bin", config, "net462", PluginAssembly + ".dll");
                if (File.Exists(path)) return path;
            }
        return null;
    }

    public async Task InstallAsync(string? assemblyPath, IReadOnlyList<ServiceCase> services, CancellationToken ct)
    {
        if (assemblyPath is null || !File.Exists(assemblyPath))
        {
            await log("WARNING: workflow engine not installed: build it first (dotnet build runtime/Vsd.Runtime.slnx -c Release with the signing key at runtime/vsd.snk).");
            return;
        }
        var name = AssemblyName.GetAssemblyName(assemblyPath);
        var token = name.GetPublicKeyToken();
        if (token is null || token.Length == 0)
        {
            await log($"WARNING: workflow engine not installed: {Path.GetFileName(assemblyPath)} is not strong-name signed (put the key at runtime/vsd.snk and build again).");
            return;
        }

        var bytes = await File.ReadAllBytesAsync(assemblyPath, ct);
        var hash = "sha256:" + Convert.ToHexString(SHA256.HashData(bytes));
        var assemblyId = await UpsertAssemblyAsync(name, token, bytes, hash, ct);

        var types = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var t in PluginTypes) types[t] = await EnsurePluginTypeAsync(assemblyId, Ns + t, ct);

        foreach (var step in Steps(services)) await EnsureStepAsync(step, types[step.Type], ct);
        await EnsureDueTimersApiAsync(types["ProcessDueTimersPlugin"], ct);
        await log($"Workflow engine ready: {services.Count} case table(s) start cases ({string.Join(", ", services.Select(s => s.CaseTable))}).");
    }

    private async Task<Guid> UpsertAssemblyAsync(AssemblyName name, byte[] token, byte[] bytes, string hash, CancellationToken ct)
    {
        var existing = await FindAsync("pluginassembly", "name", PluginAssembly, ct, "description", "version");
        var fields = new Dictionary<string, object?>
        {
            ["content"] = Convert.ToBase64String(bytes),
            ["version"] = name.Version?.ToString() ?? "1.0.0.0",
            ["culture"] = "neutral",
            ["publickeytoken"] = Convert.ToHexString(token).ToLowerInvariant(),
            ["description"] = hash,
        };
        if (existing is not null)
        {
            if (existing.GetAttributeValue<string>("description") == hash)
            {
                await log($"Workflow engine assembly {PluginAssembly} {name.Version} is up to date.");
                return existing.Id;
            }
            var update = new Entity("pluginassembly", existing.Id);
            foreach (var (k, v) in fields) update[k] = v;
            await executor.ExecuteAsync(new UpdateRequest { Target = update }, ct);
            await log($"Updated workflow engine assembly {PluginAssembly} to {name.Version}.");
            return existing.Id;
        }
        var row = new Entity("pluginassembly")
        {
            ["name"] = PluginAssembly,
            ["isolationmode"] = new OptionSetValue(2), // sandbox
            ["sourcetype"] = new OptionSetValue(0),    // database
        };
        foreach (var (k, v) in fields) row[k] = v;
        var id = await CreateAsync(row, ct);
        await log($"Registered workflow engine assembly {PluginAssembly} {name.Version}.");
        return id;
    }

    private async Task<Guid> EnsurePluginTypeAsync(Guid assemblyId, string typeName, CancellationToken ct)
    {
        var q = Query("plugintype", 1, "typename");
        q.Criteria.AddCondition("typename", ConditionOperator.Equal, typeName);
        q.Criteria.AddCondition("pluginassemblyid", ConditionOperator.Equal, assemblyId);
        if (await FirstAsync(q, ct) is { } found) return found.Id;
        return await CreateAsync(new Entity("plugintype")
        {
            ["pluginassemblyid"] = new EntityReference("pluginassembly", assemblyId),
            ["typename"] = typeName,
            ["friendlyname"] = typeName[Ns.Length..],
            ["name"] = typeName,
        }, ct, solutionComponent: false);
    }

    private async Task EnsureStepAsync(StepSpec step, Guid typeId, CancellationToken ct)
    {
        var message = await FindAsync("sdkmessage", "name", step.Message, ct);
        if (message is null)
        {
            await log($"Could not register step \"{step.Name}\": message {step.Message} not found.");
            return;
        }
        var fq = Query("sdkmessagefilter", 1, "sdkmessagefilterid");
        fq.Criteria.AddCondition("sdkmessageid", ConditionOperator.Equal, message.Id);
        fq.Criteria.AddCondition("primaryobjecttypecode", ConditionOperator.Equal, step.Table);
        var filter = await FirstAsync(fq, ct);
        if (filter is null)
        {
            await log($"Could not register step \"{step.Name}\": table {step.Table} has no {step.Message} message (is the table deployed?).");
            return;
        }

        var fields = new Dictionary<string, object?>
        {
            ["eventhandler"] = new EntityReference("plugintype", typeId),
            ["sdkmessageid"] = new EntityReference("sdkmessage", message.Id),
            ["sdkmessagefilterid"] = new EntityReference("sdkmessagefilter", filter.Id),
            ["stage"] = new OptionSetValue(40), // post-operation
            ["mode"] = new OptionSetValue(step.Async ? 1 : 0),
            ["rank"] = 1,
            ["supporteddeployment"] = new OptionSetValue(0), // server
            ["filteringattributes"] = step.Filtering,
            ["configuration"] = step.Configuration,
            ["asyncautodelete"] = step.Async,
        };
        var existing = await FindAsync("sdkmessageprocessingstep", "name", step.Name, ct, "configuration", "filteringattributes");
        if (existing is not null)
        {
            if (existing.GetAttributeValue<string>("configuration") == step.Configuration
                && existing.GetAttributeValue<string>("filteringattributes") == step.Filtering) return;
            var update = new Entity("sdkmessageprocessingstep", existing.Id);
            foreach (var (k, v) in fields) update[k] = v;
            await executor.ExecuteAsync(new UpdateRequest { Target = update }, ct);
            await log($"Updated step \"{step.Name}\".");
            return;
        }
        var row = new Entity("sdkmessageprocessingstep") { ["name"] = step.Name, ["description"] = "Visual Service Designer workflow engine" };
        foreach (var (k, v) in fields) row[k] = v;
        await CreateAsync(row, ct);
        await log($"Registered step \"{step.Name}\" ({step.Message} of {step.Table}).");
    }

    private async Task EnsureDueTimersApiAsync(Guid typeId, CancellationToken ct)
    {
        var api = await FindAsync("customapi", "uniquename", DueTimersApi, ct);
        var apiId = api?.Id ?? await CreateAsync(new Entity("customapi")
        {
            ["uniquename"] = DueTimersApi,
            ["name"] = DueTimersApi,
            ["displayname"] = "VSD: process due timers",
            ["description"] = "Wakes cases whose SLA or timer is due. Call it every few minutes from a scheduled flow.",
            ["bindingtype"] = new OptionSetValue(0),                     // global
            ["isfunction"] = false,
            ["allowedcustomprocessingsteptype"] = new OptionSetValue(0), // none
            ["plugintypeid"] = new EntityReference("plugintype", typeId),
        }, ct);
        if (api is null) await log($"Registered custom API {DueTimersApi}.");

        await EnsureApiPartAsync("customapirequestparameter", apiId, "InstanceId", 10, isOptional: true, ct); // String
        await EnsureApiPartAsync("customapiresponseproperty", apiId, "Processed", 7, isOptional: null, ct);   // Integer
    }

    private async Task EnsureApiPartAsync(string table, Guid apiId, string name, int type, bool? isOptional, CancellationToken ct)
    {
        var q = Query(table, 1, "uniquename");
        q.Criteria.AddCondition("customapiid", ConditionOperator.Equal, apiId);
        q.Criteria.AddCondition("uniquename", ConditionOperator.Equal, name);
        if (await FirstAsync(q, ct) is not null) return;
        var row = new Entity(table)
        {
            ["customapiid"] = new EntityReference("customapi", apiId),
            ["uniquename"] = name,
            ["name"] = $"{DueTimersApi}.{name}",
            ["displayname"] = name,
            ["description"] = name,
            ["type"] = new OptionSetValue(type),
        };
        if (isOptional is { } optional) row["isoptional"] = optional;
        await CreateAsync(row, ct);
    }

    private async Task<Guid> CreateAsync(Entity row, CancellationToken ct, bool solutionComponent = true)
    {
        var create = new CreateRequest { Target = row };
        if (solutionComponent && solution is not null) create["SolutionUniqueName"] = solution;
        return ((CreateResponse)await executor.ExecuteAsync(create, ct)).id;
    }

    private static QueryExpression Query(string table, int top, params string[] columns) =>
        new(table) { ColumnSet = new ColumnSet(columns), TopCount = top };

    private async Task<Entity?> FirstAsync(QueryExpression q, CancellationToken ct) =>
        ((RetrieveMultipleResponse)await executor.ExecuteAsync(new RetrieveMultipleRequest { Query = q }, ct)).EntityCollection.Entities.FirstOrDefault();

    private Task<Entity?> FindAsync(string table, string column, string value, CancellationToken ct, params string[] columns)
    {
        var q = Query(table, 1, columns.Length == 0 ? [column] : columns);
        q.Criteria.AddCondition(column, ConditionOperator.Equal, value);
        return FirstAsync(q, ct);
    }
}
