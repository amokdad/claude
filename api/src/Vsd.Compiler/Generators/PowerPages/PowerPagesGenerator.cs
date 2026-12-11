using System.Text.Json.Nodes;
using Vsd.Compiler.Components;
using Vsd.Domain.Definition;

namespace Vsd.Compiler.Generators.PowerPages;

/// <summary>
/// Power Pages site content for the applicant side: web roles, table permissions (global, contact, account,
/// self, parent scopes), multistep (advanced) and basic forms for portal steps, the service landing page,
/// one page per portal step, an applicant dashboard (my requests list + request details), site settings
/// (incl. Web API enablement) and bilingual content snippets.
/// </summary>
public sealed class PowerPagesGenerator : ComponentGenerator
{
    public override string Target => "powerpages";

    /// <summary>Built-in web role every signed-in portal user has.</summary>
    public const string AuthenticatedUsers = "Authenticated Users";

    /// <summary>Built-in web role of visitors who are not signed in.</summary>
    public const string AnonymousUsers = "Anonymous Users";

    /// <summary>Dataverse values of adx_entitypermission scope.</summary>
    public static int ScopeValue(PermissionScope scope) => scope switch
    {
        PermissionScope.Global => 756150000,
        PermissionScope.Contact => 756150001,
        PermissionScope.Account => 756150002,
        PermissionScope.Parent => 756150003,
        PermissionScope.Self => 756150004,
        _ => 756150000,
    };

    protected override void Build(GeneratorContext ctx)
    {
        var def = ctx.Definition;
        var ix = new ServiceIndex(def);
        var key = ctx.ServiceKey;
        var url = Naming.Kebab(key);
        var caseTable = ix.CaseTableName;

        // Web roles and table permissions.
        var external = (def.Org?.Roles ?? []).Where(r => r.Audience == RoleAudience.External || (r.WebRoles?.Count ?? 0) > 0).ToList();
        var webRoles = external.SelectMany(r => r.WebRoles ?? []).Distinct().Order().ToList();
        foreach (var w in webRoles)
            ctx.Add("webRole", w, w, new { name = w, authenticatedUsersRole = false });

        var permissions = external.SelectMany(r => (r.TablePermissions ?? []).Select(tp => (role: r, tp))).ToList();
        var permissionNames = permissions.Select(x => x.tp.Name ?? $"{key}-{x.tp.Table}-{x.tp.Scope}").ToHashSet(StringComparer.Ordinal);
        foreach (var (role, tp) in permissions)
        {
            var name = tp.Name ?? $"{key}-{tp.Table}-{tp.Scope}";
            var path = $"org.roles[{role.Id}].tablePermissions[{name}]";
            if (tp.Scope is PermissionScope.Contact or PermissionScope.Account or PermissionScope.Parent && string.IsNullOrWhiteSpace(tp.Relationship))
                ctx.Warn("permissionRelationship", path, $"Table permission '{name}' with {tp.Scope} scope needs a relationship.");
            if (tp.Scope == PermissionScope.Parent && (tp.ParentPermission is null || !permissionNames.Contains(tp.ParentPermission)))
                ctx.Warn("permissionParent", path, $"Table permission '{name}' has Parent scope but its parent permission '{tp.ParentPermission}' is not defined.");

            var deps = (role.WebRoles ?? []).Select(w => $"webRole:{w}").ToList();
            if (tp.ParentPermission is { } parent) deps.Add($"tablePermission:{parent}");
            ctx.Add("tablePermission", name, name, new
            {
                name,
                table = tp.Table,
                scope = tp.Scope.ToString(),
                scopeValue = ScopeValue(tp.Scope),
                privileges = (tp.Privileges ?? []).Select(x => x.ToString()).Order().ToList(),
                relationship = tp.Relationship,
                parentPermission = tp.ParentPermission,
                webRoles = (role.WebRoles ?? []).Order().ToList(),
            }, deps.ToArray());
        }

        // A public request form (e.g. Contact Us): the journey's only portal step is its start step and it just creates
        // the request, so nobody needs to sign in. Any later portal step means the applicant comes back to the request,
        // so then every portal step requires sign-in.
        var allPortalSteps = ix.Steps.Where(s => s.Channel == Channel.Portal && s.Type != StepType.End).ToList();
        var anonymousForms = new HashSet<string>(StringComparer.Ordinal);
        if (webRoles.Count == 0 && allPortalSteps.Count == 1 && allPortalSteps[0].Id == def.Journey?.StartStepId
            && allPortalSteps[0].FormId is { } publicForm && ix.Forms.TryGetValue(publicForm, out var pf)
            && pf.Mode is null or FormMode.Create)
            anonymousForms.Add(publicForm);

        // Applicant access when the designer gave none on the case table: submit (global create; a public form lets
        // anonymous visitors create too), read and update their own requests through the applicant lookup, link their own
        // contact, and read/add notes (comments and attachments) on their requests.
        var hasCasePermission = permissions.Any(x => string.Equals(x.tp.Table, caseTable, StringComparison.OrdinalIgnoreCase)
            && (x.tp.Privileges ?? []).Contains(Privilege.Read));
        var defaultRoles = webRoles.Count > 0 ? webRoles : [AuthenticatedUsers];
        if (!hasCasePermission && ix.HasPortal)
        {
            void Permission(string name, string table, PermissionScope scope, string[] privileges, string? relationship, string? parent, IReadOnlyList<string> roles)
            {
                var deps = roles.Where(r => webRoles.Contains(r)).Select(r => $"webRole:{r}").ToList();
                if (parent is not null) deps.Add($"tablePermission:{parent}");
                ctx.Add("tablePermission", name, name, new
                {
                    name,
                    table,
                    scope = scope.ToString(),
                    scopeValue = ScopeValue(scope),
                    privileges = privileges.Order().ToList(),
                    relationship,
                    parentPermission = parent,
                    webRoles = roles.Order().ToList(),
                    generated = true,
                }, deps.ToArray());
            }
            var mine = $"{key} - my requests";
            Permission($"{key} - submit", caseTable, PermissionScope.Global, ["Create", "Append"], null, null,
                anonymousForms.Count > 0 ? [.. defaultRoles, AnonymousUsers] : defaultRoles);
            Permission(mine, caseTable, PermissionScope.Contact, ["Read", "Write", "Append", "AppendTo"], ix.ApplicantRelationship, null, defaultRoles);
            Permission($"{key} - my contact", "contact", PermissionScope.Self, ["Read", "AppendTo"], null, null, defaultRoles);
            Permission($"{key} - request notes", "annotation", PermissionScope.Parent, ["Read", "Create", "Append"], $"{caseTable}_Annotations", mine, defaultRoles);
            permissionNames.Add(mine);
        }

        // Every portal form needs create/write access to its table.
        foreach (var f in ix.PortalForms)
        {
            var table = f.Table ?? caseTable;
            var covered = permissions.Any(x => string.Equals(x.tp.Table, table, StringComparison.OrdinalIgnoreCase)
                && (x.tp.Privileges ?? []).Any(pr => pr is Privilege.Create or Privilege.Write));
            if (!covered && !(string.Equals(table, caseTable, StringComparison.OrdinalIgnoreCase) && !hasCasePermission))
                ctx.Warn("portalFormWithoutPermission", $"forms[{f.Id}]", $"Portal form '{f.Id}' writes to '{table}' but no table permission grants create or write on it.");
        }

        var siteWebRoles = webRoles.Count > 0 ? webRoles : ["Authenticated Users"];
        var roleDeps = webRoles.Select(w => $"webRole:{w}").ToArray();

        // Forms: wizard or multi-section portal forms become multistep forms, others basic forms. A form used by a later
        // portal step (the applicant comes back to the request) opens the request from the page's ?id= and, when it can
        // be edited, carries the hidden applicant-action column the page fills in on submit so the workflow moves on.
        var startStepId = def.Journey?.StartStepId;
        var laterStepForms = allPortalSteps.Where(s => s.Id != startStepId && s.FormId is not null).Select(s => s.FormId!).ToHashSet(StringComparer.Ordinal);
        var formComponent = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in ix.PortalForms)
        {
            var table = f.Table ?? caseTable;
            var name = $"{url}-{Naming.Kebab(f.Id)}";
            var onCase = string.Equals(table, caseTable, StringComparison.OrdinalIgnoreCase);
            var existingRecord = laterStepForms.Contains(f.Id) && onCase;
            var mode = f.Mode switch
            {
                FormMode.ReadOnly => "ReadOnly",
                FormMode.Edit => "Edit",
                _ => existingRecord ? "Edit" : "Insert",
            };
            var recordSource = existingRecord ? new { type = "QueryString", parameter = "id" } : null;
            var associatePortalUser = mode == "Insert" && onCase && ix.HasPortal ? ix.ApplicantColumn : null;
            var hiddenAction = existingRecord && mode == "Edit" ? ix.ApplicantActionColumn : null;
            var sections = (f.Sections ?? []).Select(sec => new
            {
                id = sec.Id,
                title = GeneratorContext.Label(sec.Label),
                columns = sec.Columns ?? 1,
                conditional = sec.VisibleWhen is not null,
                fields = (sec.Fields ?? []).Select(fl => new
                {
                    id = fl.Id,
                    column = ServiceIndex.BoundColumn(f, fl)?.Column,
                    type = fl.Type.ToString(),
                    label = GeneratorContext.Label(fl.Label),
                    required = fl.FieldRequired ?? false,
                    conditional = fl.VisibleWhen is not null || fl.RequiredWhen is not null,
                    accept = fl.File?.Accept,
                    maxSizeMb = fl.File?.MaxSizeMb,
                    hidden = false,
                }).ToList(),
            }).ToList();
            if (hiddenAction is not null && sections.Count > 0)
                sections[^1].fields.Add(new
                {
                    id = "applicantAction",
                    column = (string?)hiddenAction,
                    type = nameof(FieldType.Text),
                    label = (object)new { en = "Applicant action", ar = "إجراء مقدم الطلب" },
                    required = false,
                    conditional = false,
                    accept = (List<string>?)null,
                    maxSizeMb = (double?)null,
                    hidden = true,
                });

            if (f.Wizard == true || sections.Count > 1)
            {
                ctx.Add("multistepForm", name, f.Name?.En ?? f.Id, new
                {
                    name,
                    table,
                    title = GeneratorContext.Label(f.Name),
                    mode,
                    recordSource,
                    associatePortalUser,
                    hiddenAction,
                    authenticationRequired = !anonymousForms.Contains(f.Id),
                    allowAnonymous = anonymousForms.Contains(f.Id),
                    startStep = sections.FirstOrDefault()?.id,
                    steps = sections.Select((s, i) => new
                    {
                        s.id,
                        s.title,
                        type = "LoadForm",
                        order = i + 1,
                        nextStep = i + 1 < sections.Count ? sections[i + 1].id : null,
                        s.columns,
                        s.conditional,
                        s.fields,
                    }).ToList(),
                    webRoles = siteWebRoles,
                }, roleDeps);
                formComponent[f.Id] = $"multistepForm:{name}";
            }
            else
            {
                ctx.Add("basicForm", name, f.Name?.En ?? f.Id, new
                {
                    name,
                    table,
                    title = GeneratorContext.Label(f.Name),
                    mode,
                    recordSource,
                    associatePortalUser,
                    hiddenAction,
                    authenticationRequired = !anonymousForms.Contains(f.Id),
                    allowAnonymous = anonymousForms.Contains(f.Id),
                    fields = sections.SelectMany(s => s.fields).ToList(),
                    webRoles = siteWebRoles,
                }, roleDeps);
                formComponent[f.Id] = $"basicForm:{name}";
            }
        }

        // Pages: landing, one per portal step, and the applicant dashboard.
        var home = $"/{url}/";
        ctx.Add("webPage", home, def.Metadata.Name.En, new
        {
            partialUrl = url,
            parent = "/",
            title = GeneratorContext.Label(def.Metadata.Name),
            summary = GeneratorContext.Label(def.Metadata.Description),
            template = "ServiceLanding",
            snippets = new[] { $"{key}/title", $"{key}/description" },
            requiresSignIn = false,
        });

        var portalSteps = ix.OrderedSteps().Where(s => s.Channel == Channel.Portal && s.Type != StepType.End).ToList();
        foreach (var s in portalSteps)
        {
            var path = $"/{url}/{Naming.Kebab(s.Id)}/";
            var deps = new List<string> { $"webPage:{home}" };
            if (s.FormId is { } fid && formComponent.TryGetValue(fid, out var fc)) deps.Add(fc);
            ctx.Add("webPage", path, s.Name?.En ?? s.Id, new
            {
                partialUrl = Naming.Kebab(s.Id),
                parent = home,
                stepId = s.Id,
                stepType = s.Type.ToString(),
                title = GeneratorContext.Label(s.Name),
                form = s.FormId is { } f && formComponent.TryGetValue(f, out var fcomp) ? fcomp : null,
                template = s.Type == StepType.Payment ? "Payment" : "StepForm",
                returnsToRequest = s.Id != startStepId,
                outcomes = (s.Outcomes ?? []).Where(o => o.Id is not null).Select(o => new { id = o.Id, label = GeneratorContext.Label(o.Label) }).ToList(),
                applicantActionColumn = ix.ApplicantActionColumn,
                detailsPage = $"/{url}/request/",
                requiresSignIn = !(s.FormId is { } af && anonymousForms.Contains(af)),
                webRoles = siteWebRoles,
            }, deps.ToArray());
        }

        // Applicant dashboard: "My requests" (the signed-in contact's requests, newest first, with their status and what is
        // waiting for them) and a read-only request page (everything they submitted, the status, comments and attachments,
        // and a link to the step when the request is back with them). The publisher renders both with Liquid.
        var statusValues = ix.StatusValues();
        var visibleStatuses = (def.Journey?.StatusModel ?? []).Where(s => s.VisibleToApplicant != false && s.Id is not null && statusValues.ContainsKey(s.Id)).ToList();
        var hiddenStatuses = (def.Journey?.StatusModel ?? []).Where(s => s.VisibleToApplicant == false && s.Id is not null && statusValues.ContainsKey(s.Id))
            .Select(s => statusValues[s.Id]).ToList();
        var stepInfo = ix.OrderedSteps().Where(s => s.Id is not null && s.Type != StepType.End).Select(s => new
        {
            id = s.Id,
            name = GeneratorContext.Label(s.Name),
            waitsForApplicant = s.Channel == Channel.Portal && s.Id != startStepId,
            page = s.Channel == Channel.Portal && s.Id != startStepId ? $"/{url}/{Naming.Kebab(s.Id)}/" : null,
        }).ToList();
        var submittedFields = ix.PortalForms
            .SelectMany(f => ServiceIndex.Fields(f).Select(fl => (f, fl, bc: ServiceIndex.BoundColumn(f, fl))))
            .Where(x => x.bc is { } b && string.Equals(b.Table, caseTable, StringComparison.OrdinalIgnoreCase))
            .GroupBy(x => x.bc!.Value.Column, StringComparer.OrdinalIgnoreCase)
            .Select(g => new { column = g.Key, label = GeneratorContext.Label(g.First().fl.Label), type = g.First().fl.Type.ToString() })
            .ToList();
        var hasStatus = statusValues.Count > 0;
        var dashboard = new
        {
            caseTable,
            applicantColumn = ix.ApplicantColumn,
            numberColumn = ix.CaseNumberColumn,
            statusColumn = hasStatus ? ix.CaseStatusColumn : null,
            stepColumn = ix.CaseStepColumn,
            applicantActionColumn = ix.ApplicantActionColumn,
            hiddenStatusValues = hiddenStatuses,
            steps = stepInfo,
            serviceName = GeneratorContext.Label(def.Metadata.Name),
            startPage = allPortalSteps.FirstOrDefault(s => s.Id == startStepId) is { } st ? $"/{url}/{Naming.Kebab(st.Id)}/" : null,
        };
        ctx.Add("webPage", $"/{url}/my-requests/", "My requests", new
        {
            partialUrl = "my-requests",
            parent = home,
            title = new { en = "My requests", ar = "طلباتي" },
            template = "MyRequests",
            dashboard,
            detailsPage = $"/{url}/request/",
            requiresSignIn = true,
            webRoles = siteWebRoles,
        }, $"webPage:{home}");
        ctx.Add("webPage", $"/{url}/request/", "Request details", new
        {
            partialUrl = "request",
            parent = home,
            title = new { en = "Request details", ar = "تفاصيل الطلب" },
            template = "RequestDetails",
            dashboard,
            fields = submittedFields,
            comments = true,
            attachments = true,
            listPage = $"/{url}/my-requests/",
            requiresSignIn = true,
            webRoles = siteWebRoles,
        }, $"webPage:{home}");

        // Site settings.
        var portalFields = ix.PortalForms.SelectMany(f => ServiceIndex.Fields(f).Select(fl => (f, fl))).ToList();
        var fileFields = portalFields.Where(x => x.fl.Type == FieldType.File && x.fl.File is not null).Select(x => x.fl.File).ToList();
        var webApiColumns = portalFields
            .Select(x => ServiceIndex.BoundColumn(x.f, x.fl))
            .Where(b => b is { } v && string.Equals(v.Table, caseTable, StringComparison.OrdinalIgnoreCase))
            .Select(b => b!.Value.Column)
            .Concat(new[] { ix.CaseNumberColumn, ix.CaseStatusColumn, ix.CaseStepColumn })
            .Concat(ix.HasPortal ? new[] { ix.ApplicantActionColumn, ix.ApplicantColumn } : [])
            .Distinct().Order().ToList();
        var languages = (def.Metadata.Languages ?? []).Select(l => l.ToString().ToLowerInvariant()).ToList();
        void Setting(string name, string value) => ctx.Add("siteSetting", name, name, new { name, value });
        Setting($"VSD/{key}/CaseTable", caseTable);
        Setting($"VSD/{key}/DefaultLanguage", def.Metadata.DefaultLanguage?.ToString().ToLowerInvariant() ?? "en");
        Setting($"VSD/{key}/Languages", languages.Count > 0 ? string.Join(',', languages) : "en,ar");
        Setting($"VSD/{key}/HomePage", home);
        if (fileFields.Count > 0)
        {
            Setting($"VSD/{key}/MaxUploadSizeMb", fileFields.Max(f => f!.MaxSizeMb ?? 10).ToString(System.Globalization.CultureInfo.InvariantCulture));
            Setting($"VSD/{key}/AllowedFileTypes", string.Join(',', fileFields.SelectMany(f => f!.Accept ?? []).Distinct().Order()));
        }
        Setting($"Webapi/{caseTable}/enabled", "true");
        Setting($"Webapi/{caseTable}/fields", string.Join(',', webApiColumns));
        if (ix.HasPortal)
        {
            // Comments and attachments: notes on the applicant's request, created through the portal Web API.
            Setting("Webapi/annotation/enabled", "true");
            Setting("Webapi/annotation/fields", "subject,notetext,filename,mimetype,documentbody,objectid,objecttypecode,createdon");
        }

        // Bilingual content snippets.
        void Snippet(string name, LocalizedText? text)
        {
            if (text is null) return;
            if (string.IsNullOrWhiteSpace(text.Ar))
                ctx.Info("missingArabic", name, $"Snippet '{name}' has no Arabic text; English will be shown.");
            ctx.Add("contentSnippet", name, name, new { name, value = new { en = text.En, ar = text.Ar ?? text.En } });
        }
        Snippet($"{key}/title", def.Metadata.Name);
        Snippet($"{key}/description", def.Metadata.Description);
        foreach (var s in portalSteps) Snippet($"{key}/steps/{s.Id}", s.Name);
        foreach (var s in visibleStatuses) Snippet($"{key}/status/{s.Id}", s.Label);
        foreach (var (f, fl) in portalFields)
        {
            Snippet($"{key}/{f.Id}/{fl.Id}", fl.Label);
            if (fl.Help is not null) Snippet($"{key}/{f.Id}/{fl.Id}/help", fl.Help);
        }
    }

    protected override IEnumerable<GeneratedArtifact> ExtraArtifacts(GeneratorContext ctx)
    {
        JsonArray Specs(string kind) => new(ctx.Components.Where(c => c.Kind == kind).Select(c => (JsonNode?)c.Spec.DeepClone()).ToArray());
        yield return new GeneratedArtifact(Target, $"powerpages/{ctx.ServiceKey}/security.json",
            new JsonObject { ["webRoles"] = Specs("webRole"), ["tablePermissions"] = Specs("tablePermission") }.ToJsonString(ComponentJson.Indented));
        yield return new GeneratedArtifact(Target, $"powerpages/{ctx.ServiceKey}/pages.json",
            new JsonObject { ["pages"] = Specs("webPage"), ["multistepForms"] = Specs("multistepForm"), ["basicForms"] = Specs("basicForm") }.ToJsonString(ComponentJson.Indented));
        yield return new GeneratedArtifact(Target, $"powerpages/{ctx.ServiceKey}/content-snippets.json", Specs("contentSnippet").ToJsonString(ComponentJson.Indented));
        yield return new GeneratedArtifact(Target, $"powerpages/{ctx.ServiceKey}/site-settings.json", Specs("siteSetting").ToJsonString(ComponentJson.Indented));
    }
}
