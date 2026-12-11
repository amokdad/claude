using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Vsd.Dataverse;
using Vsd.Infrastructure.Deployment.Dataverse;

namespace Vsd.Api.Endpoints;

/// <summary>
/// Settings screen: Dataverse environments entered in the UI (URL, tenant, app registration client id + secret).
/// Secrets are encrypted with ASP.NET Core Data Protection and are never returned. Saved environments join
/// the ones from configuration in <see cref="IDataverseEnvironments"/> right away (Data tab, deploy targets).
/// </summary>
public static partial class DataverseSettingsEndpoints
{
    private const string Mask = "••••••••";

    public static IServiceCollection AddDataverseSettings(this IServiceCollection services, IConfiguration config, IHostEnvironment env)
    {
        services.AddDataProtection().SetApplicationName("VisualServiceDesigner");
        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        var path = config["Dataverse:SettingsFile"];
        path = string.IsNullOrWhiteSpace(path)
            ? Path.Combine(env.ContentRootPath, "App_Data", "dataverse-environments.json")
            : Path.GetFullPath(path, env.ContentRootPath);
        services.AddSingleton<IDataverseSettingsStore>(sp => new FileDataverseSettingsStore(path, sp.GetRequiredService<ISecretProtector>()));
        return services;
    }

    public static IEndpointRouteBuilder MapDataverseSettingsEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/settings/dataverse").WithTags("Settings");

        g.MapGet("/environments", (IDataverseSettingsStore store, DataverseEnvironments envs) => Results.Ok(ListAll(store, envs)));

        g.MapPost("/environments", (EnvironmentInput body, IDataverseSettingsStore store, DataverseEnvironments envs) =>
        {
            var name = body.Name?.Trim() ?? "";
            if (Validate(body, name, requireSecret: true) is { } bad) return bad;
            if (envs.IsConfigName(name) || store.Get(name) is not null)
                return Results.Problem($"An environment named '{name}' already exists.", statusCode: 409);
            store.Upsert(ToSaved(name, body, store.ProtectSecret(body.ClientSecret!.Trim())));
            return Results.Created($"/api/settings/dataverse/environments/{name}", View(name, store, envs));
        });

        g.MapPut("/environments/{name}", (string name, EnvironmentInput body, IDataverseSettingsStore store, DataverseEnvironments envs) =>
        {
            var existing = store.Get(name);
            if (existing is null)
                return envs.IsConfigName(name)
                    ? Results.Problem($"'{name}' comes from configuration (appsettings, user-secrets or environment variables) and cannot be edited here.", statusCode: 409)
                    : Results.NotFound();
            if (Validate(body, name, requireSecret: false) is { } bad) return bad;
            // Blank secret keeps the saved one.
            var secret = string.IsNullOrWhiteSpace(body.ClientSecret) ? existing.ProtectedClientSecret : store.ProtectSecret(body.ClientSecret.Trim());
            store.Upsert(ToSaved(existing.Name, body, secret) with { PowerPagesSiteId = existing.PowerPagesSiteId, PowerPagesSiteName = existing.PowerPagesSiteName });
            return Results.Ok(View(existing.Name, store, envs));
        });

        g.MapDelete("/environments/{name}", (string name, IDataverseSettingsStore store, DataverseEnvironments envs) =>
            envs.IsConfigName(name) ? Results.Problem($"'{name}' comes from configuration and cannot be deleted here.", statusCode: 409)
            : store.Delete(name) ? Results.NoContent()
            : Results.NotFound());

        // Power Pages sites of an environment, and the one Deploy pushes portal content to.
        g.MapGet("/environments/{name}/sites", async (string name, DataverseEnvironments envs, PowerPagesSites sites, CancellationToken ct) =>
        {
            if (envs.GetOptions(name) is not { IsConfigured: true, IsSample: false })
                return Results.Problem($"Environment '{name}' is not a configured Dataverse environment.", statusCode: 404);
            try { return Results.Ok(await sites.ListAsync(name, ct)); }
            catch (Exception ex) when (ex is not OperationCanceledException) { return Results.Problem(ex.Message, statusCode: 502); }
        });

        g.MapPut("/environments/{name}/site", (string name, SiteInput body, IDataverseSettingsStore store, DataverseEnvironments envs) =>
        {
            if (envs.IsConfigName(name))
            {
                // Configured environments stay read-only; only the site choice is saved here, on top of configuration.
                if (envs.GetOptions(name) is not { IsConfigured: true, IsSample: false })
                    return Results.Problem($"'{name}' has no Power Pages sites to choose from.", statusCode: 409);
                if (body.SiteId is null) store.Delete(name);
                else store.Upsert(new SavedDataverseEnvironment
                {
                    Name = name, Url = "", ClientId = "",
                    PowerPagesSiteId = body.SiteId, PowerPagesSiteName = Blank(body.SiteName), UpdatedAt = DateTimeOffset.UtcNow,
                });
                return Results.Ok(View(name, store, envs));
            }
            var existing = store.Get(name);
            if (existing is null) return Results.NotFound();
            store.Upsert(existing with
            {
                PowerPagesSiteId = body.SiteId,
                PowerPagesSiteName = body.SiteId is null ? null : Blank(body.SiteName),
                UpdatedAt = DateTimeOffset.UtcNow,
            });
            return Results.Ok(View(existing.Name, store, envs));
        });

        // Read-only sample of a site's components: name, type and content JSON (diagnostics / format checks).
        g.MapGet("/environments/{name}/sites/{siteId:guid}/components", async (string name, Guid siteId, int? type, string? search, int? top, DataverseEnvironments envs, PowerPagesSites sites, CancellationToken ct) =>
        {
            if (envs.GetOptions(name) is not { IsConfigured: true, IsSample: false })
                return Results.Problem($"Environment '{name}' is not a configured Dataverse environment.", statusCode: 404);
            try { return Results.Ok(await sites.ComponentsAsync(name, siteId, type, search, top ?? 20, ct)); }
            catch (Exception ex) when (ex is not OperationCanceledException) { return Results.Problem(ex.Message, statusCode: 502); }
        });

        // Body: the form values. With a name and a blank secret, the saved (or configured) secret is used.
        g.MapPost("/test", async (TestInput body, IDataverseSettingsStore store, DataverseEnvironments envs, CancellationToken ct) =>
        {
            DataverseEnvironmentOptions options;
            var saved = string.IsNullOrWhiteSpace(body.Name) ? null : envs.GetOptions(body.Name);
            if (string.IsNullOrWhiteSpace(body.Url) && saved is not null)
            {
                options = saved; // test an existing environment as saved
            }
            else
            {
                options = new DataverseEnvironmentOptions
                {
                    Url = body.Url?.Trim().TrimEnd('/'),
                    TenantId = Blank(body.TenantId),
                    ClientId = Blank(body.ClientId),
                    ClientSecret = Blank(body.ClientSecret) ?? saved?.ClientSecret,
                };
            }
            if (options.IsSample) return Results.Ok(new TestResult(true, "Sample environment (offline).", null, null, null));
            if (!options.IsConfigured)
                return Results.Ok(new TestResult(false, "Enter the environment URL, client ID and client secret.", null, null, null));

            using var connector = new DataverseConnector(options.BuildConnectionString());
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(60));
                var who = await connector.WhoAmIAsync(cts.Token);
                return Results.Ok(new TestResult(true, "Connected.", who.UserId, who.OrganizationId, who.BusinessUnitId));
            }
            catch (Exception ex)
            {
                return Results.Ok(new TestResult(false, Scrub(ex.Message, options.ClientSecret), null, null, null));
            }
        });

        return app;
    }

    public sealed record EnvironmentInput(string? Name, string? DisplayName, string? Stage, string? Url, string? TenantId, string? ClientId, string? ClientSecret);

    public sealed record SiteInput(Guid? SiteId, string? SiteName);

    public sealed record TestInput(string? Name, string? Url, string? TenantId, string? ClientId, string? ClientSecret);

    public sealed record TestResult(bool Ok, string Message, Guid? UserId, Guid? OrganizationId, Guid? BusinessUnitId);

    /// <summary>What the Settings screen sees. The secret is reported only as present (masked) or missing.</summary>
    public sealed record EnvironmentView(
        string Name, string DisplayName, string? Stage, string? Url, string? TenantId, string? ClientId,
        bool HasSecret, string? ClientSecretMask, string Source, bool Editable, bool IsConfigured, bool IsDefault, DateTimeOffset? UpdatedAt,
        Guid? PowerPagesSiteId = null, string? PowerPagesSiteName = null);

    private static List<EnvironmentView> ListAll(IDataverseSettingsStore store, DataverseEnvironments envs) =>
        envs.List().Select(e => View(e.Name, store, envs)!).ToList();

    private static EnvironmentView? View(string name, IDataverseSettingsStore store, DataverseEnvironments envs)
    {
        var info = envs.List().FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
        if (info is null) return null;
        var opts = envs.GetOptions(info.Name);
        var saved = info.Source == DataverseEnvironments.SettingsSource ? store.Get(info.Name) : null;
        var hasSecret = !string.IsNullOrWhiteSpace(opts?.ClientSecret) || !string.IsNullOrWhiteSpace(opts?.ConnectionString) || !string.IsNullOrWhiteSpace(opts?.CertificateThumbprint);
        return new EnvironmentView(
            info.Name, info.DisplayName, info.Stage, info.Url, opts?.TenantId, opts?.ClientId,
            hasSecret, hasSecret && info.Kind != DataverseEnvironmentOptions.SampleKind ? Mask : null,
            info.Source, saved is not null, info.IsConfigured, info.IsDefault, saved?.UpdatedAt,
            opts?.PowerPagesSiteId, opts?.PowerPagesSiteName);
    }

    private static SavedDataverseEnvironment ToSaved(string name, EnvironmentInput body, string? protectedSecret) => new()
    {
        Name = name,
        DisplayName = Blank(body.DisplayName),
        Stage = Blank(body.Stage),
        Url = body.Url!.Trim().TrimEnd('/'),
        TenantId = Blank(body.TenantId),
        ClientId = body.ClientId!.Trim(),
        ProtectedClientSecret = protectedSecret,
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    private static IResult? Validate(EnvironmentInput body, string name, bool requireSecret)
    {
        var errors = new Dictionary<string, string[]>();
        if (!NamePattern().IsMatch(name))
            errors["name"] = ["Use 1-40 letters, digits or dashes, starting with a letter or digit."];
        if (!Uri.TryCreate(body.Url?.Trim(), UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
            errors["url"] = ["Enter the environment URL, e.g. https://yourorg.crm.dynamics.com"];
        if (!string.IsNullOrWhiteSpace(body.TenantId) && !IsTenant(body.TenantId.Trim()))
            errors["tenantId"] = ["Enter the tenant ID (a GUID) or domain, e.g. contoso.onmicrosoft.com"];
        if (!Guid.TryParse(body.ClientId?.Trim(), out _))
            errors["clientId"] = ["Enter the application (client) ID, a GUID."];
        if (requireSecret && string.IsNullOrWhiteSpace(body.ClientSecret))
            errors["clientSecret"] = ["Enter the client secret."];
        return errors.Count == 0 ? null : Results.ValidationProblem(errors);
    }

    private static bool IsTenant(string v) => Guid.TryParse(v, out _) || DomainPattern().IsMatch(v);

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private static string Scrub(string message, string? secret) =>
        string.IsNullOrEmpty(secret) ? message : message.Replace(secret, Mask, StringComparison.Ordinal);

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9-]{0,39}$")]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"^[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$")]
    private static partial Regex DomainPattern();
}

/// <summary>Data Protection keys live in the user profile (DPAPI-encrypted on Windows), outside the repo.</summary>
public sealed class DataProtectionSecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector("Vsd.Dataverse.ClientSecret.v1");

    public string Protect(string plaintext) => _protector.Protect(plaintext);

    public string Unprotect(string protectedValue) => _protector.Unprotect(protectedValue);
}
