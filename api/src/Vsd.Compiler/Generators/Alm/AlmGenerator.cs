using System.Text.Json.Nodes;
using Vsd.Compiler.Components;
using Vsd.Domain.Definition;

namespace Vsd.Compiler.Generators.Alm;

/// <summary>
/// Environment variables and connection references, so the same solution moves Dev -> Test -> Prod with
/// only a deployment settings file changing. Also emits a pac-compatible deployment-settings.json template.
/// </summary>
public sealed class AlmGenerator : ComponentGenerator
{
    public override string Target => "alm";

    /// <summary>Connector ids for built-in channels used by actions.</summary>
    private static readonly Dictionary<string, (string Connector, string En)> BuiltIn = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dataverse"] = ("/providers/Microsoft.PowerApps/apis/shared_commondataserviceforapps", "Microsoft Dataverse"),
        ["email"] = ("/providers/Microsoft.PowerApps/apis/shared_office365", "Office 365 Outlook"),
        ["teams"] = ("/providers/Microsoft.PowerApps/apis/shared_teams", "Microsoft Teams"),
        ["document"] = ("/providers/Microsoft.PowerApps/apis/shared_wordonlinebusiness", "Word Online (Business)"),
    };

    protected override void Build(GeneratorContext ctx)
    {
        var def = ctx.Definition;
        var p = ctx.Prefix;
        var slug = ctx.Slug;

        void EnvVar(string schemaName, string en, string ar, string type, string? defaultValue, string? description = null) =>
            ctx.Add("environmentVariable", schemaName, en, new
            {
                schemaName,
                displayName = new { en, ar },
                type,
                defaultValue,
                description,
            });

        void ConnRef(string logicalName, string connectorId, string en) =>
            ctx.Add("connectionReference", logicalName, en, new { logicalName, connectorId, displayName = en });

        // Which version new cases start on. In-flight cases keep the version stored on the case.
        EnvVar($"{p}_{slug}_activeversion", "Active service version", "إصدار الخدمة الفعّال", "String", ctx.Version,
            "New cases start on this version; in-flight cases stay on the version stored on the case.");
        EnvVar($"{p}_{slug}_portalurl", "Portal base URL", "عنوان البوابة", "String", null);

        var actions = def.Actions ?? [];
        foreach (var connector in actions.Where(a => a.CallApi?.ConnectorKey is not null).Select(a => a.CallApi.ConnectorKey).Distinct().Order())
        {
            var s = Naming.Slug(connector);
            EnvVar($"{p}_{s}_baseurl", $"{connector} base URL", $"عنوان {connector}", "String", null);
            ConnRef($"{p}_{s}", $"/providers/Microsoft.PowerApps/apis/shared_{p}-5f{s}", $"{connector} (custom connector)");
        }

        foreach (var gateway in (def.Journey?.Steps ?? []).Where(st => st.Payment?.Gateway is not null).Select(st => st.Payment.Gateway).Distinct().Order())
        {
            var s = Naming.Slug(gateway);
            EnvVar($"{p}_{slug}_payment_{s}_merchantid", $"{gateway} merchant id", $"معرف التاجر {gateway}", "String", null);
            EnvVar($"{p}_{slug}_payment_{s}_secret", $"{gateway} secret", $"سر {gateway}", "Secret", null);
        }

        if (actions.Any(a => a.Type == ActionType.RunFlow || a.Type == ActionType.CreateRecord || a.Type == ActionType.UpdateField))
            ConnRef($"{p}_dataverse", BuiltIn["dataverse"].Connector, BuiltIn["dataverse"].En);
        var channels = actions.SelectMany(a => a.Notify?.Channels ?? []).Distinct().ToList();
        if (channels.Contains(NotifyChannel.Email)) ConnRef($"{p}_email", BuiltIn["email"].Connector, BuiltIn["email"].En);
        if (channels.Contains(NotifyChannel.Teams)) ConnRef($"{p}_teams", BuiltIn["teams"].Connector, BuiltIn["teams"].En);
        if (channels.Contains(NotifyChannel.Sms))
        {
            EnvVar($"{p}_sms_provider", "SMS provider", "مزود الرسائل النصية", "String", null);
            ctx.Info("smsProvider", "actions", "SMS notifications need an SMS provider connector; set the provider in the environment variable.");
        }
        if (actions.Any(a => a.Type == ActionType.GenerateDocument))
            ConnRef($"{p}_document", BuiltIn["document"].Connector, BuiltIn["document"].En);
    }

    protected override IEnumerable<GeneratedArtifact> ExtraArtifacts(GeneratorContext ctx)
    {
        // Same shape as `pac solution create-settings`, so pipelines can pass it to `pac solution import --settings-file`.
        var settings = new JsonObject
        {
            ["EnvironmentVariables"] = new JsonArray(ctx.Components.Where(c => c.Kind == "environmentVariable")
                .Select(c => (JsonNode?)new JsonObject { ["SchemaName"] = c.Key, ["Value"] = (string?)c.Spec["defaultValue"] ?? "" }).ToArray()),
            ["ConnectionReferences"] = new JsonArray(ctx.Components.Where(c => c.Kind == "connectionReference")
                .Select(c => (JsonNode?)new JsonObject { ["LogicalName"] = c.Key, ["ConnectionId"] = "", ["ConnectorId"] = (string?)c.Spec["connectorId"] }).ToArray()),
        };
        yield return new GeneratedArtifact(Target, $"alm/{ctx.ServiceKey}/deployment-settings.json", settings.ToJsonString(ComponentJson.Indented));
    }
}
