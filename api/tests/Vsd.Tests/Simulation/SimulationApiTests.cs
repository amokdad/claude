using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vsd.Tests.Simulation;

public class SimulationApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _http = factory.CreateClient();

    [Fact]
    public async Task Run_returns_a_trace_for_the_sample()
    {
        var body = new JsonObject
        {
            ["definition"] = JsonNode.Parse(TestPaths.TradeLicenseRenewal),
            ["input"] = new JsonObject
            {
                ["startAt"] = "2026-12-07T09:00:00+04:00",
                ["data"] = new JsonObject { ["form"] = new JsonObject { ["renewalPeriodYears"] = 3 }, ["applicant.account.region"] = "North" },
                ["outcomes"] = new JsonObject { ["review"] = new JsonArray("returnForInfo", "recommend") },
            },
        };
        var res = await _http.PostAsync("/api/simulations/run", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("completed", json.GetProperty("status").GetString());
        var steps = json.GetProperty("path").GetProperty("stepIds").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("info", steps);
        Assert.Contains("split", steps);  // North + 3 years → inspection
        var first = json.GetProperty("trace")[0];
        Assert.Equal("submit", first.GetProperty("stepId").GetString());
        Assert.Equal("Submit application", first.GetProperty("stepName").GetProperty("en").GetString());
        Assert.Equal("case.started", first.GetProperty("reasons")[0].GetProperty("code").GetString());
    }

    [Fact]
    public async Task Run_rejects_a_body_without_definition()
    {
        var res = await _http.PostAsync("/api/simulations/run", new StringContent("{\"input\":{}}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }
}
