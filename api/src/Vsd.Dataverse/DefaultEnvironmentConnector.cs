namespace Vsd.Dataverse;

/// <summary>
/// <see cref="IDataverseConnector"/> for the default real (non-sample) environment, looked up on every call so it
/// follows environments added, edited or removed at runtime.
/// </summary>
public sealed class DefaultEnvironmentConnector(IDataverseEnvironments environments) : IDataverseConnector
{
    private static readonly DataverseConnector NotConfigured = new(null);

    private IDataverseConnector Current
    {
        get
        {
            var list = environments.List();
            var real = list.FirstOrDefault(e => e.Kind != DataverseEnvironmentOptions.SampleKind && e.IsConfigured && e.IsDefault)
                ?? list.FirstOrDefault(e => e.Kind != DataverseEnvironmentOptions.SampleKind && e.IsConfigured);
            return (real is null ? null : environments.Get(real.Name)) ?? NotConfigured;
        }
    }

    public bool IsConfigured => Current.IsConfigured;

    public Task<DataverseIdentity> WhoAmIAsync(CancellationToken ct = default) => Current.WhoAmIAsync(ct);

    public Task<IReadOnlyList<DataverseTableInfo>> ListTablesAsync(CancellationToken ct = default) => Current.ListTablesAsync(ct);

    public Task<CatalogMetadata> ReadMetadataAsync(MetadataImportOptions options, CancellationToken ct = default) => Current.ReadMetadataAsync(options, ct);

    public Task<OrgDirectory> ReadOrgAsync(CancellationToken ct = default) => Current.ReadOrgAsync(ct);
}
