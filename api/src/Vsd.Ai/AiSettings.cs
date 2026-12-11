using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;

namespace Vsd.Ai;

/// <summary>Everything needed to call one Azure OpenAI chat deployment. Never sent to the browser.</summary>
public sealed record AiConnection(string Endpoint, string Deployment, string ApiVersion, string ApiKey)
{
    public const string DefaultApiVersion = "2024-10-21";
}

/// <summary>Azure OpenAI settings entered in the Settings screen. The API key is held encrypted.</summary>
public sealed record SavedAiSettings
{
    public string? Endpoint { get; init; }
    public string? Deployment { get; init; }
    public string? ApiVersion { get; init; }
    public string? ProtectedApiKey { get; init; }
    public bool Enabled { get; init; } = true;
    public DateTimeOffset? UpdatedAt { get; init; }
}

public interface IAiSettingsStore
{
    SavedAiSettings? Get();
    void Save(SavedAiSettings settings);
    bool Delete();
    string ProtectKey(string apiKey);
    /// <summary>The decrypted key, or null when none is saved or it can no longer be decrypted.</summary>
    string? GetKey();
}

/// <summary>JSON file next to the Dataverse settings (App_Data). The key is encrypted with ASP.NET Core Data Protection.</summary>
public sealed class FileAiSettingsStore(string path, IDataProtectionProvider provider) : IAiSettingsStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly IDataProtector _protector = provider.CreateProtector("Vsd.Ai.AzureOpenAi.ApiKey.v1");
    private readonly Lock _lock = new();
    private SavedAiSettings? _cache;
    private bool _loaded;

    public string FilePath => path;

    public SavedAiSettings? Get()
    {
        lock (_lock)
        {
            if (!_loaded)
            {
                _cache = File.Exists(path) ? JsonSerializer.Deserialize<SavedAiSettings>(File.ReadAllText(path), Json) : null;
                _loaded = true;
            }
            return _cache;
        }
    }

    public void Save(SavedAiSettings settings)
    {
        lock (_lock)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Json));
            File.Move(tmp, path, overwrite: true);
            _cache = settings;
            _loaded = true;
        }
    }

    public bool Delete()
    {
        lock (_lock)
        {
            var existed = File.Exists(path);
            if (existed) File.Delete(path);
            _cache = null;
            _loaded = true;
            return existed;
        }
    }

    public string ProtectKey(string apiKey) => _protector.Protect(apiKey);

    public string? GetKey()
    {
        var p = Get()?.ProtectedApiKey;
        if (string.IsNullOrEmpty(p)) return null;
        try { return _protector.Unprotect(p); }
        catch (Exception) { return null; } // keys rotated or another machine: ask the user to re-enter it
    }
}

/// <summary>
/// Resolves the active connection: settings saved in the UI win; otherwise configuration
/// (<c>AzureOpenAI:Endpoint</c>, <c>:Deployment</c>, <c>:ApiVersion</c>, <c>:ApiKey</c>, e.g. via user-secrets).
/// </summary>
public sealed class AiConfiguration(IAiSettingsStore store, IConfiguration config)
{
    public const string SettingsSource = "settings";
    public const string ConfigSource = "configuration";

    public AiSettingsView Describe()
    {
        var saved = store.Get();
        if (saved is not null)
        {
            var hasKey = !string.IsNullOrEmpty(saved.ProtectedApiKey);
            var keyReadable = hasKey && store.GetKey() is not null;
            return new AiSettingsView(
                Configured: saved.Enabled && IsComplete(saved.Endpoint, saved.Deployment, keyReadable),
                Enabled: saved.Enabled,
                Endpoint: saved.Endpoint, Deployment: saved.Deployment, ApiVersion: saved.ApiVersion ?? AiConnection.DefaultApiVersion,
                HasKey: hasKey, KeyMask: hasKey ? Mask : null, KeyUnreadable: hasKey && !keyReadable,
                Source: SettingsSource, Editable: true, UpdatedAt: saved.UpdatedAt);
        }
        var s = config.GetSection("AzureOpenAI");
        var cfgKey = !string.IsNullOrWhiteSpace(s["ApiKey"]);
        var any = !string.IsNullOrWhiteSpace(s["Endpoint"]) || cfgKey;
        return new AiSettingsView(
            Configured: IsComplete(s["Endpoint"], s["Deployment"], cfgKey),
            Enabled: true,
            Endpoint: Blank(s["Endpoint"]), Deployment: Blank(s["Deployment"]), ApiVersion: Blank(s["ApiVersion"]) ?? AiConnection.DefaultApiVersion,
            HasKey: cfgKey, KeyMask: cfgKey ? Mask : null, KeyUnreadable: false,
            Source: any ? ConfigSource : SettingsSource, Editable: true, UpdatedAt: null);
    }

    /// <summary>The connection to use, or null when AI is off or not fully configured.</summary>
    public AiConnection? Resolve()
    {
        var saved = store.Get();
        if (saved is not null)
        {
            if (!saved.Enabled) return null;
            var key = store.GetKey();
            return IsComplete(saved.Endpoint, saved.Deployment, key is not null)
                ? new AiConnection(saved.Endpoint!.Trim(), saved.Deployment!.Trim(), Blank(saved.ApiVersion) ?? AiConnection.DefaultApiVersion, key!)
                : null;
        }
        var s = config.GetSection("AzureOpenAI");
        return IsComplete(s["Endpoint"], s["Deployment"], !string.IsNullOrWhiteSpace(s["ApiKey"]))
            ? new AiConnection(s["Endpoint"]!.Trim(), s["Deployment"]!.Trim(), Blank(s["ApiVersion"]) ?? AiConnection.DefaultApiVersion, s["ApiKey"]!.Trim())
            : null;
    }

    /// <summary>The key currently in effect (saved or configured), for "blank keeps the current key" on save and test.</summary>
    public string? CurrentKey() =>
        store.Get() is not null ? store.GetKey() : Blank(config["AzureOpenAI:ApiKey"]);

    public const string Mask = "••••••••";

    private static bool IsComplete(string? endpoint, string? deployment, bool hasKey) =>
        hasKey && !string.IsNullOrWhiteSpace(endpoint) && (!string.IsNullOrWhiteSpace(deployment) || AzureOpenAiChatClient.EndpointNamesDeployment(endpoint));

    public static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}

/// <summary>What the Settings screen sees. The key is reported only as present (masked) or missing.</summary>
public sealed record AiSettingsView(
    bool Configured, bool Enabled, string? Endpoint, string? Deployment, string ApiVersion,
    bool HasKey, string? KeyMask, bool KeyUnreadable, string Source, bool Editable, DateTimeOffset? UpdatedAt);
