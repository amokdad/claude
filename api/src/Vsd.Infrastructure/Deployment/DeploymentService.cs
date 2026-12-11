using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vsd.Compiler;
using Vsd.Compiler.Components;
using Vsd.Compiler.Deployment;
using Vsd.Domain.Definition;
using Vsd.Domain.Services;
using Vsd.Infrastructure.Audit;
using Vsd.Infrastructure.Persistence;
using Vsd.Dataverse;

namespace Vsd.Infrastructure.Deployment;

/// <summary>Outcome of a service operation: a value, or an HTTP-like status with an error message.</summary>
public sealed record OpResult<T>(T? Value, int Status = 200, string? Error = null, object? Details = null)
{
    public bool Ok => Status is >= 200 and < 300;
    public static OpResult<T> Success(T value) => new(value);
    public static OpResult<T> Fail(int status, string error, object? details = null) => new(default, status, error, details);
}

public sealed record DeployRequest(string Environment, bool AcknowledgeWarnings = false, bool AllowDestructive = false, Guid? PlanJobId = null);

public sealed record PlanResponse(Guid JobId, string Fingerprint, DeploymentPlan Plan);

/// <summary>
/// Plans and deploys service versions to environments, keeps job logs and per-environment snapshots,
/// and writes the audit trail. Deploy jobs run in the background (<see cref="DeploymentQueue"/>) or inline.
/// </summary>
public sealed class DeploymentService(
    VsdDbContext db,
    ServiceCompiler compiler,
    IEnumerable<IDeploymentTarget> targets,
    AuditLog audit,
    DeploymentQueue queue,
    IDataverseEnvironments dataverse)
{
    public static readonly JsonSerializerOptions PlanJson = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task<IReadOnlyList<DeploymentEnvironmentRecord>> ListEnvironmentsAsync(CancellationToken ct = default)
    {
        await EnsureDefaultEnvironmentsAsync(ct);
        return (await db.Environments.AsNoTracking().ToListAsync(ct)).OrderBy(e => e.SortOrder).ThenBy(e => e.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>Seeds Dev/Test/Prod simulated environments, plus one per configured (non-sample) Dataverse environment.</summary>
    public async Task EnsureDefaultEnvironmentsAsync(CancellationToken ct = default)
    {
        var existing = (await db.Environments.Select(e => e.Key).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        void Seed(string key, string name, string kind, bool isProtected, int order, string? url = null, string? connection = null)
        {
            if (existing.Add(key))
                db.Environments.Add(new DeploymentEnvironmentRecord { Key = key, Name = name, Kind = kind, IsProtected = isProtected, SortOrder = order, Url = url, Connection = connection });
        }
        Seed("dev", "Dev (simulated)", EnvironmentKinds.Simulated, false, 10);
        Seed("test", "Test (simulated)", EnvironmentKinds.Simulated, true, 20);
        Seed("prod", "Production (simulated)", EnvironmentKinds.Simulated, true, 30);
        var order = 40;
        foreach (var dv in dataverse.List().Where(e => e.Kind != DataverseEnvironmentOptions.SampleKind && e.IsConfigured))
        {
            var key = ("dv-" + new string(dv.Name.ToLowerInvariant().Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').ToArray()));
            var stage = dv.Stage?.ToLowerInvariant();
            Seed(key.Length > 50 ? key[..50] : key, $"Dataverse: {dv.DisplayName}", EnvironmentKinds.Dataverse,
                isProtected: stage is "test" or "prod" or "production", order++, dv.Url, dv.Name);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<OpResult<(ServiceDefinition Definition, ServiceVersionRecord Record, CompilationResult Compiled)>> CompileVersionAsync(string key, string version, CancellationToken ct = default)
    {
        var record = await db.ServiceVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Service!.Key == key && v.Version == version, ct);
        if (record is null) return OpResult<(ServiceDefinition, ServiceVersionRecord, CompilationResult)>.Fail(404, $"Version {version} of '{key}' not found.");
        var def = DefinitionJson.Parse(record.DefinitionJson);
        var compiled = compiler.Compile(def);
        if (!compiled.Success)
            return OpResult<(ServiceDefinition, ServiceVersionRecord, CompilationResult)>.Fail(422, "The definition has validation errors.", compiled.Issues);
        return OpResult<(ServiceDefinition, ServiceVersionRecord, CompilationResult)>.Success((def, record, compiled));
    }

    /// <summary>
    /// Runs one test case through the workflow engine installed in a Dataverse environment (see <see cref="Dataverse.DataverseRuntimeCheck"/>).
    /// Creates real records there, so it is refused on protected environments.
    /// </summary>
    public async Task<OpResult<Dataverse.DataverseRuntimeCheck.Result>> RuntimeCheckAsync(string key, string version, string environmentKey,
        Dataverse.IDataverseRequestExecutorFactory executors, string actor, CancellationToken ct = default)
    {
        await EnsureDefaultEnvironmentsAsync(ct);
        var env = await db.Environments.AsNoTracking().FirstOrDefaultAsync(e => e.Key == environmentKey, ct);
        if (env is null || env.Kind != EnvironmentKinds.Dataverse)
            return OpResult<Dataverse.DataverseRuntimeCheck.Result>.Fail(404, $"Dataverse environment '{environmentKey}' not found.");
        if (env.IsProtected)
            return OpResult<Dataverse.DataverseRuntimeCheck.Result>.Fail(409, $"{env.Name} is protected: the runtime check creates test records, so it only runs on development environments.");
        var compiled = await CompileVersionAsync(key, version, ct);
        if (!compiled.Ok) return OpResult<Dataverse.DataverseRuntimeCheck.Result>.Fail(compiled.Status, compiled.Error!, compiled.Details);
        var (def, _, result) = compiled.Value;
        var caseTable = Dataverse.DataverseDeploymentTarget.ServiceCases(result.Components ?? []).FirstOrDefault()?.CaseTable;
        if (caseTable is null) return OpResult<Dataverse.DataverseRuntimeCheck.Result>.Fail(422, "The service has no case table.");
        var executor = executors.For(env.Connection);
        if (executor is null) return OpResult<Dataverse.DataverseRuntimeCheck.Result>.Fail(503, $"{env.Name} has no saved connection.");

        var check = await new Dataverse.DataverseRuntimeCheck(executor).RunAsync(def, caseTable, ct);
        audit.Add(actor, key, version, "runtimeChecked", $"{env.Name}: case {check.CaseId} {(check.Closed ? "ran to the end" : "did not finish")}");
        await db.SaveChangesAsync(ct);
        return OpResult<Dataverse.DataverseRuntimeCheck.Result>.Success(check);
    }

    public async Task<OpResult<PlanResponse>> PlanAsync(string key, string version, string environmentKey, string actor, CancellationToken ct = default)
    {
        await EnsureDefaultEnvironmentsAsync(ct);
        var env = await db.Environments.AsNoTracking().FirstOrDefaultAsync(e => e.Key == environmentKey, ct);
        if (env is null) return OpResult<PlanResponse>.Fail(404, $"Environment '{environmentKey}' not found.");
        var compiled = await CompileVersionAsync(key, version, ct);
        if (!compiled.Ok) return OpResult<PlanResponse>.Fail(compiled.Status, compiled.Error!, compiled.Details);

        var (_, record, result) = compiled.Value;
        var plan = await BuildPlanAsync(key, version, env, result.Components ?? [], ct);
        AddVersionWarnings(plan, env, record, out var finalPlan);

        var job = new DeploymentJobRecord
        {
            Seq = Sequence.Next(),
            ServiceKey = key,
            Version = version,
            EnvironmentKey = env.Key,
            Type = JobTypes.Plan,
            Status = JobStatuses.Succeeded,
            RequestedBy = actor,
            StartedAt = DateTimeOffset.UtcNow,
            FinishedAt = DateTimeOffset.UtcNow,
            PlanJson = JsonSerializer.Serialize(finalPlan, PlanJson),
            PlanFingerprint = Fingerprint(finalPlan),
        };
        db.DeploymentJobs.Add(job);
        audit.Add(actor, key, version, "planned",
            $"{env.Name}: {finalPlan.Summary.Create} to create, {finalPlan.Summary.Update} to change, {finalPlan.Summary.Delete} to delete, {finalPlan.Summary.Warnings} warning(s), {finalPlan.Summary.Blocking} blocking");
        await db.SaveChangesAsync(ct);
        return OpResult<PlanResponse>.Success(new PlanResponse(job.Id, job.PlanFingerprint!, finalPlan));
    }

    private static void AddVersionWarnings(DeploymentPlan plan, DeploymentEnvironmentRecord env, ServiceVersionRecord record, out DeploymentPlan result)
    {
        result = plan;
        if (env.IsProtected && record.Status is not (VersionStatus.Approved or VersionStatus.Published))
        {
            var warnings = plan.Warnings.Append(new PlanWarning(PlanSeverity.Blocking, "releaseNotApproved", "version", record.Version,
                $"{env.Name} only accepts approved or published versions; {record.Version} is {record.Status}.")).ToList();
            result = plan with { Warnings = warnings, Summary = plan.Summary with { Blocking = plan.Summary.Blocking + 1 } };
        }
        if (env.Kind == EnvironmentKinds.Simulated)
        {
            // A simulated environment never touches Dataverse. Say so in every plan and make the deploy require an explicit
            // acknowledgement, so a "successful" simulated deploy is never mistaken for a real one.
            var warnings = result.Warnings.Prepend(new PlanWarning(PlanSeverity.Warning, "simulatedEnvironment", "environment", env.Key,
                $"{env.Name} is a simulation: nothing is sent to Dataverse or Power Pages. Connect a Dataverse environment in Settings to deploy for real.")).ToList();
            result = result with { Warnings = warnings, Summary = result.Summary with { Warnings = result.Summary.Warnings + 1 } };
        }
        if (record.Status == VersionStatus.Retired)
        {
            var warnings = result.Warnings.Append(new PlanWarning(PlanSeverity.Blocking, "versionRetired", "version", record.Version,
                $"Version {record.Version} is retired and cannot be deployed.")).ToList();
            result = result with { Warnings = warnings, Summary = result.Summary with { Blocking = result.Summary.Blocking + 1 } };
        }
    }

    private async Task<DeploymentPlan> BuildPlanAsync(string key, string version, DeploymentEnvironmentRecord env, IReadOnlyList<DeploymentComponent> desired, CancellationToken ct)
    {
        var target = TargetFor(env);
        var info = Info(env);
        var lastDeployed = await LastSnapshotAsync(key, env.Key, ct);
        var live = await target.ReadStateAsync(info, desired.Concat(lastDeployed).ToList(), ct);
        return DeploymentPlanner.Plan(key, version, env.Name, desired, lastDeployed, live);
    }

    public async Task<OpResult<DeploymentJobRecord>> StartDeployAsync(string key, string version, DeployRequest request, string actor, bool runInline, CancellationToken ct = default)
    {
        await EnsureDefaultEnvironmentsAsync(ct);
        var env = await db.Environments.AsNoTracking().FirstOrDefaultAsync(e => e.Key == request.Environment, ct);
        if (env is null) return OpResult<DeploymentJobRecord>.Fail(404, $"Environment '{request.Environment}' not found.");

        var busy = await db.DeploymentJobs.AnyAsync(j => j.EnvironmentKey == env.Key && j.Type == JobTypes.Deploy
            && (j.Status == JobStatuses.Queued || j.Status == JobStatuses.Running), ct);
        if (busy) return OpResult<DeploymentJobRecord>.Fail(409, $"A deployment to {env.Name} is already running.");

        var compiled = await CompileVersionAsync(key, version, ct);
        if (!compiled.Ok) return OpResult<DeploymentJobRecord>.Fail(compiled.Status, compiled.Error!, compiled.Details);
        var (_, record, result) = compiled.Value;

        var raw = await BuildPlanAsync(key, version, env, result.Components ?? [], ct);
        AddVersionWarnings(raw, env, record, out var plan);
        var fingerprint = Fingerprint(plan);

        if (request.PlanJobId is { } planId)
        {
            var reviewed = await db.DeploymentJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == planId, ct);
            if (reviewed is null || reviewed.ServiceKey != key || reviewed.Version != version || reviewed.EnvironmentKey != env.Key)
                return OpResult<DeploymentJobRecord>.Fail(400, "The reviewed plan does not belong to this service, version and environment.");
            if (reviewed.PlanFingerprint != fingerprint)
                return OpResult<DeploymentJobRecord>.Fail(409, "The environment or design changed since the plan was reviewed. Run the plan again.", plan);
        }
        if (!plan.CanDeploy)
            return OpResult<DeploymentJobRecord>.Fail(422, "The plan has blocking warnings.", plan);
        if (plan.RequiresAcknowledgement && !request.AcknowledgeWarnings)
            return OpResult<DeploymentJobRecord>.Fail(422, "The plan has warnings that must be acknowledged (acknowledgeWarnings: true).", plan);

        var job = new DeploymentJobRecord
        {
            Seq = Sequence.Next(),
            ServiceKey = key,
            Version = version,
            EnvironmentKey = env.Key,
            Type = JobTypes.Deploy,
            Status = JobStatuses.Queued,
            AllowDestructive = request.AllowDestructive,
            RequestedBy = actor,
            PlanJson = JsonSerializer.Serialize(plan, PlanJson),
            PlanFingerprint = fingerprint,
        };
        db.DeploymentJobs.Add(job);
        audit.Add(actor, key, version, "deployStarted", $"{env.Name}: {plan.Summary.Create} to create, {plan.Summary.Update} to change, {plan.Summary.Delete} to delete");
        await db.SaveChangesAsync(ct);

        if (runInline) await RunJobAsync(job.Id, ct);
        else queue.Enqueue(job.Id);
        return OpResult<DeploymentJobRecord>.Success((await GetJobAsync(job.Id, ct))!);
    }

    /// <summary>Executes a queued deploy job: applies the plan in dependency order and records the new snapshot.</summary>
    public async Task RunJobAsync(Guid jobId, CancellationToken ct = default)
    {
        var job = await db.DeploymentJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
        if (job is null || job.Status != JobStatuses.Queued) return;
        var env = await db.Environments.AsNoTracking().FirstAsync(e => e.Key == job.EnvironmentKey, ct);
        var seq = 0;
        var clock = Stopwatch.StartNew();
        async Task Log(string message, string level = "info")
        {
            db.DeploymentLogs.Add(new DeploymentLogRecord { JobId = job.Id, Seq = ++seq, Level = level, Message = message });
            await db.SaveChangesAsync(ct);
        }

        job.Status = JobStatuses.Running;
        job.StartedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        try
        {
            var compiled = await CompileVersionAsync(job.ServiceKey, job.Version, ct);
            if (!compiled.Ok) throw new InvalidOperationException(compiled.Error);
            var (def, _, result) = compiled.Value;
            var desired = result.Components ?? [];
            var solution = desired.FirstOrDefault(c => c.Kind == "solution")?.Key ?? job.ServiceKey;
            await Log($"Compiled {def.Metadata.Name.En} {job.Version}: {desired.Count} components ({string.Join(", ", desired.GroupBy(c => c.Target).Select(g => $"{g.Key} {g.Count()}"))})");
            if (env.Kind == EnvironmentKinds.Simulated)
                await Log($"SIMULATION: {env.Name} is not a real environment. Nothing below is sent to Dataverse or Power Pages.", "warning");
            await Log($"Packaging solution {solution} {job.Version} (unmanaged) for {env.Name}");

            var plan = JsonSerializer.Deserialize<DeploymentPlan>(job.PlanJson!, PlanJson)!;
            var target = TargetFor(env);
            var info = Info(env);
            var byId = desired.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
            var applied = new Dictionary<ChangeAction, int>();
            var skipped = new List<PlannedChange>();
            var viaSolution = new List<PlannedChange>();
            if (target is Dataverse.DataverseDeploymentTarget dvTarget) dvTarget.Progress = m => Log(m);
            await target.BeginAsync(info, desired, ct);

            foreach (var change in DeploymentPlanner.ApplyOrder(plan, desired))
            {
                if (!target.CanApply(change.Kind))
                {
                    viaSolution.Add(change);
                    continue;
                }
                if (change.Action == ChangeAction.Delete && !job.AllowDestructive && IsDataKind(change.Kind))
                {
                    skipped.Add(change);
                    await Log($"Skipped delete of {change.Kind} {change.Key} (destructive changes not allowed)", "warning");
                    continue;
                }
                if (IsSlowKind(change.Kind) && change.Action == ChangeAction.Create)
                    await Log($"Creating {change.Kind} {change.Key} (Dataverse can take a few minutes)...");
                await target.ApplyAsync(info, change, byId.GetValueOrDefault(change.Id), ct);
                applied[change.Action] = applied.GetValueOrDefault(change.Action) + 1;
                var verb = change.Action switch { ChangeAction.Create => "Created", ChangeAction.Update => "Updated", _ => "Deleted" };
                var detail = change.Changes.Count > 0 ? $" ({string.Join(", ", change.Changes.Select(c => c.Property))})" : "";
                await Log($"{verb} {change.Kind} {change.Key}{detail}");
            }

            await target.CompleteAsync(info, ct);
            if (target is Dataverse.DataverseDeploymentTarget)
                viaSolution.RemoveAll(c => Dataverse.DataverseDeploymentTarget.PublishedOnComplete.Contains(c.Kind)); // forms and portal content: done in CompleteAsync
            if (viaSolution.Count > 0)
                await Log($"Not applied directly ({string.Join(", ", viaSolution.GroupBy(c => c.Kind).Select(g => $"{g.Count()} {g.Key}"))}): import the exported solution with pac to deploy them.", "warning");

            // Snapshot: everything now deployed for this service, including runtime rows kept for in-flight cases
            // and deletions that were skipped.
            var previous = await LastSnapshotAsync(job.ServiceKey, job.EnvironmentKey, ct);
            var keepIds = plan.Changes.Where(c => c.Action == ChangeAction.Retain).Select(c => c.Id)
                .Concat(skipped.Select(s => s.Id)).ToHashSet(StringComparer.Ordinal);
            var notApplied = viaSolution.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
            var previousById = previous.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
            var snapshot = desired
                .Select(d => notApplied.Contains(d.Id) ? previousById.GetValueOrDefault(d.Id) : d)
                .OfType<DeploymentComponent>()
                .Concat(previous.Where(p => keepIds.Contains(p.Id) && !byId.ContainsKey(p.Id)))
                .ToList();
            job.SnapshotJson = ComponentJson.WriteComponents(snapshot);

            var retained = plan.Changes.Count(c => c.Action == ChangeAction.Retain);
            var inFlight = def.Versioning.InFlightPolicy ?? InFlightPolicy.FinishOnOriginal;
            await Log($"Active version for new cases in {env.Name}: {job.Version}. In-flight policy: {inFlight}" +
                (retained > 0 ? $"; {retained} runtime records of earlier versions kept for in-flight cases." : "."));

            job.Status = JobStatuses.Succeeded;
            job.FinishedAt = DateTimeOffset.UtcNow;
            await Log($"Deployed to {env.Name} in {clock.Elapsed.TotalSeconds:0.0} s: {applied.GetValueOrDefault(ChangeAction.Create)} created, {applied.GetValueOrDefault(ChangeAction.Update)} changed, {applied.GetValueOrDefault(ChangeAction.Delete)} deleted.", "success");
            audit.Add(job.RequestedBy ?? "system", job.ServiceKey, job.Version, "deployed",
                $"{env.Name}: {applied.GetValueOrDefault(ChangeAction.Create)} created, {applied.GetValueOrDefault(ChangeAction.Update)} changed, {applied.GetValueOrDefault(ChangeAction.Delete)} deleted");
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            job.Status = JobStatuses.Failed;
            job.FinishedAt = DateTimeOffset.UtcNow;
            var message = Describe(ex);
            job.Error = message.Length > 4000 ? message[..4000] : message;
            await Log($"Failed: {job.Error}", "error");
            audit.Add(job.RequestedBy ?? "system", job.ServiceKey, job.Version, "deployFailed", $"{env.Name}: {job.Error}");
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }

    private static bool IsSlowKind(string kind) => kind is "table" or "relationship" or "choice";

    /// <summary>The exception and its inner exceptions, e.g. "An error occurred while sending the request. -> The SSL connection could not be established".</summary>
    internal static string Describe(Exception ex)
    {
        var parts = new List<string>();
        for (var e = ex; e is not null && parts.Count < 6; e = e.InnerException)
            if (!string.IsNullOrWhiteSpace(e.Message) && !parts.Contains(e.Message)) parts.Add(e.Message);
        if (ex is AggregateException agg)
            foreach (var inner in agg.InnerExceptions.Skip(1).Take(3)) parts.Add(inner.Message);
        return string.Join(" -> ", parts);
    }

    public async Task<DeploymentJobRecord?> GetJobAsync(Guid id, CancellationToken ct = default)
    {
        var job = await db.DeploymentJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == id, ct);
        if (job is null) return null;
        job.Logs = await db.DeploymentLogs.AsNoTracking().Where(l => l.JobId == id).OrderBy(l => l.Seq).ToListAsync(ct);
        return job;
    }

    public async Task<IReadOnlyList<DeploymentJobRecord>> ListJobsAsync(string? serviceKey, string? environmentKey, int take = 50, CancellationToken ct = default)
    {
        var q = db.DeploymentJobs.AsNoTracking();
        if (serviceKey is not null) q = q.Where(j => j.ServiceKey == serviceKey);
        if (environmentKey is not null) q = q.Where(j => j.EnvironmentKey == environmentKey);
        return await q.OrderByDescending(j => j.Seq).Take(take).ToListAsync(ct);
    }

    /// <summary>Components deployed by the last successful deploy of this service to the environment.</summary>
    public async Task<IReadOnlyList<DeploymentComponent>> LastSnapshotAsync(string serviceKey, string environmentKey, CancellationToken ct = default)
    {
        var last = await db.DeploymentJobs.AsNoTracking()
            .Where(j => j.ServiceKey == serviceKey && j.EnvironmentKey == environmentKey && j.Type == JobTypes.Deploy && j.Status == JobStatuses.Succeeded)
            .OrderByDescending(j => j.Seq).FirstOrDefaultAsync(ct);
        return ComponentJson.ReadComponents(last?.SnapshotJson);
    }

    /// <summary>Latest successfully deployed version per environment for a service.</summary>
    public async Task<IReadOnlyDictionary<string, string>> LiveVersionsAsync(string serviceKey, CancellationToken ct = default)
    {
        var jobs = await db.DeploymentJobs.AsNoTracking()
            .Where(j => j.ServiceKey == serviceKey && j.Type == JobTypes.Deploy && j.Status == JobStatuses.Succeeded)
            .OrderByDescending(j => j.Seq).Select(j => new { j.EnvironmentKey, j.Version }).ToListAsync(ct);
        return jobs.GroupBy(j => j.EnvironmentKey).ToDictionary(g => g.Key, g => g.First().Version, StringComparer.Ordinal);
    }

    private IDeploymentTarget TargetFor(DeploymentEnvironmentRecord env) =>
        targets.FirstOrDefault(t => string.Equals(t.Kind, env.Kind, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException($"No deployment target for environment kind '{env.Kind}'.");

    private static DeploymentEnvironmentInfo Info(DeploymentEnvironmentRecord env) => new(env.Key, env.Name, env.Kind, env.Url, env.IsProtected, env.Connection);

    private static bool IsDataKind(string kind) => kind is "table" or "column" or "choice" or "relationship";

    public static string Fingerprint(DeploymentPlan plan)
    {
        var sb = new StringBuilder();
        foreach (var c in plan.Changes.OrderBy(c => c.Id, StringComparer.Ordinal))
            sb.Append(c.Action).Append(':').Append(c.Id).Append(':').Append(string.Join(',', c.Changes.Select(x => x.Property))).Append('\n');
        foreach (var w in plan.Warnings.OrderBy(w => w.Code, StringComparer.Ordinal).ThenBy(w => w.Key, StringComparer.Ordinal))
            sb.Append(w.Severity).Append(':').Append(w.Code).Append(':').Append(w.Key).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..32].ToLowerInvariant();
    }
}

/// <summary>Runs deploy jobs in the background, each in its own DI scope.</summary>
public sealed class DeploymentQueue(IServiceScopeFactory scopes)
{
    public void Enqueue(Guid jobId) => _ = Task.Run(async () =>
    {
        await using var scope = scopes.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<DeploymentService>();
        await service.RunJobAsync(jobId, CancellationToken.None);
    });
}
