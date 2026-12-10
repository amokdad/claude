namespace Vsd.Dataverse;

/// <summary>
/// Port to a Dataverse environment. The Dataverse workstream owns the implementation;
/// the API and the compiler's deploy step depend only on this interface.
/// </summary>
public interface IDataverseConnector
{
    bool IsConfigured { get; }

    Task<DataverseIdentity> WhoAmIAsync(CancellationToken ct = default);

    /// <summary>Lists tables (logical + display name) for binding pickers in the designer.</summary>
    Task<IReadOnlyList<DataverseTableInfo>> ListTablesAsync(CancellationToken ct = default);
}

public sealed record DataverseIdentity(Guid UserId, Guid OrganizationId, Guid BusinessUnitId);

public sealed record DataverseTableInfo(string LogicalName, string? DisplayName, bool IsCustom);
