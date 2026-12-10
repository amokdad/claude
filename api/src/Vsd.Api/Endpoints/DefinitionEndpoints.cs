using Vsd.Compiler;
using Vsd.Compiler.Validation;

namespace Vsd.Api.Endpoints;

/// <summary>Stateless validate/compile of a posted definition. Owned by the Compiler workstream.</summary>
public static class DefinitionEndpoints
{
    public static IEndpointRouteBuilder MapDefinitionEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/definitions").WithTags("Definitions");

        g.MapPost("/validate", async (HttpRequest req, CancellationToken ct) =>
        {
            var (def, _, error) = await DefinitionBody.ReadAsync(req, ct);
            if (def is null) return Results.BadRequest(new { error });
            var issues = DefinitionValidator.Validate(def);
            return Results.Ok(new { valid = issues.All(i => i.Severity != IssueSeverity.Error), issues });
        });

        // ?targets=dataverse,powerpages (default: all)
        g.MapPost("/compile", async (HttpRequest req, ServiceCompiler compiler, string? targets, CancellationToken ct) =>
        {
            var (def, _, error) = await DefinitionBody.ReadAsync(req, ct);
            if (def is null) return Results.BadRequest(new { error });
            var list = targets?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var result = compiler.Compile(def, list);
            return result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);
        });

        g.MapGet("/targets", (ServiceCompiler compiler) => Results.Ok(compiler.Targets));

        return app;
    }
}
