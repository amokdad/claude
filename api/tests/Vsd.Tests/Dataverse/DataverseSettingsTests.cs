using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Vsd.Dataverse;

namespace Vsd.Tests.Dataverse;

public class DataverseSettingsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Secret = "s3cr3t-value-never-returned";
    private readonly HttpClient _http = factory.CreateClient();

    private static object Input(string name, string? secret = Secret) => new
    {
        name,
        displayName = "UAT",
        stage = "test",
        url = "https://contoso-uat.crm4.dynamics.com/",
        tenantId = "11111111-2222-3333-4444-555555555555",
        clientId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
        clientSecret = secret,
    };

    [Fact]
    public async Task Add_edit_delete_without_ever_returning_the_secret()
    {
        var create = await _http.PostAsJsonAsync("/api/settings/dataverse/environments", Input("uat"));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var body = await create.Content.ReadAsStringAsync();
        Assert.DoesNotContain(Secret, body);
        var view = JsonDocument.Parse(body).RootElement;
        Assert.True(view.GetProperty("hasSecret").GetBoolean());
        Assert.Equal("••••••••", view.GetProperty("clientSecretMask").GetString());
        Assert.Equal("https://contoso-uat.crm4.dynamics.com", view.GetProperty("url").GetString());
        Assert.True(view.GetProperty("editable").GetBoolean());

        // Picked up by the connector and the Data tab without a restart.
        var envs = await _http.GetFromJsonAsync<JsonElement>("/api/dataverse/environments");
        var uat = envs.EnumerateArray().Single(e => e.GetProperty("name").GetString() == "uat");
        Assert.True(uat.GetProperty("isConfigured").GetBoolean());
        Assert.Equal("settings", uat.GetProperty("source").GetString());
        var status = await _http.GetFromJsonAsync<JsonElement>("/api/dataverse/status");
        Assert.True(status.GetProperty("configured").GetBoolean());

        // Blank secret on edit keeps the saved one.
        var edit = await _http.PutAsJsonAsync("/api/settings/dataverse/environments/uat", Input("uat", secret: ""));
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        var edited = await edit.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(edited.GetProperty("hasSecret").GetBoolean());

        var list = await _http.GetStringAsync("/api/settings/dataverse/environments");
        Assert.DoesNotContain(Secret, list);
        Assert.Contains("\"sample\"", list);

        Assert.Equal(HttpStatusCode.Conflict, (await _http.PostAsJsonAsync("/api/settings/dataverse/environments", Input("UAT"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _http.DeleteAsync("/api/settings/dataverse/environments/uat")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.DeleteAsync("/api/settings/dataverse/environments/uat")).StatusCode);
        envs = await _http.GetFromJsonAsync<JsonElement>("/api/dataverse/environments");
        Assert.DoesNotContain(envs.EnumerateArray(), e => e.GetProperty("name").GetString() == "uat");
    }

    [Fact]
    public async Task Invalid_input_is_400_and_config_environments_are_read_only()
    {
        var bad = await _http.PostAsJsonAsync("/api/settings/dataverse/environments",
            new { name = "x y", url = "http://not-https", clientId = "nope", clientSecret = "" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var problem = await bad.Content.ReadFromJsonAsync<JsonElement>();
        var errors = problem.GetProperty("errors");
        foreach (var field in new[] { "name", "url", "clientId", "clientSecret" })
            Assert.True(errors.TryGetProperty(field, out _), field);

        Assert.Equal(HttpStatusCode.Conflict, (await _http.PostAsJsonAsync("/api/settings/dataverse/environments", Input("sample"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _http.DeleteAsync("/api/settings/dataverse/environments/sample")).StatusCode);
    }

    [Fact]
    public async Task Test_connection_reports_missing_fields_without_calling_dataverse()
    {
        var res = await _http.PostAsJsonAsync("/api/settings/dataverse/test", new { url = "https://contoso.crm.dynamics.com" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var r = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(r.GetProperty("ok").GetBoolean());

        var sample = await _http.PostAsJsonAsync("/api/settings/dataverse/test", new { name = "sample" });
        Assert.True((await sample.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("ok").GetBoolean());
    }

    [Fact]
    public async Task Site_can_be_chosen_for_a_saved_environment()
    {
        Assert.Equal(HttpStatusCode.Created, (await _http.PostAsJsonAsync("/api/settings/dataverse/environments", Input("site-env"))).StatusCode);
        var siteId = Guid.NewGuid();
        var res = await _http.PutAsJsonAsync("/api/settings/dataverse/environments/site-env/site", new { siteId, siteName = "Contoso portal" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var view = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(siteId, view.GetProperty("powerPagesSiteId").GetGuid());

        // Editing the connection keeps the site.
        var edit = await (await _http.PutAsJsonAsync("/api/settings/dataverse/environments/site-env", Input("site-env", secret: ""))).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Contoso portal", edit.GetProperty("powerPagesSiteName").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/settings/dataverse/environments/sample/sites")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _http.PutAsJsonAsync("/api/settings/dataverse/environments/sample/site", new { siteId })).StatusCode);
        await _http.DeleteAsync("/api/settings/dataverse/environments/site-env");
    }

    [Fact]
    public void Secret_is_encrypted_in_the_settings_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"vsd-settings-{Guid.NewGuid():N}.json");
        try
        {
            var store = new FileDataverseSettingsStore(path, new ReversingProtector());
            var envs = new DataverseEnvironments(Options.Create(new DataverseOptions()), store);
            store.Upsert(new SavedDataverseEnvironment
            {
                Name = "dev",
                Url = "https://org.crm.dynamics.com",
                ClientId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
                ProtectedClientSecret = store.ProtectSecret("plain-secret"),
            });

            Assert.DoesNotContain("plain-secret", File.ReadAllText(path));
            Assert.Equal("plain-secret", envs.GetOptions("dev")?.ClientSecret);
            Assert.Equal("dev", envs.DefaultName);

            // A fresh store (app restart) reads the same file.
            var reloaded = new DataverseEnvironments(Options.Create(new DataverseOptions()), new FileDataverseSettingsStore(path, new ReversingProtector()));
            Assert.True(reloaded.List().Single(e => e.Name == "dev").IsConfigured);

            store.Delete("dev");
            Assert.Null(envs.GetOptions("dev"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Configured_environment_takes_its_site_from_settings_and_keeps_its_connection()
    {
        var path = Path.Combine(Path.GetTempPath(), $"vsd-settings-{Guid.NewGuid():N}.json");
        try
        {
            var store = new FileDataverseSettingsStore(path, new ReversingProtector());
            var options = new DataverseOptions();
            options.Environments["prod"] = new DataverseEnvironmentOptions
            {
                Url = "https://prod.crm.dynamics.com", ClientId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee", ClientSecret = "config-secret",
            };
            var envs = new DataverseEnvironments(Options.Create(options), store);
            var site = Guid.NewGuid();
            store.Upsert(new SavedDataverseEnvironment { Name = "prod", Url = "", ClientId = "", PowerPagesSiteId = site, PowerPagesSiteName = "Prod portal" });

            var o = envs.GetOptions("prod")!;
            Assert.Equal(site, o.PowerPagesSiteId);
            Assert.Equal("Prod portal", o.PowerPagesSiteName);
            Assert.Equal("https://prod.crm.dynamics.com", o.Url);
            Assert.Equal("config-secret", o.ClientSecret);
            Assert.Equal("config", envs.List().Single(e => e.Name == "prod").Source);
            Assert.Null(options.Environments["prod"].PowerPagesSiteId); // configuration itself is untouched

            store.Delete("prod");
            Assert.Null(envs.GetOptions("prod")!.PowerPagesSiteId);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class ReversingProtector : ISecretProtector
    {
        public string Protect(string plaintext) => "enc:" + new string(plaintext.Reverse().ToArray());
        public string Unprotect(string protectedValue) => new(protectedValue["enc:".Length..].Reverse().ToArray());
    }
}
