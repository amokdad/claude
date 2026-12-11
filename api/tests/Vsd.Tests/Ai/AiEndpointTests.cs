using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Vsd.Ai;

namespace Vsd.Tests.Ai;

public sealed class AiApiFactory : ApiFactory
{
    public FakeAiChatClient Fake { get; } = new();
    public string SettingsFile { get; } = Path.Combine(Path.GetTempPath(), $"vsd-test-{Guid.NewGuid():N}-ai.json");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("AzureOpenAI:SettingsFile", SettingsFile);
        builder.ConfigureTestServices(s => s.AddSingleton<IAiChatClient>(Fake));
    }
}

public class AiEndpointTests
{
    [Fact]
    public async Task Without_settings_ai_is_off_and_assist_is_refused()
    {
        await using var f = new AiApiFactory();
        var http = f.CreateClient();

        var status = await http.GetFromJsonAsync<JsonElement>("/api/ai/status");
        Assert.False(status.GetProperty("enabled").GetBoolean());
        var settings = await http.GetFromJsonAsync<JsonElement>("/api/settings/ai");
        Assert.False(settings.GetProperty("configured").GetBoolean());

        var res = await http.PostAsJsonAsync("/api/ai/assist", new { definition = JsonNode.Parse(TestPaths.TradeLicenseRenewal), page = "journey", prompt = "x" });
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
    }

    [Fact]
    public async Task Settings_save_encrypt_and_never_return_the_key()
    {
        await using var f = new AiApiFactory();
        var http = f.CreateClient();

        var bad = await http.PutAsJsonAsync("/api/settings/ai", new { endpoint = "http://insecure", deployment = "", apiKey = "" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var put = await http.PutAsJsonAsync("/api/settings/ai", new { endpoint = "https://r.openai.azure.com/", deployment = "gpt-4.1", apiKey = "my-plain-key" });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var text = await put.Content.ReadAsStringAsync();
        Assert.DoesNotContain("my-plain-key", text);

        var view = await http.GetFromJsonAsync<JsonElement>("/api/settings/ai");
        Assert.True(view.GetProperty("configured").GetBoolean());
        Assert.True(view.GetProperty("hasKey").GetBoolean());
        Assert.Equal("https://r.openai.azure.com", view.GetProperty("endpoint").GetString());
        Assert.DoesNotContain("my-plain-key", view.GetRawText());
        Assert.DoesNotContain("my-plain-key", await File.ReadAllTextAsync(f.SettingsFile));

        // Blank key keeps the saved one.
        var again = await http.PutAsJsonAsync("/api/settings/ai", new { endpoint = "https://r.openai.azure.com", deployment = "gpt-4o", apiKey = "" });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        f.Fake.Enqueue("ok");
        var test = await http.PostAsJsonAsync("/api/settings/ai/test", new { });
        Assert.True((await test.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("ok").GetBoolean());
        Assert.Equal("my-plain-key", f.Fake.Calls[^1].Connection.ApiKey);
        Assert.Equal("gpt-4o", f.Fake.Calls[^1].Connection.Deployment);

        // Turning it off hides AI without losing the settings.
        await http.PutAsJsonAsync("/api/settings/ai", new { endpoint = "https://r.openai.azure.com", deployment = "gpt-4o", enabled = false });
        Assert.False((await http.GetFromJsonAsync<JsonElement>("/api/ai/status")).GetProperty("enabled").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync("/api/settings/ai")).StatusCode);
        Assert.False((await http.GetFromJsonAsync<JsonElement>("/api/settings/ai")).GetProperty("hasKey").GetBoolean());
    }

    [Fact]
    public async Task Assist_returns_a_preview_and_saves_nothing()
    {
        await using var f = new AiApiFactory();
        var http = f.CreateClient();
        await http.PutAsJsonAsync("/api/settings/ai", new { endpoint = "https://r.openai.azure.com", deployment = "gpt-4.1", apiKey = "k" });
        f.Fake.Enqueue("Added a notes field.", FakeAiChatClient.Op("add", "/forms/@reviewForm/sections/0/fields/-",
            new { id = "notes", type = "multiline", label = new { en = "Notes", ar = "ملاحظات" } }));

        var res = await http.PostAsJsonAsync("/api/ai/assist", new { definition = JsonNode.Parse(TestPaths.TradeLicenseRenewal), page = "forms", prompt = "add notes" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Added a notes field.", body.GetProperty("summary").GetString());
        Assert.Equal(JsonValueKind.Object, body.GetProperty("definition").ValueKind);
        Assert.Equal(1, body.GetProperty("changes").GetArrayLength());

        var saved = await http.GetFromJsonAsync<JsonElement>("/api/services/tradeLicenseRenewal");
        Assert.DoesNotContain("\"notes\"", saved.GetRawText());
    }

    [Fact]
    public async Task Model_service_errors_become_502()
    {
        await using var f = new AiApiFactory();
        var http = f.CreateClient();
        await http.PutAsJsonAsync("/api/settings/ai", new { endpoint = "https://r.openai.azure.com", deployment = "gpt-4.1", apiKey = "k" });
        // no answers queued: the fake throws AiServiceException
        var res = await http.PostAsJsonAsync("/api/ai/assist", new { definition = JsonNode.Parse(TestPaths.TradeLicenseRenewal), page = "org", prompt = "add a team" });
        Assert.Equal(HttpStatusCode.BadGateway, res.StatusCode);
    }
}
