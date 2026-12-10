using Microsoft.Crm.Sdk.Messages;
using Microsoft.Extensions.Options;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;

namespace Vsd.Dataverse;

/// <summary>ServiceClient-based implementation. Creates one client lazily and reuses it (ServiceClient is thread-safe for requests).</summary>
public sealed class DataverseConnector(IOptions<DataverseOptions> options) : IDataverseConnector, IDisposable
{
    private readonly DataverseOptions _options = options.Value;
    private readonly Lazy<ServiceClient> _client = new(() => Connect(options.Value));

    public bool IsConfigured => _options.IsConfigured;

    public async Task<DataverseIdentity> WhoAmIAsync(CancellationToken ct = default)
    {
        var res = (WhoAmIResponse)await _client.Value.ExecuteAsync(new WhoAmIRequest(), ct);
        return new DataverseIdentity(res.UserId, res.OrganizationId, res.BusinessUnitId);
    }

    public async Task<IReadOnlyList<DataverseTableInfo>> ListTablesAsync(CancellationToken ct = default)
    {
        var req = new RetrieveAllEntitiesRequest { EntityFilters = EntityFilters.Entity, RetrieveAsIfPublished = true };
        var res = (RetrieveAllEntitiesResponse)await _client.Value.ExecuteAsync(req, ct);
        return res.EntityMetadata
            .Select(e => new DataverseTableInfo(e.LogicalName, e.DisplayName?.UserLocalizedLabel?.Label, e.IsCustomEntity ?? false))
            .OrderBy(t => t.LogicalName)
            .ToList();
    }

    private static ServiceClient Connect(DataverseOptions o)
    {
        if (!o.IsConfigured)
            throw new InvalidOperationException("Dataverse is not configured. Set Dataverse:ConnectionString.");
        var client = new ServiceClient(o.ConnectionString);
        if (!client.IsReady)
            throw new InvalidOperationException($"Could not connect to Dataverse: {client.LastError}");
        return client;
    }

    public void Dispose()
    {
        if (_client.IsValueCreated) _client.Value.Dispose();
    }
}
