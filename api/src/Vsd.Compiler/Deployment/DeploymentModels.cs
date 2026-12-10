using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Vsd.Compiler.Components;

namespace Vsd.Compiler.Deployment;

[JsonConverter(typeof(JsonStringEnumConverter<ChangeAction>))]
public enum ChangeAction
{
    Create,
    Update,
    Delete,
    /// <summary>Exists and matches the design.</summary>
    NoChange,
    /// <summary>Bound component (owned elsewhere): only checked for existence.</summary>
    Reference,
    /// <summary>Not in this version but kept (e.g. runtime rows used by in-flight cases on an older version).</summary>
    Retain,
}

[JsonConverter(typeof(JsonStringEnumConverter<PlanSeverity>))]
public enum PlanSeverity
{
    Info,
    /// <summary>Must be acknowledged before deploying.</summary>
    Warning,
    /// <summary>Deploy is not possible until fixed.</summary>
    Blocking,
}

public sealed record PropertyChange(string Property, string? From, string? To);

public sealed record PlannedChange(
    ChangeAction Action,
    string Target,
    string Kind,
    string Key,
    string DisplayName,
    IReadOnlyList<PropertyChange> Changes,
    string? Note = null)
{
    public string Id => DeploymentComponent.ComponentId(Kind, Key);
}

public sealed record PlanWarning(PlanSeverity Severity, string Code, string Kind, string Key, string Message);

public sealed record PlanSummary(int Create, int Update, int Delete, int Unchanged, int Retained, int Warnings, int Blocking, int Drifted)
{
    public bool HasChanges => Create + Update + Delete > 0;
}

public sealed record DeploymentPlan(
    string ServiceKey,
    string Version,
    string Environment,
    DateTimeOffset CreatedAt,
    bool LiveStateRead,
    IReadOnlyList<PlannedChange> Changes,
    IReadOnlyList<PlanWarning> Warnings,
    PlanSummary Summary)
{
    public bool CanDeploy => Summary.Blocking == 0;
    public bool RequiresAcknowledgement => Summary.Warnings > 0;
}

/// <summary>
/// What an environment holds for one component. Spec is null when only existence is known; Partial means the
/// spec holds only the properties the target can read (e.g. a column's type and length), so only those are compared.
/// </summary>
public sealed record LiveComponent(string Kind, string Key, JsonObject? Spec, bool Partial = false)
{
    public string Id => DeploymentComponent.ComponentId(Kind, Key);
}

/// <summary>Live state of an environment as far as a deployment target can read it.</summary>
public sealed record LiveState(IReadOnlyDictionary<string, LiveComponent> Components, IReadOnlySet<string> ReadableKinds)
{
    public static LiveState Unknown { get; } = new(new Dictionary<string, LiveComponent>(), new HashSet<string>());

    public bool CanRead(string kind) => ReadableKinds.Contains(kind) || ReadableKinds.Contains("*");
}

/// <param name="Connection">For Dataverse environments: the configured Dataverse environment name (Dataverse:Environments).</param>
public sealed record DeploymentEnvironmentInfo(string Key, string Name, string Kind, string? Url, bool IsProtected, string? Connection = null);

/// <summary>
/// Applies plans to one kind of environment. Implementations: a simulated environment (local, stored in the
/// designer DB) and Dataverse (through the Dataverse connector).
/// </summary>
public interface IDeploymentTarget
{
    /// <summary>"simulated" or "dataverse"; matches the environment's kind.</summary>
    string Kind { get; }

    Task<LiveState> ReadStateAsync(DeploymentEnvironmentInfo environment, IReadOnlyCollection<DeploymentComponent> components, CancellationToken ct);

    Task ApplyAsync(DeploymentEnvironmentInfo environment, PlannedChange change, DeploymentComponent? component, CancellationToken ct);

    /// <summary>Called once before the first change, with every desired component (e.g. to learn the solution name).</summary>
    Task BeginAsync(DeploymentEnvironmentInfo environment, IReadOnlyList<DeploymentComponent> desired, CancellationToken ct) => Task.CompletedTask;

    /// <summary>False for kinds this target cannot apply directly; those ship with the exported solution instead.</summary>
    bool CanApply(string kind) => true;

    /// <summary>Called once after all changes were applied (e.g. publish customizations).</summary>
    Task CompleteAsync(DeploymentEnvironmentInfo environment, CancellationToken ct) => Task.CompletedTask;
}
