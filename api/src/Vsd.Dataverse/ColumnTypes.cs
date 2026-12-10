namespace Vsd.Dataverse;

/// <summary>Maps Dataverse attribute types onto the definition's ColumnType values (schema enum, camelCase).</summary>
public static class ColumnTypes
{
    /// <param name="dataverseType">AttributeTypeName (e.g. StringType, MultiSelectPicklistType) or AttributeTypeCode (e.g. String).</param>
    public static string? FromDataverse(string dataverseType, bool dateOnly = false, bool autoNumber = false)
    {
        var t = dataverseType.EndsWith("Type", StringComparison.Ordinal) && dataverseType.Length > 4
            ? dataverseType[..^4]
            : dataverseType;
        return t.ToLowerInvariant() switch
        {
            "string" => autoNumber ? "autoNumber" : "string",
            "memo" => "memo",
            "integer" or "bigint" => "integer",
            "decimal" or "double" => "decimal",
            "money" => "money",
            "boolean" => "boolean",
            "datetime" => dateOnly ? "date" : "datetime",
            "picklist" or "state" or "status" => "choice",
            "multiselectpicklist" => "multiChoice",
            "lookup" or "customer" or "owner" => "lookup",
            "file" => "file",
            "image" => "image",
            _ => null,
        };
    }

    /// <summary>The definition's camelCase name for a generated ColumnType enum value.</summary>
    public static string ToSchemaName<TEnum>(TEnum value) where TEnum : struct, Enum
    {
        var s = value.ToString();
        return char.ToLowerInvariant(s[0]) + s[1..];
    }
}
