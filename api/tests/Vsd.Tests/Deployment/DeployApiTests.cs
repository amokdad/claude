using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Vsd.Infrastructure.Deployment;

namespace Vsd.Tests.Deployment;

/// <summary>End-to-end over HTTP: versions lifecycle, plan, deploy jobs with logs, drift, export, audit.</summary>
public class DeployApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _http = factory.CreateClient();

    /// <summary>Each test works on its own copy of the sample so tests stay independent.</summary>
    private async Task<string> NewServiceAsync(string key)
    {
        var json = TestPaths.TradeLicenseRenewal.Replace("\"id\": \"tradeLicenseRenewal\"", $"\"id\": \"{key}\"");
        var res = await _http.PutAsync($"/api/services/{key}/versions/1.2.0", new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return key;
    }

    private async Task<HttpResponseMessage> SetStatus(string key, string version, string status) =>
        await _http.PostAsJsonAsync($"/api/services/{key}/versions/{version}/status", new { status, comment = "test" });

    private async Task<JsonElement> Plan(string key, string version, string env)
    {
        var res = await _http.PostAsync($"/api/services/{key}/versions/{version}/plan?environment={env}", null);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<JsonElement> DeployAndWait(string key, string version, object body)
    {
        var res = await _http.PostAsJsonAsync($"/api/services/{key}/versions/{version}/deploy?wait=true", body);
        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Default_environments_are_listed()
    {
        var envs = await _http.GetFromJsonAsync<JsonElement>("/api/environments");
        var keys = envs.EnumerateArray().Select(e => e.GetProperty("key").GetString()).ToList();
        Assert.Equal(new[] { "dev", "test", "prod" }, keys);
        Assert.True(envs.EnumerateArray().Single(e => e.GetProperty("key").GetString() == "prod").GetProperty("isProtected").GetBoolean());
    }

    [Fact]
    public async Task Plan_deploy_then_replan_shows_no_changes_and_logs_are_kept()
    {
        var key = await NewServiceAsync("planDeploy");

        var plan = await Plan(key, "1.2.0", "dev");
        var summary = plan.GetProperty("plan").GetProperty("summary");
        Assert.True(summary.GetProperty("create").GetInt32() > 20);
        Assert.Equal(0, summary.GetProperty("blocking").GetInt32());
        Assert.Contains(plan.GetProperty("plan").GetProperty("warnings").EnumerateArray(), w => w.GetProperty("code").GetString() == "simulatedEnvironment");

        var job = await DeployAndWait(key, "1.2.0", new { environment = "dev", acknowledgeWarnings = true, planJobId = plan.GetProperty("jobId").GetGuid() });
        Assert.Equal("succeeded", job.GetProperty("status").GetString());
        var logs = job.GetProperty("logs").EnumerateArray().Select(l => l.GetProperty("message").GetString()!).ToList();
        Assert.Contains(logs, l => l.StartsWith("Created sitemap vsd_plandeploy")); // service-specific; shared tables may exist from other tests
        Assert.Contains(logs, l => l.StartsWith("Deployed to Dev"));
        Assert.Contains(logs, l => l.StartsWith("SIMULATION:"));

        var again = await Plan(key, "1.2.0", "dev");
        Assert.False(again.GetProperty("plan").GetProperty("summary").GetProperty("hasChanges").GetBoolean());

        var versions = await _http.GetFromJsonAsync<JsonElement>($"/api/services/{key}/versions");
        Assert.Contains("dev", versions[0].GetProperty("liveIn").EnumerateArray().Select(x => x.GetString()));

        var list = await _http.GetFromJsonAsync<JsonElement>($"/api/deployments?service={key}");
        Assert.Contains(list.EnumerateArray(), j => j.GetProperty("type").GetString() == "deploy");
    }

    [Fact]
    public async Task Background_deploy_completes_and_can_be_polled()
    {
        var key = await NewServiceAsync("bgDeploy");
        var res = await _http.PostAsJsonAsync($"/api/services/{key}/versions/1.2.0/deploy", new { environment = "dev", acknowledgeWarnings = true });
        Assert.Equal(HttpStatusCode.Accepted, res.StatusCode);
        var id = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        string? status = null;
        for (var i = 0; i < 100 && status is not ("succeeded" or "failed"); i++)
        {
            await Task.Delay(100);
            status = (await _http.GetFromJsonAsync<JsonElement>($"/api/deployments/{id}")).GetProperty("status").GetString();
        }
        Assert.Equal("succeeded", status);
    }

    [Fact]
    public async Task Protected_environment_requires_an_approved_version()
    {
        var key = await NewServiceAsync("protectedEnv");
        var plan = await Plan(key, "1.2.0", "test");
        Assert.Contains(plan.GetProperty("plan").GetProperty("warnings").EnumerateArray(), w => w.GetProperty("code").GetString() == "releaseNotApproved");

        var refused = await _http.PostAsJsonAsync($"/api/services/{key}/versions/1.2.0/deploy?wait=true", new { environment = "test" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await SetStatus(key, "1.2.0", "InReview")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SetStatus(key, "1.2.0", "Approved")).StatusCode);
        var job = await DeployAndWait(key, "1.2.0", new { environment = "test", acknowledgeWarnings = true });
        Assert.Equal("succeeded", job.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Version_lifecycle_freezes_published_versions_and_new_draft_keeps_old_runtime_rows()
    {
        var key = await NewServiceAsync("lifecycle");
        Assert.Equal(HttpStatusCode.Conflict, (await SetStatus(key, "1.2.0", "Published")).StatusCode); // must be approved first
        await SetStatus(key, "1.2.0", "InReview");
        await SetStatus(key, "1.2.0", "Approved");
        var published = await SetStatus(key, "1.2.0", "Published");
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        var info = await published.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(info.GetProperty("editable").GetBoolean());
        Assert.True(info.GetProperty("isCurrent").GetBoolean());

        // Stored definition reflects the status; edits are refused.
        var def = await _http.GetStringAsync($"/api/services/{key}/versions/1.2.0");
        Assert.Contains("\"published\"", def);
        var put = await _http.PutAsync($"/api/services/{key}/versions/1.2.0", new StringContent(def, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Conflict, put.StatusCode);

        await DeployAndWait(key, "1.2.0", new { environment = "dev", acknowledgeWarnings = true });

        // New draft from the published version.
        var draftRes = await _http.PostAsJsonAsync($"/api/services/{key}/versions/1.2.0/drafts", new { });
        Assert.Equal(HttpStatusCode.Created, draftRes.StatusCode);
        var draft = await draftRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("1.3.0", draft.GetProperty("version").GetString());
        Assert.Equal("1.2.0", draft.GetProperty("basedOnVersion").GetString());

        // Deploying 1.3.0 keeps the 1.2.0 runtime rows for in-flight cases.
        var plan = await Plan(key, "1.3.0", "dev");
        var changes = plan.GetProperty("plan").GetProperty("changes").EnumerateArray().ToList();
        Assert.Contains(changes, c => c.GetProperty("action").GetString() == "Retain" && c.GetProperty("key").GetString()!.Contains("@1.2.0"));
        Assert.DoesNotContain(changes, c => c.GetProperty("action").GetString() == "Delete");

        var diff = await _http.GetFromJsonAsync<JsonElement>($"/api/services/{key}/diff?from=1.2.0&to=1.3.0");
        Assert.Equal(JsonValueKind.Array, diff.ValueKind);

        var audit = await _http.GetFromJsonAsync<JsonElement>($"/api/services/{key}/audit");
        var actions = audit.EnumerateArray().Select(a => a.GetProperty("action").GetString()).ToList();
        Assert.Contains("statusChanged", actions);
        Assert.Contains("draftCreated", actions);
        Assert.Contains("deployed", actions);
        Assert.Contains("planned", actions);
    }

    [Fact]
    public async Task Drift_in_environment_needs_acknowledgement()
    {
        var key = await NewServiceAsync("drift");
        await DeployAndWait(key, "1.2.0", new { environment = "dev", acknowledgeWarnings = true });

        // Someone edits a column in Dev by hand.
        using (var scope = factory.Services.CreateScope())
        {
            var sim = scope.ServiceProvider.GetRequiredService<SimulatedDeploymentTarget>();
            await sim.SetAsync("dev", "column", "vsd_violation.vsd_code", new JsonObject
            {
                ["table"] = "vsd_violation", ["logicalName"] = "vsd_code", ["type"] = "String", ["maxLength"] = 400,
            });
        }

        var plan = await Plan(key, "1.2.0", "dev");
        var p = plan.GetProperty("plan");
        Assert.True(p.GetProperty("requiresAcknowledgement").GetBoolean());
        Assert.Contains(p.GetProperty("warnings").EnumerateArray(), w => w.GetProperty("code").GetString() == "drift");

        var refused = await _http.PostAsJsonAsync($"/api/services/{key}/versions/1.2.0/deploy?wait=true", new { environment = "dev" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);

        var job = await DeployAndWait(key, "1.2.0", new { environment = "dev", acknowledgeWarnings = true });
        Assert.Equal("succeeded", job.GetProperty("status").GetString());
        var after = await Plan(key, "1.2.0", "dev");
        Assert.Equal(0, after.GetProperty("plan").GetProperty("summary").GetProperty("drifted").GetInt32());
    }

    [Fact]
    public async Task Stale_plan_is_rejected()
    {
        var key = await NewServiceAsync("stalePlan");
        var plan = await Plan(key, "1.2.0", "dev");
        await DeployAndWait(key, "1.2.0", new { environment = "dev", acknowledgeWarnings = true });
        var res = await _http.PostAsJsonAsync($"/api/services/{key}/versions/1.2.0/deploy?wait=true",
            new { environment = "dev", acknowledgeWarnings = true, planJobId = plan.GetProperty("jobId").GetGuid() });
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
    }

    [Fact]
    public async Task Export_returns_managed_and_unmanaged_packages()
    {
        var key = await NewServiceAsync("export");
        foreach (var managed in new[] { "false", "true" })
        {
            var res = await _http.GetAsync($"/api/services/{key}/versions/1.2.0/export?managed={managed}");
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.Equal("application/zip", res.Content.Headers.ContentType?.MediaType);
            using var zip = new ZipArchive(await res.Content.ReadAsStreamAsync());
            Assert.NotNull(zip.GetEntry("solution/solution.xml"));
        }

        var compileZip = await _http.PostAsync("/api/definitions/compile?format=zip&managed=true",
            new StringContent(TestPaths.TradeLicenseRenewal, Encoding.UTF8, "application/json"));
        Assert.Equal("application/zip", compileZip.Content.Headers.ContentType?.MediaType);
    }
}
