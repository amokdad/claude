using System.Text.Json;
using System.Text.Json.Nodes;
using Vsd.Compiler.Simulation;
using Vsd.Domain.Definition;

namespace Vsd.Api.Endpoints;

/// <summary>Stateless simulation of a posted definition. Owned by the Simulate workstream.</summary>
public static class SimulationEndpoints
{
    public static IEndpointRouteBuilder MapSimulationEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/simulations").WithTags("Simulation");

        // Body: { "definition": { ...service definition... }, "input": { ...SimulationInput... } }
        g.MapPost("/run", async (HttpRequest req, CancellationToken ct) =>
        {
            JsonNode? body;
            try { body = await JsonNode.ParseAsync(req.Body, cancellationToken: ct); }
            catch (JsonException ex) { return Results.BadRequest(new { error = $"Invalid JSON: {ex.Message}" }); }

            if (body?["definition"] is not JsonObject defNode)
                return Results.BadRequest(new { error = "Body needs a 'definition' object." });

            ServiceDefinition definition;
            try { definition = DefinitionJson.Parse(defNode.ToJsonString()); }
            catch (Exception ex) { return Results.BadRequest(new { error = $"Invalid service definition: {ex.Message}" }); }

            SimulationInput input;
            try { input = body["input"]?.Deserialize<SimulationInput>(JsonSerializerOptions.Web) ?? new SimulationInput(); }
            catch (JsonException ex) { return Results.BadRequest(new { error = $"Invalid simulation input: {ex.Message}" }); }

            return Results.Ok(SimulationEngine.Run(definition, input));
        });

        return app;
    }
}
