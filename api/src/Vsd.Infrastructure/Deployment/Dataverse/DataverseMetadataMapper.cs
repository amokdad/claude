using System.Text.Json.Nodes;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;
using Vsd.Compiler.Components;
using Vsd.Compiler.Deployment;

namespace Vsd.Infrastructure.Deployment.Dataverse;

/// <summary>
/// Turns planned schema changes (choice, table, column, relationship) into Dataverse metadata requests.
/// Pure: no I/O, so the mapping is unit-tested without an environment.
/// </summary>
public static class DataverseMetadataMapper
{
    public const int English = 1033;
    public const int Arabic = 1025;

    public static readonly IReadOnlySet<string> SchemaKinds = new HashSet<string> { "choice", "table", "column", "relationship" };

    public static Label Localized(JsonNode? text, string fallback = "")
    {
        var en = (string?)text?["en"];
        var ar = (string?)text?["ar"];
        var label = new Label(string.IsNullOrWhiteSpace(en) ? fallback : en, English);
        if (!string.IsNullOrWhiteSpace(ar)) label.LocalizedLabels.Add(new LocalizedLabel(ar, Arabic));
        return label;
    }

    private static string? Str(JsonObject spec, string p) => spec[p] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>
    /// A whole number however the spec holds it: compiled specs carry CLR ints (TryGetValue&lt;long&gt; fails on those),
    /// specs read back from storage carry JSON elements.
    /// </summary>
    private static int? Int(JsonObject spec, string p) =>
        spec[p] is JsonValue v && long.TryParse(v.ToJsonString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) ? (int)n : null;

    private static bool Bool(JsonObject spec, string p) => spec[p] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    /// <summary>Requests for one change, in order. Empty when nothing needs to be sent (e.g. lookup columns are created by their relationship).</summary>
    public static IReadOnlyList<OrganizationRequest> Map(PlannedChange change, DeploymentComponent? component, string? solution)
    {
        var spec = component?.Spec ?? new JsonObject();
        var list = change.Kind switch
        {
            "choice" => Choice(change, spec),
            "table" => Table(change, spec),
            "column" => Column(change, spec),
            "relationship" => Relationship(change, spec),
            _ => throw new NotSupportedException($"{change.Kind} is not a schema component."),
        };
        if (solution is not null)
            foreach (var r in list.Where(r => r is CreateOptionSetRequest or CreateEntityRequest or CreateAttributeRequest or CreateOneToManyRequest or CreateManyToManyRequest))
                r["SolutionUniqueName"] = solution;
        return list;
    }

    private static List<OrganizationRequest> Choice(PlannedChange change, JsonObject spec)
    {
        if (change.Action == ChangeAction.Delete) return [new DeleteOptionSetRequest { Name = change.Key }];
        var options = (spec["options"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
            .Select(o => new OptionMetadata(Localized(o["label"], Str(o, "statusId") ?? ""), Int(o, "value"))).ToList();
        if (change.Action == ChangeAction.Create)
        {
            var set = new OptionSetMetadata
            {
                Name = change.Key,
                DisplayName = Localized(spec["displayName"], change.DisplayName),
                IsGlobal = true,
                OptionSetType = OptionSetType.Picklist,
            };
            foreach (var o in options) set.Options.Add(o);
            return [new CreateOptionSetRequest { OptionSet = set }];
        }
        // Update: insert options; values that already exist are updated by the target on failure.
        return options.Select(o => (OrganizationRequest)new InsertOptionValueRequest { OptionSetName = change.Key, Value = o.Value, Label = o.Label }).ToList();
    }

    /// <summary>Label update for an option that already exists (used when insert fails).</summary>
    public static UpdateOptionValueRequest UpdateOption(InsertOptionValueRequest insert) =>
        new() { OptionSetName = insert.OptionSetName, Value = insert.Value ?? 0, Label = insert.Label, MergeLabels = true };

    private static List<OrganizationRequest> Table(PlannedChange change, JsonObject spec)
    {
        if (change.Action == ChangeAction.Delete) return [new DeleteEntityRequest { LogicalName = change.Key }];
        var display = Localized(spec["displayName"], change.Key);
        var entity = new EntityMetadata
        {
            SchemaName = change.Key,
            LogicalName = change.Key,
            DisplayName = display,
            DisplayCollectionName = Localized(spec["displayName"], change.Key),
            OwnershipType = Str(spec, "ownership") == "OrganizationOwned" ? OwnershipTypes.OrganizationOwned : OwnershipTypes.UserOwned,
            IsActivity = false,
            IsAuditEnabled = new BooleanManagedProperty(true),
        };
        if (Bool(spec, "isQueueEnabled")) entity.IsValidForQueue = new BooleanManagedProperty(true);
        if (change.Action == ChangeAction.Update)
            return [new UpdateEntityRequest { Entity = entity, HasNotes = Bool(spec, "hasNotes"), HasActivities = Bool(spec, "hasActivities"), MergeLabels = true }];

        var primary = Str(spec, "primaryColumn") ?? $"{change.Key.Split('_')[0]}_name";
        return
        [
            new CreateEntityRequest
            {
                Entity = entity,
                HasNotes = Bool(spec, "hasNotes"),
                HasActivities = Bool(spec, "hasActivities"),
                PrimaryAttribute = new StringAttributeMetadata
                {
                    SchemaName = primary,
                    LogicalName = primary,
                    RequiredLevel = new AttributeRequiredLevelManagedProperty(AttributeRequiredLevel.None),
                    MaxLength = 100,
                    FormatName = StringFormatName.Text,
                    DisplayName = new Label("Name", English),
                },
            },
        ];
    }

    private static List<OrganizationRequest> Column(PlannedChange change, JsonObject spec)
    {
        var table = Str(spec, "table") ?? change.Key.Split('.')[0];
        var name = Str(spec, "logicalName") ?? change.Key.Split('.').Last();
        if (change.Action == ChangeAction.Delete) return [new DeleteAttributeRequest { EntityLogicalName = table, LogicalName = name }];
        var type = Str(spec, "type") ?? "String";
        if (type == "Lookup") return []; // created and changed through its relationship

        var attribute = Attribute(type, spec);
        attribute.SchemaName = name;
        attribute.LogicalName = name;
        attribute.DisplayName = Localized(spec["displayName"], name);
        attribute.RequiredLevel = new AttributeRequiredLevelManagedProperty(
            Str(spec, "requiredLevel") == "ApplicationRequired" ? AttributeRequiredLevel.ApplicationRequired : AttributeRequiredLevel.None);

        if (change.Action == ChangeAction.Update && change.Changes.All(d => d.Property != "maxLength"))
        {
            // Leave the live length alone unless the plan changes it (it may be wider than the design).
            if (attribute is StringAttributeMetadata text) text.MaxLength = null;
            if (attribute is MemoAttributeMetadata memo) memo.MaxLength = null;
        }

        if (change.Action == ChangeAction.Update || Bool(spec, "isPrimaryName"))
            return [new UpdateAttributeRequest { EntityName = table, Attribute = attribute, MergeLabels = true }];
        return [new CreateAttributeRequest { EntityName = table, Attribute = attribute }];
    }

    internal static AttributeMetadata Attribute(string type, JsonObject spec)
    {
        OptionSetMetadata OptionSet() => Bool(spec, "isGlobalOptionSet")
            ? new OptionSetMetadata { IsGlobal = true, Name = Str(spec, "optionSet") }
            : new OptionSetMetadata { IsGlobal = false, OptionSetType = OptionSetType.Picklist };

        return type switch
        {
            "String" => new StringAttributeMetadata { MaxLength = Int(spec, "maxLength") ?? 100, FormatName = StringFormatName.Text, AutoNumberFormat = Str(spec, "autoNumberFormat") },
            "Memo" => new MemoAttributeMetadata { MaxLength = Int(spec, "maxLength") ?? 2000, Format = StringFormat.TextArea },
            "Integer" => new IntegerAttributeMetadata { Format = IntegerFormat.None },
            "Decimal" => new DecimalAttributeMetadata { Precision = Int(spec, "precision") ?? 2 },
            "Money" => new MoneyAttributeMetadata { Precision = Int(spec, "precision") ?? 2, PrecisionSource = 2 },
            "Boolean" => new BooleanAttributeMetadata
            {
                OptionSet = new BooleanOptionSetMetadata(
                    new OptionMetadata(new Label("Yes", English) { LocalizedLabels = { new LocalizedLabel("نعم", Arabic) } }, 1),
                    new OptionMetadata(new Label("No", English) { LocalizedLabels = { new LocalizedLabel("لا", Arabic) } }, 0)),
                DefaultValue = false,
            },
            "DateTime" => new DateTimeAttributeMetadata { Format = Str(spec, "format") == "DateOnly" ? DateTimeFormat.DateOnly : DateTimeFormat.DateAndTime },
            "Picklist" => new PicklistAttributeMetadata { OptionSet = OptionSet() },
            "MultiSelectPicklist" => new MultiSelectPicklistAttributeMetadata { OptionSet = OptionSet() },
            "File" => new FileAttributeMetadata { MaxSizeInKB = Int(spec, "maxSizeInKb") ?? 32768 },
            "Image" => new ImageAttributeMetadata { CanStoreFullImage = true },
            _ => throw new NotSupportedException($"Column type {type} is not supported."),
        };
    }

    private static List<OrganizationRequest> Relationship(PlannedChange change, JsonObject spec)
    {
        if (change.Action == ChangeAction.Delete) return [new DeleteRelationshipRequest { Name = change.Key }];
        if (change.Action == ChangeAction.Update) return []; // relationship shape changes need a new relationship
        var referenced = Str(spec, "referencedTable") ?? "";
        var referencing = Str(spec, "referencingTable") ?? "";
        if (Str(spec, "type") == "ManyToMany")
            return
            [
                new CreateManyToManyRequest
                {
                    IntersectEntitySchemaName = change.Key,
                    ManyToManyRelationship = new ManyToManyRelationshipMetadata
                    {
                        SchemaName = change.Key,
                        Entity1LogicalName = referenced,
                        Entity2LogicalName = referencing,
                    },
                },
            ];

        var lookup = Str(spec, "lookupColumn") ?? DefaultLookupName(referenced, referencing);
        return
        [
            new CreateOneToManyRequest
            {
                OneToManyRelationship = new OneToManyRelationshipMetadata
                {
                    SchemaName = change.Key,
                    ReferencedEntity = referenced,
                    ReferencingEntity = referencing,
                    CascadeConfiguration = new CascadeConfiguration
                    {
                        Assign = CascadeType.NoCascade,
                        Delete = Str(spec, "cascadeDelete") == "RemoveLink" ? CascadeType.RemoveLink : CascadeType.Restrict,
                        Merge = CascadeType.NoCascade,
                        Reparent = CascadeType.NoCascade,
                        Share = CascadeType.NoCascade,
                        Unshare = CascadeType.NoCascade,
                    },
                },
                Lookup = new LookupAttributeMetadata
                {
                    SchemaName = lookup,
                    LogicalName = lookup,
                    DisplayName = spec["lookupDisplayName"] is JsonObject ld ? Localized(ld, referenced) : new Label(referenced, English),
                    RequiredLevel = new AttributeRequiredLevelManagedProperty(AttributeRequiredLevel.None),
                },
            },
        ];
    }

    /// <summary>vsd_inspection -> vsd_licenserenewal: "vsd_licenserenewalid"; account -> vsd_x: "vsd_accountid".</summary>
    public static string DefaultLookupName(string referenced, string referencing)
    {
        if (referenced.Contains('_')) return $"{referenced}id";
        var prefix = referencing.Contains('_') ? referencing[..referencing.IndexOf('_')] : "new";
        return $"{prefix}_{referenced}id";
    }
}
