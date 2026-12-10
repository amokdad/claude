using System.Text.Json.Nodes;
using Vsd.Compiler.Components;
using Vsd.Compiler.Generators.Dataverse;
using Vsd.Domain.Definition;

namespace Vsd.Compiler.Generators.Runtime;

/// <summary>
/// Config rows the workflow plug-ins read at run time: one {prefix}_serviceconfig row per service@version carrying
/// the full definition (the runtime parses it; see runtime/docs/config-tables.md). Publishing a new version adds a
/// row and never changes the rows in-flight cases use (the planner retains them). Field -> column: prefix_ + lower-case name.
/// </summary>
public sealed class RuntimeConfigGenerator : ComponentGenerator
{
    public override string Target => "runtime";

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
    }

    protected override IEnumerable<GeneratedArtifact> ExtraArtifacts(GeneratorContext ctx)
    {
        yield return new GeneratedArtifact(Target, $"runtime/{ctx.ServiceKey}/definition.json", DefinitionJson.Write(ctx.Definition));
    }
}
