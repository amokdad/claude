using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Vsd.Dataverse;

public static class DependencyInjection
{
    public static IServiceCollection AddVsdDataverse(this IServiceCollection services, IConfiguration config)
    {
        var section = config.GetSection(DataverseOptions.SectionName);
        services.Configure<DataverseOptions>(o =>
        {
            o.ConnectionString = section["ConnectionString"];
            o.PublisherPrefix = section["PublisherPrefix"] ?? o.PublisherPrefix;
        });
        services.AddSingleton<IDataverseConnector, DataverseConnector>();
        return services;
    }
}
