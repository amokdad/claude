using System.Text.Json;
using System.Text.Json.Nodes;
using Vsd.Compiler.Deployment;
using Vsd.Infrastructure.Deployment;

namespace Vsd.Api.Endpoints;

/// <summary>Environments, plan (diff), deploy jobs with logs, and solution export. Owned by the Versions & Deploy workstream.</summary>
public static class DeploymentEndpoints
{
    public static IEndpointRouteBuilder MapDeploymentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/environments", async (DeploymentService deployments, CancellationToken ct) =>
            Results.Ok((await deployments.ListEnvironmentsAsync(ct)).Select(e => new { e.Key, e.Name, e.Kind, e.Url, e.IsProtected, e.Connection })))
            .WithTags("Deploy");

        var g = app.MapGroup("/api/services/{key}/versions/{version}").WithTags("Deploy");

        // Compare the compiled version with the environment. Nothing is changed.
        g.MapPost("/plan", async (string key, string version, string? environment, HttpRequest req, DeploymentService deployments, CancellationToken ct) =>
            (await deployments.PlanAsync(key, version, environment ?? "dev", Actor.Of(req), ct)).ToResult());

        // Run one test case through the installed workflow engine (development environments only; creates test records).
        g.MapPost("/runtime-check", async (string key, string version, string environment, HttpRequest req, DeploymentService deployments,
                Vsd.Infrastructure.Deployment.Dataverse.IDataverseRequestExecutorFactory executors, CancellationToken ct) =>
            (await deployments.RuntimeCheckAsync(key, version, environment, executors, Actor.Of(req), ct)).ToResult());

        // Start a deploy job. ?wait=true runs it inline and returns the finished job (handy for pipelines).
        g.MapPost("/deploy", async (string key, string version, DeployRequest body, bool? wait, HttpRequest req, DeploymentService deployments, CancellationToken ct) =>
        {
            var r = await deployments.StartDeployAsync(key, version, body, Actor.Of(req), wait == true, ct);
            if (!r.Ok) return Results.Json(new { error = r.Error, details = r.Details }, statusCode: r.Status);
            var dto = JobDto(r.Value!);
            return wait == true ? Results.Ok(dto) : Results.Accepted($"/api/deployments/{r.Value!.Id}", dto);
        });

        // Solution package for pipelines: ?managed=true|false. ?format=solution returns only the importable solution zip.
        g.MapGet("/export", async (string key, string version, bool? managed, string? format, DeploymentService deployments, CancellationToken ct) =>
        {
            var r = await deployments.CompileVersionAsync(key, version, ct);
            if (!r.Ok) return Results.Json(new { error = r.Error, details = r.Details }, statusCode: r.Status);
            var (def, _, compiled) = r.Value;
            var isManaged = managed ?? false;
            if (string.Equals(format, "solution", StringComparison.OrdinalIgnoreCase))
                return Results.File(SolutionPackager.SolutionZip(def, compiled, isManaged), "application/zip", SolutionPackager.SolutionZipName(def, compiled, isManaged));
            var bytes = SolutionPackager.Package(def, compiled, isManaged);
            var name = $"{key}_{version.Replace('.', '_')}_{(isManaged ? "managed" : "unmanaged")}.zip";
            return Results.File(bytes, "application/zip", name);
        });

        var jobs = app.MapGroup("/api/deployments").WithTags("Deploy");
        jobs.MapGet("/", async (string? service, string? environment, DeploymentService deployments, CancellationToken ct) =>
            Results.Ok((await deployments.ListJobsAsync(service, environment, 50, ct)).Select(j => JobDto(j, includePlan: false))));
        jobs.MapGet("/{id:guid}", async (Guid id, DeploymentService deployments, CancellationToken ct) =>
            await deployments.GetJobAsync(id, ct) is { } job ? Results.Ok(JobDto(job)) : Results.NotFound());

        return app;
    }

    private static object JobDto(DeploymentJobRecord j, bool includePlan = true) => new
    {
        j.Id,
        j.ServiceKey,
        j.Version,
        environment = j.EnvironmentKey,
        j.Type,
        j.Status,
        j.AllowDestructive,
        j.RequestedBy,
        j.CreatedAt,
        j.StartedAt,
        j.FinishedAt,
        j.Error,
        j.PlanFingerprint,
        summary = j.PlanJson is null ? null : JsonSerializer.Deserialize<DeploymentPlan>(j.PlanJson, DeploymentService.PlanJson)?.Summary,
        plan = includePlan && j.PlanJson is not null ? JsonNode.Parse(j.PlanJson) : null,
        logs = j.Logs.OrderBy(l => l.Seq).Select(l => new { l.Seq, l.At, l.Level, l.Message }),
    };
}
