using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vsd.Tests.EndToEnd;

/// <summary>
/// The designer's flow over HTTP for the Trade License Renewal sample: save → validate → simulate → plan → deploy to the
/// simulated Dev environment → export the importable solution. The runtime half of the journey (config row → plug-ins)
/// is covered by runtime/Vsd.Runtime.Tests/EndToEnd/DesignToRuntimeTests.cs.
/// </summary>
public class DesignToDeployApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _http = factory.CreateClient();

    [Fact]
    public async Task Sample_goes_from_design_to_a_deployed_dev_environment_and_a_solution_zip()
    {
        const string key = "e2eTradeLicense";
        var json = TestPaths.TradeLicenseRenewal.Replace("\"id\": \"tradeLicenseRenewal\"", $"\"id\": \"{key}\"");
        StringContent Body(string s) => new(s, Encoding.UTF8, "application/json");

        Assert.Equal(HttpStatusCode.OK, (await _http.PutAsync($"/api/services/{key}/versions/1.2.0", Body(json))).StatusCode);

        var issues = await (await _http.PostAsync("/api/definitions/validate", Body(json))).Content.ReadFromJsonAsync<JsonElement>();
        var list = issues.ValueKind == JsonValueKind.Array ? issues : issues.GetProperty("issues");
        Assert.DoesNotContain(list.EnumerateArray(), i => i.GetProperty("severity").GetString() is "error" or "Error");

        var simBody = new JsonObject
        {
            ["definition"] = JsonNode.Parse(json),
            ["input"] = new JsonObject { ["data"] = new JsonObject { ["form"] = new JsonObject { ["renewalPeriodYears"] = 1, ["activity"] = new JsonObject { ["riskLevel"] = "low" } } } },
        };
        var sim = await (await _http.PostAsync("/api/simulations/run", Body(simBody.ToJsonString()))).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("completed", sim.GetProperty("status").GetString());

        var plan = await (await _http.PostAsync($"/api/services/{key}/versions/1.2.0/plan?environment=dev", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, plan.GetProperty("plan").GetProperty("summary").GetProperty("blocking").GetInt32());
        var planned = plan.GetProperty("plan").GetProperty("changes").EnumerateArray()
            .Select(c => c.GetProperty("kind").GetString() + ":" + c.GetProperty("key").GetString()).ToList();
        Assert.Contains($"configRecord:vsd_serviceconfig/{key}@1.2.0/service", planned);
        Assert.Contains("table:vsd_workflowinstance", planned);

        var deploy = await _http.PostAsJsonAsync($"/api/services/{key}/versions/1.2.0/deploy?wait=true",
            new { environment = "dev", planJobId = plan.GetProperty("jobId").GetGuid(), acknowledgeWarnings = true });
        var job = await deploy.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(deploy.IsSuccessStatusCode, job.ToString());
        Assert.Equal("succeeded", job.GetProperty("status").GetString());

        var again = await (await _http.PostAsync($"/api/services/{key}/versions/1.2.0/plan?environment=dev", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(again.GetProperty("plan").GetProperty("summary").GetProperty("hasChanges").GetBoolean());

        var export = await _http.GetAsync($"/api/services/{key}/versions/1.2.0/export?format=solution");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        using var zip = new ZipArchive(await export.Content.ReadAsStreamAsync());
        Assert.NotNull(zip.GetEntry("solution.xml"));
        Assert.NotNull(zip.GetEntry("customizations.xml"));
    }
}
