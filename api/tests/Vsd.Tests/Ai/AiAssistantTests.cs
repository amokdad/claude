using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Vsd.Ai;

namespace Vsd.Tests.Ai;

public class AiAssistantTests
{
    private readonly FakeAiChatClient _fake = new();

    private AiAssistant Assistant(bool configured = true)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(configured
            ? new Dictionary<string, string?>
            {
                ["AzureOpenAI:Endpoint"] = "https://unit.openai.azure.com",
                ["AzureOpenAI:Deployment"] = "gpt-test",
                ["AzureOpenAI:ApiKey"] = "secret-key",
            }
            : []).Build();
        var store = new FileAiSettingsStore(Path.Combine(Path.GetTempPath(), $"vsd-ai-{Guid.NewGuid():N}.json"), new EphemeralDataProtectionProvider());
        return new AiAssistant(_fake, new AiConfiguration(store, config), DefinitionSchema.Default);
    }

    private static JsonNode Sample() => JsonNode.Parse(TestPaths.TradeLicenseRenewal)!;

    [Fact]
    public async Task Proposes_a_validated_change_without_touching_the_input()
    {
        _fake.Enqueue("Renamed the review step.",
            FakeAiChatClient.Op("replace", "/journey/steps/@review/name", new { en = "Initial check", ar = "الفحص الأولي" }));
        var input = Sample();

        var r = await Assistant().AssistAsync(new AssistRequest(input, "journey", "Rename review to Initial check"), default);

        Assert.True(r.CanApply);
        Assert.Equal(1, r.Attempts);
        Assert.Equal("Initial check", r.Definition!["journey"]!["steps"]![1]!["name"]!["en"]!.GetValue<string>());
        Assert.NotEqual("Initial check", input["journey"]!["steps"]![1]!["name"]!["en"]!.GetValue<string>());
        var change = Assert.Single(r.Changes);
        Assert.NotNull(change.Before);
        Assert.Equal("الفحص الأولي", change.After!["ar"]!.GetValue<string>());

        var (conn, req) = Assert.Single(_fake.Calls);
        Assert.Equal("gpt-test", conn.Deployment);
        Assert.NotNull(req.ResponseSchema);
        Assert.Contains("\"definitions\"", req.Messages[0].Content); // the schema travels in the system prompt
        Assert.Contains("Journey page", req.Messages[^1].Content);
        Assert.Contains("Rename review", req.Messages[^1].Content);
    }

    [Fact]
    public async Task Schema_errors_are_sent_back_for_a_correction()
    {
        _fake.Enqueue("Bad.", FakeAiChatClient.Op("replace", "/journey/steps/@review/type", "teleport"))
             .Enqueue("Fixed.", FakeAiChatClient.Op("replace", "/journey/steps/@review/type", "task"),
                                FakeAiChatClient.Op("replace", "/journey/steps/@review/name/en", "Review application"));

        var r = await Assistant().AssistAsync(new AssistRequest(Sample(), "journey", "do it"), default);

        Assert.True(r.CanApply);
        Assert.Equal(2, r.Attempts);
        Assert.Contains("Schema", _fake.Calls[1].Request.Messages[^1].Content);
        Assert.Contains("ORIGINAL", _fake.Calls[1].Request.Messages[^1].Content);
    }

    [Fact]
    public async Task New_semantic_errors_are_sent_back_too()
    {
        _fake.Enqueue("Bad ref.", FakeAiChatClient.Op("replace", "/journey/steps/@review/formId", "noSuchForm"))
             .Enqueue("Fixed.", FakeAiChatClient.Op("replace", "/journey/steps/@review/formId", "reviewForm"));

        var r = await Assistant().AssistAsync(new AssistRequest(Sample(), "forms", "use another form"), default);

        Assert.Equal(2, r.Attempts);
        Assert.Contains("noSuchForm", _fake.Calls[1].Request.Messages[^1].Content);
    }

    [Fact]
    public async Task Gives_up_after_the_repairs_and_reports_why()
    {
        for (var i = 0; i < 3; i++) _fake.Enqueue("Bad.", FakeAiChatClient.Op("remove", "/journey/steps/@ghost"));

        var r = await Assistant().AssistAsync(new AssistRequest(Sample(), "journey", "remove ghost"), default);

        Assert.False(r.CanApply);
        Assert.Equal(AiAssistant.MaxRepairs + 1, r.Attempts);
        Assert.Contains(r.Issues, i => i.Source == "patch");
        Assert.Equal(3, _fake.Calls.Count);
    }

    [Fact]
    public async Task A_question_comes_back_with_no_changes()
    {
        _fake.Enqueue("Which step should get the SLA?");
        var r = await Assistant().AssistAsync(new AssistRequest(Sample(), "rules", "add an SLA"), default);
        Assert.False(r.CanApply);
        Assert.Null(r.Definition);
        Assert.Empty(r.Changes);
        Assert.Equal("Which step should get the SLA?", r.Summary);
    }

    [Fact]
    public async Task History_is_passed_for_follow_ups()
    {
        _fake.Enqueue("Ok.");
        await Assistant().AssistAsync(new AssistRequest(Sample(), "rules", "make it 3 days", null,
            [new AiTurn("user", "add a 5 day SLA"), new AiTurn("assistant", "Added a 5 day SLA.")]), default);
        var msgs = _fake.Calls[0].Request.Messages;
        Assert.Equal(["system", "user", "assistant", "user"], msgs.Select(m => m.Role));
    }

    [Fact]
    public async Task Without_settings_it_refuses()
    {
        await Assert.ThrowsAsync<AiNotConfiguredException>(() => Assistant(configured: false).AssistAsync(new AssistRequest(Sample(), "journey", "x"), default));
        Assert.Empty(_fake.Calls);
    }

    [Fact]
    public async Task Create_from_description_replaces_sections()
    {
        var sample = Sample();
        var skeleton = Sample();
        skeleton["forms"] = new JsonArray();
        _fake.Enqueue("Built the service.",
            FakeAiChatClient.Op("replace", "/forms", sample["forms"]),
            FakeAiChatClient.Op("replace", "/metadata/name", new { en = "Renewal", ar = "تجديد" }));

        var r = await Assistant().AssistAsync(new AssistRequest(skeleton, "new", "A trade license renewal service"), default);

        Assert.True(r.CanApply);
        Assert.Equal(5, r.Definition!["forms"]!.AsArray().Count);
        Assert.Contains("NEW service", _fake.Calls[0].Request.Messages[^1].Content);
    }
}
