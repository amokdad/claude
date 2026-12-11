using Vsd.Domain.Definition;

namespace Vsd.Compiler.Generators;

/// <summary>Lookups over a definition shared by the generators (tables, forms, bound columns, journey order).</summary>
internal sealed class ServiceIndex
{
    public ServiceIndex(ServiceDefinition def)
    {
        Definition = def;
        Prefix = Naming.Prefix(def);
        Tables = def.Data?.Tables ?? [];
        TableByName = Tables.Where(t => t.LogicalName is not null)
            .GroupBy(t => t.LogicalName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        CaseTable = Tables.FirstOrDefault(t => t.IsCaseTable == true)
            ?? (def.Metadata.PrimaryTable is { } p && TableByName.TryGetValue(p, out var pt) ? pt : null);
        CaseTableName = CaseTable?.LogicalName ?? def.Metadata.PrimaryTable ?? $"{Prefix}_{Naming.Slug(def.Metadata.Id)}case";
        Forms = (def.Forms ?? []).Where(f => f.Id is not null).GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First());
        Steps = def.Journey?.Steps ?? [];
        Transitions = def.Journey?.Transitions ?? [];

        var portalFormIds = Steps.Where(s => s.Channel == Channel.Portal && s.FormId is not null).Select(s => s.FormId).ToHashSet();
        var backofficeFormIds = Steps.Where(s => s.Channel != Channel.Portal && s.FormId is not null).Select(s => s.FormId).ToHashSet();
        PortalForms = Forms.Values.Where(f => f.Channel == Channel.Portal || (f.Channel is null && portalFormIds.Contains(f.Id))).ToList();
        BackofficeForms = Forms.Values.Where(f => f.Channel == Channel.Backoffice || (f.Channel is null && backofficeFormIds.Contains(f.Id) && !portalFormIds.Contains(f.Id))).ToList();
    }

    public ServiceDefinition Definition { get; }
    public string Prefix { get; }
    public IReadOnlyList<DataTable> Tables { get; }
    public IReadOnlyDictionary<string, DataTable> TableByName { get; }
    public DataTable? CaseTable { get; }
    public string CaseTableName { get; }
    public IReadOnlyDictionary<string, Form> Forms { get; }
    public IReadOnlyList<Step> Steps { get; }
    public IReadOnlyList<Transition> Transitions { get; }
    public IReadOnlyList<Form> PortalForms { get; }
    public IReadOnlyList<Form> BackofficeForms { get; }

    public string CaseVersionColumn => $"{Prefix}_serviceversion";
    public string CaseStepColumn => $"{Prefix}_currentstepid";
    public string CaseStatusColumn => $"{Prefix}_casestatus";
    public string StatusChoiceName => $"{Prefix}_{Naming.Slug(Definition.Metadata.Id)}status";

    /// <summary>Contact lookup on the case table: who applied on the portal ("My requests" filters on it).</summary>
    public string ApplicantColumn => $"{Prefix}_applicantid";

    /// <summary>Relationship contact -> case table behind <see cref="ApplicantColumn"/> (portal table permissions use it).</summary>
    public string ApplicantRelationship => $"{CaseTableName}_applicant";

    /// <summary>Written by the portal when the applicant finishes their step; the runtime completes it (ApplicantActionPlugin).</summary>
    public string ApplicantActionColumn => $"{Prefix}_applicantaction";

    /// <summary>True when applicants use the portal (any portal step).</summary>
    public bool HasPortal => Steps.Any(s => s.Channel == Channel.Portal);

    /// <summary>Primary/request-number column of the case table.</summary>
    public string CaseNumberColumn =>
        CaseTable?.PrimaryColumn
        ?? CaseTable?.Columns?.FirstOrDefault(c => c.Type == ColumnType.AutoNumber)?.LogicalName
        ?? $"{Prefix}_requestid";

    /// <summary>Option value per status id for the generated case status choice (stable across reorders).</summary>
    public IReadOnlyDictionary<string, long> StatusValues()
    {
        var used = new HashSet<long>();
        return (Definition.Journey?.StatusModel ?? []).Where(s => s.Id is not null).GroupBy(s => s.Id)
            .ToDictionary(g => g.Key, g => Naming.StableOptionValue(g.Key, used), StringComparer.Ordinal);
    }

    public static IEnumerable<Field> Fields(Form form) =>
        (form.Sections ?? []).SelectMany(s => s.Fields ?? []);

    /// <summary>The (table, column) a field writes to, or null for unbound fields.</summary>
    public static (string Table, string Column)? BoundColumn(Form form, Field field)
    {
        var b = field.Binding;
        if (b is null || b.Mode == DataBindingMode.Unbound || string.IsNullOrWhiteSpace(b.Column)) return null;
        var table = b.Table ?? form.Table;
        return string.IsNullOrWhiteSpace(table) ? null : (table, b.Column);
    }

    /// <summary>Label for a column: its own display name, else the label of a form field bound to it.</summary>
    public LocalizedText ColumnLabel(string table, DataColumn column)
    {
        if (column.DisplayName is { } dn) return dn;
        foreach (var f in Forms.Values)
            foreach (var fl in Fields(f))
                if (BoundColumn(f, fl) is { } bc && string.Equals(bc.Table, table, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(bc.Column, column.LogicalName, StringComparison.OrdinalIgnoreCase))
                    return fl.Label;
        return new LocalizedText { En = Naming.Humanize(column.LogicalName) };
    }

    /// <summary>Steps in journey order: breadth-first from the start step, ignoring loop-back edges.</summary>
    public IReadOnlyList<Step> OrderedSteps()
    {
        var byId = Steps.Where(s => s.Id is not null).GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First());
        var order = new List<Step>();
        var seen = new HashSet<string>();
        var queue = new Queue<string>();
        if (Definition.Journey?.StartStepId is { } start && byId.ContainsKey(start)) { queue.Enqueue(start); seen.Add(start); }
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            order.Add(byId[id]);
            foreach (var t in Transitions.Where(t => t.From == id && t.IsLoopBack != true).OrderBy(t => t.Priority ?? long.MaxValue))
                if (t.To is not null && byId.ContainsKey(t.To) && seen.Add(t.To)) queue.Enqueue(t.To);
        }
        order.AddRange(Steps.Where(s => s.Id is not null && !seen.Contains(s.Id)));
        return order;
    }
}
