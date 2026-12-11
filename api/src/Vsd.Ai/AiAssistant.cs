using System.Text.Json;
using System.Text.Json.Nodes;
using Vsd.Compiler;
using Vsd.Compiler.Validation;
using Vsd.Domain.Definition;

namespace Vsd.Ai;

public sealed record AiTurn(string Role, string Content);

/// <param name="Definition">The definition as currently edited in the designer (unsaved changes included).</param>
/// <param name="Page">journey, forms, rules, org, data, simulate, versions, deploy, or new (create from a description).</param>
/// <param name="Focus">Optional: what is selected on the page, e.g. "step review" or "form reviewForm".</param>
/// <param name="History">Earlier prompts and summaries in this panel, oldest first, so follow-ups ("make it 3 days instead") work.</param>
public sealed record AssistRequest(JsonNode? Definition, string? Page, string? Prompt, string? Focus = null, IReadOnlyList<AiTurn>? History = null);

/// <summary>One proposed change for the preview: the value before and after, at a readable path.</summary>
public sealed record AiChange(string Op, string Path, string? From, JsonNode? Before, JsonNode? After);

/// <param name="Source">patch, schema or semantic.</param>
public sealed record AiIssue(string Severity, string Source, string Path, string Message);

/// <param name="Definition">The whole proposed definition (null when nothing changes or the patch could not be applied).</param>
/// <param name="CanApply">True when the proposal applies cleanly and matches the schema. Semantic errors are listed but do not block.</param>
public sealed record AssistResult(
    string Summary, IReadOnlyList<AiChange> Changes, JsonNode? Definition, bool CanApply,
    IReadOnlyList<AiIssue> Issues, int Attempts, int? PromptTokens, int? CompletionTokens);

public sealed class AiNotConfiguredException() : Exception("AI is not configured. Add the Azure OpenAI endpoint, deployment and key in Settings.");

/// <summary>
/// Turns a natural-language request into a validated JSON Patch on the service definition.
/// Nothing is saved here: the designer previews <see cref="AssistResult"/> and the user applies or discards it.
/// When the model's patch does not apply, breaks the schema or adds semantic errors, the problems are sent back
/// for up to <see cref="MaxRepairs"/> corrections.
/// </summary>
public sealed class AiAssistant(IAiChatClient client, AiConfiguration configuration, DefinitionSchema schema)
{
    public const int MaxRepairs = 2;
    private const int MaxPromptLength = 8000;

    public async Task<AssistResult> AssistAsync(AssistRequest request, CancellationToken ct)
    {
        var connection = configuration.Resolve() ?? throw new AiNotConfiguredException();
        if (request.Definition is not JsonObject original) throw new ArgumentException("definition is required.");
        var prompt = request.Prompt?.Trim();
        if (string.IsNullOrEmpty(prompt)) throw new ArgumentException("prompt is required.");
        if (prompt.Length > MaxPromptLength) throw new ArgumentException($"prompt is longer than {MaxPromptLength} characters.");
        var page = AiPrompts.Pages.Contains(request.Page) ? request.Page : null;

        var baseline = SemanticErrorKeys(original);
        var messages = new List<AiChatMessage> { new("system", AiPrompts.System(schema)) };
        foreach (var turn in (request.History ?? []).TakeLast(10))
        {
            if (string.IsNullOrWhiteSpace(turn.Content)) continue;
            messages.Add(new(turn.Role == "assistant" ? "assistant" : "user", turn.Content.Length > 2000 ? turn.Content[..2000] : turn.Content));
        }
        messages.Add(new("user", AiPrompts.User(original.ToJsonString(), page, prompt, request.Focus)));

        int? promptTokens = null, completionTokens = null;
        AssistResult? last = null;
        for (var attempt = 1; attempt <= MaxRepairs + 1; attempt++)
        {
            var response = await client.CompleteAsync(connection, new AiChatRequest(messages, AiPrompts.ResponseSchema(), "definition_patch"), ct);
            promptTokens = (promptTokens ?? 0) + (response.PromptTokens ?? 0);
            completionTokens = (completionTokens ?? 0) + (response.CompletionTokens ?? 0);

            var (result, problems) = Evaluate(original, response.Content, baseline, attempt);
            last = result with { PromptTokens = promptTokens, CompletionTokens = completionTokens };
            if (problems.Count == 0) return last;

            messages.Add(new("assistant", response.Content));
            messages.Add(new("user", AiPrompts.Repair(problems)));
        }
        return last!;
    }

    /// <summary>Applies and checks one model answer. Returns the problems worth sending back for a correction.</summary>
    internal (AssistResult Result, List<string> Problems) Evaluate(JsonObject original, string content, HashSet<string> baseline, int attempt)
    {
        var problems = new List<string>();
        var issues = new List<AiIssue>();
        string summary = "";
        List<PatchOperation> ops;
        try
        {
            var root = JsonNode.Parse(StripFences(content)) as JsonObject ?? throw new PatchException("the answer is not a JSON object.");
            summary = root["summary"] is JsonValue sv && sv.TryGetValue<string>(out var s) ? s.Trim() : "";
            ops = DefinitionPatch.FromModel(root["operations"]);
        }
        catch (Exception ex) when (ex is JsonException or PatchException or InvalidOperationException)
        {
            problems.Add($"The answer could not be read: {ex.Message}");
            issues.Add(new("error", "patch", "", problems[^1]));
            return (new AssistResult(summary.Length > 0 ? summary : "The AI answer could not be read.", [], null, false, issues, attempt, null, null), problems);
        }

        if (ops.Count == 0)
            return (new AssistResult(summary.Length > 0 ? summary : "No changes proposed.", [], null, false, [], attempt, null, null), problems);

        JsonNode proposed;
        try
        {
            proposed = DefinitionPatch.Apply(original, ops);
        }
        catch (PatchException ex)
        {
            problems.Add(ex.Message);
            issues.Add(new("error", "patch", "", ex.Message));
            return (new AssistResult(summary, Describe(original, original, ops), null, false, issues, attempt, null, null), problems);
        }

        foreach (var e in schema.Validate(proposed))
        {
            issues.Add(new("error", "schema", e.Path, e.Message));
            problems.Add($"Schema: {e.Path} {e.Message}");
        }

        if (issues.Count == 0)
        {
            ServiceDefinition? def = null;
            try { def = DefinitionJson.Parse(proposed.ToJsonString()); }
            catch (Exception ex)
            {
                issues.Add(new("error", "schema", "", ex.Message));
                problems.Add($"The definition does not parse: {ex.Message}");
            }
            if (def is not null)
            {
                foreach (var i in DefinitionValidator.Validate(def))
                {
                    var isNew = !baseline.Contains(Key(i));
                    if (i.Severity == IssueSeverity.Info) continue;
                    issues.Add(new(i.Severity == IssueSeverity.Error ? "error" : "warning", "semantic", i.Path, i.Message));
                    if (isNew && i.Severity == IssueSeverity.Error) problems.Add($"{i.Path}: {i.Message}");
                }
            }
        }

        var canApply = !issues.Any(i => i.Source is "patch" or "schema");
        var changed = !JsonNode.DeepEquals(original, proposed);
        if (!changed) problems.Clear();
        return (new AssistResult(
            changed ? summary : (summary.Length > 0 ? summary : "No changes proposed."),
            Describe(original, proposed, ops),
            changed ? proposed : null,
            canApply && changed, issues, attempt, null, null), problems);
    }

    private static List<AiChange> Describe(JsonNode original, JsonNode proposed, List<PatchOperation> ops) =>
        ops.Select(op =>
        {
            var before = op.Op is "add" ? DefinitionPatch.TryGet(original, op.Path) is { } existing && !op.Path.EndsWith("/-") ? existing.DeepClone() : null
                : DefinitionPatch.TryGet(original, op.Path)?.DeepClone();
            var after = op.Op is "remove" ? null : op.Value?.DeepClone();
            return new AiChange(op.Op, op.Path, op.From, before, after);
        }).ToList();

    private static HashSet<string> SemanticErrorKeys(JsonObject definition)
    {
        try
        {
            var def = DefinitionJson.Parse(definition.ToJsonString());
            return DefinitionValidator.Validate(def).Select(Key).ToHashSet();
        }
        catch (Exception)
        {
            return [];
        }
    }

    private static string Key(DefinitionIssue i) => $"{i.Severity}|{i.Code}|{i.Path}|{i.Message}";

    private static string StripFences(string content)
    {
        var t = content.Trim();
        if (!t.StartsWith("```", StringComparison.Ordinal)) return t;
        var start = t.IndexOf('\n');
        var end = t.LastIndexOf("```", StringComparison.Ordinal);
        return start >= 0 && end > start ? t[(start + 1)..end] : t;
    }

    /// <summary>Sends a one-line request to check the endpoint, deployment and key.</summary>
    public static async Task<(bool Ok, string Message)> TestAsync(IAiChatClient client, AiConnection connection, CancellationToken ct)
    {
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray("ok"),
            ["properties"] = new JsonObject { ["ok"] = new JsonObject { ["type"] = "boolean" } },
        };
        try
        {
            await client.CompleteAsync(connection,
                new AiChatRequest([new("user", "Connection test. Reply with JSON {\"ok\": true}.")], schema, "connection_test"), ct);
            return (true, string.IsNullOrWhiteSpace(connection.Deployment) ? "Connected." : $"Connected to deployment '{connection.Deployment}'.");
        }
        catch (AiServiceException ex)
        {
            return (false, ex.Message);
        }
    }
}
