using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Vsd.Tests;

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _db = Path.Combine(Path.GetTempPath(), $"vsd-test-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("ConnectionStrings:Vsd", $"Data Source={_db}");
        builder.UseSetting("Database:SeedSamples", "true");
        builder.UseSetting("Dataverse:SettingsFile", Path.Combine(Path.GetTempPath(), $"vsd-test-{Guid.NewGuid():N}-dataverse.json"));
    }
}

public class ApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _http = factory.CreateClient();

    [Fact]
    public async Task Health_is_ok()
    {
        var res = await _http.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task Seeded_sample_is_listed_and_readable()
    {
        var list = await _http.GetFromJsonAsync<JsonElement>("/api/services");
        Assert.Contains(list.EnumerateArray(), s => s.GetProperty("key").GetString() == "tradeLicenseRenewal");

        var def = await _http.GetFromJsonAsync<JsonElement>("/api/services/tradeLicenseRenewal");
        Assert.Equal("TL-REN", def.GetProperty("metadata").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Validate_and_compile_endpoints_work()
    {
        var body = new StringContent(TestPaths.TradeLicenseRenewal, Encoding.UTF8, "application/json");
        var v = await _http.PostAsync("/api/definitions/validate", body);
        Assert.Equal(HttpStatusCode.OK, v.StatusCode);
        Assert.True((await v.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("valid").GetBoolean());

        var c = await _http.PostAsync("/api/definitions/compile", new StringContent(TestPaths.TradeLicenseRenewal, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, c.StatusCode);
    }

    [Fact]
    public async Task Put_new_version_then_read_it_back()
    {
        var json = TestPaths.TradeLicenseRenewal.Replace("\"version\": \"1.2.0\"", "\"version\": \"1.3.0\"");
        var res = await _http.PutAsync("/api/services/tradeLicenseRenewal/versions/1.3.0", new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var back = await _http.GetAsync("/api/services/tradeLicenseRenewal/versions/1.3.0");
        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
    }

    [Fact]
    public async Task Dataverse_reports_not_configured()
    {
        var s = await _http.GetFromJsonAsync<JsonElement>("/api/dataverse/status");
        Assert.False(s.GetProperty("configured").GetBoolean());
    }
}
