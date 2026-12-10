using Microsoft.Extensions.Options;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;
using Vsd.Dataverse;

namespace Vsd.Infrastructure.Deployment.Dataverse;

/// <summary>
/// Sends organization requests (metadata and records) to Dataverse. Separate from the Dataverse workstream's
/// read-only <see cref="IDataverseConnector"/> so deploys can write metadata without changing that interface.
/// </summary>
public interface IDataverseRequestExecutor
{
    bool IsConfigured { get; }

    Task<OrganizationResponse> ExecuteAsync(OrganizationRequest request, CancellationToken ct);
}

/// <summary>ServiceClient-based executor using the same Dataverse:ConnectionString as the connector.</summary>
public sealed class ServiceClientRequestExecutor(IOptions<DataverseOptions> options) : IDataverseRequestExecutor, IDisposable
{
    private readonly Lazy<ServiceClient> _client = new(() =>
    {
        var o = options.Value;
        if (!o.IsConfigured) throw new InvalidOperationException("Dataverse is not configured. Set Dataverse:ConnectionString.");
        var client = new ServiceClient(o.ConnectionString);
        if (!client.IsReady) throw new InvalidOperationException($"Could not connect to Dataverse: {client.LastError}");
        return client;
    });

    public bool IsConfigured => options.Value.IsConfigured;

    public Task<OrganizationResponse> ExecuteAsync(OrganizationRequest request, CancellationToken ct) =>
        _client.Value.ExecuteAsync(request, ct);

    public void Dispose()
    {
        if (_client.IsValueCreated) _client.Value.Dispose();
    }
}
