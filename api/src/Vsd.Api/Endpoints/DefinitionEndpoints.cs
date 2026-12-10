using Vsd.Compiler;
using Vsd.Compiler.Deployment;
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

        // ?targets=dataverse,modeldriven,powerpages,alm,runtime (default: all)
        // ?format=zip returns the deployment bundle, ?format=solution only the importable solution zip (add &managed=true
        // for managed), so a pipeline can compile a
        // definition file from source control without the designer database.
        g.MapPost("/compile", async (HttpRequest req, ServiceCompiler compiler, string? targets, string? format, bool? managed, CancellationToken ct) =>
        {
            var (def, _, error) = await DefinitionBody.ReadAsync(req, ct);
            if (def is null) return Results.BadRequest(new { error });
            var list = targets?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var result = compiler.Compile(def, list);
            if (!result.Success) return Results.UnprocessableEntity(result);
            if (string.Equals(format, "solution", StringComparison.OrdinalIgnoreCase))
                return Results.File(SolutionPackager.SolutionZip(def, result, managed ?? false), "application/zip", SolutionPackager.SolutionZipName(def, result, managed ?? false));
            if (string.Equals(format, "zip", StringComparison.OrdinalIgnoreCase))
            {
                var isManaged = managed ?? false;
                return Results.File(SolutionPackager.Package(def, result, isManaged), "application/zip",
                    $"{def.Metadata.Id}_{def.Versioning.Version.Replace('.', '_')}_{(isManaged ? "managed" : "unmanaged")}.zip");
            }
            return Results.Ok(result);
        });

        g.MapGet("/targets", (ServiceCompiler compiler) => Results.Ok(compiler.Targets));

        return app;
    }
}
