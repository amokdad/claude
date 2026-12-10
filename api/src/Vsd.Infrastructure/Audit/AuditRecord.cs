namespace Vsd.Infrastructure.Audit;

/// <summary>Who did what to which service version, and when. Append-only.</summary>
public class AuditRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Monotonic order (provider-neutral; avoids ordering on DateTimeOffset in SQLite).</summary>
    public long Seq { get; set; }

    public required string Actor { get; set; }
    public required string ServiceKey { get; set; }
    public string? Version { get; set; }

    /// <summary>saved, statusChanged, draftCreated, planned, deployStarted, deployed, deployFailed.</summary>
    public required string Action { get; set; }

    public string? Details { get; set; }
}
