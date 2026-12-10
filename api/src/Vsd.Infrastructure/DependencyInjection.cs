using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Vsd.Compiler.Deployment;
using Vsd.Domain.Services;
using Vsd.Infrastructure.Audit;
using Vsd.Infrastructure.Deployment;
using Vsd.Infrastructure.Deployment.Dataverse;
using Vsd.Infrastructure.Persistence;
using Vsd.Infrastructure.Versioning;

namespace Vsd.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers persistence plus the services built on it (versions, audit trail, deployments). Provider is config-driven:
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
        services.AddScoped<AuditLog>();
        services.AddScoped<VersionService>();
        services.AddScoped<DeploymentService>();
        services.AddScoped<SimulatedDeploymentTarget>();
        services.AddScoped<IDeploymentTarget>(sp => sp.GetRequiredService<SimulatedDeploymentTarget>());
        services.AddSingleton<IDataverseRequestExecutorFactory, ServiceClientExecutorFactory>();
        services.AddSingleton<PowerPagesSites>();
        services.AddScoped<IDeploymentTarget>(sp => new DataverseDeploymentTarget(
            sp.GetRequiredService<Vsd.Dataverse.IDataverseEnvironments>(), sp.GetRequiredService<IDataverseRequestExecutorFactory>()));
        services.AddSingleton<DeploymentQueue>();
        return services;
    }
}
