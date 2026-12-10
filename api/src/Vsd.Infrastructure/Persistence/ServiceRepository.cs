using Microsoft.EntityFrameworkCore;
using Vsd.Domain.Services;

namespace Vsd.Infrastructure.Persistence;

public class ServiceRepository(VsdDbContext db) : IServiceRepository
{
    public async Task<IReadOnlyList<ServiceRecord>> ListAsync(CancellationToken ct = default) =>
        await db.Services.AsNoTracking().Include(s => s.Versions).OrderBy(s => s.NameEn).ToListAsync(ct);

    public Task<ServiceRecord?> GetByKeyAsync(string key, CancellationToken ct = default) =>
        db.Services.Include(s => s.Versions).FirstOrDefaultAsync(s => s.Key == key, ct);

    public Task<ServiceVersionRecord?> GetVersionAsync(string key, string version, CancellationToken ct = default) =>
        db.ServiceVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Service!.Key == key && v.Version == version, ct);

    public async Task<ServiceVersionRecord?> GetLatestVersionAsync(string key, CancellationToken ct = default)
    {
        // Version strings are semver; order client-side to avoid provider-specific string ordering issues.
        var versions = await db.ServiceVersions.AsNoTracking().Where(v => v.Service!.Key == key).ToListAsync(ct);
        return versions.OrderByDescending(v => ParseVersion(v.Version)).FirstOrDefault();
    }

    public async Task<ServiceVersionRecord> SaveVersionAsync(ServiceRecord service, string version, string definitionJson, CancellationToken ct = default)
    {
        var existing = await db.Services.Include(s => s.Versions).FirstOrDefaultAsync(s => s.Key == service.Key, ct);
        if (existing is null)
        {
            existing = service;
            db.Services.Add(existing);
        }
        else
        {
            existing.Code = service.Code;
            existing.NameEn = service.NameEn;
            existing.NameAr = service.NameAr;
            existing.UpdatedAt = DateTimeOffset.UtcNow;
        }

        var v = existing.Versions.FirstOrDefault(x => x.Version == version);
        if (v is null)
        {
            v = new ServiceVersionRecord { Version = version, DefinitionJson = definitionJson, ServiceId = existing.Id };
            // Explicit Add: ids are client-generated, so attaching via the navigation would be treated as an update.
            db.ServiceVersions.Add(v);
        }
        else
        {
            // Only drafts and versions in review are editable; approved, published and retired versions are frozen.
            if (v.Status is not (VersionStatus.Draft or VersionStatus.InReview))
                throw new InvalidOperationException($"Version {version} of '{service.Key}' is {v.Status} and cannot be changed. Create a new draft from it.");
            v.DefinitionJson = definitionJson;
            v.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        return v;
    }

    private static Version ParseVersion(string s) => System.Version.TryParse(s.Split('-', '+')[0], out var v) ? v : new Version(0, 0);
}
