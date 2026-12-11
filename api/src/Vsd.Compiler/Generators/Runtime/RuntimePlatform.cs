using System.Text.Json.Nodes;
using Vsd.Compiler.Components;
using Vsd.Domain.Definition;

namespace Vsd.Compiler.Generators.Runtime;

/// <summary>
/// The service-agnostic tables the Dataverse runtime plug-ins read and write (runtime/docs/config-tables.md and
/// runtime/Vsd.Runtime.Plugins/Dataverse/RuntimeSchema.cs). Every service compiles them as owned components, so the
/// first deploy to an environment creates them through the same metadata path as the service's own tables and later
/// deploys see them as unchanged. The plug-ins use fixed logical names, so the prefix is always <see cref="Prefix"/>.
/// </summary>
public static class RuntimePlatform
{
    public const string Prefix = "vsd";
    public const string ServiceConfigTable = "vsd_serviceconfig";
    public const string InstanceTable = "vsd_workflowinstance";
    public const string InstanceLookup = "vsd_workflowinstanceid";
    public const string WorkItemTable = "vsd_workitem";

    /// <summary>Largest Dataverse memo column: holds the full definition JSON and engine state.</summary>
    public const int MaxMemo = 1_048_576;

    private sealed record Col(string Name, string Type, string En, string Ar, int? MaxLength = null);

    private sealed record Tbl(string Name, string Ownership, string En, string Ar, Col[] Columns, bool QueueEnabled = false);

    private static Col S(string name, string en, string ar, int len = 100) => new(name, "String", en, ar, len);
    private static Col M(string name, string en, string ar, int len = MaxMemo) => new(name, "Memo", en, ar, len);

    private static readonly Tbl[] Tables =
    [
        new("vsd_serviceconfig", "OrganizationOwned", "Service configuration", "إعدادات الخدمة",
        [
            S("vsd_servicekey", "Service", "الخدمة"),
            S("vsd_serviceversion", "Version", "الإصدار", 50),
            S("vsd_status", "Version status", "حالة الإصدار", 50),
            S("vsd_inflightpolicy", "In-flight policy", "سياسة الطلبات الجارية", 50),
            S("vsd_basedonversion", "Based on version", "مبني على الإصدار", 50),
            M("vsd_stepmapping", "Step mapping", "ربط الخطوات", 100_000),
            S("vsd_startstepid", "Start step", "خطوة البداية"),
            S("vsd_casetable", "Case table", "جدول الطلب"),
            S("vsd_caseversioncolumn", "Case version column", "عمود إصدار الطلب"),
            S("vsd_casestepcolumn", "Case step column", "عمود خطوة الطلب"),
            S("vsd_casestatuscolumn", "Case status column", "عمود حالة الطلب"),
            S("vsd_definitionhash", "Definition hash", "بصمة التعريف", 50),
            M("vsd_definition", "Definition (JSON)", "التعريف (JSON)"),
        ]),
        new(InstanceTable, "UserOwned", "Workflow instance", "مثيل سير العمل",
        [
            S("vsd_serviceid", "Service", "الخدمة"),
            S("vsd_version", "Version", "الإصدار", 50),
            S("vsd_regardingtable", "Regarding table", "الجدول المرتبط"),
            S("vsd_regardingid", "Regarding record", "السجل المرتبط"),
            S("vsd_submitterref", "Submitter", "مقدم الطلب", 200),
            M("vsd_formdata", "Form data (JSON)", "بيانات النموذج (JSON)"),
            S("vsd_startoutcome", "Start outcome", "نتيجة البداية"),
            M("vsd_state", "Engine state (JSON)", "حالة المحرك (JSON)"),
            S("vsd_status", "Status", "الحالة"),
            S("vsd_currentsteps", "Current steps", "الخطوات الحالية", 1000),
            new("vsd_nexttimerdue", "DateTime", "Next timer due", "موعد المؤقت التالي"),
            new("vsd_isclosed", "Boolean", "Closed", "مغلق"),
            S("vsd_result", "Result", "النتيجة"),
        ]),
        new("vsd_workitem", "UserOwned", "Work item", "مهمة",
        [
            S("vsd_key", "Key", "المفتاح", 200),
            S("vsd_stepid", "Step", "الخطوة"),
            S("vsd_kind", "Kind", "النوع", 50),
            S("vsd_state", "State", "الحالة", 50),
            S("vsd_assigneeref", "Assignee", "المكلف", 200),
            S("vsd_teamref", "Team", "الفريق", 200),
            S("vsd_queue", "Queue", "قائمة الانتظار", 200),
            new("vsd_claimrequired", "Boolean", "Claim required", "يتطلب الاستلام"),
            new("vsd_escalated", "Boolean", "Escalated", "مصعدة"),
            S("vsd_outcome", "Outcome", "النتيجة"),
            S("vsd_decision", "Decision", "القرار", 50),
            M("vsd_comment", "Comment", "تعليق", 4000),
            new("vsd_claim", "Boolean", "Claim", "استلام"),
            M("vsd_actions", "Available actions (JSON)", "الإجراءات المتاحة (JSON)", 4000),
            S("vsd_regardingtable", "Request table", "جدول الطلب"),
            S("vsd_regardingid", "Request", "الطلب"),
            S("vsd_casenumber", "Request number", "رقم الطلب"),
        ], QueueEnabled: true),
        new("vsd_auditlog", "OrganizationOwned", "Workflow audit", "سجل تدقيق سير العمل",
        [
            S("vsd_event", "Event", "الحدث"),
            S("vsd_stepid", "Step", "الخطوة"),
            S("vsd_userref", "User", "المستخدم", 200),
            M("vsd_detail", "Detail", "التفاصيل", 4000),
            S("vsd_version", "Version", "الإصدار", 50),
            new("vsd_at", "DateTime", "At", "الوقت"),
        ]),
        new("vsd_actionrequest", "OrganizationOwned", "Action request", "طلب إجراء",
        [
            S("vsd_type", "Type", "النوع", 50),
            S("vsd_actionid", "Action", "الإجراء"),
            S("vsd_stepid", "Step", "الخطوة"),
            M("vsd_payload", "Payload (JSON)", "الحمولة (JSON)", 100_000),
            M("vsd_response", "Response (JSON)", "الاستجابة (JSON)", 100_000),
            S("vsd_status", "Status", "الحالة", 50),
            new("vsd_maxattempts", "Integer", "Max attempts", "الحد الأقصى للمحاولات"),
            S("vsd_backoff", "Back-off", "مهلة إعادة المحاولة", 50),
        ]),
        new("vsd_runtimecounter", "OrganizationOwned", "Runtime counter", "عداد التشغيل",
        [
            new("vsd_value", "Integer", "Value", "القيمة"),
        ]),
    ];

    /// <summary>True for the service-agnostic runtime tables this class defines.</summary>
    public static bool IsPlatformTable(string table) => Tables.Any(t => string.Equals(t.Name, table, StringComparison.OrdinalIgnoreCase));

    /// <summary>Tables whose rows link to the instance with a vsd_workflowinstanceid lookup.</summary>
    private static readonly string[] InstanceChildren = ["vsd_workitem", "vsd_auditlog", "vsd_actionrequest"];

    /// <summary>Adds the platform tables, their columns and instance lookups, plus a lookup on each table a createRecord action relates to the case.</summary>
    public static void Add(GeneratorContext ctx)
    {
        foreach (var t in Tables)
        {
            ctx.Add("table", t.Name, t.En, new JsonObject
            {
                ["logicalName"] = t.Name,
                ["displayName"] = Label(t.En, t.Ar),
                ["ownership"] = t.Ownership,
                ["primaryColumn"] = "vsd_name",
                ["isPlatform"] = true,
                ["isAuditEnabled"] = false,
                ["isQueueEnabled"] = t.QueueEnabled,
            });
            foreach (var c in t.Columns)
            {
                var spec = new JsonObject
                {
                    ["table"] = t.Name,
                    ["logicalName"] = c.Name,
                    ["type"] = c.Type,
                    ["displayName"] = Label(c.En, c.Ar),
                    ["requiredLevel"] = "None",
                };
                if (c.MaxLength is { } len) spec["maxLength"] = len;
                ctx.Add("column", $"{t.Name}.{c.Name}", c.En, spec, $"table:{t.Name}");
            }
        }

        var related = (ctx.Definition.Actions ?? [])
            .Where(a => a.CreateRecord is { RelateToCase: true } && !string.IsNullOrWhiteSpace(a.CreateRecord.Table))
            .Select(a => a.CreateRecord!.Table!);
        foreach (var child in InstanceChildren.Concat(related).Distinct(StringComparer.OrdinalIgnoreCase))
            AddInstanceLookup(ctx, child);
    }

    private static void AddInstanceLookup(GeneratorContext ctx, string child)
    {
        var name = $"vsd_workflowinstance_{child}";
        ctx.Add("relationship", name, name, new JsonObject
        {
            ["schemaName"] = name,
            ["type"] = "ManyToOne",
            ["referencedTable"] = InstanceTable,
            ["referencingTable"] = child,
            ["lookupColumn"] = InstanceLookup,
            ["cascadeDelete"] = "RemoveLink",
        }, $"table:{InstanceTable}", $"table:{child}");
        ctx.Add("column", $"{child}.{InstanceLookup}", "Workflow instance", new JsonObject
        {
            ["table"] = child,
            ["logicalName"] = InstanceLookup,
            ["type"] = "Lookup",
            ["displayName"] = Label("Workflow instance", "مثيل سير العمل"),
            ["requiredLevel"] = "None",
            ["targets"] = new JsonArray(InstanceTable),
        }, $"table:{child}", $"relationship:{name}");
    }

    /// <summary>
    /// Dataverse column values of a runtime configRecord: field -> vsd_ + lower-case name; JSON values are stored
    /// as JSON text; planner-only fields (retainOnRemoval) are skipped. Also sets vsd_name.
    /// </summary>
    public static Dictionary<string, object?> ToColumns(DeploymentComponent record)
    {
        var columns = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["vsd_name"] = Truncate(record.DisplayName, 100),
        };
        foreach (var (field, value) in record.Spec)
        {
            if (field == "retainOnRemoval") continue;
            columns[$"{Prefix}_{field.ToLowerInvariant()}"] = value switch
            {
                null => null,
                JsonValue v when v.TryGetValue<string>(out var s) => s,
                JsonValue v when v.TryGetValue<bool>(out var b) => b,
                JsonValue v when v.TryGetValue<long>(out var n) => n,
                JsonValue v when v.TryGetValue<int>(out var i) => (long)i,
                _ => value.ToJsonString(),
            };
        }
        return columns;
    }

    /// <summary>"vsd_serviceconfig/tradeLicenseRenewal@1.2.0/service" -> "vsd_serviceconfig".</summary>
    public static string RecordTable(DeploymentComponent record) => record.Key.Split('/')[0];

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    private static JsonObject Label(string en, string ar) => new() { ["en"] = en, ["ar"] = ar };
}
