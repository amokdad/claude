using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;
using Vsd.Dataverse;

namespace Vsd.Infrastructure.Deployment.Dataverse;

/// <summary>
/// Sends organization requests (metadata and records) to one Dataverse environment. Separate from the Dataverse
/// workstream's read-side <see cref="IDataverseConnector"/>, so deploys can write metadata without changing it.
/// </summary>
public interface IDataverseRequestExecutor
{
    Task<OrganizationResponse> ExecuteAsync(OrganizationRequest request, CancellationToken ct);
}

/// <summary>One executor per configured Dataverse environment (same settings as the connector: Dataverse:Environments).</summary>
public interface IDataverseRequestExecutorFactory
{
    /// <summary>Null when the environment is unknown, the offline sample, or has no credentials.</summary>
    IDataverseRequestExecutor? For(string? environment);
}

public sealed class ServiceClientExecutorFactory(IOptions<DataverseOptions> options) : IDataverseRequestExecutorFactory, IDisposable
{
    private readonly ConcurrentDictionary<string, ServiceClientRequestExecutor> _executors = new(StringComparer.OrdinalIgnoreCase);

    public IDataverseRequestExecutor? For(string? environment)
    {
        var o = options.Value;
        var name = environment ?? o.DefaultEnvironment ?? DataverseEnvironments.LegacyName;
        DataverseEnvironmentOptions? env = o.Environments.TryGetValue(name, out var e) ? e
            : string.Equals(name, DataverseEnvironments.LegacyName, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(o.ConnectionString)
                ? new DataverseEnvironmentOptions { ConnectionString = o.ConnectionString }
                : null;
        if (env is null || env.IsSample || !env.IsConfigured) return null;
        return _executors.GetOrAdd(name, _ => new ServiceClientRequestExecutor(env.BuildConnectionString()));
    }

    public void Dispose()
    {
        foreach (var x in _executors.Values) x.Dispose();
    }
}

public sealed class ServiceClientRequestExecutor(string connectionString) : IDataverseRequestExecutor, IDisposable
{
    private readonly Lazy<ServiceClient> _client = new(() =>
    {
        var client = new ServiceClient(connectionString);
        if (!client.IsReady) throw new InvalidOperationException($"Could not connect to Dataverse: {client.LastError}");
        return client;
    });

    public Task<OrganizationResponse> ExecuteAsync(OrganizationRequest request, CancellationToken ct) =>
        _client.Value.ExecuteAsync(request, ct);

    public void Dispose()
    {
        if (_client.IsValueCreated) _client.Value.Dispose();
    }
}
