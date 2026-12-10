using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Vsd.Domain.Services;
using Vsd.Infrastructure.Persistence;

namespace Vsd.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers persistence. Provider is config-driven:
    ///   "Database:Provider": "Sqlite" (default) | "SqlServer"
    ///   "ConnectionStrings:Vsd": provider connection string
    /// Switching to SQL Server later is a config change only.
    /// </summary>
    public static IServiceCollection AddVsdPersistence(this IServiceCollection services, IConfiguration config)
    {
        var provider = config["Database:Provider"] ?? "Sqlite";
        var cs = config.GetConnectionString("Vsd") ?? "Data Source=vsd.db";

        services.AddDbContext<VsdDbContext>(o =>
        {
            switch (provider.Trim().ToLowerInvariant())
            {
                case "sqlite":
                    o.UseSqlite(cs);
                    break;
                case "sqlserver":
                    o.UseSqlServer(cs);
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported Database:Provider '{provider}'. Use Sqlite or SqlServer.");
            }
        });
        services.AddScoped<IServiceRepository, ServiceRepository>();
        return services;
    }
}
