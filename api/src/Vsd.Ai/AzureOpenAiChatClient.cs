using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vsd.Ai;

public sealed record AiChatMessage(string Role, string Content);

/// <param name="ResponseSchema">JSON Schema for structured output (strict). Null asks for any JSON object.</param>
public sealed record AiChatRequest(IReadOnlyList<AiChatMessage> Messages, JsonObject? ResponseSchema = null, string SchemaName = "response", int? MaxOutputTokens = null);

public sealed record AiChatResponse(string Content, string? FinishReason, int? PromptTokens, int? CompletionTokens);

/// <summary>A chat completion call. Swapped for a fake in tests.</summary>
public interface IAiChatClient
{
    Task<AiChatResponse> CompleteAsync(AiConnection connection, AiChatRequest request, CancellationToken ct);
}

/// <summary>The model service refused or failed. The message never contains the API key.</summary>
public sealed class AiServiceException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>
/// Azure OpenAI chat completions over plain HTTP (no SDK). Accepts any of these as the endpoint:
/// the resource URL (<c>https://name.openai.azure.com</c> or an AI Foundry <c>*.services.ai.azure.com</c>),
/// a deployment URL (<c>.../openai/deployments/{name}[/chat/completions]</c>) or the v1 API (<c>.../openai/v1</c>).
/// </summary>
public sealed class AzureOpenAiChatClient(HttpClient http) : IAiChatClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static bool EndpointNamesDeployment(string? endpoint) =>
        endpoint is not null && endpoint.Contains("/deployments/", StringComparison.OrdinalIgnoreCase);

    /// <summary>The chat completions URL, and whether the body must name the model (v1 API).</summary>
    public static (Uri Url, bool SendModel) BuildUrl(AiConnection c)
    {
        var raw = c.Endpoint.Trim();
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            throw new AiServiceException("The Azure OpenAI endpoint must be an https URL, e.g. https://my-resource.openai.azure.com");
        var path = uri.AbsolutePath.TrimEnd('/');
        var query = uri.Query.TrimStart('?');
        string withVersion(string p) =>
            query.Contains("api-version=", StringComparison.OrdinalIgnoreCase)
                ? $"{uri.GetLeftPart(UriPartial.Authority)}{p}?{query}"
                : $"{uri.GetLeftPart(UriPartial.Authority)}{p}?{(query.Length > 0 ? query + "&" : "")}api-version={Uri.EscapeDataString(c.ApiVersion)}";

        if (path.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            return EndpointNamesDeployment(path)
                ? (new Uri(withVersion(path)), false)
                : (new Uri(raw), true);
        if (EndpointNamesDeployment(path))
            return (new Uri(withVersion(path + "/chat/completions")), false);
        if (path.EndsWith("/openai/v1", StringComparison.OrdinalIgnoreCase) || path.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            return (new Uri($"{uri.GetLeftPart(UriPartial.Authority)}{path}/chat/completions"), true);

        var basePath = path.EndsWith("/openai", StringComparison.OrdinalIgnoreCase) ? path[..^"/openai".Length] : path;
        return (new Uri(withVersion($"{basePath}/openai/deployments/{Uri.EscapeDataString(c.Deployment)}/chat/completions")), false);
    }

    public async Task<AiChatResponse> CompleteAsync(AiConnection connection, AiChatRequest request, CancellationToken ct)
    {
        var (url, sendModel) = BuildUrl(connection);
        var structured = request.ResponseSchema is not null;
        try
        {
            return await SendAsync(connection, url, sendModel, request, structured, ct);
        }
        catch (AiServiceException ex) when (structured && ex.Status == HttpStatusCode.BadRequest &&
            (ex.Message.Contains("response_format", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("json_schema", StringComparison.OrdinalIgnoreCase)))
        {
            // Older models / API versions: no structured outputs. Fall back to JSON mode; the caller still validates.
            return await SendAsync(connection, url, sendModel, request, structured: false, ct);
        }
    }

    private async Task<AiChatResponse> SendAsync(AiConnection c, Uri url, bool sendModel, AiChatRequest request, bool structured, CancellationToken ct)
    {
        var messages = new JsonArray();
        foreach (var m in request.Messages) messages.Add(new JsonObject { ["role"] = m.Role, ["content"] = m.Content });
        if (!structured && request.ResponseSchema is not null)
        {
            // JSON mode requires the word "JSON" in the prompt; spell out the shape too.
            messages.Add(new JsonObject
            {
                ["role"] = "system",
                ["content"] = "Reply with one JSON object only, matching this JSON Schema:\n" + request.ResponseSchema.ToJsonString(),
            });
        }
        var body = new JsonObject { ["messages"] = messages };
        if (sendModel) body["model"] = c.Deployment;
        if (request.MaxOutputTokens is { } max) body["max_completion_tokens"] = max;
        body["response_format"] = structured
            ? new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject { ["name"] = request.SchemaName, ["strict"] = true, ["schema"] = request.ResponseSchema!.DeepClone() },
            }
            : new JsonObject { ["type"] = "json_object" };

        using var msg = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        msg.Headers.Add("api-key", c.ApiKey);
        msg.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        HttpResponseMessage res;
        try
        {
            res = await http.SendAsync(msg, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new AiServiceException(Scrub($"Could not reach Azure OpenAI at {url.Host}: {ex.Message}", c.ApiKey));
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AiServiceException("Azure OpenAI did not answer in time. Try a smaller request.", HttpStatusCode.GatewayTimeout);
        }

        using (res)
        {
            var text = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
                throw new AiServiceException(Scrub(Describe(res.StatusCode, text), c.ApiKey), res.StatusCode);

            JsonNode? root;
            try { root = JsonNode.Parse(text); }
            catch (JsonException) { throw new AiServiceException("Azure OpenAI returned a response that is not JSON."); }
            var choice = root?["choices"]?[0];
            var refusal = choice?["message"]?["refusal"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(refusal)) throw new AiServiceException($"The model declined: {refusal}");
            var content = choice?["message"]?["content"]?.GetValue<string>();
            var finish = choice?["finish_reason"]?.GetValue<string>();
            if (string.IsNullOrEmpty(content))
                throw new AiServiceException(finish == "content_filter"
                    ? "Azure OpenAI's content filter blocked the response."
                    : "Azure OpenAI returned an empty response.");
            var usage = root?["usage"];
            return new AiChatResponse(content, finish, usage?["prompt_tokens"]?.GetValue<int>(), usage?["completion_tokens"]?.GetValue<int>());
        }
    }

    private static string Describe(HttpStatusCode status, string body)
    {
        string? detail = null;
        try { detail = JsonNode.Parse(body)?["error"]?["message"]?.GetValue<string>(); }
        catch (JsonException) { }
        var hint = status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Check the API key.",
            HttpStatusCode.NotFound => "Check the endpoint URL, the deployment name and the API version.",
            HttpStatusCode.TooManyRequests => "The deployment is rate limited; wait a moment and try again.",
            _ => null,
        };
        return string.Join(" ", new[] { $"Azure OpenAI answered {(int)status} {status}.", detail, hint }.Where(s => !string.IsNullOrWhiteSpace(s)));
    }

    internal static string Scrub(string message, string? secret) =>
        string.IsNullOrEmpty(secret) ? message : message.Replace(secret, AiConfiguration.Mask, StringComparison.Ordinal);
}
