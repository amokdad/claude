namespace Vsd.Infrastructure.Deployment;

/// <summary>A place a service can be deployed to. Kind "simulated" is stored locally; "dataverse" uses the connector.</summary>
public class DeploymentEnvironmentRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Key { get; set; }
    public required string Name { get; set; }
    public string Kind { get; set; } = EnvironmentKinds.Simulated;
    public string? Url { get; set; }

    /// <summary>Dataverse kind only: name of the configured Dataverse environment (Dataverse:Environments:&lt;name&gt;).</summary>
    public string? Connection { get; set; }

    /// <summary>Protected environments (Test, Prod) only accept approved or published versions.</summary>
    public bool IsProtected { get; set; }

    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public static class EnvironmentKinds
{
    public const string Simulated = "simulated";
    public const string Dataverse = "dataverse";
}

public static class JobTypes
{
    public const string Plan = "plan";
    public const string Deploy = "deploy";
}

public static class JobStatuses
{
    public const string Queued = "queued";
    public const string Running = "running";
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
}

/// <summary>A plan or deploy run. Deploy jobs keep the plan they executed and a snapshot of what was deployed.</summary>
public class DeploymentJobRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Monotonic order of creation (see Persistence.Sequence).</summary>
    public long Seq { get; set; }

    public required string ServiceKey { get; set; }
    public required string Version { get; set; }
    public required string EnvironmentKey { get; set; }
    public string Type { get; set; } = JobTypes.Plan;
    public string Status { get; set; } = JobStatuses.Queued;
    public bool AllowDestructive { get; set; }
    public string? RequestedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>DeploymentPlan JSON.</summary>
    public string? PlanJson { get; set; }

    /// <summary>Hash of the plan's actions; a deploy can require the plan the user reviewed.</summary>
    public string? PlanFingerprint { get; set; }

    /// <summary>Components in the environment after a successful deploy (the baseline for the next plan).</summary>
    public string? SnapshotJson { get; set; }

    public string? Error { get; set; }
    public List<DeploymentLogRecord> Logs { get; set; } = [];
}

public class DeploymentLogRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid JobId { get; set; }
    public int Seq { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public string Level { get; set; } = "info";
    public required string Message { get; set; }
}

/// <summary>State of a simulated environment: one row per component.</summary>
public class SimulatedComponentRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string EnvironmentKey { get; set; }
    public required string ComponentId { get; set; }
    public required string Kind { get; set; }
    public required string Key { get; set; }
    public required string SpecJson { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
