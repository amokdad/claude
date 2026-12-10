using Vsd.Compiler;
using Vsd.Compiler.Validation;
using Vsd.Compiler.Versioning;
using Vsd.Domain.Definition;
using Vsd.Domain.Services;
using Vsd.Infrastructure.Audit;
using Vsd.Infrastructure.Deployment;
using Vsd.Infrastructure.Versioning;

namespace Vsd.Api.Endpoints;

public sealed record StatusChangeRequest(string Status, string? Comment);

public sealed record NewDraftRequest(string? Version);

/// <summary>Service catalog, versioned definitions, version lifecycle and audit trail. Owned by the Versions & Deploy workstream.</summary>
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

        g.MapGet("/{key}/versions", async (string key, VersionService versions, CancellationToken ct) =>
            await versions.ListAsync(key, ct) is { } list ? Results.Ok(list) : Results.NotFound());

        g.MapGet("/{key}/versions/{version}", async (string key, string version, IServiceRepository repo, CancellationToken ct) =>
            await repo.GetVersionAsync(key, version, ct) is { } v
                ? Results.Content(v.DefinitionJson, "application/json")
                : Results.NotFound());

        // Body: a full ServiceDefinition document. metadata.id and versioning.version must match the route.
        // Only draft and in-review versions can be saved; the stored status always wins over the body's.
        g.MapPut("/{key}/versions/{version}", async (string key, string version, HttpRequest req, IServiceRepository repo, AuditLog audit, CancellationToken ct) =>
        {
            var (def, json, error) = await DefinitionBody.ReadAsync(req, ct);
            if (def is null) return Results.BadRequest(new { error });
            if (def.Metadata.Id != key || def.Versioning.Version != version)
                return Results.BadRequest(new { error = "metadata.id and versioning.version must match the URL." });
            if (version.Length > 20) return Results.BadRequest(new { error = "Version is too long (max 20 characters)." });

            var issues = DefinitionValidator.Validate(def);
            if (issues.Any(i => i.Severity == IssueSeverity.Error))
                return Results.UnprocessableEntity(new { issues });

            var existing = await repo.GetVersionAsync(key, version, ct);
            var status = existing?.Status ?? VersionStatus.Draft;
            if (def.Versioning.Status != VersionRules.ToDefinitionStatus(status))
            {
                def.Versioning.Status = VersionRules.ToDefinitionStatus(status);
                json = DefinitionJson.Write(def);
            }

            try
            {
                var saved = await repo.SaveVersionAsync(ServiceMapping.ToRecord(def), version, json!, ct);
                await audit.WriteAsync(Actor.Of(req), key, version, "saved", existing is null ? "Created version" : "Saved changes", ct);
                return Results.Ok(new { key, version = saved.Version, status = saved.Status.ToString(), issues });
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { error = ex.Message });
            }
        });

        // Lifecycle: Draft -> InReview -> Approved -> Published -> Retired.
        g.MapPost("/{key}/versions/{version}/status", async (string key, string version, StatusChangeRequest body, HttpRequest req, VersionService versions, CancellationToken ct) =>
        {
            if (!Enum.TryParse<VersionStatus>(body.Status, ignoreCase: true, out var to))
                return Results.BadRequest(new { error = $"Unknown status '{body.Status}'. Use {string.Join(", ", Enum.GetNames<VersionStatus>())}." });
            return (await versions.ChangeStatusAsync(key, version, to, Actor.Of(req), body.Comment, ct)).ToResult();
        });

        g.MapPost("/{key}/versions/{version}/drafts", async (string key, string version, NewDraftRequest? body, HttpRequest req, VersionService versions, CancellationToken ct) =>
            (await versions.CreateDraftAsync(key, version, body?.Version, Actor.Of(req), ct)).ToResult(StatusCodes.Status201Created));

        g.MapGet("/{key}/diff", async (string key, string from, string to, VersionService versions, CancellationToken ct) =>
            (await versions.DiffAsync(key, from, to, ct)).ToResult());

        g.MapGet("/{key}/audit", async (string key, string? version, AuditLog audit, CancellationToken ct) =>
            Results.Ok((await audit.ListAsync(key, version, 200, ct)).Select(a => new { a.At, a.Actor, a.Version, a.Action, a.Details })));

        app.MapDeploymentEndpoints();
        return app;
    }
}

internal static class Actor
{
    /// <summary>No authentication yet: the caller names itself in X-User (the web app sends "designer").</summary>
    public static string Of(HttpRequest req)
    {
        var user = req.Headers["X-User"].ToString();
        return string.IsNullOrWhiteSpace(user) ? "anonymous" : user.Length > 200 ? user[..200] : user;
    }
}

internal static class OpResultExtensions
{
    public static IResult ToResult<T>(this OpResult<T> r, int successStatus = StatusCodes.Status200OK) =>
        r.Ok
            ? Results.Json(r.Value, statusCode: successStatus)
            : Results.Json(new { error = r.Error, details = r.Details }, statusCode: r.Status);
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
