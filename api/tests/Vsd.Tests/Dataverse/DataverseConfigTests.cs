using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Vsd.Dataverse;

namespace Vsd.Tests.Dataverse;

public class DataverseConfigTests
{
    private static DataverseOptions Bind(Dictionary<string, string?> values)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var o = new DataverseOptions();
        DependencyInjection.Bind(config.GetSection(DataverseOptions.SectionName), o);
        return o;
    }

    [Theory]
    [InlineData("String", false, false, "string")]
    [InlineData("StringType", false, true, "autoNumber")]
    [InlineData("DateTime", true, false, "date")]
    [InlineData("DateTimeType", false, false, "datetime")]
    [InlineData("MultiSelectPicklistType", false, false, "multiChoice")]
    [InlineData("Status", false, false, "choice")]
    [InlineData("Customer", false, false, "lookup")]
    [InlineData("FileType", false, false, "file")]
    [InlineData("Uniqueidentifier", false, false, null)]
    public void Dataverse_types_map_to_definition_column_types(string dv, bool dateOnly, bool auto, string? expected) =>
        Assert.Equal(expected, ColumnTypes.FromDataverse(dv, dateOnly, auto));

    [Fact]
    public void Environments_bind_and_build_a_client_secret_connection_string()
    {
        var o = Bind(new()
        {
            ["Dataverse:DefaultEnvironment"] = "dev",
            ["Dataverse:Environments:dev:Url"] = "https://contoso-dev.crm4.dynamics.com",
            ["Dataverse:Environments:dev:TenantId"] = "tenant",
            ["Dataverse:Environments:dev:ClientId"] = "app",
            ["Dataverse:Environments:dev:ClientSecret"] = "s3cret",
            ["Dataverse:Environments:test:Url"] = "https://contoso-test.crm4.dynamics.com",
        });

        Assert.True(o.IsConfigured);
        Assert.True(o.Environments["dev"].IsConfigured);
        Assert.False(o.Environments["test"].IsConfigured);
        Assert.Equal("AuthType=ClientSecret;Url=https://contoso-dev.crm4.dynamics.com;ClientId=app;ClientSecret=s3cret;TenantId=tenant;",
            o.Environments["dev"].BuildConnectionString());
    }

    [Fact]
    public void Environment_list_never_exposes_secrets_and_includes_the_sample()
    {
        var o = Bind(new()
        {
            ["Dataverse:Environments:dev:Url"] = "https://contoso-dev.crm4.dynamics.com",
            ["Dataverse:Environments:dev:ClientId"] = "app",
            ["Dataverse:Environments:dev:ClientSecret"] = "s3cret",
        });
        var envs = new DataverseEnvironments(Options.Create(o));

        var list = envs.List();
        Assert.Equal("dev", envs.DefaultName);
        Assert.Contains(list, e => e.Name == DataverseEnvironments.SampleName && e.Kind == "sample");
        Assert.DoesNotContain("s3cret", System.Text.Json.JsonSerializer.Serialize(list));
        Assert.IsType<SampleDataverseConnector>(envs.Get("sample"));
        Assert.Null(envs.Get("nope"));
    }

    [Fact]
    public void Legacy_connection_string_becomes_the_default_environment()
    {
        var envs = new DataverseEnvironments(Options.Create(Bind(new()
        {
            ["Dataverse:ConnectionString"] = "AuthType=ClientSecret;Url=https://legacy.crm.dynamics.com;ClientId=a;ClientSecret=b",
            ["Dataverse:EnableSampleEnvironment"] = "false",
        })));

        var only = Assert.Single(envs.List());
        Assert.Equal(DataverseEnvironments.LegacyName, only.Name);
        Assert.Equal("https://legacy.crm.dynamics.com", only.Url);
        Assert.True(only.IsDefault);
    }

    [Fact]
    public void Without_configuration_the_sample_is_the_default()
    {
        var envs = new DataverseEnvironments(Options.Create(new DataverseOptions()));
        Assert.Equal(DataverseEnvironments.SampleName, envs.DefaultName);
    }
}
