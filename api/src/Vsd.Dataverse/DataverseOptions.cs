namespace Vsd.Dataverse;

/// <summary>
/// Bound from configuration section "Dataverse". Secrets never go in appsettings.json: use user-secrets,
/// environment variables or Azure Key Vault (any IConfiguration provider works, e.g. the Key Vault
/// secret <c>Dataverse--Environments--dev--ClientSecret</c> maps to <c>Dataverse:Environments:dev:ClientSecret</c>).
///
/// <code>
/// "Dataverse": {
///   "DefaultEnvironment": "dev",
///   "EnableSampleEnvironment": true,
///   "Environments": {
///     "dev": { "DisplayName": "Dev", "Stage": "dev", "Url": "https://org.crm4.dynamics.com",
///              "TenantId": "...", "ClientId": "...", "ClientSecret": "(secret store)" }
///   }
/// }
/// </code>
/// The legacy single <c>Dataverse:ConnectionString</c> still works and becomes environment "default".
/// </summary>
public sealed class DataverseOptions
{
    public const string SectionName = "Dataverse";

    /// <summary>Legacy single connection string, e.g. AuthType=ClientSecret;Url=...;ClientId=...;ClientSecret=...</summary>
    public string? ConnectionString { get; set; }

    /// <summary>Default publisher prefix for owned components, e.g. "vsd".</summary>
    public string PublisherPrefix { get; set; } = "vsd";

    /// <summary>Environment used when a caller does not name one. Falls back to the first configured real environment.</summary>
    public string? DefaultEnvironment { get; set; }

    /// <summary>Adds an in-memory "sample" environment so the designer works without a real Dataverse.</summary>
    public bool EnableSampleEnvironment { get; set; } = true;

    public Dictionary<string, DataverseEnvironmentOptions> Environments { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when at least one real (non-sample) environment has credentials.</summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ConnectionString) || Environments.Values.Any(e => !e.IsSample && e.IsConfigured);
}

/// <summary>One Dataverse environment reached through an Entra ID app registration (server-to-server).</summary>
public sealed class DataverseEnvironmentOptions
{
    public const string SampleKind = "sample";

    public string? DisplayName { get; set; }

    /// <summary>"dataverse" (default) or "sample" (in-memory, no network).</summary>
    public string Kind { get; set; } = "dataverse";

    /// <summary>Free text: dev, test, prod.</summary>
    public string? Stage { get; set; }

    public string? Url { get; set; }
    public string? TenantId { get; set; }
    public string? ClientId { get; set; }

    /// <summary>App registration secret. Load from a secret store, never commit.</summary>
    public string? ClientSecret { get; set; }

    /// <summary>Alternative to a secret: certificate in the current user's store.</summary>
    public string? CertificateThumbprint { get; set; }

    /// <summary>Power Pages site (powerpagesite id) that Deploy pushes portal content to. Optional.</summary>
    public Guid? PowerPagesSiteId { get; set; }
    public string? PowerPagesSiteName { get; set; }

    /// <summary>Full connection string; wins over the individual settings above.</summary>
    public string? ConnectionString { get; set; }

    public bool IsSample => string.Equals(Kind, SampleKind, StringComparison.OrdinalIgnoreCase);

    /// <summary>A copy that publishes portal content to another Power Pages site (chosen in Settings).</summary>
    public DataverseEnvironmentOptions WithSite(Guid? siteId, string? siteName)
    {
        var copy = (DataverseEnvironmentOptions)MemberwiseClone();
        copy.PowerPagesSiteId = siteId;
        copy.PowerPagesSiteName = siteId is null ? null : siteName;
        return copy;
    }

    public bool IsConfigured =>
        IsSample
        || !string.IsNullOrWhiteSpace(ConnectionString)
        || (!string.IsNullOrWhiteSpace(Url) && !string.IsNullOrWhiteSpace(ClientId)
            && (!string.IsNullOrWhiteSpace(ClientSecret) || !string.IsNullOrWhiteSpace(CertificateThumbprint)));

    public string AuthType =>
        IsSample ? "none"
        : !string.IsNullOrWhiteSpace(ConnectionString) ? "connectionString"
        : !string.IsNullOrWhiteSpace(CertificateThumbprint) ? "certificate"
        : "clientSecret";

    /// <summary>Builds the ServiceClient connection string. Contains secrets: never log or return it.</summary>
    public string BuildConnectionString()
    {
        if (!string.IsNullOrWhiteSpace(ConnectionString)) return ConnectionString;
        if (!IsConfigured || IsSample) throw new InvalidOperationException("Environment has no Dataverse credentials.");
        var tenant = string.IsNullOrWhiteSpace(TenantId) ? "" : $"TenantId={TenantId};";
        return !string.IsNullOrWhiteSpace(CertificateThumbprint)
            ? $"AuthType=Certificate;Url={Url};ClientId={ClientId};Thumbprint={CertificateThumbprint};StoreName=My;{tenant}"
            : $"AuthType=ClientSecret;Url={Url};ClientId={ClientId};ClientSecret={ClientSecret};{tenant}";
    }
}
