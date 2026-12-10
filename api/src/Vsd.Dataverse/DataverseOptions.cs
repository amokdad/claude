namespace Vsd.Dataverse;

/// <summary>
/// Bound from configuration section "Dataverse". Example connection string (client secret):
/// AuthType=ClientSecret;Url=https://org.crm.dynamics.com;ClientId=...;ClientSecret=...
/// Keep secrets in user-secrets / environment variables, never in appsettings.json.
/// </summary>
public sealed class DataverseOptions
{
    public const string SectionName = "Dataverse";

    public string? ConnectionString { get; set; }

    /// <summary>Default publisher prefix for owned components, e.g. "vsd".</summary>
    public string PublisherPrefix { get; set; } = "vsd";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ConnectionString);
}
