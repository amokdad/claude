using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Vsd.Ai;

namespace Vsd.Tests.Ai;

public class AzureOpenAiChatClientTests
{
    private sealed class Handler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Seen.Add((request, body));
            return respond(request, body);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private const string Ok = """{"choices":[{"message":{"content":"{\"ok\":true}"},"finish_reason":"stop"}],"usage":{"prompt_tokens":12,"completion_tokens":3}}""";

    private static AiConnection Conn(string endpoint, string deployment = "gpt-4.1") => new(endpoint, deployment, "2024-10-21", "super-secret");

    [Theory]
    [InlineData("https://r.openai.azure.com", "https://r.openai.azure.com/openai/deployments/gpt-4.1/chat/completions?api-version=2024-10-21", false)]
    [InlineData("https://r.openai.azure.com/openai/", "https://r.openai.azure.com/openai/deployments/gpt-4.1/chat/completions?api-version=2024-10-21", false)]
    [InlineData("https://r.services.ai.azure.com/openai/deployments/mine", "https://r.services.ai.azure.com/openai/deployments/mine/chat/completions?api-version=2024-10-21", false)]
    [InlineData("https://r.openai.azure.com/openai/deployments/mine/chat/completions?api-version=2025-01-01-preview", "https://r.openai.azure.com/openai/deployments/mine/chat/completions?api-version=2025-01-01-preview", false)]
    [InlineData("https://r.openai.azure.com/openai/v1", "https://r.openai.azure.com/openai/v1/chat/completions", true)]
    public void Builds_the_chat_completions_url(string endpoint, string expected, bool sendModel)
    {
        var (url, model) = AzureOpenAiChatClient.BuildUrl(Conn(endpoint));
        Assert.Equal(expected, url.ToString());
        Assert.Equal(sendModel, model);
    }

    [Fact]
    public async Task Sends_key_header_and_strict_json_schema()
    {
        var h = new Handler((_, _) => Json(HttpStatusCode.OK, Ok));
        var client = new AzureOpenAiChatClient(new HttpClient(h));
        var schema = new JsonObject { ["type"] = "object" };

        var res = await client.CompleteAsync(Conn("https://r.openai.azure.com"), new AiChatRequest([new("user", "hi")], schema, "x"), default);

        Assert.Equal("{\"ok\":true}", res.Content);
        Assert.Equal(12, res.PromptTokens);
        var (req, body) = Assert.Single(h.Seen);
        Assert.Equal("super-secret", req.Headers.GetValues("api-key").Single());
        var json = JsonNode.Parse(body)!;
        Assert.Equal("json_schema", json["response_format"]!["type"]!.GetValue<string>());
        Assert.True(json["response_format"]!["json_schema"]!["strict"]!.GetValue<bool>());
        Assert.Null(json["model"]);
    }

    [Fact]
    public async Task Falls_back_to_json_mode_when_structured_output_is_unsupported()
    {
        var h = new Handler((_, body) => body.Contains("json_schema")
            ? Json(HttpStatusCode.BadRequest, """{"error":{"message":"response_format value as json_schema is enabled only for api versions 2024-08-01-preview and later"}}""")
            : Json(HttpStatusCode.OK, Ok));
        var client = new AzureOpenAiChatClient(new HttpClient(h));

        var res = await client.CompleteAsync(Conn("https://r.openai.azure.com"), new AiChatRequest([new("user", "hi")], new JsonObject { ["type"] = "object" }), default);

        Assert.Equal(2, h.Seen.Count);
        Assert.Contains("json_object", h.Seen[1].Body);
        Assert.Contains("JSON Schema", h.Seen[1].Body);
        Assert.Equal("stop", res.FinishReason);
    }

    [Fact]
    public async Task Errors_explain_and_never_echo_the_key()
    {
        var h = new Handler((_, _) => Json(HttpStatusCode.Unauthorized, """{"error":{"message":"Access denied for key super-secret"}}"""));
        var client = new AzureOpenAiChatClient(new HttpClient(h));

        var ex = await Assert.ThrowsAsync<AiServiceException>(() =>
            client.CompleteAsync(Conn("https://r.openai.azure.com"), new AiChatRequest([new("user", "hi")]), default));

        Assert.Equal(HttpStatusCode.Unauthorized, ex.Status);
        Assert.DoesNotContain("super-secret", ex.Message);
        Assert.Contains("API key", ex.Message);
    }
}
