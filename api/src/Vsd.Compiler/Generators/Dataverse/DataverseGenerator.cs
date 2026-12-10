using Vsd.Domain.Definition;

namespace Vsd.Compiler.Generators.Dataverse;

/// <summary>
/// STUB (owned by the Compiler/Dataverse workstream). Emits a deployment plan for the Dataverse side:
/// owned tables/columns/choices, security roles, teams/BUs and the runtime config rows the plugins read.
/// Next step: turn this plan into solution XML (customizations.xml) or Web API metadata calls.
/// </summary>
public sealed class DataverseGenerator : IArtifactGenerator
{
    public string Target => "dataverse";

    public IEnumerable<GeneratedArtifact> Generate(ServiceDefinition def)
    {
        var prefix = def.Data?.PublisherPrefix ?? "vsd";
        var key = def.Metadata.Id;

        var schemaPlan = new
        {
            solution = def.Data?.SolutionName ?? key,
            publisherPrefix = prefix,
            choices = (def.Data?.Choices ?? []).Where(c => c.Mode != BindingMode.Bound).Select(c => new
            {
                c.Name,
                c.IsGlobal,
                options = (c.Options ?? []).Select(o => new { o.Value, en = o.Label.En, ar = o.Label.Ar }),
            }),
            tables = (def.Data?.Tables ?? []).Select(t => new
            {
                t.LogicalName,
                action = t.Mode == BindingMode.Owned ? "create" : "extend",
                displayName = new { en = t.DisplayName.En, ar = t.DisplayName.Ar },
                newColumns = (t.Columns ?? []).Where(c => c.Mode != BindingMode.Bound).Select(c => new
                {
                    c.LogicalName,
                    type = c.Type.ToString(),
                    c.MaxLength,
                    c.ChoiceSetRef,
                    c.LookupTable,
                    c.AutoNumberFormat,
                }),
            }),
        };

        var securityPlan = new
        {
            businessUnits = (def.Org?.BusinessUnits ?? []).Select(b => new { b.Id, b.Name, b.ParentId, action = b.Mode == BindingMode.Owned ? "create" : "map" }),
            teams = (def.Org?.Teams ?? []).Select(t => new { t.Id, t.Name, type = t.Type.ToString(), t.BusinessUnitId, t.HasQueue, action = t.Mode == BindingMode.Owned ? "create" : "map" }),
            securityRoles = (def.Org?.Roles ?? []).Where(r => r.Audience != RoleAudience.External)
                .SelectMany(r => r.DataverseSecurityRoles ?? []).Distinct().Order(),
        };

        // Runtime config: what the workflow plugins read at execution time.
        var runtimeConfig = new
        {
            service = key,
            version = def.Versioning.Version,
            startStepId = def.Journey.StartStepId,
            steps = (def.Journey.Steps ?? []).Select(s => new
            {
                s.Id,
                type = s.Type.ToString(),
                channel = s.Channel?.ToString(),
                s.FormId,
                s.AssignmentStrategyId,
                s.ApprovalPolicyId,
                s.SlaPolicyId,
                outcomes = (s.Outcomes ?? []).Select(o => o.Id),
            }),
            transitionCount = def.Journey.Transitions?.Count ?? 0,
        };

        yield return new GeneratedArtifact("dataverse", $"dataverse/{key}/schema-plan.json", GeneratorJson.Write(schemaPlan));
        yield return new GeneratedArtifact("dataverse", $"dataverse/{key}/security-plan.json", GeneratorJson.Write(securityPlan));
        yield return new GeneratedArtifact("dataverse", $"dataverse/{key}/runtime-config.json", GeneratorJson.Write(runtimeConfig));
        // The full definition is stored as a config row the runtime can load as-is.
        yield return new GeneratedArtifact("dataverse", $"dataverse/{key}/definition.json", DefinitionJson.Write(def));
    }
}
