using Vsd.Dataverse;

namespace Vsd.Api.Endpoints;

/// <summary>Dataverse connectivity. Owned by the Dataverse workstream.</summary>
public static class DataverseEndpoints
{
    public static IEndpointRouteBuilder MapDataverseEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/dataverse").WithTags("Dataverse");

        g.MapGet("/status", (IDataverseConnector dv) => Results.Ok(new { configured = dv.IsConfigured }));

        g.MapGet("/whoami", async (IDataverseConnector dv, CancellationToken ct) =>
            dv.IsConfigured
                ? Results.Ok(await dv.WhoAmIAsync(ct))
                : Results.Problem("Dataverse is not configured. Set Dataverse:ConnectionString.", statusCode: 503));

        g.MapGet("/tables", async (IDataverseConnector dv, CancellationToken ct) =>
            dv.IsConfigured
                ? Results.Ok(await dv.ListTablesAsync(ct))
                : Results.Problem("Dataverse is not configured. Set Dataverse:ConnectionString.", statusCode: 503));

        return app;
    }
}
