using Microsoft.Crm.Sdk.Messages;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;
using Microsoft.Xrm.Sdk.Query;

namespace Vsd.Dataverse;

/// <summary>
/// ServiceClient-based implementation for one environment. Creates the client lazily and reuses it
/// (ServiceClient is thread-safe for requests). Read-only: it never creates or changes anything.
/// </summary>
public sealed class DataverseConnector : IDataverseConnector, IDisposable
{
    private const int English = 1033, Arabic = 1025;
    private readonly string? _connectionString;
    private readonly Lazy<ServiceClient> _client;

    public DataverseConnector(string? connectionString)
    {
        _connectionString = connectionString;
        // PublicationOnly: a failed connect (e.g. a dropped token request) is retried next time instead of cached forever.
        _client = new Lazy<ServiceClient>(Connect, LazyThreadSafetyMode.PublicationOnly);
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_connectionString);

    public async Task<DataverseIdentity> WhoAmIAsync(CancellationToken ct = default)
    {
        var res = (WhoAmIResponse)await _client.Value.ExecuteAsync(new WhoAmIRequest(), ct);
        return new DataverseIdentity(res.UserId, res.OrganizationId, res.BusinessUnitId);
    }

    public async Task<IReadOnlyList<DataverseTableInfo>> ListTablesAsync(CancellationToken ct = default)
    {
        var req = new RetrieveAllEntitiesRequest { EntityFilters = EntityFilters.Entity, RetrieveAsIfPublished = true };
        var res = (RetrieveAllEntitiesResponse)await _client.Value.ExecuteAsync(req, ct);
        return res.EntityMetadata
            .Select(e => new DataverseTableInfo(e.LogicalName, e.DisplayName?.UserLocalizedLabel?.Label, e.IsCustomEntity ?? false))
            .OrderBy(t => t.LogicalName)
            .ToList();
    }

    public async Task<CatalogMetadata> ReadMetadataAsync(MetadataImportOptions options, CancellationToken ct = default)
    {
        var all = (RetrieveAllEntitiesResponse)await _client.Value.ExecuteAsync(
            new RetrieveAllEntitiesRequest { EntityFilters = EntityFilters.Entity, RetrieveAsIfPublished = true }, ct);

        var forms = options.IncludeForms ? await ReadFormsAsync(ct) : new Dictionary<string, List<CatalogForm>>();
        var tables = new List<CatalogTable>();
        foreach (var e in all.EntityMetadata.Where(e => e.IsIntersect != true).OrderBy(e => e.LogicalName))
        {
            var isCustom = e.IsCustomEntity ?? false;
            if (!options.WantsDetail(e.LogicalName, isCustom))
            {
                tables.Add(MapTable(e, hasDetail: false, [], [], []));
                continue;
            }
            var detail = (RetrieveEntityResponse)await _client.Value.ExecuteAsync(new RetrieveEntityRequest
            {
                LogicalName = e.LogicalName,
                EntityFilters = EntityFilters.Attributes | EntityFilters.Relationships,
                RetrieveAsIfPublished = true,
            }, ct);
            var m = detail.EntityMetadata;
            var columns = (m.Attributes ?? [])
                .Where(a => a.AttributeOf is null && a.IsValidForRead != false)
                .Select(MapColumn)
                .OrderBy(c => c.LogicalName)
                .ToList();
            tables.Add(MapTable(m, hasDetail: true, columns, MapRelationships(m), forms.GetValueOrDefault(m.LogicalName) ?? []));
        }

        var choicesRes = (RetrieveAllOptionSetsResponse)await _client.Value.ExecuteAsync(
            new RetrieveAllOptionSetsRequest { RetrieveAsIfPublished = true }, ct);
        var choices = choicesRes.OptionSetMetadata
            .OfType<OptionSetMetadata>()
            .Select(o => new CatalogChoice(o.Name, Label(o.DisplayName), o.IsCustomOptionSet ?? false, MapOptions(o.Options)))
            .OrderBy(c => c.Name)
            .ToList();

        return new CatalogMetadata(tables, choices);
    }

    public async Task<OrgDirectory> ReadOrgAsync(CancellationToken ct = default)
    {
        var bus = (await RetrieveAllAsync(new QueryExpression("businessunit") { ColumnSet = new ColumnSet("name", "parentbusinessunitid") }, ct))
            .Select(e => new OrgBusinessUnit(e.Id, e.GetAttributeValue<string>("name"), e.GetAttributeValue<EntityReference>("parentbusinessunitid")?.Id))
            .ToList();

        var members = (await RetrieveAllAsync(new QueryExpression("teammembership") { ColumnSet = new ColumnSet("teamid", "systemuserid") }, ct))
            .GroupBy(e => e.GetAttributeValue<Guid>("teamid"))
            .ToDictionary(g => g.Key, g => (IReadOnlyList<Guid>)g.Select(e => e.GetAttributeValue<Guid>("systemuserid")).ToList());

        var teams = (await RetrieveAllAsync(new QueryExpression("team")
            {
                ColumnSet = new ColumnSet("name", "teamtype", "businessunitid", "queueid", "azureactivedirectoryobjectid", "isdefault"),
                Criteria = { Conditions = { new ConditionExpression("isdefault", ConditionOperator.Equal, false) } },
            }, ct))
            .Select(e => new OrgTeam(
                e.Id,
                e.GetAttributeValue<string>("name"),
                (e.GetAttributeValue<OptionSetValue>("teamtype")?.Value ?? 0) switch { 1 => "access", 2 or 3 => "aadGroup", _ => "owner" },
                e.GetAttributeValue<EntityReference>("businessunitid")?.Id,
                e.GetAttributeValue<EntityReference>("queueid") is not null,
                e.Contains("azureactivedirectoryobjectid") ? e.GetAttributeValue<Guid>("azureactivedirectoryobjectid").ToString() : null,
                members.GetValueOrDefault(e.Id) ?? []))
            .ToList();

        // Roles are copied into every business unit; keep the root copies (parentrootroleid = roleid).
        var roles = (await RetrieveAllAsync(new QueryExpression("role") { ColumnSet = new ColumnSet("name", "parentrootroleid", "ismanaged") }, ct))
            .Where(e => e.GetAttributeValue<EntityReference>("parentrootroleid")?.Id is not Guid root || root == e.Id)
            .Select(e => new OrgSecurityRole(e.Id, e.GetAttributeValue<string>("name"), !e.GetAttributeValue<bool>("ismanaged")))
            .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderBy(r => r.Name)
            .ToList();

        var workload = await ReadWorkloadAsync(ct);
        var users = (await RetrieveAllAsync(new QueryExpression("systemuser")
            {
                ColumnSet = new ColumnSet("fullname", "internalemailaddress", "title", "businessunitid"),
                Criteria =
                {
                    Conditions =
                    {
                        new ConditionExpression("isdisabled", ConditionOperator.Equal, false),
                        new ConditionExpression("accessmode", ConditionOperator.NotIn, 3, 4, 5), // non-interactive, support, delegated admin
                    },
                },
            }, ct))
            .Select(e => new OrgUser(
                e.Id,
                e.GetAttributeValue<string>("fullname"),
                e.GetAttributeValue<string>("internalemailaddress"),
                e.GetAttributeValue<string>("title"),
                e.GetAttributeValue<EntityReference>("businessunitid")?.Id,
                workload.GetValueOrDefault(e.Id)))
            .OrderBy(u => u.Name)
            .ToList();

        return new OrgDirectory(bus, teams, roles, users, await ReadWebRolesAsync(ct));
    }

    // ---------- helpers ----------

    private async Task<Dictionary<string, List<CatalogForm>>> ReadFormsAsync(CancellationToken ct)
    {
        var q = new QueryExpression("systemform")
        {
            ColumnSet = new ColumnSet("name", "type", "objecttypecode"),
            Criteria = { Conditions = { new ConditionExpression("type", ConditionOperator.In, 2, 6, 7, 11) } },
        };
        return (await RetrieveAllAsync(q, ct))
            .GroupBy(e => e.GetAttributeValue<string>("objecttypecode") ?? "")
            .ToDictionary(
                g => g.Key,
                g => g.Select(e => new CatalogForm(e.Id, e.GetAttributeValue<string>("name"),
                    (e.GetAttributeValue<OptionSetValue>("type")?.Value ?? 0) switch { 2 => "main", 6 => "quickView", 7 => "quickCreate", 11 => "card", _ => "other" })).ToList(),
                StringComparer.OrdinalIgnoreCase);
    }

    private async Task<Dictionary<Guid, int>> ReadWorkloadAsync(CancellationToken ct)
    {
        const string fetch = """
            <fetch aggregate="true">
              <entity name="queueitem">
                <attribute name="queueitemid" alias="n" aggregate="count" />
                <attribute name="workerid" alias="w" groupby="true" />
                <filter><condition attribute="statecode" operator="eq" value="0" /></filter>
              </entity>
            </fetch>
            """;
        try
        {
            var res = await _client.Value.RetrieveMultipleAsync(new FetchExpression(fetch), ct);
            var map = new Dictionary<Guid, int>();
            foreach (var e in res.Entities)
            {
                if (e.GetAttributeValue<AliasedValue>("w")?.Value is EntityReference worker && e.GetAttributeValue<AliasedValue>("n")?.Value is int n)
                    map[worker.Id] = n;
            }
            return map;
        }
        catch (Exception)
        {
            return []; // Workload is best effort: queues may not be used in this environment.
        }
    }

    private async Task<IReadOnlyList<OrgWebRole>> ReadWebRolesAsync(CancellationToken ct)
    {
        // Power Pages enhanced data model first, then the standard (adx) model. Either may be missing.
        foreach (var (table, name, site) in new[] { ("mspp_webrole", "mspp_name", "mspp_websiteid"), ("adx_webrole", "adx_name", "adx_websiteid") })
        {
            try
            {
                var rows = await RetrieveAllAsync(new QueryExpression(table) { ColumnSet = new ColumnSet(name, site) }, ct);
                return rows.Select(e => new OrgWebRole(e.Id, e.GetAttributeValue<string>(name), e.GetAttributeValue<EntityReference>(site)?.Name))
                    .OrderBy(r => r.Name).ToList();
            }
            catch (Exception)
            {
                // table not installed in this environment
            }
        }
        return [];
    }

    private async Task<List<Entity>> RetrieveAllAsync(QueryExpression q, CancellationToken ct)
    {
        q.PageInfo = new PagingInfo { Count = 5000, PageNumber = 1 };
        var all = new List<Entity>();
        while (true)
        {
            var page = await _client.Value.RetrieveMultipleAsync(q, ct);
            all.AddRange(page.Entities);
            if (!page.MoreRecords) return all;
            q.PageInfo.PageNumber++;
            q.PageInfo.PagingCookie = page.PagingCookie;
        }
    }

    private static CatalogTable MapTable(EntityMetadata e, bool hasDetail, IReadOnlyList<CatalogColumn> columns, IReadOnlyList<CatalogRelationship> rels, IReadOnlyList<CatalogForm> forms) =>
        new(e.LogicalName, Label(e.DisplayName), e.IsCustomEntity ?? false, e.IsManaged ?? false,
            e.PrimaryIdAttribute, e.PrimaryNameAttribute,
            e.OwnershipType == OwnershipTypes.OrganizationOwned ? "organization" : "userOrTeam",
            hasDetail, columns, rels, forms);

    private static CatalogColumn MapColumn(AttributeMetadata a)
    {
        var typeName = a.AttributeTypeName?.Value ?? a.AttributeType?.ToString() ?? "Unknown";
        var auto = (a as StringAttributeMetadata)?.AutoNumberFormat;
        var dateOnly = (a as DateTimeAttributeMetadata)?.Format == DateTimeFormat.DateOnly;
        var optionSet = (a as EnumAttributeMetadata)?.OptionSet;
        var required = a.RequiredLevel?.Value is AttributeRequiredLevel.ApplicationRequired or AttributeRequiredLevel.SystemRequired;
        return new CatalogColumn(
            a.LogicalName,
            Label(a.DisplayName),
            typeName,
            ColumnTypes.FromDataverse(typeName, dateOnly, !string.IsNullOrEmpty(auto)),
            a.IsCustomAttribute ?? false,
            required,
            MaxLength: (a as StringAttributeMetadata)?.MaxLength ?? (a as MemoAttributeMetadata)?.MaxLength,
            Precision: (a as DecimalAttributeMetadata)?.Precision ?? (a as MoneyAttributeMetadata)?.Precision,
            Targets: (a as LookupAttributeMetadata)?.Targets,
            OptionSetName: optionSet?.Name,
            IsGlobalOptionSet: optionSet?.IsGlobal,
            Options: optionSet is null ? null : MapOptions(optionSet.Options),
            AutoNumberFormat: string.IsNullOrEmpty(auto) ? null : auto);
    }

    private static IReadOnlyList<CatalogRelationship> MapRelationships(EntityMetadata m)
    {
        var list = new List<CatalogRelationship>();
        list.AddRange((m.ManyToOneRelationships ?? []).Select(r => new CatalogRelationship(r.SchemaName, "manyToOne", r.ReferencedEntity, r.ReferencingAttribute)));
        list.AddRange((m.OneToManyRelationships ?? []).Select(r => new CatalogRelationship(r.SchemaName, "oneToMany", r.ReferencingEntity, r.ReferencingAttribute)));
        list.AddRange((m.ManyToManyRelationships ?? []).Select(r => new CatalogRelationship(r.SchemaName, "manyToMany",
            string.Equals(r.Entity1LogicalName, m.LogicalName, StringComparison.OrdinalIgnoreCase) ? r.Entity2LogicalName : r.Entity1LogicalName)));
        return list.OrderBy(r => r.SchemaName).ToList();
    }

    private static IReadOnlyList<CatalogOption> MapOptions(OptionMetadataCollection? options) =>
        (options?.AsEnumerable() ?? Enumerable.Empty<OptionMetadata>())
            .Where(o => o.Value.HasValue)
            .Select(o => new CatalogOption(o.Value!.Value, Label(o.Label), (o as StatusOptionMetadata)?.State))
            .ToList();

    private static CatalogLabel Label(Label? label)
    {
        if (label is null) return CatalogLabel.Empty;
        string? Pick(int lcid) => label.LocalizedLabels?.FirstOrDefault(l => l.LanguageCode == lcid)?.Label;
        return new CatalogLabel(Pick(English) ?? label.UserLocalizedLabel?.Label, Pick(Arabic));
    }

    private ServiceClient Connect()
    {
        if (!IsConfigured)
            throw new InvalidOperationException("Dataverse is not configured. Set Dataverse:ConnectionString or Dataverse:Environments.");
        if (ServiceClient.MaxConnectionTimeout < TimeSpan.FromMinutes(10)) ServiceClient.MaxConnectionTimeout = TimeSpan.FromMinutes(10);
        var client = new ServiceClient(_connectionString);
        if (!client.IsReady)
            throw new InvalidOperationException($"Could not connect to Dataverse: {client.LastError}");
        return client;
    }

    public void Dispose()
    {
        if (_client.IsValueCreated) _client.Value.Dispose();
    }
}
