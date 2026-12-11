using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Vsd.Ai;

public static class DependencyInjection
{
    /// <summary>
    /// Optional AI assistant. Settings file: <c>AzureOpenAI:SettingsFile</c> or App_Data/ai-settings.json under
    /// <paramref name="contentRoot"/>. Without settings the designer works as before and the AI endpoints answer 409.
    /// </summary>
    public static IServiceCollection AddVsdAi(this IServiceCollection services, IConfiguration config, string contentRoot)
    {
        services.AddDataProtection();
        var path = config["AzureOpenAI:SettingsFile"];
        path = string.IsNullOrWhiteSpace(path)
            ? Path.Combine(contentRoot, "App_Data", "ai-settings.json")
            : Path.GetFullPath(path, contentRoot);
        services.AddSingleton<IAiSettingsStore>(sp => new FileAiSettingsStore(path, sp.GetRequiredService<IDataProtectionProvider>()));
        services.AddSingleton<AiConfiguration>();
        services.AddSingleton(_ => DefinitionSchema.Default);
        services.AddHttpClient<IAiChatClient, AzureOpenAiChatClient>(h => h.Timeout = TimeSpan.FromMinutes(5));
        services.AddScoped<AiAssistant>();
        return services;
    }
}
