using System.Text.Json.Nodes;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;

namespace Vsd.Infrastructure.Deployment.Dataverse;

public sealed record PowerPagesSiteInfo(Guid Id, string Name, string Model);

/// <summary>Reads Power Pages sites (enhanced data model: powerpagesite / powerpagecomponent) of an environment.</summary>
public sealed class PowerPagesSites(IDataverseRequestExecutorFactory executors)
{
    public async Task<IReadOnlyList<PowerPagesSiteInfo>> ListAsync(string environment, CancellationToken ct)
    {
        var exec = executors.For(environment) ?? throw new InvalidOperationException($"Environment '{environment}' has no credentials.");
        var sites = new List<PowerPagesSiteInfo>();
        try
        {
            var q = new QueryExpression("powerpagesite") { ColumnSet = new ColumnSet("name"), TopCount = 200 };
            var res = (RetrieveMultipleResponse)await exec.ExecuteAsync(new RetrieveMultipleRequest { Query = q }, ct);
            sites.AddRange(res.EntityCollection.Entities.Select(e => new PowerPagesSiteInfo(e.Id, e.GetAttributeValue<string>("name") ?? e.Id.ToString(), "enhanced")));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // No enhanced data model in this environment; fall through to the standard model.
        }
        try
        {
            var q = new QueryExpression("adx_website") { ColumnSet = new ColumnSet("adx_name"), TopCount = 200 };
            var res = (RetrieveMultipleResponse)await exec.ExecuteAsync(new RetrieveMultipleRequest { Query = q }, ct);
            sites.AddRange(res.EntityCollection.Entities.Select(e => new PowerPagesSiteInfo(e.Id, e.GetAttributeValue<string>("adx_name") ?? e.Id.ToString(), "standard")));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Standard data model not installed.
        }
        return sites.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Read-only sample of a site's components (name, type, content JSON), for diagnostics and format checks.</summary>
    public async Task<IReadOnlyList<JsonObject>> ComponentsAsync(string environment, Guid site, int? type, string? name, int top, CancellationToken ct)
    {
        var exec = executors.For(environment) ?? throw new InvalidOperationException($"Environment '{environment}' has no credentials.");
        var q = new QueryExpression("powerpagecomponent")
        {
            ColumnSet = new ColumnSet("name", "powerpagecomponenttype", "content", "powerpagesitelanguageid", "statecode"),
            TopCount = Math.Clamp(top, 1, 200),
        };
        q.Criteria.AddCondition("powerpagesiteid", ConditionOperator.Equal, site);
        if (type is { } t) q.Criteria.AddCondition("powerpagecomponenttype", ConditionOperator.Equal, t);
        if (!string.IsNullOrWhiteSpace(name)) q.Criteria.AddCondition("name", ConditionOperator.Like, $"%{name}%");
        var res = (RetrieveMultipleResponse)await exec.ExecuteAsync(new RetrieveMultipleRequest { Query = q }, ct);
        return res.EntityCollection.Entities.Select(e =>
        {
            JsonNode? content = null;
            var raw = e.GetAttributeValue<string>("content");
            try { content = raw is null ? null : JsonNode.Parse(raw); } catch (Exception) { content = raw; }
            return new JsonObject
            {
                ["id"] = e.Id.ToString(),
                ["name"] = e.GetAttributeValue<string>("name"),
                ["type"] = e.GetAttributeValue<OptionSetValue>("powerpagecomponenttype")?.Value,
                ["language"] = e.GetAttributeValue<EntityReference>("powerpagesitelanguageid")?.Id.ToString(),
                ["content"] = content,
            };
        }).ToList();
    }
}
