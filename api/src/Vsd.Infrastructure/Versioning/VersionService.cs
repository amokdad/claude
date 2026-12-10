using Microsoft.EntityFrameworkCore;
using Vsd.Compiler;
using Vsd.Compiler.Versioning;
using Vsd.Domain.Definition;
using Vsd.Domain.Services;
using Vsd.Infrastructure.Audit;
using Vsd.Infrastructure.Deployment;
using Vsd.Infrastructure.Persistence;

namespace Vsd.Infrastructure.Versioning;

public sealed record VersionInfo(
    string Version,
    string Status,
    string? BasedOnVersion,
    string? InFlightPolicy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? PublishedAt,
    string? CreatedBy,
    bool Editable,
    bool IsCurrent,
    IReadOnlyList<string> NextStatuses,
    IReadOnlyList<string> LiveIn,
    string? Summary);

/// <summary>
/// Version lifecycle on top of the service repository: status changes with checks, new drafts from any
/// version, diffs between versions. Published versions are never modified; every change is audited.
/// </summary>
public sealed class VersionService(VsdDbContext db, AuditLog audit, DeploymentService deployments)
{
    public async Task<IReadOnlyList<VersionInfo>?> ListAsync(string key, CancellationToken ct = default)
    {
        var service = await db.Services.AsNoTracking().Include(s => s.Versions).FirstOrDefaultAsync(s => s.Key == key, ct);
        if (service is null) return null;
        var live = await deployments.LiveVersionsAsync(key, ct);
        var current = service.Versions.Where(v => v.Status == VersionStatus.Published)
            .OrderByDescending(v => VersionRules.SortKey(v.Version)).FirstOrDefault()?.Version;

        return service.Versions.OrderByDescending(v => VersionRules.SortKey(v.Version)).Select(v =>
        {
            var def = TryParse(v.DefinitionJson);
            var summary = def?.Versioning.ChangeLog?.LastOrDefault(c => c.Version == v.Version)?.Summary;
            return new VersionInfo(
                v.Version,
                v.Status.ToString(),
                def?.Versioning.BasedOnVersion,
                def?.Versioning.InFlightPolicy?.ToString(),
                v.CreatedAt,
                v.UpdatedAt,
                v.PublishedAt,
                v.CreatedBy,
                VersionRules.IsEditable(v.Status),
                v.Version == current,
                VersionRules.NextStatuses(v.Status).Select(s => s.ToString()).ToList(),
                live.Where(kv => kv.Value == v.Version).Select(kv => kv.Key).Order().ToList(),
                summary);
        }).ToList();
    }

    public async Task<OpResult<VersionInfo>> ChangeStatusAsync(string key, string version, VersionStatus to, string actor, string? comment, CancellationToken ct = default)
    {
        var v = await db.ServiceVersions.Include(x => x.Service).FirstOrDefaultAsync(x => x.Service!.Key == key && x.Version == version, ct);
        if (v is null) return OpResult<VersionInfo>.Fail(404, $"Version {version} of '{key}' not found.");
        if (v.Status == to) return OpResult<VersionInfo>.Fail(409, $"Version {version} is already {to}.");
        if (!VersionRules.CanTransition(v.Status, to))
            return OpResult<VersionInfo>.Fail(409, $"Cannot move version {version} from {v.Status} to {to}. Allowed: {string.Join(", ", VersionRules.NextStatuses(v.Status))}.");

        var def = DefinitionJson.Parse(v.DefinitionJson);
        if (to is VersionStatus.Approved or VersionStatus.Published)
        {
            ServiceDefinition? basedOn = null;
            if (def.Versioning.BasedOnVersion is { } baseVersion)
            {
                var b = await db.ServiceVersions.AsNoTracking().FirstOrDefaultAsync(x => x.ServiceId == v.ServiceId && x.Version == baseVersion, ct);
                if (b is not null) basedOn = DefinitionJson.Parse(b.DefinitionJson);
            }
            var issues = VersionRules.PublishChecks(def, basedOn);
            if (issues.Count > 0) return OpResult<VersionInfo>.Fail(422, $"Version {version} cannot be {to.ToString().ToLowerInvariant()} yet.", issues);
        }

        var from = v.Status;
        v.Status = to;
        v.UpdatedAt = DateTimeOffset.UtcNow;
        if (to == VersionStatus.Published) v.PublishedAt = DateTimeOffset.UtcNow;
        def.Versioning.Status = VersionRules.ToDefinitionStatus(to);
        v.DefinitionJson = DefinitionJson.Write(def);
        audit.Add(actor, key, version, "statusChanged", $"{from} → {to}{(string.IsNullOrWhiteSpace(comment) ? "" : $": {comment}")}");
        await db.SaveChangesAsync(ct);
        return OpResult<VersionInfo>.Success((await ListAsync(key, ct))!.First(x => x.Version == version));
    }

    /// <summary>Copies a version into a new draft (default: next free minor version) with basedOnVersion set.</summary>
    public async Task<OpResult<VersionInfo>> CreateDraftAsync(string key, string fromVersion, string? newVersion, string actor, CancellationToken ct = default)
    {
        var service = await db.Services.Include(s => s.Versions).FirstOrDefaultAsync(s => s.Key == key, ct);
        var source = service?.Versions.FirstOrDefault(v => v.Version == fromVersion);
        if (service is null || source is null) return OpResult<VersionInfo>.Fail(404, $"Version {fromVersion} of '{key}' not found.");

        var existing = service.Versions.Select(v => v.Version).ToHashSet(StringComparer.Ordinal);
        var target = newVersion;
        if (string.IsNullOrWhiteSpace(target))
        {
            target = VersionRules.NextMinor(service.Versions.Select(v => v.Version).OrderByDescending(VersionRules.SortKey).First());
            while (existing.Contains(target)) target = VersionRules.NextMinor(target);
        }
        else if (existing.Contains(target))
            return OpResult<VersionInfo>.Fail(409, $"Version {target} already exists.");
        if (target.Length > 20) return OpResult<VersionInfo>.Fail(400, "Version is too long.");

        var def = DefinitionJson.Parse(source.DefinitionJson);
        def.Versioning.Version = target;
        def.Versioning.BasedOnVersion = fromVersion;
        def.Versioning.Status = DefinitionStatus.Draft;
        def.Versioning.ChangeLog ??= [];
        def.Versioning.ChangeLog.Add(new ChangeLog { Version = target, Summary = $"Draft created from {fromVersion}", Author = actor, Date = DateTimeOffset.UtcNow });

        var record = new ServiceVersionRecord
        {
            ServiceId = service.Id,
            Version = target,
            Status = VersionStatus.Draft,
            DefinitionJson = DefinitionJson.Write(def),
            CreatedBy = actor,
        };
        db.ServiceVersions.Add(record);
        service.UpdatedAt = DateTimeOffset.UtcNow;
        audit.Add(actor, key, target, "draftCreated", $"From {fromVersion}");
        await db.SaveChangesAsync(ct);
        return OpResult<VersionInfo>.Success((await ListAsync(key, ct))!.First(x => x.Version == target));
    }

    public async Task<OpResult<IReadOnlyList<DefinitionChange>>> DiffAsync(string key, string from, string to, CancellationToken ct = default)
    {
        var versions = await db.ServiceVersions.AsNoTracking().Where(v => v.Service!.Key == key && (v.Version == from || v.Version == to)).ToListAsync(ct);
        var a = versions.FirstOrDefault(v => v.Version == from);
        var b = versions.FirstOrDefault(v => v.Version == to);
        if (a is null || b is null) return OpResult<IReadOnlyList<DefinitionChange>>.Fail(404, "One of the versions was not found.");
        return OpResult<IReadOnlyList<DefinitionChange>>.Success(DefinitionDiff.Compare(DefinitionJson.Parse(a.DefinitionJson), DefinitionJson.Parse(b.DefinitionJson)));
    }

    private static ServiceDefinition? TryParse(string json)
    {
        try { return DefinitionJson.Parse(json); }
        catch (Exception) { return null; }
    }
}
