using Microsoft.EntityFrameworkCore;
using Vsd.Infrastructure.Persistence;

namespace Vsd.Infrastructure.Audit;

public sealed class AuditLog(VsdDbContext db)
{
    /// <summary>Adds an entry to the change tracker; it is saved with the caller's next SaveChanges.</summary>
    public void Add(string actor, string serviceKey, string? version, string action, string? details = null) =>
        db.Audit.Add(new AuditRecord
        {
            Actor = string.IsNullOrWhiteSpace(actor) ? "anonymous" : actor,
            ServiceKey = serviceKey,
            Version = version,
            Action = action,
            Details = details,
            Seq = Sequence.Next(),
        });

    public async Task WriteAsync(string actor, string serviceKey, string? version, string action, string? details = null, CancellationToken ct = default)
    {
        Add(actor, serviceKey, version, action, details);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<AuditRecord>> ListAsync(string serviceKey, string? version = null, int take = 200, CancellationToken ct = default)
    {
        var q = db.Audit.AsNoTracking().Where(a => a.ServiceKey == serviceKey);
        if (version is not null) q = q.Where(a => a.Version == version);
        return await q.OrderByDescending(a => a.Seq).Take(take).ToListAsync(ct);
    }
}
