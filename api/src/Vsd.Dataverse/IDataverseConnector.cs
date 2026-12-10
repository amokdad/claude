namespace Vsd.Dataverse;

/// <summary>
/// Port to a Dataverse environment. The Dataverse workstream owns the implementations
/// (<see cref="DataverseConnector"/> for a real environment, <see cref="SampleDataverseConnector"/> in memory);
/// the API and the compiler's deploy step depend only on this interface.
/// All operations are read-only: the designer reads everything and only deploy writes what it owns.
/// </summary>
public interface IDataverseConnector
{
    bool IsConfigured { get; }

    Task<DataverseIdentity> WhoAmIAsync(CancellationToken ct = default);

    /// <summary>Lists tables (logical + display name) for binding pickers in the designer.</summary>
    Task<IReadOnlyList<DataverseTableInfo>> ListTablesAsync(CancellationToken ct = default);

    /// <summary>Reads tables, columns, relationships, choices and forms for the data catalog.</summary>
    Task<CatalogMetadata> ReadMetadataAsync(MetadataImportOptions options, CancellationToken ct = default);

    /// <summary>Reads business units, teams, security roles, users (with workload) and Power Pages web roles.</summary>
    Task<OrgDirectory> ReadOrgAsync(CancellationToken ct = default);
}

public sealed record DataverseIdentity(Guid UserId, Guid OrganizationId, Guid BusinessUnitId);

public sealed record DataverseTableInfo(string LogicalName, string? DisplayName, bool IsCustom);

/// <summary>
/// What to import. Tables listed in <see cref="Tables"/> are always read in full; with <see cref="IncludeAllCustom"/>
/// every custom table is too. Other tables are listed without columns (still visible in the catalog as read-only).
/// </summary>
public sealed record MetadataImportOptions
{
    public IReadOnlyCollection<string> Tables { get; init; } = [];
    public bool IncludeAllCustom { get; init; } = true;
    public bool IncludeForms { get; init; } = true;

    public bool WantsDetail(string logicalName, bool isCustom) =>
        (IncludeAllCustom && isCustom) || Tables.Contains(logicalName, StringComparer.OrdinalIgnoreCase);
}
