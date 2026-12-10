using System.Text.Json;

namespace Vsd.Dataverse;

/// <summary>Encrypts secrets at rest. The API host implements it with ASP.NET Core Data Protection.</summary>
public interface ISecretProtector
{
    string Protect(string plaintext);
    string Unprotect(string protectedValue);
}

/// <summary>A Dataverse environment entered in the Settings screen. The secret is held encrypted.</summary>
public sealed record SavedDataverseEnvironment
{
    public required string Name { get; init; }
    public string? DisplayName { get; init; }
    public string? Stage { get; init; }
    public required string Url { get; init; }
    public string? TenantId { get; init; }
    public required string ClientId { get; init; }

    /// <summary>Client secret encrypted with <see cref="ISecretProtector"/>. Never returned by the API.</summary>
    public string? ProtectedClientSecret { get; init; }

    /// <summary>Power Pages site (powerpagesite id) that Deploy pushes portal content to.</summary>
    public Guid? PowerPagesSiteId { get; init; }
    public string? PowerPagesSiteName { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>Environments saved from the UI. Changes raise <see cref="Changed"/> so connectors are rebuilt without a restart.</summary>
public interface IDataverseSettingsStore
{
    IReadOnlyList<SavedDataverseEnvironment> List();
    SavedDataverseEnvironment? Get(string name);
    void Upsert(SavedDataverseEnvironment environment);
    bool Delete(string name);

    /// <summary>Decrypts the saved secret. Null when none is saved or it can no longer be decrypted.</summary>
    string? GetSecret(string name);

    string ProtectSecret(string secret);

    event Action? Changed;
}

/// <summary>
/// Keeps saved environments in a JSON file (default <c>App_Data/dataverse-environments.json</c>), so it works
/// with any database provider and needs no schema migration. Secrets are written only in encrypted form.
/// </summary>
public sealed class FileDataverseSettingsStore(string path, ISecretProtector protector) : IDataverseSettingsStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly Lock _lock = new();
    private List<SavedDataverseEnvironment>? _cache;

    public event Action? Changed;

    public string FilePath => path;

    public IReadOnlyList<SavedDataverseEnvironment> List()
    {
        lock (_lock) return Load().OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public SavedDataverseEnvironment? Get(string name)
    {
        lock (_lock) return Load().FirstOrDefault(e => Same(e.Name, name));
    }

    public void Upsert(SavedDataverseEnvironment environment)
    {
        lock (_lock)
        {
            var items = Load();
            items.RemoveAll(e => Same(e.Name, environment.Name));
            items.Add(environment);
            Save(items);
        }
        Changed?.Invoke();
    }

    public bool Delete(string name)
    {
        bool removed;
        lock (_lock)
        {
            var items = Load();
            removed = items.RemoveAll(e => Same(e.Name, name)) > 0;
            if (removed) Save(items);
        }
        if (removed) Changed?.Invoke();
        return removed;
    }

    public string? GetSecret(string name)
    {
        var p = Get(name)?.ProtectedClientSecret;
        if (string.IsNullOrEmpty(p)) return null;
        try
        {
            return protector.Unprotect(p);
        }
        catch (Exception)
        {
            // Keys changed (e.g. another machine): treat as missing so the user re-enters it.
            return null;
        }
    }

    public string ProtectSecret(string secret) => protector.Protect(secret);

    private List<SavedDataverseEnvironment> Load()
    {
        if (_cache is not null) return _cache;
        _cache = File.Exists(path)
            ? JsonSerializer.Deserialize<List<SavedDataverseEnvironment>>(File.ReadAllText(path), Json) ?? []
            : [];
        return _cache;
    }

    private void Save(List<SavedDataverseEnvironment> items)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(items, Json));
        File.Move(tmp, path, overwrite: true);
        _cache = items;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
