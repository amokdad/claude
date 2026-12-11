using System.Text.Json.Nodes;
using Vsd.Ai;

namespace Vsd.Tests.Ai;

/// <summary>Stands in for Azure OpenAI: returns queued answers and records every request.</summary>
public sealed class FakeAiChatClient : IAiChatClient
{
    public Queue<string> Answers { get; } = new();
    public List<(AiConnection Connection, AiChatRequest Request)> Calls { get; } = [];

    public FakeAiChatClient Enqueue(string summary, params object[] operations)
    {
        var ops = new JsonArray();
        foreach (var o in operations)
        {
            var node = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(o))!.AsObject();
            ops.Add(node);
        }
        Answers.Enqueue(new JsonObject { ["summary"] = summary, ["operations"] = ops }.ToJsonString());
        return this;
    }

    /// <summary>An operation as the model sends it: value serialized to JSON text.</summary>
    public static object Op(string op, string path, object? value = null, string? from = null) =>
        new { op, path, from, value = value is null ? null : System.Text.Json.JsonSerializer.Serialize(value) };

    public Task<AiChatResponse> CompleteAsync(AiConnection connection, AiChatRequest request, CancellationToken ct)
    {
        Calls.Add((connection, request));
        if (Answers.Count == 0) throw new AiServiceException("No more fake answers.");
        return Task.FromResult(new AiChatResponse(Answers.Dequeue(), "stop", 100, 20));
    }
}
