namespace Vsd.Dataverse;

/// <summary>Bilingual label read from Dataverse (LCID 1033 / 1025). Serializes as { en, ar } like LocalizedText.</summary>
public sealed record CatalogLabel(string? En, string? Ar = null)
{
    public static readonly CatalogLabel Empty = new(En: null);
}

public sealed record CatalogOption(int Value, CatalogLabel Label, int? State = null);

/// <summary>A column as it exists in the environment.</summary>
/// <param name="DataverseType">Raw Dataverse attribute type, e.g. String, DateTime, Picklist, Lookup.</param>
/// <param name="Type">Mapped definition column type (schema ColumnType) or null when the designer has no equivalent.</param>
public sealed record CatalogColumn(
    string LogicalName,
    CatalogLabel DisplayName,
    string DataverseType,
    string? Type,
    bool IsCustom,
    bool Required = false,
    int? MaxLength = null,
    int? Precision = null,
    IReadOnlyList<string>? Targets = null,
    string? OptionSetName = null,
    bool? IsGlobalOptionSet = null,
    IReadOnlyList<CatalogOption>? Options = null,
    string? AutoNumberFormat = null);

/// <param name="Type">manyToOne | oneToMany | manyToMany, from the point of view of the owning table.</param>
public sealed record CatalogRelationship(string SchemaName, string Type, string RelatedTable, string? LookupColumn = null);

/// <param name="Type">main | quickCreate | quickView | card | other.</param>
public sealed record CatalogForm(Guid Id, string Name, string Type);

public sealed record CatalogTable(
    string LogicalName,
    CatalogLabel DisplayName,
    bool IsCustom,
    bool IsManaged,
    string? PrimaryIdColumn,
    string? PrimaryNameColumn,
    string Ownership,
    bool HasDetail,
    IReadOnlyList<CatalogColumn> Columns,
    IReadOnlyList<CatalogRelationship> Relationships,
    IReadOnlyList<CatalogForm> Forms)
{
    public CatalogColumn? Column(string logicalName) =>
        Columns.FirstOrDefault(c => string.Equals(c.LogicalName, logicalName, StringComparison.OrdinalIgnoreCase));
}

public sealed record CatalogChoice(string Name, CatalogLabel DisplayName, bool IsCustom, IReadOnlyList<CatalogOption> Options);

/// <summary>Everything read from an environment's metadata.</summary>
public sealed record CatalogMetadata(IReadOnlyList<CatalogTable> Tables, IReadOnlyList<CatalogChoice> Choices)
{
    public CatalogTable? Table(string logicalName) =>
        Tables.FirstOrDefault(t => string.Equals(t.LogicalName, logicalName, StringComparison.OrdinalIgnoreCase));

    public CatalogChoice? Choice(string name) =>
        Choices.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A metadata import kept in the catalog store, with the environment and time it was read.</summary>
public sealed record CatalogSnapshot(string Environment, DateTimeOffset SyncedAt, CatalogMetadata Metadata)
{
    public CatalogSummary Summary => new(
        Environment, SyncedAt,
        Metadata.Tables.Count,
        Metadata.Tables.Count(t => t.HasDetail),
        Metadata.Tables.Sum(t => t.Columns.Count),
        Metadata.Choices.Count,
        Metadata.Tables.Sum(t => t.Forms.Count));
}

public sealed record CatalogSummary(string Environment, DateTimeOffset SyncedAt, int Tables, int TablesWithDetail, int Columns, int Choices, int Forms);

// ---------- org ----------

public sealed record OrgBusinessUnit(Guid Id, string Name, Guid? ParentId);

/// <param name="Type">owner | access | aadGroup (same values as the schema TeamType).</param>
public sealed record OrgTeam(Guid Id, string Name, string Type, Guid? BusinessUnitId, bool HasQueue, string? AadGroupId, IReadOnlyList<Guid> MemberIds);

public sealed record OrgSecurityRole(Guid Id, string Name, bool IsCustom);

/// <param name="OpenItems">Active queue items worked by the user (workload).</param>
public sealed record OrgUser(Guid Id, string Name, string? Email, string? Title, Guid? BusinessUnitId, int OpenItems);

public sealed record OrgWebRole(Guid Id, string Name, string? Website);

public sealed record OrgDirectory(
    IReadOnlyList<OrgBusinessUnit> BusinessUnits,
    IReadOnlyList<OrgTeam> Teams,
    IReadOnlyList<OrgSecurityRole> SecurityRoles,
    IReadOnlyList<OrgUser> Users,
    IReadOnlyList<OrgWebRole> WebRoles);
