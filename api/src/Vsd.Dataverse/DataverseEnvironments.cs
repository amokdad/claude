using System.Collections.Concurrent;
using Microsoft.Extensions.Options;

namespace Vsd.Dataverse;

/// <summary>Public view of a configured environment. Never contains secrets.</summary>
public sealed record DataverseEnvironmentInfo(
    string Name,
    string DisplayName,
    string Kind,
    string? Stage,
    string? Url,
    string AuthType,
    bool IsConfigured,
    bool IsDefault);

/// <summary>Configured environments and one connector per environment (created on first use).</summary>
public interface IDataverseEnvironments
{
    IReadOnlyList<DataverseEnvironmentInfo> List();

    /// <summary>Default environment name, or null when none is configured.</summary>
    string? DefaultName { get; }

    /// <summary>Returns the connector, or null when the environment is unknown.</summary>
    IDataverseConnector? Get(string name);
}

public sealed class DataverseEnvironments : IDataverseEnvironments, IDisposable
{
    public const string SampleName = "sample";
    public const string LegacyName = "default";

    private readonly Dictionary<string, DataverseEnvironmentOptions> _envs;
    private readonly ConcurrentDictionary<string, IDataverseConnector> _connectors = new(StringComparer.OrdinalIgnoreCase);

    public DataverseEnvironments(IOptions<DataverseOptions> options)
    {
        var o = options.Value;
        _envs = new Dictionary<string, DataverseEnvironmentOptions>(o.Environments, StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(o.ConnectionString) && !_envs.ContainsKey(LegacyName))
            _envs[LegacyName] = new DataverseEnvironmentOptions { DisplayName = "Default", ConnectionString = o.ConnectionString };
        if (o.EnableSampleEnvironment && !_envs.ContainsKey(SampleName))
            _envs[SampleName] = new DataverseEnvironmentOptions { DisplayName = "Sample (offline)", Kind = DataverseEnvironmentOptions.SampleKind, Stage = "dev" };

        DefaultName =
            (o.DefaultEnvironment is { } d && _envs.ContainsKey(d) ? d : null)
            ?? _envs.Where(e => !e.Value.IsSample && e.Value.IsConfigured).Select(e => e.Key).OrderBy(k => k).FirstOrDefault()
            ?? (_envs.ContainsKey(SampleName) ? SampleName : null);
    }

    public string? DefaultName { get; }

    public IReadOnlyList<DataverseEnvironmentInfo> List() =>
        _envs.OrderBy(e => e.Value.IsSample).ThenBy(e => e.Key)
            .Select(e => new DataverseEnvironmentInfo(
                e.Key,
                e.Value.DisplayName ?? e.Key,
                e.Value.IsSample ? DataverseEnvironmentOptions.SampleKind : "dataverse",
                e.Value.Stage,
                e.Value.IsSample ? null : e.Value.Url ?? UrlFromConnectionString(e.Value.ConnectionString),
                e.Value.AuthType,
                e.Value.IsConfigured,
                string.Equals(e.Key, DefaultName, StringComparison.OrdinalIgnoreCase)))
            .ToList();

    public IDataverseConnector? Get(string name) =>
        _envs.TryGetValue(name, out var env)
            ? _connectors.GetOrAdd(name, _ => env.IsSample
                ? new SampleDataverseConnector()
                : new DataverseConnector(env.IsConfigured ? env.BuildConnectionString() : null))
            : null;

    internal static string? UrlFromConnectionString(string? cs) =>
        cs?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2 && (p[0].Equals("Url", StringComparison.OrdinalIgnoreCase) || p[0].Equals("ServiceUri", StringComparison.OrdinalIgnoreCase)))
            .Select(p => p[1])
            .FirstOrDefault();

    public void Dispose()
    {
        foreach (var c in _connectors.Values.OfType<IDisposable>()) c.Dispose();
    }
}

/// <summary>Latest metadata import per environment. In memory for now; persisted with the catalog later.</summary>
public interface ICatalogStore
{
    CatalogSnapshot? Get(string environment);
    void Put(CatalogSnapshot snapshot);
}

public sealed class InMemoryCatalogStore : ICatalogStore
{
    private readonly ConcurrentDictionary<string, CatalogSnapshot> _items = new(StringComparer.OrdinalIgnoreCase);

    public CatalogSnapshot? Get(string environment) => _items.GetValueOrDefault(environment);

    public void Put(CatalogSnapshot snapshot) => _items[snapshot.Environment] = snapshot;
}
