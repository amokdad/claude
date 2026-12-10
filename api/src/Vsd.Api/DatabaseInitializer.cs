using Microsoft.EntityFrameworkCore;
using Vsd.Domain.Definition;
using Vsd.Domain.Services;
using Vsd.Infrastructure.Persistence;

namespace Vsd.Api;

internal static class DatabaseInitializer
{
    /// <summary>
    /// Creates the database (EnsureCreated for now; switch to EF migrations per provider before first real deployment)
    /// and seeds the sample definitions from /samples when the catalog is empty and Database:SeedSamples is true.
    /// </summary>
    public static async Task InitializeAsync(IServiceProvider services, IConfiguration config)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VsdDbContext>();
        await db.Database.EnsureCreatedAsync();

        if (!config.GetValue("Database:SeedSamples", true) || await db.Services.AnyAsync()) return;

        var repo = scope.ServiceProvider.GetRequiredService<IServiceRepository>();
        var dir = Path.Combine(AppContext.BaseDirectory, "Samples");
        if (!Directory.Exists(dir)) return;

        foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
        {
            var json = await File.ReadAllTextAsync(file);
            var def = DefinitionJson.Parse(json);
            await repo.SaveVersionAsync(ServiceMapping.ToRecord(def), def.Versioning.Version, json);
        }
    }
}
