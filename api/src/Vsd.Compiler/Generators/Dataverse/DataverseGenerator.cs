using System.Text.Json.Nodes;
using Vsd.Compiler.Components;
using Vsd.Domain.Definition;

namespace Vsd.Compiler.Generators.Dataverse;

/// <summary>
/// Dataverse schema and security: solution, global choices, tables, columns (incl. auto-number request IDs),
/// relationships, business units, teams, queues and security roles with table privileges.
/// Bound items are emitted as references (checked, never changed); owned items are created or updated.
/// </summary>
public sealed class DataverseGenerator : ComponentGenerator
{
    public override string Target => "dataverse";

    /// <summary>Platform tables the runtime plug-ins read. Created once per environment by the runtime solution.</summary>
    internal static readonly string[] RuntimeConfigTables = [Runtime.RuntimePlatform.ServiceConfigTable];

    protected override void Build(GeneratorContext ctx)
    {
        var def = ctx.Definition;
        var ix = new ServiceIndex(def);
        var p = ctx.Prefix;
        var solution = def.Data?.SolutionName ?? Naming.Kebab(ctx.ServiceKey).Replace("-", "");

        ctx.Add("solution", solution, solution, new
        {
            uniqueName = solution,
            displayName = GeneratorContext.Label(def.Metadata.Name),
            version = SolutionVersion(ctx.Version),
            publisherPrefix = p,
            description = def.Metadata.Description?.En,
        });

        BuildChoices(ctx, ix);
        BuildTables(ctx, ix);
        BuildRelationships(ctx, ix);
        BuildSecurity(ctx, ix);
    }

    /// <summary>Dataverse solution versions have four parts: 1.2.0 -> 1.2.0.0.</summary>
    public static string SolutionVersion(string semver)
    {
        var core = semver.Split('-', '+')[0];
        var parts = core.Split('.').Select(s => int.TryParse(s, out var n) ? n : 0).ToList();
        while (parts.Count < 4) parts.Add(0);
        return string.Join('.', parts.Take(4));
    }

    private static void BuildChoices(GeneratorContext ctx, ServiceIndex ix)
    {
        foreach (var c in ctx.Definition.Data?.Choices ?? [])
        {
            var bound = c.Mode == BindingMode.Bound;
            ctx.Add("choice", c.Name, c.Name, bound
                ? new { name = c.Name, bound = true }
                : new
                {
                    name = c.Name,
                    isGlobal = c.IsGlobal ?? true,
                    options = (c.Options ?? []).Select(o => new { value = o.Value, label = GeneratorContext.Label(o.Label) }),
                });
        }

        // Case status choice generated from the journey status model.
        var statuses = ctx.Definition.Journey?.StatusModel ?? [];
        if (statuses.Count > 0)
        {
            var values = ix.StatusValues();
            ctx.Add("choice", ix.StatusChoiceName, $"{ctx.Definition.Metadata.Name.En} status", new
            {
                name = ix.StatusChoiceName,
                isGlobal = true,
                options = statuses.Where(s => s.Id is not null && values.ContainsKey(s.Id)).GroupBy(s => s.Id).Select(g => g.First()).Select(s => new
                {
                    value = values[s.Id],
                    statusId = s.Id,
                    category = s.Category?.ToString(),
                    visibleToApplicant = s.VisibleToApplicant ?? true,
                    label = GeneratorContext.Label(s.Label),
                }).ToList(),
            });
        }
    }

    private static void BuildTables(GeneratorContext ctx, ServiceIndex ix)
    {
        var p = ctx.Prefix;
        foreach (var t in ix.Tables)
        {
            var bound = t.Mode == BindingMode.Bound;
            ctx.Add("table", t.LogicalName, t.DisplayName?.En ?? t.LogicalName, bound
                ? new { logicalName = t.LogicalName, bound = true }
                : new
                {
                    logicalName = t.LogicalName,
                    displayName = GeneratorContext.Label(t.DisplayName),
                    ownership = (t.Ownership ?? Ownership.UserOrTeam) == Ownership.Organization ? "OrganizationOwned" : "UserOwned",
                    primaryColumn = t.PrimaryColumn ?? $"{p}_name",
                    isCaseTable = t.IsCaseTable ?? false,
                    hasNotes = t.IsCaseTable ?? false,
                    hasActivities = t.IsCaseTable ?? false,
                    isAuditEnabled = true,
                    isQueueEnabled = (t.IsCaseTable ?? false) && (ctx.Definition.Org?.Teams ?? []).Any(x => x.HasQueue == true),
                });

            foreach (var c in t.Columns ?? [])
                AddColumn(ctx, ix, t, c, bound && c.Mode != BindingMode.Owned || c.Mode == BindingMode.Bound);
        }

        // Case-table columns the runtime needs: the version a case started on (in-flight cases stay on it),
        // its current step and status, and an auto-number request id when the model has none.
        var caseTable = ix.CaseTableName;
        if (!ix.TableByName.ContainsKey(caseTable))
            ctx.Warn("caseTableMissing", "metadata.primaryTable", $"Case table '{caseTable}' is not in data.tables; it must already exist in the environment.");

        AddSystemColumn(ctx, caseTable, ix.CaseVersionColumn, "Service version", "إصدار الخدمة", new { type = "String", maxLength = 20 });
        AddSystemColumn(ctx, caseTable, ix.CaseStepColumn, "Current step", "الخطوة الحالية", new { type = "String", maxLength = 100 });
        if (ctx.Has("choice", ix.StatusChoiceName))
            AddSystemColumn(ctx, caseTable, ix.CaseStatusColumn, "Case status", "حالة الطلب", new { type = "Picklist", optionSet = ix.StatusChoiceName, isGlobalOptionSet = true });

        // Portal services: the applicant (contact) who submitted, and the column the portal writes when the applicant
        // finishes a later step (resubmit after a return, confirm they read the result).
        if (ix.HasPortal)
        {
            AddSystemColumn(ctx, caseTable, ix.ApplicantActionColumn, "Applicant action", "إجراء مقدم الطلب", new { type = "String", maxLength = 200 });
            ctx.Add("relationship", ix.ApplicantRelationship, ix.ApplicantRelationship, new
            {
                schemaName = ix.ApplicantRelationship,
                type = nameof(RelationshipType.ManyToOne),
                referencedTable = "contact",
                referencingTable = caseTable,
                lookupColumn = ix.ApplicantColumn,
                lookupDisplayName = new { en = "Applicant", ar = "مقدم الطلب" },
                cascadeDelete = "RemoveLink",
            }, ix.TableByName.ContainsKey(caseTable) ? [$"table:{caseTable}"] : []);
            var lookup = ComponentJson.From(new { type = "Lookup", targets = new[] { "contact" } });
            lookup["table"] = caseTable;
            lookup["logicalName"] = ix.ApplicantColumn;
            lookup["displayName"] = new JsonObject { ["en"] = "Applicant", ["ar"] = "مقدم الطلب" };
            lookup["requiredLevel"] = "None";
            lookup["system"] = true;
            ctx.Add("column", $"{caseTable}.{ix.ApplicantColumn}", "Applicant", lookup, $"table:{caseTable}", $"relationship:{ix.ApplicantRelationship}");
        }

        var hasAutoNumber = (ix.CaseTable?.Columns ?? []).Any(c => c.Type == ColumnType.AutoNumber);
        if (!hasAutoNumber)
        {
            var format = ctx.Definition.Metadata.CaseNumberFormat is { Length: > 0 } f
                ? Naming.ToAutoNumberFormat(f)
                : $"{ctx.Definition.Metadata.Code}-{{DATETIMEUTC:yyyy}}-{{SEQNUM:6}}";
            AddSystemColumn(ctx, caseTable, $"{p}_requestid", "Request number", "رقم الطلب", new { type = "String", maxLength = 100, autoNumberFormat = format });
        }
    }

    private static void AddSystemColumn(GeneratorContext ctx, string table, string column, string en, string ar, object typeSpec)
    {
        var spec = ComponentJson.From(typeSpec);
        spec["table"] = table;
        spec["logicalName"] = column;
        spec["displayName"] = new JsonObject { ["en"] = en, ["ar"] = ar };
        spec["requiredLevel"] = "None";
        spec["system"] = true;
        ctx.Add("column", $"{table}.{column}", en, spec, $"table:{table}");
    }

    private static void AddColumn(GeneratorContext ctx, ServiceIndex ix, DataTable t, DataColumn c, bool bound)
    {
        var key = $"{t.LogicalName}.{c.LogicalName}";
        var label = ix.ColumnLabel(t.LogicalName, c);
        if (bound)
        {
            ctx.Add("column", key, label.En, new { table = t.LogicalName, logicalName = c.LogicalName, type = AttributeType(c.Type), bound = true }, $"table:{t.LogicalName}");
            return;
        }

        var spec = new JsonObject
        {
            ["table"] = t.LogicalName,
            ["logicalName"] = c.LogicalName,
            ["type"] = AttributeType(c.Type),
            ["displayName"] = ComponentJson.From(new { en = label.En, ar = label.Ar }),
            ["requiredLevel"] = c.DataColumnRequired == true ? "ApplicationRequired" : "None",
        };
        if (string.Equals(c.LogicalName, t.PrimaryColumn, StringComparison.OrdinalIgnoreCase))
            spec["isPrimaryName"] = true; // created with the table; deploy updates it (e.g. auto-number format)
        var deps = new List<string> { $"table:{t.LogicalName}" };
        switch (c.Type)
        {
            case ColumnType.String:
                spec["maxLength"] = c.MaxLength ?? 100; break;
            case ColumnType.Memo:
                spec["maxLength"] = c.MaxLength ?? 2000; break;
            case ColumnType.AutoNumber:
                spec["maxLength"] = c.MaxLength ?? 100;
                spec["autoNumberFormat"] = c.AutoNumberFormat ?? $"{ctx.Definition.Metadata.Code}-{{SEQNUM:6}}";
                break;
            case ColumnType.Decimal:
            case ColumnType.Money:
                spec["precision"] = c.Precision ?? 2; break;
            case ColumnType.Date:
                spec["format"] = "DateOnly"; break;
            case ColumnType.Datetime:
                spec["format"] = "DateAndTime"; break;
            case ColumnType.File:
                spec["maxSizeInKb"] = 32768; break;
            case ColumnType.Choice:
            case ColumnType.MultiChoice:
                if (c.ChoiceSetRef is { } cs)
                {
                    spec["optionSet"] = cs;
                    spec["isGlobalOptionSet"] = true;
                    deps.Add($"choice:{cs}");
                }
                else
                {
                    spec["optionSet"] = $"{t.LogicalName}_{c.LogicalName}";
                    spec["isGlobalOptionSet"] = false;
                    ctx.Warn("choiceWithoutOptions", $"data.tables[{t.LogicalName}].columns[{c.LogicalName}]",
                        $"Choice column '{c.LogicalName}' has no choiceSetRef; a local choice with no options will be created.");
                }
                break;
            case ColumnType.Lookup:
                spec["targets"] = new JsonArray(c.LookupTable ?? "");
                if (c.LookupTable is { } lt)
                {
                    if (!ix.TableByName.ContainsKey(lt))
                        ctx.Warn("lookupTargetUnknown", $"data.tables[{t.LogicalName}].columns[{c.LogicalName}]",
                            $"Lookup target '{lt}' is not in the data model; it must already exist in the environment.");
                    else deps.Add($"table:{lt}");
                }
                break;
        }
        ctx.Add("column", key, label.En, spec, deps.ToArray());
    }

    public static string AttributeType(ColumnType type) => type switch
    {
        ColumnType.String or ColumnType.AutoNumber => "String",
        ColumnType.Memo => "Memo",
        ColumnType.Integer => "Integer",
        ColumnType.Decimal => "Decimal",
        ColumnType.Money => "Money",
        ColumnType.Boolean => "Boolean",
        ColumnType.Date or ColumnType.Datetime => "DateTime",
        ColumnType.Choice => "Picklist",
        ColumnType.MultiChoice => "MultiSelectPicklist",
        ColumnType.Lookup => "Lookup",
        ColumnType.File => "File",
        ColumnType.Image => "Image",
        _ => type.ToString(),
    };

    private static void BuildRelationships(GeneratorContext ctx, ServiceIndex ix)
    {
        var lookupsCovered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in ix.Tables)
        {
            foreach (var r in t.Relationships ?? [])
            {
                var (referenced, referencing) = r.Type switch
                {
                    RelationshipType.ManyToOne => (r.RelatedTable, t.LogicalName),
                    RelationshipType.OneToMany => (t.LogicalName, r.RelatedTable),
                    _ => (t.LogicalName, r.RelatedTable),
                };
                if (r.LookupColumn is { } lc) lookupsCovered.Add($"{referencing}.{lc}");
                ctx.Add("relationship", r.Name, r.Name, new
                {
                    schemaName = r.Name,
                    type = r.Type.ToString(),
                    referencedTable = referenced,
                    referencingTable = referencing,
                    lookupColumn = r.LookupColumn,
                    cascadeDelete = r.Type == RelationshipType.OneToMany ? "RemoveLink" : null,
                }, Deps(ix, referenced, referencing));
            }
        }

        // Lookup columns without an explicit relationship get one, named after the referencing column.
        foreach (var t in ix.Tables.Where(t => t.Mode == BindingMode.Owned))
            foreach (var c in (t.Columns ?? []).Where(c => c.Type == ColumnType.Lookup && c.LookupTable is not null && c.Mode != BindingMode.Bound))
            {
                if (lookupsCovered.Contains($"{t.LogicalName}.{c.LogicalName}")) continue;
                var name = $"{c.LookupTable}_{t.LogicalName}_{c.LogicalName}";
                ctx.Add("relationship", name, name, new
                {
                    schemaName = name,
                    type = nameof(RelationshipType.ManyToOne),
                    referencedTable = c.LookupTable,
                    referencingTable = t.LogicalName,
                    lookupColumn = c.LogicalName,
                }, Deps(ix, c.LookupTable!, t.LogicalName).Append($"column:{t.LogicalName}.{c.LogicalName}").ToArray());
            }
    }

    private static string[] Deps(ServiceIndex ix, params string[] tables) =>
        tables.Where(ix.TableByName.ContainsKey).Select(x => $"table:{x}").ToArray();

    private static void BuildSecurity(GeneratorContext ctx, ServiceIndex ix)
    {
        var org = ctx.Definition.Org;
        foreach (var b in org?.BusinessUnits ?? [])
            ctx.Add("businessUnit", b.Id, b.Name, b.Mode == BindingMode.Bound
                ? new { name = b.Name, bound = true }
                : new { name = b.Name, parentBusinessUnit = b.ParentId }, b.ParentId is null ? Array.Empty<string>() : new[] { $"businessUnit:{b.ParentId}" });

        var rolesById = (org?.Roles ?? []).Where(r => r.Id is not null).GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());

        // Table privileges per designer role: actors on a step get write access to the case table, readers get read.
        var actors = new HashSet<string>(StringComparer.Ordinal);
        var readers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in ix.Steps)
        {
            if (s.ActorRoleId is { } a) actors.Add(a);
            foreach (var e in s.Permissions?.EditRoleIds ?? []) actors.Add(e);
            foreach (var r in s.Permissions?.ReadRoleIds ?? []) readers.Add(r);
        }
        foreach (var a in ctx.Definition.AssignmentStrategies ?? [])
            if (a.RoleId is { } rid) actors.Add(rid);

        var ownedTables = ix.Tables.Where(t => t.Mode == BindingMode.Owned).Select(t => t.LogicalName).ToList();
        var configTables = RuntimeConfigTables;

        foreach (var role in (org?.Roles ?? []).Where(r => r.Audience != RoleAudience.External))
        {
            foreach (var name in role.DataverseSecurityRoles ?? [])
            {
                if (role.Mode == BindingMode.Bound)
                {
                    ctx.Add("securityRole", name, name, new { name, bound = true });
                    continue;
                }
                var isActor = actors.Contains(role.Id);
                var privileges = new JsonArray();
                foreach (var t in ownedTables)
                {
                    var write = isActor;
                    var rights = write ? new[] { "Read", "Write", "Append", "AppendTo" } : new[] { "Read" };
                    if (write && t != ix.CaseTableName) rights = [.. rights, "Create"];
                    privileges.Add(ComponentJson.From(new { table = t, depth = "BusinessUnit", rights }));
                }
                foreach (var t in configTables)
                    privileges.Add(ComponentJson.From(new { table = t, depth = "Organization", rights = new[] { "Read" } }));
                // Runtime tables: actors complete work items (the plug-ins run as the "VSD runtime" application user
                // and do the rest); everyone with a role can follow a case's progress and audit trail.
                privileges.Add(ComponentJson.From(new { table = "vsd_workitem", depth = "BusinessUnit", rights = isActor ? new[] { "Read", "Write", "Append", "AppendTo" } : new[] { "Read" } }));
                privileges.Add(ComponentJson.From(new { table = Runtime.RuntimePlatform.InstanceTable, depth = "BusinessUnit", rights = new[] { "Read" } }));
                privileges.Add(ComponentJson.From(new { table = "vsd_auditlog", depth = "BusinessUnit", rights = new[] { "Read" } }));

                // The same Dataverse role may serve several designer roles; first one wins, others are noted.
                if (!ctx.Add("securityRole", name, name, new JsonObject
                {
                    ["name"] = name,
                    ["businessUnit"] = ctx.Definition.Metadata.OwnerBusinessUnitId,
                    ["designerRoles"] = new JsonArray(role.Id),
                    ["privileges"] = privileges,
                }))
                    ctx.Info("sharedSecurityRole", $"org.roles[{role.Id}]", $"Security role '{name}' is shared by several designer roles.");
            }
        }

        var userGuids = (org?.Users ?? []).Where(u => u.Id is not null && u.DataverseId is not null)
            .GroupBy(u => u.Id).ToDictionary(g => g.Key, g => g.First().DataverseId!.Value.ToString());
        foreach (var t in org?.Teams ?? [])
        {
            var roles = (t.RoleIds ?? []).Where(rolesById.ContainsKey).SelectMany(r => rolesById[r].DataverseSecurityRoles ?? []).Distinct().Order().ToList();
            var deps = new List<string>();
            if (t.BusinessUnitId is { } bu) deps.Add($"businessUnit:{bu}");
            deps.AddRange(roles.Select(r => $"securityRole:{r}"));
            ctx.Add("team", t.Id, t.Name, t.Mode == BindingMode.Bound
                ? new { name = t.Name, bound = true, securityRoles = roles }
                : new
                {
                    name = t.Name,
                    teamType = t.Type.ToString(),
                    businessUnit = t.BusinessUnitId,
                    aadGroupId = t.AadGroupId,
                    securityRoles = roles,
                    members = (t.MemberUserIds ?? []).Where(userGuids.ContainsKey).Select(u => userGuids[u]).ToList(),
                }, deps.ToArray());

            if (t.HasQueue == true)
                ctx.Add("queue", t.Id, $"{t.Name} queue", new { name = t.Name, ownerTeam = t.Id, queueType = "Private", entities = new[] { ix.CaseTableName } }, $"team:{t.Id}");
        }
    }

    protected override IEnumerable<GeneratedArtifact> ExtraArtifacts(GeneratorContext ctx)
    {
        object Kind(string k) => ctx.Components.Where(c => c.Kind == k).Select(c => new { c.Key, c.IsBound, spec = c.Spec }).ToList();
        yield return new GeneratedArtifact(Target, $"dataverse/{ctx.ServiceKey}/schema-plan.json", ComponentJson.Write(new
        {
            solution = Kind("solution"),
            choices = Kind("choice"),
            tables = Kind("table"),
            columns = Kind("column"),
            relationships = Kind("relationship"),
        }));
        yield return new GeneratedArtifact(Target, $"dataverse/{ctx.ServiceKey}/security-plan.json", ComponentJson.Write(new
        {
            businessUnits = Kind("businessUnit"),
            teams = Kind("team"),
            queues = Kind("queue"),
            securityRoles = Kind("securityRole"),
        }));
    }
}
