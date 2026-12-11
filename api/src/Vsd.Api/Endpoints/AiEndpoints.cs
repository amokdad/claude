using Vsd.Ai;

namespace Vsd.Api.Endpoints;

/// <summary>
/// Optional AI assistant (Azure OpenAI). Settings: endpoint, deployment, API version and key; the key is encrypted with
/// ASP.NET Core Data Protection and never returned. Assist: natural language → a validated JSON Patch preview that the
/// designer applies or discards. Nothing is saved by these endpoints except the settings.
/// </summary>
public static class AiEndpoints
{
    public static IEndpointRouteBuilder MapAiEndpoints(this IEndpointRouteBuilder app)
    {
        var settings = app.MapGroup("/api/settings/ai").WithTags("Settings");

        settings.MapGet("", (AiConfiguration cfg) => Results.Ok(cfg.Describe()));

        // Blank apiKey keeps the current key (saved or from configuration).
        settings.MapPut("", (AiSettingsInput body, IAiSettingsStore store, AiConfiguration cfg) =>
        {
            if (Validate(body) is { } bad) return bad;
            var existing = store.Get();
            string? protectedKey;
            if (!string.IsNullOrWhiteSpace(body.ApiKey)) protectedKey = store.ProtectKey(body.ApiKey.Trim());
            else if (existing?.ProtectedApiKey is { Length: > 0 } p) protectedKey = p;
            else if (cfg.CurrentKey() is { } k) protectedKey = store.ProtectKey(k);
            else return Results.ValidationProblem(new Dictionary<string, string[]> { ["apiKey"] = ["Enter the API key."] });

            store.Save(new SavedAiSettings
            {
                Endpoint = body.Endpoint!.Trim().TrimEnd('/'),
                Deployment = AiConfiguration.Blank(body.Deployment),
                ApiVersion = AiConfiguration.Blank(body.ApiVersion) ?? AiConnection.DefaultApiVersion,
                ProtectedApiKey = protectedKey,
                Enabled = body.Enabled ?? true,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
            return Results.Ok(cfg.Describe());
        });

        settings.MapDelete("", (IAiSettingsStore store) => { store.Delete(); return Results.NoContent(); });

        // Body: the form values (blank key = the current key). Empty body tests what is saved.
        settings.MapPost("/test", async (AiSettingsInput? body, AiConfiguration cfg, IAiChatClient client, CancellationToken ct) =>
        {
            AiConnection? connection;
            if (body is null || string.IsNullOrWhiteSpace(body.Endpoint))
            {
                connection = cfg.Resolve();
                if (connection is null) return Results.Ok(new AiTestResult(false, "Enter the endpoint, deployment and API key."));
            }
            else
            {
                if (Validate(body) is not null) return Results.Ok(new AiTestResult(false, "Enter a valid https endpoint and a deployment name."));
                var key = AiConfiguration.Blank(body.ApiKey) ?? cfg.CurrentKey();
                if (key is null) return Results.Ok(new AiTestResult(false, "Enter the API key."));
                connection = new AiConnection(body.Endpoint.Trim().TrimEnd('/'), body.Deployment?.Trim() ?? "",
                    AiConfiguration.Blank(body.ApiVersion) ?? AiConnection.DefaultApiVersion, key);
            }
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(60));
            var (ok, message) = await AiAssistant.TestAsync(client, connection, cts.Token);
            return Results.Ok(new AiTestResult(ok, message));
        });

        var ai = app.MapGroup("/api/ai").WithTags("AI");

        // The designer shows AI entry points only when this says enabled.
        ai.MapGet("/status", (AiConfiguration cfg) => Results.Ok(new { enabled = cfg.Resolve() is not null }));

        ai.MapPost("/assist", async (AssistRequest body, AiAssistant assistant, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await assistant.AssistAsync(body, ct));
            }
            catch (AiNotConfiguredException ex) { return Results.Problem(ex.Message, statusCode: 409, title: "AI is not configured"); }
            catch (ArgumentException ex) { return Results.Problem(ex.Message, statusCode: 400); }
            catch (AiServiceException ex) { return Results.Problem(ex.Message, statusCode: 502, title: "Azure OpenAI error"); }
        });

        return app;
    }

    public sealed record AiSettingsInput(string? Endpoint, string? Deployment, string? ApiVersion, string? ApiKey, bool? Enabled);

    public sealed record AiTestResult(bool Ok, string Message);

    private static IResult? Validate(AiSettingsInput body)
    {
        var errors = new Dictionary<string, string[]>();
        if (!Uri.TryCreate(body.Endpoint?.Trim(), UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
            errors["endpoint"] = ["Enter the Azure OpenAI endpoint, e.g. https://my-resource.openai.azure.com"];
        else if (string.IsNullOrWhiteSpace(body.Deployment) && !AzureOpenAiChatClient.EndpointNamesDeployment(body.Endpoint))
            errors["deployment"] = ["Enter the deployment (model) name, e.g. gpt-4.1"];
        if (body.ApiVersion is { Length: > 0 } v && !System.Text.RegularExpressions.Regex.IsMatch(v.Trim(), @"^\d{4}-\d{2}-\d{2}(-preview)?$|^v1$|^latest$|^preview$"))
            errors["apiVersion"] = ["Use an API version like 2024-10-21 or 2025-04-01-preview."];
        return errors.Count == 0 ? null : Results.ValidationProblem(errors);
    }
}
