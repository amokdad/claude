using Vsd.Compiler.Components;
using Vsd.Compiler.Deployment;
using Vsd.Dataverse;

namespace Vsd.Infrastructure.Deployment;

/// <summary>
/// Real Dataverse environment through <see cref="IDataverseConnector"/> (owned by the Dataverse workstream).
/// Today the connector can list tables, so plans check table existence (bound tables, drift on deleted tables).
/// Metadata writes are not in the connector yet: apply fails with a clear message and the pipeline path
/// (export solution + pac solution import) is the way to deploy until the connector grows write support.
/// </summary>
public sealed class DataverseDeploymentTarget(IDataverseConnector connector) : IDeploymentTarget
{
    public string Kind => EnvironmentKinds.Dataverse;

    public async Task<LiveState> ReadStateAsync(DeploymentEnvironmentInfo environment, IReadOnlyCollection<DeploymentComponent> components, CancellationToken ct)
    {
        if (!connector.IsConfigured) return LiveState.Unknown;
        var tables = await connector.ListTablesAsync(ct);
        var map = tables.ToDictionary(
            t => DeploymentComponent.ComponentId("table", t.LogicalName),
            t => new LiveComponent("table", t.LogicalName, null),
            StringComparer.Ordinal);
        return new LiveState(map, new HashSet<string> { "table" });
    }

    public Task ApplyAsync(DeploymentEnvironmentInfo environment, PlannedChange change, DeploymentComponent? component, CancellationToken ct) =>
        throw new NotSupportedException(
            "Direct apply to Dataverse needs metadata write support in the Dataverse connector. " +
            "Export the solution (managed or unmanaged) and import it with `pac solution import`.");
}
