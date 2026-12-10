using Vsd.Compiler;
using Vsd.Compiler.Validation;
using Vsd.Domain.Definition;
using Vsd.Domain.Services;

namespace Vsd.Api.Endpoints;

/// <summary>Service catalog + versioned definitions. Owned by the API/Versions workstream.</summary>
public static class ServiceEndpoints
{
    public static IEndpointRouteBuilder MapServiceEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/services").WithTags("Services");

        g.MapGet("/", async (IServiceRepository repo, CancellationToken ct) =>
            Results.Ok((await repo.ListAsync(ct)).Select(ServiceMapping.ToSummary)));

        g.MapGet("/{key}", async (string key, IServiceRepository repo, CancellationToken ct) =>
            await repo.GetLatestVersionAsync(key, ct) is { } v
                ? Results.Content(v.DefinitionJson, "application/json")
                : Results.NotFound());

        g.MapGet("/{key}/versions/{version}", async (string key, string version, IServiceRepository repo, CancellationToken ct) =>
            await repo.GetVersionAsync(key, version, ct) is { } v
                ? Results.Content(v.DefinitionJson, "application/json")
                : Results.NotFound());

        // Body: a full ServiceDefinition document. metadata.id and versioning.version must match the route.
        g.MapPut("/{key}/versions/{version}", async (string key, string version, HttpRequest req, IServiceRepository repo, CancellationToken ct) =>
        {
            var (def, json, error) = await DefinitionBody.ReadAsync(req, ct);
            if (def is null) return Results.BadRequest(new { error });
            if (def.Metadata.Id != key || def.Versioning.Version != version)
                return Results.BadRequest(new { error = "metadata.id and versioning.version must match the URL." });

            var issues = DefinitionValidator.Validate(def);
            if (issues.Any(i => i.Severity == IssueSeverity.Error))
                return Results.UnprocessableEntity(new { issues });

            try
            {
                var saved = await repo.SaveVersionAsync(ServiceMapping.ToRecord(def), version, json!, ct);
                return Results.Ok(new { key, version = saved.Version, status = saved.Status.ToString(), issues });
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { error = ex.Message });
            }
        });

        return app;
    }
}

internal static class DefinitionBody
{
    public static async Task<(ServiceDefinition? Definition, string? Json, string? Error)> ReadAsync(HttpRequest req, CancellationToken ct)
    {
        using var reader = new StreamReader(req.Body);
        var json = await reader.ReadToEndAsync(ct);
        try
        {
            return (DefinitionJson.Parse(json), json, null);
        }
        catch (Exception ex)
        {
            return (null, null, $"Invalid service definition: {ex.Message}");
        }
    }
}
