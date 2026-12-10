using Vsd.Compiler.Generators;
using Vsd.Domain.Definition;

namespace Vsd.Compiler;

/// <summary>
/// Fills in the data model a designer user implies but never typed: a service built in the Forms tab has owned
/// fields (new columns) and no explicit tables. Before generating, this adds
/// <list type="bullet">
/// <item>the case table (<c>{prefix}_{service}case</c>, owned) when no table is marked as the case table;</item>
/// <item>an owned column for every owned form field whose column is not in the model yet (type from the field);</item>
/// <item>a local choice set for owned choice fields without one.</item>
/// </list>
/// Owned columns created with another publisher prefix (e.g. the designer's old default <c>new_</c>) are renamed to the
/// service prefix so they can be created. Works on a copy; the stored definition is untouched.
/// </summary>
public static class ImplicitDataModel
{
    public static ServiceDefinition Complete(ServiceDefinition source)
    {
        var def = DefinitionJson.Parse(DefinitionJson.Write(source));
        var prefix = Naming.Prefix(def);
        def.Data ??= new DataModel();
        def.Data.Tables ??= [];
        def.Data.Choices ??= [];

        var caseTable = def.Data.Tables.FirstOrDefault(t => t.IsCaseTable == true)
            ?? (def.Metadata.PrimaryTable is { } p ? def.Data.Tables.FirstOrDefault(t => Same(t.LogicalName, p)) : null);
        if (caseTable is null && string.IsNullOrWhiteSpace(def.Metadata.PrimaryTable))
        {
            caseTable = new DataTable
            {
                LogicalName = $"{prefix}_{Naming.Slug(def.Metadata.Id)}case",
                DisplayName = new LocalizedText { En = def.Metadata.Name.En, Ar = def.Metadata.Name.Ar },
                Mode = BindingMode.Owned,
                IsCaseTable = true,
                Ownership = Ownership.UserOrTeam,
                Columns = [],
            };
            def.Data.Tables.Insert(0, caseTable);
        }
        var caseName = caseTable?.LogicalName ?? def.Metadata.PrimaryTable;

        foreach (var form in def.Forms ?? [])
        {
            foreach (var field in (form.Sections ?? []).SelectMany(s => s.Fields ?? []))
            {
                var b = field.Binding;
                if (b is null || b.Mode != DataBindingMode.Owned || string.IsNullOrWhiteSpace(b.Column)) continue;
                b.Table ??= form.Table ?? caseName;
                if (b.Table is null) continue;
                b.Column = WithPrefix(b.Column, prefix);

                var table = def.Data.Tables.FirstOrDefault(t => Same(t.LogicalName, b.Table));
                if (table is null || table.Mode != BindingMode.Owned) continue;
                table.Columns ??= [];
                if (table.Columns.Any(c => Same(c.LogicalName, b.Column))) continue;
                if (ColumnFor(def, prefix, field, b.Column) is { } column) table.Columns.Add(column);
            }
        }
        return def;
    }

    private static DataColumn? ColumnFor(ServiceDefinition def, string prefix, Field field, string name)
    {
        var column = new DataColumn
        {
            LogicalName = name,
            DisplayName = field.Label is null ? null : new LocalizedText { En = field.Label.En, Ar = field.Label.Ar },
            Mode = BindingMode.Owned,
        };
        switch (field.Type)
        {
            case FieldType.Text:
                column.Type = ColumnType.String; column.MaxLength = 200; break;
            case FieldType.Email:
            case FieldType.Phone:
                column.Type = ColumnType.String; column.MaxLength = 100; break;
            case FieldType.Url:
                column.Type = ColumnType.String; column.MaxLength = 500; break;
            case FieldType.Multiline:
            case FieldType.Address:
                column.Type = ColumnType.Memo; column.MaxLength = 4000; break;
            case FieldType.Number:
                column.Type = ColumnType.Integer; break;
            case FieldType.Decimal:
                column.Type = ColumnType.Decimal; column.Precision = 2; break;
            case FieldType.Currency:
                column.Type = ColumnType.Money; break;
            case FieldType.Date:
                column.Type = ColumnType.Date; break;
            case FieldType.Datetime:
                column.Type = ColumnType.Datetime; break;
            case FieldType.Boolean:
                column.Type = ColumnType.Boolean; break;
            case FieldType.File:
                column.Type = ColumnType.File; break;
            case FieldType.Signature:
                column.Type = ColumnType.Image; break;
            case FieldType.Lookup when field.Lookup?.Table is { } target:
                column.Type = ColumnType.Lookup; column.LookupTable = target; break;
            case FieldType.Choice:
            case FieldType.MultiChoice:
                column.Type = field.Type == FieldType.Choice ? ColumnType.Choice : ColumnType.MultiChoice;
                column.ChoiceSetRef = field.OptionSetRef ?? EnsureChoiceSet(def, prefix, field, name);
                break;
            default:
                return null; // repeater, read-only info, lookup without a table: nothing to store
        }
        return column;
    }

    private static string EnsureChoiceSet(ServiceDefinition def, string prefix, Field field, string column)
    {
        var name = column;
        if (def.Data!.Choices!.Any(c => Same(c.Name, name))) return name;
        var options = (field.Options ?? []).Select((o, i) => new ChoiceOption
        {
            Value = 100000000 + i,
            Label = o.Label is null ? new LocalizedText { En = $"Option {i + 1}" } : new LocalizedText { En = o.Label.En, Ar = o.Label.Ar },
        }).ToList();
        if (options.Count == 0) options.Add(new ChoiceOption { Value = 100000000, Label = new LocalizedText { En = "Option 1" } });
        def.Data.Choices!.Add(new ChoiceSet { Name = name, IsGlobal = true, Mode = BindingMode.Owned, Options = options });
        return name;
    }

    /// <summary>"new_email" with prefix "vsd" -> "vsd_email". Names without a prefix get one.</summary>
    internal static string WithPrefix(string column, string prefix)
    {
        var i = column.IndexOf('_');
        var rest = i > 0 ? column[(i + 1)..] : column;
        return i > 0 && string.Equals(column[..i], prefix, StringComparison.OrdinalIgnoreCase) ? column.ToLowerInvariant() : $"{prefix}_{rest}".ToLowerInvariant();
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
