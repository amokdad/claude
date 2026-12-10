using System.Text.Json.Nodes;
using Vsd.Compiler.Components;

namespace Vsd.Compiler.Deployment;

/// <summary>
/// Compares the compiled design with what was last deployed to an environment and with what the environment
/// holds now. Produces create/update/delete/no-change items plus warnings, including drift (the environment
/// was changed outside the designer since the last deploy).
/// </summary>
public static class DeploymentPlanner
{
    /// <summary>Kinds whose removal or type change loses data.</summary>
    private static readonly HashSet<string> DataKinds = ["table", "column", "choice", "relationship"];

    public static DeploymentPlan Plan(
        string serviceKey,
        string version,
        string environment,
        IReadOnlyList<DeploymentComponent> desired,
        IReadOnlyList<DeploymentComponent> lastDeployed,
        LiveState live,
        DateTimeOffset? now = null)
    {
        var changes = new List<PlannedChange>();
        var warnings = new List<PlanWarning>();
        var previous = lastDeployed.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
        var drifted = 0;

        foreach (var c in desired)
        {
            previous.TryGetValue(c.Id, out var prev);
            var canRead = live.CanRead(c.Kind);
            live.Components.TryGetValue(c.Id, out var actual);

            if (c.IsBound)
            {
                if (canRead && actual is null)
                    warnings.Add(new(PlanSeverity.Blocking, "boundMissing", c.Kind, c.Key, $"{c.Kind} '{c.Key}' is bound to an existing item but was not found in {environment}."));
                else if (canRead && actual?.Spec is { } aspec && c.Spec["type"] is JsonNode want && aspec["type"] is JsonNode have && !JsonNode.DeepEquals(want, have))
                    warnings.Add(new(PlanSeverity.Warning, "boundTypeMismatch", c.Kind, c.Key, $"Bound {c.Kind} '{c.Key}' is {have} in {environment}, the design expects {want}. The deploy does not change bound items."));
                changes.Add(new(ChangeAction.Reference, c.Target, c.Kind, c.Key, c.DisplayName, [], canRead ? "Exists, owned outside this service" : "Not checked"));
                continue;
            }

            // Baseline: what is in the environment now if readable, else what we deployed last time.
            JsonObject? baseline;
            bool exists;
            if (canRead && actual is { Partial: true, Spec: { } partial })
            {
                // Only some properties are readable: start from what we deployed (or the design) and overlay them.
                exists = true;
                baseline = (JsonObject)(prev?.Spec ?? c.Spec).DeepClone();
                foreach (var (k, v) in partial) baseline[k] = v?.DeepClone();
            }
            else if (canRead)
            {
                exists = actual is not null;
                baseline = actual?.Spec ?? (exists ? prev?.Spec : null);
            }
            else
            {
                exists = prev is not null;
                baseline = prev?.Spec;
            }

            // A wider runtime column we deliberately kept (see KeepWiderColumn) is not drift.
            if (prev is not null && actual?.Spec is { } liveSpec && c.Kind == "column"
                && Generators.Runtime.RuntimePlatform.IsPlatformTable((string?)c.Spec["table"] ?? c.Key.Split('.')[0])
                && Number(liveSpec["maxLength"]) is { } liveLength && Number(prev.Spec["maxLength"]) is { } deployedLength && liveLength > deployedLength)
            {
                var kept = (JsonObject)prev.Spec.DeepClone();
                kept["maxLength"] = liveLength;
                prev = prev with { Spec = kept };
            }

            // Drift: the environment no longer matches what we deployed.
            if (canRead && prev is not null)
            {
                if (actual is null)
                {
                    drifted++;
                    warnings.Add(new(PlanSeverity.Warning, "driftDeleted", c.Kind, c.Key, $"{c.Kind} '{c.Key}' was deployed before but has been deleted in {environment}. It will be created again."));
                }
                else if (actual.Spec is not null && (actual.Partial
                    ? actual.Spec.Any(p => !ComponentJson.SameSpec(p.Value, prev.Spec[p.Key]))
                    : !ComponentJson.SameSpec(actual.Spec, prev.Spec)))
                {
                    drifted++;
                    var props = actual.Partial
                        ? actual.Spec.Where(p => !ComponentJson.SameSpec(p.Value, prev.Spec[p.Key])).Select(p => p.Key)
                        : Diff(prev.Spec, actual.Spec).Select(d => d.Property);
                    warnings.Add(new(PlanSeverity.Warning, "drift", c.Kind, c.Key, $"{c.Kind} '{c.Key}' was changed in {environment} after the last deploy ({string.Join(", ", props)}). Deploying overwrites those changes."));
                }
            }

            if (!exists)
            {
                changes.Add(new(ChangeAction.Create, c.Target, c.Kind, c.Key, c.DisplayName, []));
                continue;
            }

            var wanted = KeepWiderColumn(c, prev, baseline);
            if (baseline is null || ComponentJson.SameSpec(baseline, wanted))
            {
                changes.Add(new(ChangeAction.NoChange, c.Target, c.Kind, c.Key, c.DisplayName, []));
                continue;
            }

            var diff = Diff(baseline, wanted);
            changes.Add(new(ChangeAction.Update, c.Target, c.Kind, c.Key, c.DisplayName, diff));
            if (c.Kind == "column" && diff.FirstOrDefault(d => d.Property is "type") is { } typeChange)
                warnings.Add(new(PlanSeverity.Blocking, "columnTypeChange", c.Kind, c.Key, $"Column '{c.Key}' changes type from {typeChange.From} to {typeChange.To}. Dataverse cannot change a column's type; add a new column instead."));
            if (c.Kind == "column" && diff.FirstOrDefault(d => d.Property is "maxLength") is { } len
                && long.TryParse(len.From, out var from) && long.TryParse(len.To, out var to) && to < from)
                warnings.Add(new(PlanSeverity.Warning, "columnShrink", c.Kind, c.Key, $"Column '{c.Key}' max length shrinks from {from} to {to}; longer values will be rejected."));
            if (c.Kind == "choice" && OptionValues(baseline).Except(OptionValues(c.Spec)).ToList() is { Count: > 0 } removed)
                warnings.Add(new(PlanSeverity.Warning, "choiceOptionRemoved", c.Kind, c.Key, $"Choice '{c.Key}' removes option value(s) {string.Join(", ", removed)}; records using them keep the old value."));
        }

        // Removed from the design since the last deploy.
        var desiredIds = desired.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var prev in lastDeployed.Where(p => !desiredIds.Contains(p.Id) && !p.IsBound))
        {
            if (prev.Spec["retainOnRemoval"] is JsonValue r && r.TryGetValue<bool>(out var retain) && retain)
            {
                var ver = (string?)prev.Spec["serviceVersion"];
                changes.Add(new(ChangeAction.Retain, prev.Target, prev.Kind, prev.Key, prev.DisplayName, [], $"Kept for in-flight cases on version {ver}"));
                continue;
            }
            if (live.CanRead(prev.Kind) && !live.Components.ContainsKey(prev.Id)) continue; // already gone
            changes.Add(new(ChangeAction.Delete, prev.Target, prev.Kind, prev.Key, prev.DisplayName, []));
            if (DataKinds.Contains(prev.Kind))
                warnings.Add(new(PlanSeverity.Warning, "dataLoss", prev.Kind, prev.Key, $"{prev.Kind} '{prev.Key}' is no longer in the design. Deleting it removes its data; it is only deleted when the deploy allows destructive changes."));
        }

        var ordered = changes
            .OrderBy(c => c.Action switch { ChangeAction.Create => 0, ChangeAction.Update => 1, ChangeAction.Delete => 2, ChangeAction.Retain => 4, ChangeAction.Reference => 5, _ => 3 })
            .ToList();
        var summary = new PlanSummary(
            changes.Count(c => c.Action == ChangeAction.Create),
            changes.Count(c => c.Action == ChangeAction.Update),
            changes.Count(c => c.Action == ChangeAction.Delete),
            changes.Count(c => c.Action is ChangeAction.NoChange or ChangeAction.Reference),
            changes.Count(c => c.Action == ChangeAction.Retain),
            warnings.Count(w => w.Severity == PlanSeverity.Warning),
            warnings.Count(w => w.Severity == PlanSeverity.Blocking),
            drifted);
        return new DeploymentPlan(serviceKey, version, environment, now ?? DateTimeOffset.UtcNow, live.ReadableKinds.Count > 0, ordered, warnings, summary);
    }

    /// <summary>
    /// A column that is already wider in the environment than the design asks for is kept as it is when this designer
    /// never deployed it (it was created elsewhere or by an older build), and always for the shared runtime tables:
    /// shrinking only rejects longer values. A service column this designer deployed is still planned back to the design.
    /// </summary>
    private static JsonObject KeepWiderColumn(DeploymentComponent c, DeploymentComponent? prev, JsonObject? baseline)
    {
        if (c.Kind != "column" || Number(baseline?["maxLength"]) is not { } live || Number(c.Spec["maxLength"]) is not { } asked || live <= asked)
            return c.Spec;
        var platform = Generators.Runtime.RuntimePlatform.IsPlatformTable((string?)c.Spec["table"] ?? c.Key.Split('.')[0]);
        if (!platform && prev is not null)
            return c.Spec; // deployed by this designer before: a wider live length is drift and is overwritten
        var wider = (JsonObject)c.Spec.DeepClone();
        wider["maxLength"] = live;
        return wider;
    }

    /// <summary>A JSON number however it is held (an int set in code, or a parsed element).</summary>
    private static long? Number(JsonNode? node) =>
        node is JsonValue v && long.TryParse(v.ToJsonString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>Top-level property differences between two specs (nested values compared as canonical JSON).</summary>
    public static IReadOnlyList<PropertyChange> Diff(JsonObject? from, JsonObject? to)
    {
        var keys = (from?.Select(p => p.Key) ?? Enumerable.Empty<string>()).Union(to?.Select(p => p.Key) ?? Enumerable.Empty<string>()).Order(StringComparer.Ordinal);
        var result = new List<PropertyChange>();
        foreach (var k in keys)
        {
            var a = from?[k];
            var b = to?[k];
            if (ComponentJson.SameSpec(a, b)) continue;
            result.Add(new PropertyChange(k, Short(a), Short(b)));
        }
        return result;
    }

    private static string? Short(JsonNode? node)
    {
        if (node is null) return null;
        var s = node is JsonValue v && v.TryGetValue<string>(out var str) ? str : ComponentJson.Canonical(node);
        return s.Length > 200 ? s[..197] + "..." : s;
    }

    private static IEnumerable<string> OptionValues(JsonObject spec) =>
        (spec["options"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Select(o => o["value"]?.ToJsonString() ?? "");

    /// <summary>Orders changes so dependencies are applied first (creates/updates) and removed last (deletes).</summary>
    public static IReadOnlyList<PlannedChange> ApplyOrder(DeploymentPlan plan, IReadOnlyList<DeploymentComponent> desired)
    {
        var index = desired.Select((c, i) => (c.Id, i)).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().i);
        var byId = desired.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
        var depth = new Dictionary<string, int>();
        int Depth(string id, int guard = 0)
        {
            if (depth.TryGetValue(id, out var d)) return d;
            if (guard > 50 || !byId.TryGetValue(id, out var c)) return 0;
            d = (c.DependsOn ?? []).Select(x => Depth(x, guard + 1) + 1).DefaultIfEmpty(0).Max();
            depth[id] = d;
            return d;
        }

        var forward = plan.Changes.Where(c => c.Action is ChangeAction.Create or ChangeAction.Update)
            .OrderBy(c => Depth(c.Id)).ThenBy(c => index.GetValueOrDefault(c.Id, int.MaxValue));
        var deletes = plan.Changes.Where(c => c.Action == ChangeAction.Delete).Reverse();
        return forward.Concat(deletes).ToList();
    }
}
