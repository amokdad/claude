using Vsd.Domain.Definition;

namespace Vsd.Dataverse;

/// <param name="Severity">error (deploy would fail or break the service) | warning (review needed) | info.</param>
/// <param name="Area">data | org.</param>
/// <param name="Target">What the item is about, e.g. vsd_tradelicense.vsd_expirydate.</param>
public sealed record DriftItem(string Severity, string Code, string Area, string Target, string Message, string? Expected = null, string? Actual = null);

public sealed record DriftReport(string Environment, DateTimeOffset SyncedAt, IReadOnlyList<DriftItem> Items)
{
    public int Errors => Items.Count(i => i.Severity == DriftDetector.Error);
    public int Warnings => Items.Count(i => i.Severity == DriftDetector.Warning);
}

/// <summary>
/// Compares a service definition with what an environment actually contains.
/// Follows the designer's rule: read everything, own only what we create, extend additively.
/// Bound objects must exist and keep the shape the design expects; owned objects must not collide
/// with something we do not own, and existing schema is never altered.
/// </summary>
public static class DriftDetector
{
    public const string Error = "error", Warning = "warning", Info = "info";

    public static IReadOnlyList<DriftItem> Detect(ServiceDefinition def, CatalogMetadata? metadata, OrgDirectory? org)
    {
        var items = new List<DriftItem>();
        if (metadata is not null) DetectData(def, metadata, items);
        if (org is not null) DetectOrg(def, org, items);
        return items;
    }

    // ---------- data ----------

    private static void DetectData(ServiceDefinition def, CatalogMetadata md, List<DriftItem> items)
    {
        var prefix = def.Data?.PublisherPrefix;
        foreach (var table in def.Data?.Tables ?? [])
        {
            var live = md.Table(table.LogicalName);
            if (table.Mode == BindingMode.Bound)
            {
                if (live is null)
                {
                    items.Add(new(Error, "boundTableMissing", "data", table.LogicalName, $"Bound table {table.LogicalName} does not exist in the environment."));
                    continue;
                }
            }
            else
            {
                if (!string.IsNullOrEmpty(prefix) && !table.LogicalName.StartsWith(prefix + "_", StringComparison.OrdinalIgnoreCase))
                    items.Add(new(Warning, "ownedPrefix", "data", table.LogicalName, $"Owned table {table.LogicalName} does not use the publisher prefix {prefix}_."));
                if (live is not null)
                    items.Add(live.IsCustom
                        ? new(Info, "ownedExists", "data", table.LogicalName, $"Owned table {table.LogicalName} already exists (deployed before). Deploy only adds to it.")
                        : new(Error, "ownedCollision", "data", table.LogicalName, $"Owned table {table.LogicalName} collides with a system table. Bind it instead or rename."));
            }

            if (live is null || !live.HasDetail) continue;

            foreach (var col in table.Columns ?? [])
            {
                var mode = col.Mode ?? table.Mode;
                var target = $"{table.LogicalName}.{col.LogicalName}";
                var liveCol = live.Column(col.LogicalName);
                var expected = ColumnTypes.ToSchemaName(col.Type);

                if (mode == BindingMode.Bound)
                {
                    if (liveCol is null)
                    {
                        items.Add(new(Error, "boundColumnMissing", "data", target, $"Bound column {target} does not exist in the environment."));
                        continue;
                    }
                    if (liveCol.Type is not null && !SameType(expected, liveCol.Type))
                        items.Add(new(Warning, "columnTypeChanged", "data", target,
                            $"Column {target} is {Describe(liveCol)} in the environment but the design expects {expected}. The schema is not changed on deploy.",
                            expected, liveCol.Type));
                    if (col.Type == ColumnType.Lookup && !string.IsNullOrEmpty(col.LookupTable) && liveCol.Targets is { Count: > 0 } targets
                        && !targets.Contains(col.LookupTable, StringComparer.OrdinalIgnoreCase))
                        items.Add(new(Warning, "lookupTargetChanged", "data", target,
                            $"Lookup {target} points to {string.Join(", ", targets)}, not {col.LookupTable}.", col.LookupTable, string.Join(",", targets)));
                }
                else if (liveCol is not null)
                {
                    items.Add(liveCol.Type is not null && !SameType(expected, liveCol.Type)
                        ? new(Error, "ownedTypeConflict", "data", target,
                            $"Owned column {target} already exists as {liveCol.Type}. Deploy never changes an existing column's type.", expected, liveCol.Type)
                        : new(Info, "ownedExists", "data", target, $"Owned column {target} already exists (deployed before)."));
                }
            }
        }

        foreach (var choice in def.Data?.Choices ?? [])
        {
            if (choice.Mode != BindingMode.Bound) continue;
            var live = md.Choice(choice.Name);
            if (live is null)
            {
                items.Add(new(Error, "boundChoiceMissing", "data", choice.Name, $"Bound choice {choice.Name} does not exist in the environment."));
                continue;
            }
            foreach (var opt in choice.Options ?? [])
                if (live.Options.All(o => o.Value != opt.Value))
                    items.Add(new(Warning, "choiceOptionMissing", "data", $"{choice.Name}={opt.Value}",
                        $"Choice {choice.Name} has no option {opt.Value} ({opt.Label?.En}) in the environment."));
        }

        DetectStatusMappings(def, md, items);
    }

    private static void DetectStatusMappings(ServiceDefinition def, CatalogMetadata md, List<DriftItem> items)
    {
        var statuses = (def.Journey?.StatusModel ?? []).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var ownedTables = (def.Data?.Tables ?? []).Where(t => t.Mode == BindingMode.Owned).Select(t => t.LogicalName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var m in def.Data?.StatusMappings ?? [])
        {
            var column = string.IsNullOrEmpty(m.Column) ? "statuscode" : m.Column;
            var target = $"{m.Table}.{column}";
            if (!statuses.Contains(m.StatusId))
                items.Add(new(Error, "statusUnknown", "data", target, $"Status mapping refers to unknown journey status '{m.StatusId}'."));

            var liveCol = md.Table(m.Table)?.Column(column);
            if (liveCol is null)
            {
                // A column on a table the design owns will be created on deploy.
                if (!ownedTables.Contains(m.Table))
                    items.Add(new(Error, "statusColumnMissing", "data", target, $"Status mapping targets {target}, which does not exist in the environment."));
                continue;
            }

            var options = liveCol.Options ?? [];
            if (m.Mode == BindingMode.Bound)
            {
                if (m.Value is not long v)
                    items.Add(new(Error, "statusValueRequired", "data", target, $"Status '{m.StatusId}' reuses an existing option of {target} but names no value."));
                else if (options.All(o => o.Value != v))
                    items.Add(new(Error, "statusValueMissing", "data", target, $"{target} has no option {v} for status '{m.StatusId}'.", v.ToString(), null));
            }
            else
            {
                var en = m.Label?.En;
                var existing = options.FirstOrDefault(o => (m.Value is long v && o.Value == v)
                    || (!string.IsNullOrEmpty(en) && string.Equals(o.Label.En, en, StringComparison.OrdinalIgnoreCase)));
                if (existing is not null)
                    items.Add(new(Info, "statusOptionExists", "data", target,
                        $"Option '{existing.Label.En}' ({existing.Value}) already exists on {target}; it is reused, not added again."));
            }
        }
    }

    private static bool SameType(string expected, string actual) =>
        string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase)
        // The designer models auto numbers as text columns with a format.
        || (expected == "autoNumber" && actual == "string") || (expected == "string" && actual == "autoNumber");

    private static string Describe(CatalogColumn c) => c.Type switch
    {
        "date" => "Date only",
        "datetime" => "Date and time",
        _ => c.Type ?? c.DataverseType,
    };

    // ---------- org ----------

    private static void DetectOrg(ServiceDefinition def, OrgDirectory org, List<DriftItem> items)
    {
        static bool Has(IEnumerable<string> names, string? n) => n is not null && names.Contains(n, StringComparer.OrdinalIgnoreCase);
        var buNames = org.BusinessUnits.Select(b => b.Name).ToList();
        var teamNames = org.Teams.Select(t => t.Name).ToList();
        var roleNames = org.SecurityRoles.Select(r => r.Name).ToList();
        var webRoleNames = org.WebRoles.Select(r => r.Name).ToList();

        foreach (var bu in def.Org?.BusinessUnits ?? [])
        {
            var exists = bu.DataverseId is { } id ? org.BusinessUnits.Any(b => b.Id == id) : Has(buNames, bu.Name);
            if (bu.Mode == BindingMode.Bound && !exists)
                items.Add(new(Error, "boundBusinessUnitMissing", "org", bu.Id, $"Bound business unit '{bu.Name}' does not exist in the environment."));
            else if (bu.Mode != BindingMode.Bound && exists)
                items.Add(new(Warning, "ownedBusinessUnitExists", "org", bu.Id, $"Business unit '{bu.Name}' already exists. Bind it instead of creating a duplicate."));
        }

        foreach (var team in def.Org?.Teams ?? [])
        {
            var exists = team.DataverseId is { } id ? org.Teams.Any(t => t.Id == id) : Has(teamNames, team.Name);
            if (team.Mode == BindingMode.Bound && !exists)
                items.Add(new(Error, "boundTeamMissing", "org", team.Id, $"Bound team '{team.Name}' does not exist in the environment."));
            else if (team.Mode != BindingMode.Bound && exists)
                items.Add(new(Warning, "ownedTeamExists", "org", team.Id, $"Team '{team.Name}' already exists. Bind it instead of creating a duplicate."));
        }

        foreach (var role in def.Org?.Roles ?? [])
        {
            var bound = role.Mode == BindingMode.Bound;
            foreach (var sr in role.DataverseSecurityRoles ?? [])
                if (!Has(roleNames, sr))
                    items.Add(bound
                        ? new(Error, "securityRoleMissing", "org", role.Id, $"Security role '{sr}' (role {role.Id}) does not exist in the environment.")
                        : new(Info, "securityRoleCreated", "org", role.Id, $"Security role '{sr}' will be created on deploy."));
            foreach (var wr in role.WebRoles ?? [])
                if (!Has(webRoleNames, wr))
                    items.Add(bound
                        ? new(Error, "webRoleMissing", "org", role.Id, $"Web role '{wr}' (role {role.Id}) does not exist in the environment.")
                        : new(Info, "webRoleCreated", "org", role.Id, $"Web role '{wr}' will be created on deploy."));
        }

        foreach (var user in def.Org?.Users ?? [])
        {
            var exists = user.DataverseId is { } id
                ? org.Users.Any(u => u.Id == id)
                : org.Users.Any(u => string.Equals(u.Name, user.Name, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(user.Email) && string.Equals(u.Email, user.Email, StringComparison.OrdinalIgnoreCase)));
            if (!exists)
                items.Add(new(Warning, "userMissing", "org", user.Id, $"User '{user.Name}' was not found in the environment. Users are never created by deploy."));
        }
    }
}
