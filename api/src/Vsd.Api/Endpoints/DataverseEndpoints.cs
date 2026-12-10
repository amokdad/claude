using Vsd.Dataverse;
using Vsd.Domain.Definition;

namespace Vsd.Api.Endpoints;

/// <summary>
/// Dataverse environments, data catalog (metadata import), org directory and drift detection.
/// Read-only against Dataverse. Owned by the Org &amp; Data workstream.
/// </summary>
public static class DataverseEndpoints
{
    private const string NotConfigured = "Dataverse is not configured. Set Dataverse:ConnectionString or Dataverse:Environments.";

    public static IEndpointRouteBuilder MapDataverseEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/dataverse").WithTags("Dataverse");

        // ----- default (real) environment, kept for existing callers -----

        g.MapGet("/status", (IDataverseConnector dv, IDataverseEnvironments envs) =>
            Results.Ok(new { configured = dv.IsConfigured, defaultEnvironment = envs.DefaultName, environments = envs.List() }));

        g.MapGet("/whoami", async (IDataverseConnector dv, CancellationToken ct) =>
            dv.IsConfigured ? Results.Ok(await dv.WhoAmIAsync(ct)) : Results.Problem(NotConfigured, statusCode: 503));

        g.MapGet("/tables", async (IDataverseConnector dv, CancellationToken ct) =>
            dv.IsConfigured ? Results.Ok(await dv.ListTablesAsync(ct)) : Results.Problem(NotConfigured, statusCode: 503));

        // ----- per environment -----

        g.MapGet("/environments", (IDataverseEnvironments envs) => Results.Ok(envs.List()));

        var e = g.MapGroup("/environments/{env}");

        e.MapGet("/whoami", (string env, IDataverseEnvironments envs, CancellationToken ct) =>
            WithConnector(envs, env, async dv => Results.Ok(await dv.WhoAmIAsync(ct))));

        // Import metadata into the catalog. Body (optional): { "tables": ["account"], "includeAllCustom": true, "includeForms": true }
        e.MapPost("/sync", (string env, SyncRequest? body, IDataverseEnvironments envs, ICatalogStore store, CancellationToken ct) =>
            WithConnector(envs, env, async dv =>
            {
                var snap = await SyncAsync(env, dv, store, body, ct);
                return Results.Ok(snap.Summary);
            }));

        e.MapGet("/catalog", (string env, ICatalogStore store) =>
            store.Get(env) is { } snap
                ? Results.Ok(new { summary = snap.Summary, tables = snap.Metadata.Tables, choices = snap.Metadata.Choices })
                : Results.Problem($"Environment '{env}' has not been synced yet. POST /api/dataverse/environments/{env}/sync first.", statusCode: 404));

        e.MapGet("/catalog/tables/{table}", (string env, string table, ICatalogStore store) =>
            store.Get(env)?.Metadata.Table(table) is { } t ? Results.Ok(t) : Results.NotFound());

        e.MapGet("/org", (string env, IDataverseEnvironments envs, CancellationToken ct) =>
            WithConnector(envs, env, async dv => Results.Ok(await dv.ReadOrgAsync(ct))));

        // Body: a service definition. Syncs first when the environment has no catalog yet.
        e.MapPost("/drift", async (string env, HttpRequest req, IDataverseEnvironments envs, ICatalogStore store, CancellationToken ct) =>
        {
            ServiceDefinition def;
            try
            {
                using var reader = new StreamReader(req.Body);
                def = DefinitionJson.Parse(await reader.ReadToEndAsync(ct));
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = $"Invalid service definition: {ex.Message}" });
            }

            return await WithConnector(envs, env, async dv =>
            {
                var snap = store.Get(env) ?? await SyncAsync(env, dv, store, null, ct);
                var org = await dv.ReadOrgAsync(ct);
                var items = DriftDetector.Detect(def, snap.Metadata, org);
                return Results.Ok(new DriftReport(env, snap.SyncedAt, items));
            });
        });

        return app;
    }

    public sealed record SyncRequest(string[]? Tables, bool? IncludeAllCustom, bool? IncludeForms);

    private static async Task<CatalogSnapshot> SyncAsync(string env, IDataverseConnector dv, ICatalogStore store, SyncRequest? body, CancellationToken ct)
    {
        var options = new MetadataImportOptions
        {
            Tables = body?.Tables ?? [],
            IncludeAllCustom = body?.IncludeAllCustom ?? true,
            IncludeForms = body?.IncludeForms ?? true,
        };
        var snap = new CatalogSnapshot(env, DateTimeOffset.UtcNow, await dv.ReadMetadataAsync(options, ct));
        store.Put(snap);
        return snap;
    }

    private static async Task<IResult> WithConnector(IDataverseEnvironments envs, string env, Func<IDataverseConnector, Task<IResult>> action)
    {
        var dv = envs.Get(env);
        if (dv is null) return Results.Problem($"Unknown Dataverse environment '{env}'.", statusCode: 404);
        if (!dv.IsConfigured) return Results.Problem($"Environment '{env}' has no credentials. {NotConfigured}", statusCode: 503);
        try
        {
            return await action(dv);
        }
        catch (InvalidOperationException ex)
        {
            return Results.Problem(ex.Message, statusCode: 502);
        }
    }
}
