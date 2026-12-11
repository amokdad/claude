using System.Collections.Concurrent;
using Microsoft.Extensions.Options;

namespace Vsd.Dataverse;

/// <summary>Public view of a configured environment. Never contains secrets.</summary>
/// <param name="Source">"config" (appsettings / user-secrets / env vars, read-only in the UI), "settings" (saved from the UI) or "sample".</param>
public sealed record DataverseEnvironmentInfo(
    string Name,
    string DisplayName,
    string Kind,
    string? Stage,
    string? Url,
    string AuthType,
    bool IsConfigured,
    bool IsDefault,
    string Source = "config");

/// <summary>Configured environments and one connector per environment (created on first use).</summary>
public interface IDataverseEnvironments
{
    IReadOnlyList<DataverseEnvironmentInfo> List();

    /// <summary>Default environment name, or null when none is configured.</summary>
    string? DefaultName { get; }

    /// <summary>Returns the connector, or null when the environment is unknown.</summary>
    IDataverseConnector? Get(string name);

    /// <summary>Connection settings (with secrets) for one environment. Never return these from the API.</summary>
    DataverseEnvironmentOptions? GetOptions(string name);
}

/// <summary>
/// Merges environments from configuration with the ones saved in the Settings screen
/// (<see cref="IDataverseSettingsStore"/>). Configuration wins on a name clash. When the saved set changes the
/// connectors are rebuilt, so the app picks them up without a restart.
/// </summary>
public sealed class DataverseEnvironments : IDataverseEnvironments, IDisposable
{
    public const string SampleName = "sample";
    public const string LegacyName = "default";
    public const string ConfigSource = "config", SettingsSource = "settings", SampleSource = "sample";

    private sealed record Entry(DataverseEnvironmentOptions Options, string Source);

    private readonly DataverseOptions _options;
    private readonly Dictionary<string, Entry> _configured;
    private readonly IDataverseSettingsStore? _store;
    private readonly ConcurrentDictionary<string, IDataverseConnector> _connectors = new(StringComparer.OrdinalIgnoreCase);
    private volatile Dictionary<string, Entry> _envs;

    public DataverseEnvironments(IOptions<DataverseOptions> options) : this(options, null) { }

    public DataverseEnvironments(IOptions<DataverseOptions> options, IDataverseSettingsStore? store)
    {
        _options = options.Value;
        _store = store;
        _configured = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in _options.Environments) _configured[k] = new Entry(v, v.IsSample ? SampleSource : ConfigSource);
        if (!string.IsNullOrWhiteSpace(_options.ConnectionString) && !_configured.ContainsKey(LegacyName))
            _configured[LegacyName] = new Entry(new DataverseEnvironmentOptions { DisplayName = "Default", ConnectionString = _options.ConnectionString }, ConfigSource);
        if (_options.EnableSampleEnvironment && !_configured.ContainsKey(SampleName))
            _configured[SampleName] = new Entry(new DataverseEnvironmentOptions { DisplayName = "Sample (offline)", Kind = DataverseEnvironmentOptions.SampleKind, Stage = "dev" }, SampleSource);

        _envs = Build();
        if (_store is not null) _store.Changed += Reload;
    }

    /// <summary>True when a name is defined in configuration (and so cannot be saved from the UI).</summary>
    public bool IsConfigName(string name) => _configured.ContainsKey(name);

    public string? DefaultName
    {
        get
        {
            var envs = _envs;
            return (_options.DefaultEnvironment is { } d && envs.ContainsKey(d) ? d : null)
                ?? envs.Where(e => !e.Value.Options.IsSample && e.Value.Options.IsConfigured).Select(e => e.Key).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
                ?? (envs.ContainsKey(SampleName) ? SampleName : null);
        }
    }

    public IReadOnlyList<DataverseEnvironmentInfo> List()
    {
        var envs = _envs;
        var def = DefaultName;
        return envs.OrderBy(e => e.Value.Options.IsSample).ThenBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
            .Select(e => new DataverseEnvironmentInfo(
                e.Key,
                e.Value.Options.DisplayName ?? e.Key,
                e.Value.Options.IsSample ? DataverseEnvironmentOptions.SampleKind : "dataverse",
                e.Value.Options.Stage,
                e.Value.Options.IsSample ? null : e.Value.Options.Url ?? UrlFromConnectionString(e.Value.Options.ConnectionString),
                e.Value.Options.AuthType,
                e.Value.Options.IsConfigured,
                string.Equals(e.Key, def, StringComparison.OrdinalIgnoreCase),
                e.Value.Source))
            .ToList();
    }

    public DataverseEnvironmentOptions? GetOptions(string name) => _envs.TryGetValue(name, out var e) ? e.Options : null;

    public IDataverseConnector? Get(string name) =>
        _envs.TryGetValue(name, out var env)
            ? _connectors.GetOrAdd(name, _ => env.Options.IsSample
                ? new SampleDataverseConnector()
                : new DataverseConnector(env.Options.IsConfigured ? env.Options.BuildConnectionString() : null))
            : null;

    private void Reload()
    {
        _envs = Build();
        foreach (var key in _connectors.Keys.ToList())
        {
            if (_connectors.TryRemove(key, out var c) && c is IDisposable d)
            {
                try { d.Dispose(); } catch (Exception) { /* best effort */ }
            }
        }
    }

    private Dictionary<string, Entry> Build()
    {
        var envs = new Dictionary<string, Entry>(_configured, StringComparer.OrdinalIgnoreCase);
        if (_store is null) return envs;
        foreach (var s in _store.List())
        {
            if (envs.TryGetValue(s.Name, out var configured))
            {
                // A configured environment keeps its connection; Settings may only choose its Power Pages site.
                if (s.PowerPagesSiteId is not null && !configured.Options.IsSample)
                    envs[s.Name] = configured with { Options = configured.Options.WithSite(s.PowerPagesSiteId, s.PowerPagesSiteName) };
                continue;
            }
            envs[s.Name] = new Entry(new DataverseEnvironmentOptions
            {
                DisplayName = s.DisplayName,
                Stage = s.Stage,
                Url = s.Url,
                TenantId = s.TenantId,
                ClientId = s.ClientId,
                ClientSecret = _store.GetSecret(s.Name),
                PowerPagesSiteId = s.PowerPagesSiteId,
                PowerPagesSiteName = s.PowerPagesSiteName,
            }, SettingsSource);
        }
        return envs;
    }

    internal static string? UrlFromConnectionString(string? cs) =>
        cs?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2 && (p[0].Equals("Url", StringComparison.OrdinalIgnoreCase) || p[0].Equals("ServiceUri", StringComparison.OrdinalIgnoreCase)))
            .Select(p => p[1])
            .FirstOrDefault();

    public void Dispose()
    {
        if (_store is not null) _store.Changed -= Reload;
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
