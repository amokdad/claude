using Microsoft.Extensions.DependencyInjection;
using Vsd.Compiler.Generators.Alm;
using Vsd.Compiler.Generators.Dataverse;
using Vsd.Compiler.Generators.ModelDriven;
using Vsd.Compiler.Generators.PowerPages;
using Vsd.Compiler.Generators.Runtime;

namespace Vsd.Compiler;

public static class DependencyInjection
{
    public static IServiceCollection AddVsdCompiler(this IServiceCollection services)
    {
        foreach (var g in AllGenerators()) services.AddSingleton(g);
        services.AddSingleton<ServiceCompiler>();
        return services;
    }

    /// <summary>Every generator in deploy order: schema first, then apps and portal, then settings and runtime rows.</summary>
    public static IReadOnlyList<IArtifactGenerator> AllGenerators() =>
    [
        new DataverseGenerator(),
        new ModelDrivenAppGenerator(),
        new PowerPagesGenerator(),
        new AlmGenerator(),
        new RuntimeConfigGenerator(),
    ];
}
