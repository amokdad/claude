using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Vsd.Tests.Dataverse;

public class DataverseEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _http = factory.CreateClient();

    [Fact]
    public async Task Status_lists_the_sample_environment_but_stays_not_configured()
    {
        var s = await _http.GetFromJsonAsync<JsonElement>("/api/dataverse/status");
        Assert.False(s.GetProperty("configured").GetBoolean());
        Assert.Equal("sample", s.GetProperty("defaultEnvironment").GetString());
        Assert.Contains(s.GetProperty("environments").EnumerateArray(), e => e.GetProperty("name").GetString() == "sample");
    }

    [Fact]
    public async Task Sync_then_read_the_catalog()
    {
        var sync = await _http.PostAsync("/api/dataverse/environments/sample/sync", JsonContent.Create(new { }));
        Assert.Equal(HttpStatusCode.OK, sync.StatusCode);
        var summary = await sync.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(summary.GetProperty("tables").GetInt32() > 5);

        var catalog = await _http.GetFromJsonAsync<JsonElement>("/api/dataverse/environments/sample/catalog");
        var license = catalog.GetProperty("tables").EnumerateArray().Single(t => t.GetProperty("logicalName").GetString() == "vsd_tradelicense");
        Assert.Equal("الرخصة التجارية", license.GetProperty("displayName").GetProperty("ar").GetString());
        Assert.Contains(license.GetProperty("forms").EnumerateArray(), f => f.GetProperty("type").GetString() == "main");

        var table = await _http.GetFromJsonAsync<JsonElement>("/api/dataverse/environments/sample/catalog/tables/account");
        Assert.Equal("account", table.GetProperty("logicalName").GetString());
    }

    [Fact]
    public async Task Org_directory_includes_workload_and_web_roles()
    {
        var org = await _http.GetFromJsonAsync<JsonElement>("/api/dataverse/environments/sample/org");
        var layla = org.GetProperty("users").EnumerateArray().Single(u => u.GetProperty("name").GetString() == "Layla Nasser");
        Assert.Equal(6, layla.GetProperty("openItems").GetInt32());
        Assert.NotEmpty(org.GetProperty("webRoles").EnumerateArray());
    }

    [Fact]
    public async Task Drift_for_the_sample_finds_the_expiry_date_change()
    {
        var res = await _http.PostAsync("/api/dataverse/environments/sample/drift",
            new StringContent(TestPaths.TradeLicenseRenewal, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var report = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, report.GetProperty("errors").GetInt32());
        Assert.Contains(report.GetProperty("items").EnumerateArray(), i => i.GetProperty("target").GetString() == "vsd_tradelicense.vsd_expirydate");
    }

    [Fact]
    public async Task Unknown_environment_is_404_and_bad_definition_is_400()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/dataverse/environments/nope/org")).StatusCode);
        var bad = await _http.PostAsync("/api/dataverse/environments/sample/drift", new StringContent("{", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }
}
