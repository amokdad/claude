using System.Text.Json.Nodes;
using Vsd.Compiler.Components;
using Vsd.Compiler.Generators.Dataverse;
using Vsd.Domain.Definition;

namespace Vsd.Compiler.Generators.Runtime;

/// <summary>
/// Config rows the workflow plug-ins read at run time: one {prefix}_serviceconfig row per service@version carrying
/// the full definition (the runtime parses it; see runtime/docs/config-tables.md). Publishing a new version adds a
/// row and never changes the rows in-flight cases use (the planner retains them). Field -> column: vsd_ + lower-case name
/// (<see cref="RuntimePlatform.ToColumns"/>).
/// </summary>
public sealed class RuntimeConfigGenerator : ComponentGenerator
{
    public override string Target => "runtime";

    protected override void Build(GeneratorContext ctx)
    {
        var def = ctx.Definition;
        var ix = new ServiceIndex(def);
        var root = ctx.DefinitionNode;
        var sv = $"{ctx.ServiceKey}@{ctx.Version}";

        // The runtime's own tables (config, instances, work items, audit, requests, counters) ship with every
        // service, so the first deploy to an environment creates them. Their names are fixed (vsd_*).
        RuntimePlatform.Add(ctx);

        void Row(string table, string id, string display, JsonObject fields)
        {
            fields["serviceKey"] = ctx.ServiceKey;
            fields["serviceVersion"] = ctx.Version;
            fields["retainOnRemoval"] = true;
            ctx.Add("configRecord", $"{table}/{sv}/{id}", display, fields, $"table:{table}");
        }

        var definitionJson = DefinitionJson.Write(def);
        Row(RuntimePlatform.ServiceConfigTable, "service", $"{def.Metadata.Name.En} {ctx.Version}", new JsonObject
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
    }

    protected override IEnumerable<GeneratedArtifact> ExtraArtifacts(GeneratorContext ctx)
    {
        yield return new GeneratedArtifact(Target, $"runtime/{ctx.ServiceKey}/definition.json", DefinitionJson.Write(ctx.Definition));
    }
}
