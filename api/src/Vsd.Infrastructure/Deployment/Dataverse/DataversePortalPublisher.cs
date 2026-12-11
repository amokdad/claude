using System.Security;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;
using Vsd.Compiler.Components;

namespace Vsd.Infrastructure.Deployment.Dataverse;

/// <summary>
/// The part of a real deploy that used to need <c>pac</c>: Dataverse main forms (model-driven back office and the
/// forms Power Pages renders) and Power Pages site content in the enhanced data model (powerpagecomponent):
/// web roles, table permissions, basic forms, one page per portal step, site settings and content snippets.
/// Everything is matched by name and created or updated, so a re-run is safe.
/// </summary>
public sealed class DataversePortalPublisher(IDataverseRequestExecutor executor, string? solution, Func<string, Task> log)
{
    // powerpagecomponenttype values (Dataverse reference: powerpagecomponent).
    private const int PublishingState = 1, WebPage = 2, ContentSnippet = 7, SiteSetting = 9, PageAccessRule = 10, WebRole = 11, BasicForm = 15, TablePermission = 18;
    private const string AuthenticatedUsers = "Authenticated Users", AnonymousUsers = "Anonymous Users";
    private const int MainForm = 2, English = 1033, Arabic = 1025;

    // Control class ids of the classic form editor, by column type.
    private static readonly Dictionary<string, string> ControlClass = new(StringComparer.OrdinalIgnoreCase)
    {
        ["String"] = "{4273EDBD-AC1D-40d3-9FB2-095C621B552D}",
        ["Memo"] = "{E0DECE4B-6FC8-4a8f-A065-082708572369}",
        ["Picklist"] = "{3EF39988-22BB-4f0b-BBBE-64B5A3748AEE}",
        ["MultiSelectPicklist"] = "{4AA28AB7-9C13-4F57-A73D-AD894D048B5F}",
        ["Boolean"] = "{B0C6723A-8503-4fd7-BB28-C8A06AC933C2}",
        ["DateTime"] = "{5B773807-9FB2-42db-97C3-7A91EFF8ADFF}",
        ["Integer"] = "{C6D124CA-7EDA-4a60-AEA9-7FB8D318B68F}",
        ["Decimal"] = "{C3EFE0C3-0EC6-42be-8349-CBD9079DFD8E}",
        ["Money"] = "{533B9E00-756B-4312-95A0-DC888637AC78}",
        ["Lookup"] = "{270BD3DB-D9AF-4782-9025-509E298DEC0A}",
    };

    public sealed record FormField(string Column, string? Label, bool Required = false, bool ReadOnly = false);

    /// <summary>An HTML web resource shown at the top of a tab (e.g. the work item action panel).</summary>
    public sealed record FormWebResource(string Name, Guid Id, string Label, int Rows);

    public sealed record FormTab(string Name, string Label, IReadOnlyList<FormField> Fields, FormWebResource? WebResource = null);

    // ---------------- Dataverse main forms ----------------

    /// <summary>Main forms for model-driven "form" components and for every portal form.</summary>
    public async Task PublishFormsAsync(IReadOnlyList<DeploymentComponent> desired, CancellationToken ct, IReadOnlyDictionary<string, Guid>? webResources = null)
    {
        foreach (var c in desired.Where(c => c.Target == "modeldriven" && c.Kind == "form" && !c.IsBound))
        {
            var table = (string?)c.Spec["table"];
            if (table is null) continue;
            var name = (string?)c.Spec["name"]?["en"] ?? c.DisplayName;
            var tabs = (c.Spec["tabs"] as JsonArray ?? []).OfType<JsonObject>().Select(t => new FormTab(
                (string?)t["name"] ?? "general",
                (string?)t["label"]?["en"] ?? "General",
                Fields(t["fields"]),
                t["webResource"] is JsonObject wr && (string?)wr["name"] is { } wrName && webResources?.GetValueOrDefault(wrName) is { } wrId && wrId != Guid.Empty
                    ? new FormWebResource(wrName, wrId, (string?)wr["label"]?["en"] ?? "Actions", (int?)wr["rows"] ?? 10)
                    : null)).ToList();
            await TryAsync($"form {table} \"{name}\"", () => UpsertMainFormAsync(table, name, tabs, ct));
        }
        foreach (var c in desired.Where(c => c.Target == "powerpages" && c.Kind is "basicForm" or "multistepForm"))
        {
            if (PortalForm(c) is not { } f || f.Tabs.Sum(t => t.Fields.Count) == 0) continue;
            await TryAsync($"form {f.Table} \"{f.SystemFormName}\"", () => UpsertMainFormAsync(f.Table, f.SystemFormName, f.Tabs, ct));
        }
    }

    /// <summary>A form that can't be written is reported in the log; the rest of the deploy carries on.</summary>
    private async Task TryAsync(string what, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await log($"Could not write {what}: {ex.Message}");
        }
    }

    private static IReadOnlyList<FormField> Fields(JsonNode? fields) =>
        (fields as JsonArray ?? []).OfType<JsonObject>()
            .Where(f => (string?)f["column"] is not null)
            .Select(f => new FormField((string)f["column"]!, (string?)f["label"]?["en"], (bool?)f["required"] ?? false, (bool?)f["readOnly"] ?? false))
            .ToList();

    private sealed record PortalFormInfo(string Name, string Table, string SystemFormName, string Mode, IReadOnlyList<FormTab> Tabs, string Title,
        bool AllowAnonymous = false, string? RecordIdParameter = null, string? AssociatePortalUser = null);

    private static PortalFormInfo? PortalForm(DeploymentComponent c)
    {
        var table = (string?)c.Spec["table"];
        if (table is null) return null;
        var name = (string?)c.Spec["name"] ?? c.Key;
        var title = (string?)c.Spec["title"]?["en"] ?? c.DisplayName;
        var tabs = c.Kind == "multistepForm"
            ? (c.Spec["steps"] as JsonArray ?? []).OfType<JsonObject>()
                .Select(s => new FormTab((string?)s["id"] ?? "step", (string?)s["title"]?["en"] ?? "Details", Fields(s["fields"]))).ToList()
            : [new FormTab("general", title, Fields(c.Spec["fields"]))];
        return new PortalFormInfo(name, table, $"{title} (portal)", (string?)c.Spec["mode"] ?? "Insert", tabs, title, (bool?)c.Spec["allowAnonymous"] == true,
            (string?)c.Spec["recordSource"]?["parameter"], (string?)c.Spec["associatePortalUser"]);
    }

    /// <summary>Creates or replaces a main form by table + name. Fields are laid out one per row, by tab and section.</summary>
    public async Task UpsertMainFormAsync(string table, string name, IReadOnlyList<FormTab> tabs, CancellationToken ct)
    {
        var types = await ColumnTypesAsync(table, ct);
        var xml = FormXml(tabs, types);
        var q = new QueryExpression("systemform") { ColumnSet = new ColumnSet("formid"), TopCount = 1 };
        q.Criteria.AddCondition("objecttypecode", ConditionOperator.Equal, table);
        q.Criteria.AddCondition("name", ConditionOperator.Equal, name);
        q.Criteria.AddCondition("type", ConditionOperator.Equal, MainForm);
        var existing = ((RetrieveMultipleResponse)await executor.ExecuteAsync(new RetrieveMultipleRequest { Query = q }, ct)).EntityCollection.Entities.FirstOrDefault();
        if (existing is not null)
        {
            await executor.ExecuteAsync(new UpdateRequest { Target = new Entity("systemform", existing.Id) { ["formxml"] = xml } }, ct);
            await log($"Updated form {table} \"{name}\"");
            return;
        }
        var create = new CreateRequest
        {
            Target = new Entity("systemform")
            {
                ["name"] = name,
                ["objecttypecode"] = table,
                ["type"] = new OptionSetValue(MainForm),
                ["formxml"] = xml,
                ["description"] = "Generated by Visual Service Designer",
            },
        };
        if (solution is not null) create["SolutionUniqueName"] = solution;
        await executor.ExecuteAsync(create, ct);
        await log($"Created form {table} \"{name}\"");
    }

    private async Task<Dictionary<string, string>> ColumnTypesAsync(string table, CancellationToken ct)
    {
        var res = (RetrieveEntityResponse)await executor.ExecuteAsync(new RetrieveEntityRequest
        {
            LogicalName = table,
            EntityFilters = Microsoft.Xrm.Sdk.Metadata.EntityFilters.Attributes,
        }, ct);
        return (res.EntityMetadata.Attributes ?? [])
            .Where(a => a.LogicalName is not null && a.AttributeType is not null)
            .ToDictionary(a => a.LogicalName, a => a.AttributeType!.Value.ToString(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Classic form XML: one tab per designer section, one column, one field per row.</summary>
    public static string FormXml(IReadOnlyList<FormTab> tabs, IReadOnlyDictionary<string, string> columnTypes)
    {
        static XElement Labels(string text) => new("labels", new XElement("label", new XAttribute("description", text), new XAttribute("languagecode", English)));
        static string Id() => $"{{{Guid.NewGuid()}}}";

        var tabElements = tabs.Where(t => t.Fields.Count > 0 || t.WebResource is not null).Select(t => new XElement("tab",
            new XAttribute("name", t.Name), new XAttribute("id", Id()), new XAttribute("verticallayout", "true"),
            new XAttribute("expanded", "true"), new XAttribute("showlabel", "true"),
            Labels(t.Label),
            new XElement("columns", new XElement("column", new XAttribute("width", "100%"),
                new XElement("sections", new XElement("section",
                    new XAttribute("name", $"{t.Name}_section"), new XAttribute("id", Id()), new XAttribute("showlabel", "false"),
                    new XAttribute("showbar", "false"), new XAttribute("columns", "1"), new XAttribute("labelwidth", "115"),
                    new XAttribute("celllabelposition", "Left"),
                    Labels(t.Label),
                    new XElement("rows", WebResourceRows(t.WebResource), t.Fields
                        .Where(f => columnTypes.ContainsKey(f.Column))
                        .Select(f => new XElement("row", new XElement("cell",
                            new XAttribute("id", Id()), new XAttribute("showlabel", "true"),
                            Labels(f.Label ?? f.Column),
                            new XElement("control",
                                new XAttribute("id", f.Column),
                                new XAttribute("classid", ControlClass.GetValueOrDefault(columnTypes[f.Column], ControlClass["String"])),
                                new XAttribute("datafieldname", f.Column),
                                new XAttribute("disabled", f.ReadOnly ? "true" : "false")))))))))))).ToList();
        if (tabElements.Count == 0)
            tabElements.Add(new XElement("tab", new XAttribute("name", "general"), new XAttribute("id", Id()), new XAttribute("showlabel", "false"),
                Labels("General"), new XElement("columns", new XElement("column", new XAttribute("width", "100%"),
                    new XElement("sections", new XElement("section", new XAttribute("name", "general_section"), new XAttribute("id", Id()),
                        new XAttribute("showlabel", "false"), new XAttribute("columns", "1"), Labels("General"), new XElement("rows")))))));
        return new XElement("form", new XElement("tabs", tabElements)).ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>One cell spanning <c>Rows</c> rows with the web resource control, then the empty rows it spans.</summary>
    private static IEnumerable<XElement> WebResourceRows(FormWebResource? w)
    {
        if (w is null) yield break;
        yield return new XElement("row", new XElement("cell",
            new XAttribute("id", $"{{{Guid.NewGuid()}}}"), new XAttribute("showlabel", "false"), new XAttribute("rowspan", w.Rows), new XAttribute("colspan", "1"), new XAttribute("auto", "false"),
            new XElement("labels", new XElement("label", new XAttribute("description", w.Label), new XAttribute("languagecode", English))),
            new XElement("control",
                new XAttribute("id", "WebResource_" + new string(w.Name.Where(char.IsLetterOrDigit).ToArray())),
                new XAttribute("classid", WebResourceControl),
                new XElement("parameters",
                    new XElement("Url", w.Name),
                    new XElement("PassParameters", "true"),
                    new XElement("Security", "false"),
                    new XElement("Scrolling", "auto"),
                    new XElement("Border", "false"),
                    new XElement("ShowOnMobileClient", "true"),
                    new XElement("WebResourceId", w.Id.ToString("B").ToUpperInvariant())))));
        for (var i = 1; i < w.Rows; i++) yield return new XElement("row");
    }

    private const string WebResourceControl = "{9FDF5F91-88B1-47f4-AD53-C11EFC01A01D}";

    // ---------------- Power Pages (enhanced data model) ----------------

    public async Task PublishSiteAsync(Guid siteId, string? siteName, IReadOnlyList<DeploymentComponent> desired, CancellationToken ct)
    {
        var pp = desired.Where(c => c.Target == "powerpages").ToList();
        if (pp.Count == 0) return;
        await log($"Publishing portal content to Power Pages site {siteName ?? siteId.ToString()}");
        var site = new EntityReference("powerpagesite", siteId);

        // Web roles: designed ones plus the built-in Authenticated Users role used by default.
        var roles = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in await ListAsync(siteId, WebRole, ct))
        {
            roles[r.Name] = r.Id;
            // The site's built-in roles are found by their flag, whatever they were renamed to.
            if ((bool?)r.Content?["authenticatedusersrole"] == true) roles[AuthenticatedUsers] = r.Id;
            if ((bool?)r.Content?["anonymoususersrole"] == true) roles[AnonymousUsers] = r.Id;
        }
        foreach (var c in pp.Where(c => c.Kind == "webRole"))
        {
            var name = (string?)c.Spec["name"] ?? c.Key;
            roles[name] = await UpsertAsync(site, WebRole, name, null, new JsonObject
            {
                ["authenticatedusersrole"] = false,
                ["anonymoususersrole"] = false,
                ["description"] = "Generated by Visual Service Designer",
            }, ct);
        }
        Guid? Role(string name) => roles.TryGetValue(name, out var id) ? id : null;

        // Table permissions: designed ones, plus create (+ read own) for every portal form's table that has none.
        var permissions = pp.Where(c => c.Kind == "tablePermission").Select(c => (
            Name: (string?)c.Spec["name"] ?? c.Key,
            Table: (string?)c.Spec["table"],
            Scope: (int?)c.Spec["scopeValue"] ?? 756150000,
            Privileges: (c.Spec["privileges"] as JsonArray ?? []).Select(p => (string?)p).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase),
            Roles: (c.Spec["webRoles"] as JsonArray ?? []).Select(p => (string?)p).OfType<string>().ToList())).ToList();
        var forms = pp.Where(c => c.Kind is "basicForm" or "multistepForm").Select(PortalForm).OfType<PortalFormInfo>().ToList();
        foreach (var table in forms.Where(f => f.Mode != "ReadOnly").Select(f => f.Table).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (permissions.Any(p => string.Equals(p.Table, table, StringComparison.OrdinalIgnoreCase) && p.Privileges.Contains("Create"))) continue;
            // A public form (no sign-in) lets anonymous visitors create too.
            var anonymous = forms.Any(f => f.AllowAnonymous && string.Equals(f.Table, table, StringComparison.OrdinalIgnoreCase));
            permissions.Add(($"{table} - portal create", table, 756150000, new HashSet<string>(["Create"], StringComparer.OrdinalIgnoreCase),
                anonymous ? [AuthenticatedUsers, AnonymousUsers] : [AuthenticatedUsers]));
        }
        if (forms.Any(f => f.AllowAnonymous) && Role(AnonymousUsers) is null)
            await log("The site has no Anonymous Users web role: the public form will ask visitors to sign in.");
        foreach (var p in permissions.Where(p => p.Table is not null))
        {
            var roleIds = p.Roles.Select(Role).OfType<Guid>().ToList();
            var id = await UpsertAsync(site, TablePermission, p.Name, null, new JsonObject
            {
                ["entityname"] = p.Name,
                ["entitylogicalname"] = p.Table,
                ["scope"] = p.Scope,
                ["read"] = p.Privileges.Contains("Read"),
                ["write"] = p.Privileges.Contains("Write"),
                ["create"] = p.Privileges.Contains("Create"),
                ["delete"] = p.Privileges.Contains("Delete"),
                ["append"] = p.Privileges.Contains("Append"),
                ["appendto"] = p.Privileges.Contains("AppendTo"),
                ["adx_entitypermission_webrole"] = new JsonArray(roleIds.Select(r => (JsonNode?)r.ToString()).ToArray()),
            }, ct);
            await AssociateAsync(id, roleIds, ct);
        }

        // Basic forms (multistep forms are published as one basic form over all their steps for now). A form on a later
        // step opens the request named by the page's ?id=; a create form links the new request to the signed-in contact
        // so it shows in "My requests".
        var formOptions = await EntityFormOptionsAsync(ct);
        var listPage = pp.Where(c => c.Kind == "webPage" && (string?)c.Spec["template"] == "MyRequests")
            .Select(c => SitePath((string?)c.Spec["parent"], (string?)c.Spec["partialUrl"])).FirstOrDefault();
        foreach (var f in forms)
        {
            var success = f.Mode == "Insert"
                ? "<p>Thank you. Your request was submitted.</p>"
                : "<p>Thank you. Your request was sent back to the team.</p>";
            if (listPage is not null && !f.AllowAnonymous)
                success += $"<p><a href=\"{listPage}\">My requests</a></p>";
            else if (listPage is not null)
                success += $"<p>Signed in? Follow it in <a href=\"{listPage}\">My requests</a>.</p>";
            var content = new JsonObject
            {
                ["name"] = f.Name,
                ["entityname"] = f.Table,
                ["formname"] = f.SystemFormName,
                ["mode"] = f.Mode switch { "Edit" => 100000001, "ReadOnly" => 100000002, _ => 100000000 },
                ["entitypermissionsenabled"] = true,
                ["onsuccess"] = formOptions.Option("onsuccess", "message", 756150000), // display a success message
                ["successmessage"] = success,
                ["hidecaptcha"] = !f.AllowAnonymous, // anonymous visitors get a captcha
            };
            if (f.RecordIdParameter is { } parameter)
            {
                content["entitysourcetype"] = formOptions.Option("entitysourcetype", "query", 756150000);
                content["recordidquerystringparametername"] = parameter;
            }
            if (f.AssociatePortalUser is { } lookup)
            {
                content["associatecurrentportaluser"] = true;
                content["targetentityportaluserlookupattribute"] = lookup;
            }
            await UpsertAsync(site, BasicForm, f.Name, null, content, ct);
        }

        // Pages: one per portal step that has a form, under Home, cloned from the site's own Home page records.
        var pages = await ListAsync(siteId, WebPage, ct);
        var homeRoot = pages.FirstOrDefault(p => (bool?)p.Content?["isroot"] == true && (string?)p.Content?["partialurl"] == "/")
            ?? pages.FirstOrDefault(p => (bool?)p.Content?["isroot"] == true && p.Name == "Home");
        var homeLocalized = homeRoot is null
            ? new List<Component>()
            : pages.Where(p => (string?)p.Content?["rootwebpageid"] == homeRoot.Id.ToString()).ToList();
        var published = (await ListAsync(siteId, PublishingState, ct)).FirstOrDefault(s => s.Name == "Published")?.Id;
        if (homeRoot is null)
        {
            await log("No Home page found on the site: pages were not created (forms, permissions and roles were).");
        }
        else
        {
            var entitySets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            async Task<string> EntitySet(string table)
            {
                if (!entitySets.TryGetValue(table, out var set))
                {
                    try
                    {
                        var md = ((RetrieveEntityResponse)await executor.ExecuteAsync(new RetrieveEntityRequest { LogicalName = table, EntityFilters = Microsoft.Xrm.Sdk.Metadata.EntityFilters.Entity }, ct)).EntityMetadata;
                        set = md.EntitySetName ?? table + "s";
                    }
                    catch (Exception) when (!ct.IsCancellationRequested)
                    {
                        set = table + "s";
                    }
                    entitySets[table] = set;
                }
                return set;
            }

            async Task Page(DeploymentComponent page, string url, string title, string copy, bool isPublic, string what)
            {
                var rootContent = (homeRoot.Content?.DeepClone() as JsonObject) ?? [];
                rootContent["isroot"] = true;
                rootContent["parentpageid"] = homeRoot.Id.ToString();
                rootContent["partialurl"] = url;
                rootContent["title"] = title;
                rootContent["hiddenfromsitemap"] = (string?)page.Spec["template"] == "RequestDetails";
                rootContent["displayorder"] = 50;
                rootContent.Remove("rootwebpageid");
                rootContent["copy"] = "";
                if (published is { } pub) rootContent["publishingstateid"] = pub.ToString();
                var rootId = await UpsertAsync(site, WebPage, title, null, rootContent, ct, match: p => (bool?)p["isroot"] == true && (string?)p["partialurl"] == url);
                foreach (var loc in homeLocalized)
                {
                    var language = loc.Language;
                    var c = (loc.Content?.DeepClone() as JsonObject) ?? [];
                    c["isroot"] = false;
                    c["rootwebpageid"] = rootId.ToString();
                    c["parentpageid"] = homeRoot.Id.ToString();
                    c["partialurl"] = url;
                    c["title"] = title;
                    c["summary"] = "";
                    c["hiddenfromsitemap"] = rootContent["hiddenfromsitemap"]?.DeepClone();
                    c["copy"] = copy;
                    if (published is { } pub2) c["publishingstateid"] = pub2.ToString();
                    await UpsertAsync(site, WebPage, title, language, c, ct,
                        match: p => (bool?)p["isroot"] == false && (string?)p["rootwebpageid"] == rootId.ToString());
                }
                await RestrictToSignedInAsync(site, url, rootId, isPublic ? null : Role(AuthenticatedUsers), ct);
                await log(isPublic
                    ? $"Page /{url} on the portal shows {what} to everyone, signed in or not"
                    : $"Page /{url} on the portal shows {what} to signed-in users (others are sent to sign in)");
            }

            PortalTemplates.Dashboard? Dashboard(DeploymentComponent page, string entitySet)
            {
                var list = pp.FirstOrDefault(c => c.Kind == "webPage" && (string?)c.Spec["template"] == "MyRequests");
                var details = pp.FirstOrDefault(c => c.Kind == "webPage" && (string?)c.Spec["template"] == "RequestDetails");
                if (list is null || details is null) return null;
                return PortalTemplates.ReadDashboard(page.Spec["dashboard"] ?? list.Spec["dashboard"], entitySet, SitePath,
                    SitePath((string?)list.Spec["parent"], (string?)list.Spec["partialUrl"]),
                    SitePath((string?)details.Spec["parent"], (string?)details.Spec["partialUrl"]));
            }

            // Applicant dashboard pages: "My requests" and the read-only request page (Liquid; no form).
            var dashboardTable = pp.Where(c => c.Kind == "webPage" && c.Spec["dashboard"] is not null)
                .Select(c => (string?)c.Spec["dashboard"]?["caseTable"]).FirstOrDefault(t => t is not null);
            var dashboardSet = dashboardTable is null ? null : await EntitySet(dashboardTable);
            foreach (var page in pp.Where(c => c.Kind == "webPage" && (string?)c.Spec["template"] is "MyRequests" or "RequestDetails"))
            {
                if (dashboardSet is null || Dashboard(page, dashboardSet) is not { } d) continue;
                var title = (string?)page.Spec["title"]?["en"] ?? page.DisplayName;
                var url = SitePath((string?)page.Spec["parent"], (string?)page.Spec["partialUrl"]).TrimStart('/');
                var copy = (string?)page.Spec["template"] == "MyRequests"
                    ? PortalTemplates.MyRequests(d)
                    : PortalTemplates.RequestDetails(d, (page.Spec["fields"] as JsonArray ?? []).OfType<JsonObject>().Select(f => new PortalTemplates.Field(
                        (string?)f["column"] ?? "", (string?)f["label"]?["en"] ?? (string?)f["column"] ?? "",
                        (string?)f["label"]?["ar"] ?? (string?)f["label"]?["en"] ?? (string?)f["column"] ?? "", (string?)f["type"] ?? "Text"))
                        .Where(f => f.Column.Length > 0).ToList());
                await Page(page, url, title, copy, isPublic: false, (string?)page.Spec["template"] == "MyRequests" ? "the applicant's requests" : "one request (read-only)");
            }

            foreach (var page in pp.Where(c => c.Kind == "webPage" && c.Spec["form"] is not null))
            {
                var formKey = ((string?)page.Spec["form"])!.Split(':', 2).Last();
                var form = forms.FirstOrDefault(f => f.Name == formKey);
                if (form is null) continue;
                var title = (string?)page.Spec["title"]?["en"] ?? page.DisplayName;
                var partial = (string?)page.Spec["partialUrl"] ?? formKey;
                // Step pages sit directly under Home with a service-specific URL, e.g. /contact-us-submit. The prefix is
                // the whole service URL (the page's parent), so two services starting with the same word never share a page.
                var url = $"{ServiceUrl(page, form.Name)}-{partial}";
                var copy = $"<div class=\"container\"><h2>{SecurityElement.Escape(title)}</h2>{{% entityform name: '{form.Name}' %}}</div>";
                if ((bool?)page.Spec["returnsToRequest"] == true && dashboardSet is not null && Dashboard(page, dashboardSet) is { } d)
                {
                    var outcomes = (page.Spec["outcomes"] as JsonArray ?? []).OfType<JsonObject>().Select(o => new PortalTemplates.Outcome(
                        (string?)o["id"] ?? "", (string?)o["label"]?["en"] ?? (string?)o["id"] ?? "",
                        (string?)o["label"]?["ar"] ?? (string?)o["label"]?["en"] ?? (string?)o["id"] ?? "")).Where(o => o.Id.Length > 0).ToList();
                    copy += PortalTemplates.StepActions(d, (string?)page.Spec["stepId"] ?? "", form.Mode, outcomes);
                }
                var isPublic = form.AllowAnonymous && Role(AnonymousUsers) is not null;
                await Page(page, url, title, copy, isPublic, $"form '{form.Name}'");
            }
        }

        // Site settings and content snippets.
        foreach (var c in pp.Where(c => c.Kind == "siteSetting"))
        {
            var name = (string?)c.Spec["name"] ?? c.Key;
            await UpsertAsync(site, SiteSetting, name, null, new JsonObject { ["value"] = (string?)c.Spec["value"], ["description"] = "Visual Service Designer" }, ct);
        }
        var languages = homeLocalized.Select(l => l.Language).OfType<Guid>().Distinct().ToList();
        foreach (var c in pp.Where(c => c.Kind == "contentSnippet"))
        {
            var name = (string?)c.Spec["name"] ?? c.Key;
            IEnumerable<Guid?> snippetLanguages = languages.Count > 0 ? languages.Select(x => (Guid?)x).ToList() : new List<Guid?> { null };
            foreach (var language in snippetLanguages)
                await UpsertAsync(site, ContentSnippet, name, language, new JsonObject
                {
                    ["display_name"] = name,
                    ["type"] = 756150000,
                    ["value"] = (string?)c.Spec["value"]?["en"],
                }, ct);
        }
        await log("Portal content published. Clear the site cache (Power Pages > Sync, or /_services/about > Clear cache) if a page doesn't show yet.");
    }

    /// <summary>
    /// A page whose form needs a signed-in contact gets a Restrict Read rule for Authenticated Users, so an anonymous
    /// visitor is sent to sign in instead of seeing "You don't have the appropriate permissions". A public page has
    /// no such rule (one left from an earlier deploy is removed).
    /// </summary>
    private async Task RestrictToSignedInAsync(EntityReference site, string url, Guid page, Guid? authenticatedRole, CancellationToken ct)
    {
        var name = $"{url} - signed-in users";
        if (authenticatedRole is not { } role)
        {
            foreach (var old in (await ListAsync(site.Id, PageAccessRule, ct)).Where(r => r.Name == name))
                await executor.ExecuteAsync(new DeleteRequest { Target = new EntityReference("powerpagecomponent", old.Id) }, ct);
            return;
        }
        var id = await UpsertAsync(site, PageAccessRule, name, null, new JsonObject
        {
            ["name"] = name,
            ["right"] = 2, // Restrict Read
            ["scope"] = 1, // All content
            ["webpageid"] = page.ToString(),
            ["adx_webpageaccesscontrolrule_webrole"] = new JsonArray((JsonNode?)role.ToString()),
            ["description"] = "Generated by Visual Service Designer",
        }, ct);
        await AssociateAsync(id, [role], ct);
    }

    /// <summary>"/contact-request/" + "my-requests" (or "/contact-request/view-result/") -> "/contact-request-my-requests": pages sit under Home.</summary>
    internal static string SitePath(string? parent, string? partial)
    {
        var p = (parent ?? "").Trim('/');
        var x = (partial ?? "").Trim('/');
        return "/" + (p.Length == 0 ? x : x.Length == 0 ? p : $"{p}-{x}");
    }

    /// <summary>A generator page path ("/contact-request/view-result/") as the site URL.</summary>
    internal static string? SitePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var parts = path.Trim('/').Split('/', 2);
        return SitePath(parts[0], parts.Length > 1 ? parts[1] : null);
    }

    /// <summary>Option values of the basic form table (mspp_entityform), read once by label so they match the environment.</summary>
    internal sealed class FormOptions(Dictionary<string, List<(int Value, string Label)>> options)
    {
        public int Option(string column, string labelContains, int fallback) =>
            options.TryGetValue(column, out var list) && list.FirstOrDefault(o => o.Label.Contains(labelContains, StringComparison.OrdinalIgnoreCase)) is { Label: not null } hit
                ? hit.Value
                : fallback;
    }

    private async Task<FormOptions> EntityFormOptionsAsync(CancellationToken ct)
    {
        var map = new Dictionary<string, List<(int, string)>>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var res = (RetrieveEntityResponse)await executor.ExecuteAsync(new RetrieveEntityRequest { LogicalName = "mspp_entityform", EntityFilters = Microsoft.Xrm.Sdk.Metadata.EntityFilters.Attributes }, ct);
            foreach (var a in (res.EntityMetadata.Attributes ?? []).OfType<Microsoft.Xrm.Sdk.Metadata.PicklistAttributeMetadata>())
            {
                var name = a.LogicalName.StartsWith("mspp_", StringComparison.Ordinal) ? a.LogicalName[5..] : a.LogicalName;
                map[name] = (a.OptionSet?.Options ?? []).Where(o => o.Value is not null)
                    .Select(o => (o.Value!.Value, o.Label?.UserLocalizedLabel?.Label ?? o.Label?.LocalizedLabels.FirstOrDefault()?.Label ?? "")).ToList();
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // older sites: the documented defaults below
        }
        return new FormOptions(map);
    }

    /// <summary>The service's URL segment: the step page's parent (e.g. "/contact-us/"), else the (service-prefixed) form name.</summary>
    internal static string ServiceUrl(DeploymentComponent page, string formName)
    {
        var parent = ((string?)page.Spec["parent"])?.Trim('/');
        return !string.IsNullOrEmpty(parent) && !parent.Contains('/') ? parent : formName;
    }

    private sealed record Component(Guid Id, string Name, Guid? Language, JsonObject? Content);

    private async Task<List<Component>> ListAsync(Guid siteId, int type, CancellationToken ct)
    {
        var q = new QueryExpression("powerpagecomponent") { ColumnSet = new ColumnSet("name", "content", "powerpagesitelanguageid") };
        q.Criteria.AddCondition("powerpagesiteid", ConditionOperator.Equal, siteId);
        q.Criteria.AddCondition("powerpagecomponenttype", ConditionOperator.Equal, type);
        var res = (RetrieveMultipleResponse)await executor.ExecuteAsync(new RetrieveMultipleRequest { Query = q }, ct);
        return res.EntityCollection.Entities.Select(e =>
        {
            JsonObject? content = null;
            try { content = JsonNode.Parse(e.GetAttributeValue<string>("content") ?? "{}") as JsonObject; } catch (Exception) { /* not JSON */ }
            return new Component(e.Id, e.GetAttributeValue<string>("name") ?? "", e.GetAttributeValue<EntityReference>("powerpagesitelanguageid")?.Id, content);
        }).ToList();
    }

    private async Task<Guid> UpsertAsync(EntityReference site, int type, string name, Guid? language, JsonObject content, CancellationToken ct, Func<JsonObject, bool>? match = null)
    {
        var existing = (await ListAsync(site.Id, type, ct)).FirstOrDefault(c =>
            (match is null ? string.Equals(c.Name, name, StringComparison.Ordinal) : c.Content is { } cc && match(cc))
            && (language is null || c.Language == language));
        if (existing is not null)
        {
            // Keep properties the designer doesn't manage.
            var merged = existing.Content?.DeepClone() as JsonObject ?? [];
            foreach (var (k, v) in content) merged[k] = v?.DeepClone();
            await executor.ExecuteAsync(new UpdateRequest { Target = new Entity("powerpagecomponent", existing.Id) { ["content"] = merged.ToJsonString() } }, ct);
            return existing.Id;
        }
        var entity = new Entity("powerpagecomponent")
        {
            ["name"] = name,
            ["powerpagecomponenttype"] = new OptionSetValue(type),
            ["powerpagesiteid"] = site,
            ["content"] = content.ToJsonString(),
        };
        if (language is { } l) entity["powerpagesitelanguageid"] = new EntityReference("powerpagesitelanguage", l);
        var create = new CreateRequest { Target = entity };
        if (solution is not null) create["SolutionUniqueName"] = solution;
        var res = (CreateResponse)await executor.ExecuteAsync(create, ct);
        return res.id;
    }

    private async Task AssociateAsync(Guid permission, IReadOnlyList<Guid> roles, CancellationToken ct)
    {
        if (roles.Count == 0) return;
        try
        {
            await executor.ExecuteAsync(new AssociateRequest
            {
                Target = new EntityReference("powerpagecomponent", permission),
                Relationship = new Relationship("powerpagecomponent_powerpagecomponent") { PrimaryEntityRole = EntityRole.Referencing },
                RelatedEntities = new EntityReferenceCollection(roles.Select(r => new EntityReference("powerpagecomponent", r)).ToList()),
            }, ct);
        }
        catch (Exception ex) when (ex.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase))
        {
            // already linked
        }
    }
}
