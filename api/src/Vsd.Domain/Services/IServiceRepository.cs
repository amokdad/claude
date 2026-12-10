namespace Vsd.Domain.Services;

/// <summary>Persistence port for services and their versions. Implemented in Vsd.Infrastructure.</summary>
public interface IServiceRepository
{
    Task<IReadOnlyList<ServiceRecord>> ListAsync(CancellationToken ct = default);
    Task<ServiceRecord?> GetByKeyAsync(string key, CancellationToken ct = default);
    Task<ServiceVersionRecord?> GetVersionAsync(string key, string version, CancellationToken ct = default);
    Task<ServiceVersionRecord?> GetLatestVersionAsync(string key, CancellationToken ct = default);

    /// <summary>Creates the service if needed and inserts or replaces the given version (only while not published).</summary>
    Task<ServiceVersionRecord> SaveVersionAsync(ServiceRecord service, string version, string definitionJson, CancellationToken ct = default);
}
