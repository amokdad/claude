using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Vsd.Compiler.Components;
using Vsd.Compiler.Deployment;
using Vsd.Infrastructure.Persistence;

namespace Vsd.Infrastructure.Deployment;

/// <summary>
/// A local stand-in for a Dataverse + Power Pages environment, stored in the designer DB. Lets the whole
/// plan -> deploy -> drift loop run without a tenant. Bound components (existing tables, roles) are assumed
/// to exist, as in a standard org, unless removed with <see cref="MarkMissingAsync"/>.
/// </summary>
public sealed class SimulatedDeploymentTarget(VsdDbContext db) : IDeploymentTarget
{
    public const string MissingMarker = "__missing";

    public string Kind => EnvironmentKinds.Simulated;

    public async Task<LiveState> ReadStateAsync(DeploymentEnvironmentInfo environment, IReadOnlyCollection<DeploymentComponent> components, CancellationToken ct)
    {
        var rows = await db.SimulatedComponents.AsNoTracking().Where(x => x.EnvironmentKey == environment.Key).ToListAsync(ct);
        var map = new Dictionary<string, LiveComponent>(StringComparer.Ordinal);
        var missing = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in rows)
        {
            if (r.SpecJson == MissingMarker) { missing.Add(r.ComponentId); continue; }
            map[r.ComponentId] = new LiveComponent(r.Kind, r.Key, JsonNode.Parse(r.SpecJson) as JsonObject);
        }
        foreach (var c in components.Where(c => c.IsBound && !missing.Contains(c.Id) && !map.ContainsKey(c.Id)))
            map[c.Id] = new LiveComponent(c.Kind, c.Key, c.Spec);
        return new LiveState(map, new HashSet<string> { "*" });
    }

    public async Task ApplyAsync(DeploymentEnvironmentInfo environment, PlannedChange change, DeploymentComponent? component, CancellationToken ct)
    {
        var row = await db.SimulatedComponents.FirstOrDefaultAsync(x => x.EnvironmentKey == environment.Key && x.ComponentId == change.Id, ct);
        switch (change.Action)
        {
            case ChangeAction.Create:
            case ChangeAction.Update:
                var spec = ComponentJson.Canonical(component?.Spec ?? throw new InvalidOperationException($"No desired spec for {change.Id}."));
                if (row is null)
                    db.SimulatedComponents.Add(new SimulatedComponentRecord
                    {
                        EnvironmentKey = environment.Key, ComponentId = change.Id, Kind = change.Kind, Key = change.Key, SpecJson = spec,
                    });
                else
                {
                    row.SpecJson = spec;
                    row.UpdatedAt = DateTimeOffset.UtcNow;
                }
                break;
            case ChangeAction.Delete:
                if (row is not null) db.SimulatedComponents.Remove(row);
                break;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Test/demo hook: change a component in the simulated environment as if someone edited it by hand.</summary>
    public async Task SetAsync(string environmentKey, string kind, string key, JsonObject spec, CancellationToken ct = default)
    {
        var id = DeploymentComponent.ComponentId(kind, key);
        var row = await db.SimulatedComponents.FirstOrDefaultAsync(x => x.EnvironmentKey == environmentKey && x.ComponentId == id, ct);
        if (row is null)
            db.SimulatedComponents.Add(new SimulatedComponentRecord { EnvironmentKey = environmentKey, ComponentId = id, Kind = kind, Key = key, SpecJson = ComponentJson.Canonical(spec) });
        else row.SpecJson = ComponentJson.Canonical(spec);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Test/demo hook: make a component (e.g. a bound table) absent from the simulated environment.</summary>
    public async Task MarkMissingAsync(string environmentKey, string kind, string key, CancellationToken ct = default)
    {
        var id = DeploymentComponent.ComponentId(kind, key);
        var row = await db.SimulatedComponents.FirstOrDefaultAsync(x => x.EnvironmentKey == environmentKey && x.ComponentId == id, ct);
        if (row is null)
            db.SimulatedComponents.Add(new SimulatedComponentRecord { EnvironmentKey = environmentKey, ComponentId = id, Kind = kind, Key = key, SpecJson = MissingMarker });
        else row.SpecJson = MissingMarker;
        await db.SaveChangesAsync(ct);
    }
}
