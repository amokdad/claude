using System.Text.Json.Nodes;
using Vsd.Compiler.Components;
using Vsd.Compiler.Generators.Dataverse;
using Vsd.Domain.Definition;

namespace Vsd.Compiler.Generators.Runtime;

/// <summary>
/// Config rows the workflow plug-ins read at run time. Every row is keyed by service@version, so publishing a
/// new version adds rows and never changes the rows in-flight cases use (they are retained by the planner).
/// Tables: {prefix}_serviceconfig (one per version), {prefix}_stepconfig, {prefix}_transitionconfig,
/// {prefix}_ruleconfig (assignment, approval, SLA, action, fee, variable, form definitions as JSON).
/// </summary>
public sealed class RuntimeConfigGenerator : ComponentGenerator
{
    public override string Target => "runtime";

    private static readonly (string Section, string Type)[] RuleSections =
    [
        ("assignmentStrategies", "assignment"),
        ("approvalPolicies", "approval"),
        ("actions", "action"),
        ("fees", "fee"),
        ("variables", "variable"),
        ("forms", "form"),
        ("subProcesses", "subProcess"),
    ];

    protected override void Build(GeneratorContext ctx)
    {
        var def = ctx.Definition;
        var ix = new ServiceIndex(def);
        var p = ctx.Prefix;
        var root = ctx.DefinitionNode;
        var sv = $"{ctx.ServiceKey}@{ctx.Version}";

        // Platform tables are created by the runtime solution; plans only check they exist.
        foreach (var t in DataverseGenerator.RuntimeConfigTables)
            ctx.Add("configTable", $"{p}_{t}", $"{p}_{t}", new { logicalName = $"{p}_{t}", bound = true });

        string Table(string t) => $"{p}_{t}";
        void Row(string table, string id, string display, JsonObject fields)
        {
            fields["serviceKey"] = ctx.ServiceKey;
            fields["serviceVersion"] = ctx.Version;
            fields["retainOnRemoval"] = true;
            ctx.Add("configRecord", $"{table}/{sv}/{id}", display, fields, $"configTable:{table}");
        }

        var definitionJson = DefinitionJson.Write(def);
        Row(Table("serviceconfig"), "service", $"{def.Metadata.Name.En} {ctx.Version}", new JsonObject
        {
            ["status"] = def.Versioning.Status.ToString(),
            ["inFlightPolicy"] = (def.Versioning.InFlightPolicy ?? InFlightPolicy.FinishOnOriginal).ToString(),
            ["basedOnVersion"] = def.Versioning.BasedOnVersion,
            ["stepMapping"] = root["versioning"]?["stepMapping"]?.DeepClone(),
            ["startStepId"] = def.Journey.StartStepId,
            ["caseTable"] = ix.CaseTableName,
            ["caseVersionColumn"] = ix.CaseVersionColumn,
            ["caseStepColumn"] = ix.CaseStepColumn,
            ["caseStatusColumn"] = ix.CaseStatusColumn,
            ["definitionHash"] = ComponentJson.Hash(JsonNode.Parse(definitionJson)),
            ["definition"] = definitionJson,
        });

        var steps = root["journey"]?["steps"] as JsonArray ?? new JsonArray();
        foreach (var s in steps.OfType<JsonObject>())
        {
            var id = (string?)s["id"] ?? "";
            Row(Table("stepconfig"), id, $"Step {id}", new JsonObject { ["stepId"] = id, ["type"] = (string?)s["type"], ["config"] = s.DeepClone().ToJsonString() });
        }

        var transitions = root["journey"]?["transitions"] as JsonArray ?? new JsonArray();
        foreach (var t in transitions.OfType<JsonObject>())
        {
            var id = (string?)t["id"] ?? "";
            Row(Table("transitionconfig"), id, $"Transition {id}", new JsonObject
            {
                ["transitionId"] = id,
                ["from"] = (string?)t["from"],
                ["to"] = (string?)t["to"],
                ["outcomeId"] = (string?)t["outcomeId"],
                ["priority"] = t["priority"]?.DeepClone(),
                ["isDefault"] = t["isDefault"]?.DeepClone(),
                ["isLoopBack"] = t["isLoopBack"]?.DeepClone(),
                ["condition"] = t["condition"]?.ToJsonString(),
            });
        }

        foreach (var (section, type) in RuleSections)
            foreach (var item in (root[section] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            {
                var id = (string?)item["id"] ?? "";
                Row(Table("ruleconfig"), $"{type}/{id}", $"{type} {id}", new JsonObject { ["ruleType"] = type, ["ruleId"] = id, ["config"] = item.ToJsonString() });
            }

        if (root["sla"] is JsonObject sla)
        {
            foreach (var cal in (sla["calendars"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                Row(Table("ruleconfig"), $"calendar/{(string?)cal["id"]}", $"calendar {(string?)cal["id"]}", new JsonObject { ["ruleType"] = "calendar", ["ruleId"] = (string?)cal["id"], ["config"] = cal.ToJsonString() });
            foreach (var pol in (sla["policies"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                Row(Table("ruleconfig"), $"sla/{(string?)pol["id"]}", $"sla {(string?)pol["id"]}", new JsonObject { ["ruleType"] = "sla", ["ruleId"] = (string?)pol["id"], ["config"] = pol.ToJsonString() });
        }
    }

    protected override IEnumerable<GeneratedArtifact> ExtraArtifacts(GeneratorContext ctx)
    {
        yield return new GeneratedArtifact(Target, $"runtime/{ctx.ServiceKey}/definition.json", DefinitionJson.Write(ctx.Definition));
    }
}
