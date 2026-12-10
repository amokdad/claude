using Microsoft.Extensions.DependencyInjection;
using Vsd.Compiler.Generators.Dataverse;
using Vsd.Compiler.Generators.PowerPages;

namespace Vsd.Compiler;

public static class DependencyInjection
{
    public static IServiceCollection AddVsdCompiler(this IServiceCollection services)
    {
        services.AddSingleton<IArtifactGenerator, DataverseGenerator>();
        services.AddSingleton<IArtifactGenerator, PowerPagesGenerator>();
        services.AddSingleton<ServiceCompiler>();
        return services;
    }
}
