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

public sealed class ServiceClientExecutorFactory(IOptions<DataverseOptions> options, IDataverseEnvironments environments) : IDataverseRequestExecutorFactory, IDisposable
{
    private readonly ConcurrentDictionary<string, ServiceClientRequestExecutor> _executors = new(StringComparer.Ordinal);

    public IDataverseRequestExecutor? For(string? environment)
    {
        var o = options.Value;
        var name = environment ?? o.DefaultEnvironment ?? environments.DefaultName ?? DataverseEnvironments.LegacyName;
        // Includes environments saved from the Settings screen, so edits apply without a restart.
        var env = environments.GetOptions(name);
        if (env is null || env.IsSample || !env.IsConfigured) return null;
        var cs = env.BuildConnectionString();
        // Keyed by name + settings, so an edited environment gets a fresh client.
        return _executors.GetOrAdd($"{name}\n{cs}", _ => new ServiceClientRequestExecutor(cs));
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
        // Metadata calls (create table/column) can take minutes; the default client timeout is too short.
        if (ServiceClient.MaxConnectionTimeout < TimeSpan.FromMinutes(10)) ServiceClient.MaxConnectionTimeout = TimeSpan.FromMinutes(10);
        var client = new ServiceClient(connectionString);
        if (!client.IsReady) throw new InvalidOperationException($"Could not connect to Dataverse: {client.LastError}");
        return client;
    }, LazyThreadSafetyMode.PublicationOnly); // a failed connect is retried next time, not cached

    /// <summary>Reads are retried on dropped connections (seen as "The response ended prematurely"); writes are not.</summary>
    public async Task<OrganizationResponse> ExecuteAsync(OrganizationRequest request, CancellationToken ct)
    {
        var isRead = request.RequestName.StartsWith("Retrieve", StringComparison.Ordinal) || request.RequestName == "WhoAmI";
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await _client.Value.ExecuteAsync(request, ct);
            }
            catch (Exception ex) when (isRead && attempt < 3 && !ct.IsCancellationRequested && DataverseDeploymentTarget.IsTransient(ex))
            {
                await Task.Delay(TimeSpan.FromSeconds(2 * attempt), ct);
            }
        }
    }

    public void Dispose()
    {
        if (_client.IsValueCreated) _client.Value.Dispose();
    }
}
