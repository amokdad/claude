using System.Security;
using System.Text.Json.Nodes;
using Vsd.Compiler.Components;
using Vsd.Domain.Definition;

namespace Vsd.Compiler.Generators.ModelDriven;

/// <summary>
/// Back-office model-driven app: app module, sitemap, main forms (from back-office forms, or a default form
/// per owned table), views (incl. per status category and "my requests") and a business process flow
/// that follows the journey's human steps.
/// </summary>
public sealed class ModelDrivenAppGenerator : ComponentGenerator
{
    public override string Target => "modeldriven";

    /// <summary>The inbox action panel on the work item form (content: see the publisher's WorkItemInbox).</summary>
    public const string InboxWebResource = "vsd_/workitem/actions.html";

    private static readonly StepType[] BpfStepTypes = [StepType.Start, StepType.Task, StepType.Approval, StepType.Payment];

    protected override void Build(GeneratorContext ctx)
    {
        var def = ctx.Definition;
        var ix = new ServiceIndex(def);
        var p = ctx.Prefix;
        var appName = $"{p}_{ctx.Slug}";
        var forms = new List<string>();
        var views = new List<string>();

        // Main forms from back-office form definitions.
        foreach (var f in ix.BackofficeForms)
        {
            var table = f.Table ?? ix.CaseTableName;
            var tabs = (f.Sections ?? []).Select(sec => new
            {
                name = sec.Id,
                label = GeneratorContext.Label(sec.Label),
                columns = sec.Columns ?? 1,
                fields = (sec.Fields ?? [])
                    .Select(fl => (fl, bc: ServiceIndex.BoundColumn(f, fl)))
                    .Where(x => x.bc is { } b && string.Equals(b.Table, table, StringComparison.OrdinalIgnoreCase))
                    .Select(x => new
                    {
                        column = x.bc!.Value.Column,
                        label = GeneratorContext.Label(x.fl.Label),
                        required = x.fl.FieldRequired ?? false,
                        readOnly = x.fl.ReadOnly ?? f.Mode == FormMode.ReadOnly,
                    }).ToList(),
            }).ToList();
            var skipped = ServiceIndex.Fields(f).Count(fl => ServiceIndex.BoundColumn(f, fl) is null);
            if (skipped > 0)
                ctx.Info("unboundFieldsOnMainForm", $"forms[{f.Id}]", $"{skipped} unbound field(s) of form '{f.Id}' are shown only in the runtime task pane, not on the Dataverse main form.");

            var key = $"{table}.{f.Id}";
            ctx.Add("form", key, f.Name?.En ?? f.Id, new
            {
                table,
                formType = "main",
                name = GeneratorContext.Label(f.Name),
                stepForm = f.Id,
                tabs,
            }, $"table:{table}");
            forms.Add(key);
        }

        // Default main form for owned tables that have no designed back-office form.
        foreach (var t in ix.Tables.Where(t => t.Mode == BindingMode.Owned))
        {
            if (ix.BackofficeForms.Any(f => string.Equals(f.Table ?? ix.CaseTableName, t.LogicalName, StringComparison.OrdinalIgnoreCase))) continue;
            var key = $"{t.LogicalName}.main";
            ctx.Add("form", key, $"{t.DisplayName?.En ?? t.LogicalName} main form", new
            {
                table = t.LogicalName,
                formType = "main",
                name = GeneratorContext.Label(t.DisplayName),
                tabs = new[]
                {
                    new
                    {
                        name = "general",
                        label = new { en = "General", ar = "عام" },
                        columns = 2,
                        fields = (t.Columns ?? []).Select(c => new { column = c.LogicalName, required = c.DataColumnRequired ?? false }).ToList(),
                    },
                },
            }, $"table:{t.LogicalName}");
            forms.Add(key);
        }

        // Views.
        var caseTable = ix.CaseTableName;
        var caseLabel = ix.CaseTable?.DisplayName ?? def.Metadata.Name;
        var caseColumns = new List<string> { ix.CaseNumberColumn, ix.CaseStatusColumn, ix.CaseStepColumn, "ownerid", "createdon" };
        void View(string table, string id, string en, string ar, IEnumerable<string> columns, string filterXml, bool isDefault = false)
        {
            var key = $"{table}.{id}";
            var cols = columns.Distinct().ToList();
            ctx.Add("view", key, en, new
            {
                table,
                name = new { en, ar },
                isDefault,
                columns = cols,
                fetchXml = FetchXml(table, cols, filterXml),
            }, $"table:{table}");
            views.Add(key);
        }

        View(caseTable, "active", $"Active {caseLabel.En}", $"{caseLabel.Ar ?? caseLabel.En} النشطة", caseColumns, "<condition attribute=\"statecode\" operator=\"eq\" value=\"0\" />", isDefault: true);
        View(caseTable, "mine", $"My {caseLabel.En}", $"{caseLabel.Ar ?? caseLabel.En} الخاصة بي", caseColumns, "<condition attribute=\"ownerid\" operator=\"eq-userid\" />");
        var statusOptions = ctx.Definition.Journey?.StatusModel ?? [];
        var values = ix.StatusValues();
        foreach (var group in statusOptions.Where(s => s.Category is not null && s.Id is not null && values.ContainsKey(s.Id)).GroupBy(s => s.Category!.Value))
        {
            var (en, ar) = group.Key switch
            {
                StatusCategory.Open => ("Open", "المفتوحة"),
                StatusCategory.Pending => ("Waiting on applicant", "بانتظار مقدم الطلب"),
                StatusCategory.ClosedSuccess => ("Completed", "المكتملة"),
                StatusCategory.ClosedFailure => ("Rejected", "المرفوضة"),
                _ => ("Cancelled", "الملغاة"),
            };
            var inValues = string.Concat(group.Select(s => $"<value>{values[s.Id]}</value>"));
            View(caseTable, Naming.Kebab(group.Key.ToString()), $"{en} {caseLabel.En}", $"{caseLabel.Ar ?? caseLabel.En} {ar}", caseColumns,
                $"<condition attribute=\"{ix.CaseStatusColumn}\" operator=\"in\">{inValues}</condition>");
        }
        foreach (var t in ix.Tables.Where(t => t.Mode == BindingMode.Owned && t.LogicalName != caseTable))
        {
            var cols = new[] { t.PrimaryColumn ?? $"{p}_name" }.Concat((t.Columns ?? []).Take(4).Select(c => c.LogicalName)).Append("createdon");
            View(t.LogicalName, "active", $"Active {t.DisplayName?.En ?? t.LogicalName}", $"{t.DisplayName?.Ar ?? t.LogicalName} النشطة", cols,
                "<condition attribute=\"statecode\" operator=\"eq\" value=\"0\" />", isDefault: true);
        }

        // Staff inbox: the workflow engine's work items (vsd_workitem, shared by every service). Views for my work, my
        // teams' work, work waiting in a queue to be claimed, and everything open; a form whose action panel (an HTML
        // web resource) claims, approves, rejects, returns or completes the item with a comment.
        var wi = Runtime.RuntimePlatform.WorkItemTable;
        var wiColumns = new[] { "vsd_name", "vsd_casenumber", "vsd_stepid", "vsd_kind", "ownerid", "vsd_escalated", "createdon" };
        const string open = "<condition attribute=\"vsd_state\" operator=\"eq\" value=\"open\" />";
        View(wi, "my-work", "My work items", "مهامي", wiColumns, open + "<condition attribute=\"ownerid\" operator=\"eq-userid\" />", isDefault: true);
        View(wi, "team-work", "My teams' work items", "مهام فرقي", wiColumns, open + "<condition attribute=\"ownerid\" operator=\"eq-userteams\" />");
        View(wi, "to-claim", "Work items to claim", "مهام بانتظار الاستلام", wiColumns.Append("vsd_queue"),
            open + "<condition attribute=\"vsd_claimrequired\" operator=\"eq\" value=\"1\" />");
        View(wi, "open", "All open work items", "كل المهام المفتوحة", wiColumns, open);
        View(wi, "done", "Completed work items", "المهام المكتملة", wiColumns.Append("vsd_outcome").Append("modifiedon"),
            "<condition attribute=\"vsd_state\" operator=\"eq\" value=\"completed\" />");
        ctx.Add("webResource", InboxWebResource, "Work item actions", new
        {
            name = InboxWebResource,
            displayName = new { en = "Work item actions", ar = "إجراءات المهمة" },
            type = "html",
            content = "workItemInbox",
        });
        var wiForm = $"{wi}.inbox";
        ctx.Add("form", wiForm, "Work item", new
        {
            table = wi,
            formType = "main",
            name = new { en = "Work item", ar = "مهمة" },
            tabs = new object[]
            {
                new
                {
                    name = "work",
                    label = new { en = "Work item", ar = "المهمة" },
                    columns = 1,
                    webResource = new { name = InboxWebResource, label = new { en = "Actions", ar = "الإجراءات" }, rows = 12 },
                    fields = new[]
                    {
                        new { column = "vsd_name", readOnly = true },
                        new { column = "vsd_casenumber", readOnly = true },
                        new { column = "vsd_stepid", readOnly = true },
                        new { column = "vsd_kind", readOnly = true },
                        new { column = "vsd_state", readOnly = true },
                        new { column = "ownerid", readOnly = false },
                        new { column = "vsd_queue", readOnly = true },
                        new { column = "vsd_outcome", readOnly = true },
                        new { column = "vsd_decision", readOnly = true },
                        new { column = "vsd_comment", readOnly = true },
                    },
                },
            },
        }, $"table:{wi}", $"webResource:{InboxWebResource}");
        forms.Add(wiForm);

        // Business process flow over the human steps, in journey order.
        var stages = ix.OrderedSteps()
            .Where(s => BpfStepTypes.Contains(s.Type) && s.Channel != Channel.System)
            .Select(s => new
            {
                stepId = s.Id,
                name = GeneratorContext.Label(s.Name),
                channel = s.Channel?.ToString(),
                fields = s.FormId is { } fid && ix.Forms.TryGetValue(fid, out var form)
                    ? ServiceIndex.Fields(form)
                        .Where(fl => fl.FieldRequired == true && ServiceIndex.BoundColumn(form, fl) is { } b && string.Equals(b.Table, caseTable, StringComparison.OrdinalIgnoreCase))
                        .Select(fl => ServiceIndex.BoundColumn(form, fl)!.Value.Column).Distinct().Take(5).ToList()
                    : [],
            }).ToList();
        var bpfName = $"{p}_{ctx.Slug}bpf";
        if (stages.Count > 0)
            ctx.Add("bpf", bpfName, $"{def.Metadata.Name.En} process", new
            {
                uniqueName = bpfName,
                name = GeneratorContext.Label(def.Metadata.Name),
                primaryTable = caseTable,
                stages,
            }, $"table:{caseTable}");
        if (stages.Count > 30)
            ctx.Warn("bpfTooManyStages", "journey.steps", "Business process flows support at most 30 stages; the deploy will fail.");

        // Sitemap and app module.
        var otherTables = ix.Tables.Where(t => t.LogicalName != caseTable).Select(t => t.LogicalName).ToList();
        var queues = (def.Org?.Teams ?? []).Where(t => t.HasQueue == true).Select(t => t.Id).ToList();
        var sitemap = new JsonObject
        {
            ["areas"] = new JsonArray(ComponentJson.From(new
            {
                id = "service",
                title = GeneratorContext.Label(def.Metadata.Name),
                groups = new object[]
                {
                    new { id = "cases", title = new { en = "Requests", ar = "الطلبات" }, subAreas = new[] { new { table = caseTable } } },
                    new { id = "work", title = new { en = "My work", ar = "أعمالي" }, subAreas = new[] { new { table = Runtime.RuntimePlatform.WorkItemTable } }.Concat(queues.Count > 0 ? new[] { new { table = "queueitem" } } : []).ToArray() },
                    new { id = "reference", title = new { en = "Reference data", ar = "البيانات المرجعية" }, subAreas = otherTables.Select(t => new { table = t }).ToArray() },
                },
            })),
        };
        ctx.Add("sitemap", appName, $"{def.Metadata.Name.En} sitemap", sitemap);

        var appRoles = (def.Org?.Roles ?? []).Where(r => r.Audience != RoleAudience.External).SelectMany(r => r.DataverseSecurityRoles ?? []).Distinct().Order().ToList();
        ctx.Add("appModule", appName, def.Metadata.Name.En, new
        {
            uniqueName = appName,
            name = GeneratorContext.Label(def.Metadata.Name),
            description = GeneratorContext.Label(def.Metadata.Description),
            tables = new[] { caseTable, Runtime.RuntimePlatform.WorkItemTable }.Concat(otherTables).Distinct().ToList(),
            forms,
            views,
            businessProcessFlows = stages.Count > 0 ? new[] { bpfName } : [],
            sitemap = appName,
            securityRoles = appRoles,
        }, new[] { $"sitemap:{appName}" }.Concat(forms.Select(f => $"form:{f}")).Concat(views.Select(v => $"view:{v}")).ToArray());
    }

    internal static string FetchXml(string table, IEnumerable<string> columns, string filterConditions)
    {
        var attrs = string.Concat(columns.Select(c => $"<attribute name=\"{SecurityElement.Escape(c)}\" />"));
        return $"<fetch><entity name=\"{SecurityElement.Escape(table)}\">{attrs}<order attribute=\"createdon\" descending=\"true\" /><filter type=\"and\">{filterConditions}</filter></entity></fetch>";
    }

    protected override IEnumerable<GeneratedArtifact> ExtraArtifacts(GeneratorContext ctx)
    {
        var app = ctx.Components.FirstOrDefault(c => c.Kind == "appModule");
        if (app is null) yield break;
        yield return new GeneratedArtifact(Target, $"modeldriven/{ctx.ServiceKey}/app.json", ComponentJson.Write(new
        {
            app = app.Spec,
            sitemap = ctx.Components.FirstOrDefault(c => c.Kind == "sitemap")?.Spec,
            bpf = ctx.Components.FirstOrDefault(c => c.Kind == "bpf")?.Spec,
        }));
    }
}
