using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Vsd.Dataverse;

public static class DependencyInjection
{
    public static IServiceCollection AddVsdDataverse(this IServiceCollection services, IConfiguration config)
    {
        var section = config.GetSection(DataverseOptions.SectionName);
        services.Configure<DataverseOptions>(o => Bind(section, o));
        services.AddSingleton(sp => new DataverseEnvironments(
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<DataverseOptions>>(), sp.GetService<IDataverseSettingsStore>()));
        services.AddSingleton<IDataverseEnvironments>(sp => sp.GetRequiredService<DataverseEnvironments>());
        services.AddSingleton<ICatalogStore, InMemoryCatalogStore>();

        // Back-compat: the plain IDataverseConnector is the default *real* environment (never the sample),
        // so "configured" keeps meaning "a real Dataverse is reachable". Resolved on every call, so
        // environments saved from the Settings screen are picked up without a restart.
        services.AddSingleton<IDataverseConnector>(sp => new DefaultEnvironmentConnector(sp.GetRequiredService<IDataverseEnvironments>()));
        return services;
    }

    /// <summary>Manual binding (no Configuration.Binder dependency). Works with any provider, including Key Vault.</summary>
    internal static void Bind(IConfiguration section, DataverseOptions o)
    {
        o.ConnectionString = section["ConnectionString"];
        o.PublisherPrefix = section["PublisherPrefix"] ?? o.PublisherPrefix;
        o.DefaultEnvironment = section["DefaultEnvironment"];
        if (bool.TryParse(section["EnableSampleEnvironment"], out var sample)) o.EnableSampleEnvironment = sample;
        foreach (var env in section.GetSection("Environments").GetChildren())
        {
            o.Environments[env.Key] = new DataverseEnvironmentOptions
            {
                DisplayName = env["DisplayName"],
                Kind = env["Kind"] ?? "dataverse",
                Stage = env["Stage"],
                Url = env["Url"],
                TenantId = env["TenantId"],
                ClientId = env["ClientId"],
                ClientSecret = env["ClientSecret"],
                CertificateThumbprint = env["CertificateThumbprint"],
                ConnectionString = env["ConnectionString"],
                PowerPagesSiteId = Guid.TryParse(env["PowerPagesSiteId"], out var site) ? site : null,
                PowerPagesSiteName = env["PowerPagesSiteName"],
            };
        }
    }
}
