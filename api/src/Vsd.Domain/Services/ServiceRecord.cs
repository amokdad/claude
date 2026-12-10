namespace Vsd.Domain.Services;

/// <summary>A designed e-service (e.g. Trade License Renewal). Holds many versions.</summary>
public class ServiceRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Matches ServiceDefinition.metadata.id.</summary>
    public required string Key { get; set; }

    public required string Code { get; set; }
    public required string NameEn { get; set; }
    public string? NameAr { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<ServiceVersionRecord> Versions { get; set; } = [];
}

/// <summary>One version of a service. The full definition is stored as JSON (the schema is the contract).</summary>
public class ServiceVersionRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ServiceId { get; set; }
    public ServiceRecord? Service { get; set; }

    public required string Version { get; set; }
    public VersionStatus Status { get; set; } = VersionStatus.Draft;
    public required string DefinitionJson { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? PublishedAt { get; set; }
    public string? CreatedBy { get; set; }
}

public enum VersionStatus
{
    Draft = 0,
    InReview = 1,
    Approved = 2,
    Published = 3,
    Retired = 4,
}
