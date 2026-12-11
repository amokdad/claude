using System.Text.RegularExpressions;
using Vsd.Domain.Definition;

namespace Vsd.Compiler.Validation;

/// <summary>
/// Semantic checks that JSON Schema cannot express: references between steps, forms, strategies,
/// policies, actions and fees; journey graph sanity. Mirrors schema/scripts/validate.mjs (crossCheck).
/// </summary>
public static partial class DefinitionValidator
{
    public static IReadOnlyList<DefinitionIssue> Validate(ServiceDefinition def)
    {
        var issues = new List<DefinitionIssue>();
        void Error(string code, string path, string msg) => issues.Add(new(IssueSeverity.Error, code, path, msg));
        void Warn(string code, string path, string msg) => issues.Add(new(IssueSeverity.Warning, code, path, msg));

        if (def.Metadata is null) Error("required", "metadata", "metadata is required.");
        if (def.Journey is null)
        {
            Error("required", "journey", "journey is required.");
            return issues;
        }

        var steps = def.Journey.Steps ?? [];
        var transitions = def.Journey.Transitions ?? [];

        static HashSet<string> Ids<T>(IEnumerable<T>? items, Func<T, string?> id) =>
            (items ?? []).Select(id).Where(x => x is not null).Select(x => x!).ToHashSet(StringComparer.Ordinal);

        void Dups<T>(IEnumerable<T>? items, Func<T, string?> id, string what)
        {
            foreach (var g in (items ?? []).GroupBy(id).Where(g => g.Key is not null && g.Count() > 1))
                Error("duplicateId", what, $"Duplicate {what} id '{g.Key}'.");
        }

        Dups(steps, s => s.Id, "step");
        Dups(transitions, t => t.Id, "transition");
        Dups(def.Forms, f => f.Id, "form");
        Dups(def.AssignmentStrategies, a => a.Id, "assignmentStrategy");
        Dups(def.Actions, a => a.Id, "action");

        var stepIds = Ids(steps, s => s.Id);
        var forms = Ids(def.Forms, f => f.Id);
        var strategies = Ids(def.AssignmentStrategies, a => a.Id);
        var approvals = Ids(def.ApprovalPolicies, a => a.Id);
        var slas = Ids(def.Sla?.Policies, p => p.Id);
        var actions = Ids(def.Actions, a => a.Id);
        var fees = Ids(def.Fees, f => f.Id);
        var roles = Ids(def.Org?.Roles, r => r.Id);
        var statuses = Ids(def.Journey.StatusModel, s => s.Id);
        var subProcesses = (def.SubProcesses ?? []).Where(x => x.Id is not null).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        static bool IsEmpty(SubProcess sp) => !(sp.Journey?.Steps ?? []).Any(x => x.Type is not StepType.Start and not StepType.End);

        if (statuses.Count == 0 && steps.Count > 0)
            Warn("noStatuses", "journey.statusModel", "The service has no case statuses, so applicants and staff cannot see where a case is.");

        void Ref(HashSet<string> set, string? id, string what, string path)
        {
            if (id is not null && !set.Contains(id)) Error("unknownRef", path, $"Unknown {what} '{id}'.");
        }

        Ref(stepIds, def.Journey.StartStepId, "step", "journey.startStepId");

        foreach (var s in steps)
        {
            var p = $"journey.steps[{s.Id}]";
            Ref(forms, s.FormId, "form", p + ".formId");
            Ref(strategies, s.AssignmentStrategyId, "assignment strategy", p + ".assignmentStrategyId");
            Ref(approvals, s.ApprovalPolicyId, "approval policy", p + ".approvalPolicyId");
            Ref(slas, s.SlaPolicyId, "SLA policy", p + ".slaPolicyId");
            Ref(roles, s.ActorRoleId, "role", p + ".actorRoleId");
            Ref(statuses, s.Status, "status", p + ".status");
            Ref(stepIds, s.Loop?.OnExceededStepId, "step", p + ".loop.onExceededStepId");
            Ref(stepIds, s.Join?.SplitStepId, "step", p + ".join.splitStepId");
            Ref(stepIds, s.Automated?.FallbackStepId, "step", p + ".automated.fallbackStepId");

            foreach (var f in s.Payment?.FeeIds ?? []) Ref(fees, f, "fee", p + ".payment.feeIds");
            foreach (var a in s.Automated?.ActionIds ?? []) Ref(actions, a, "action", p + ".automated.actionIds");
            var invocations = (s.OnEnter ?? []).Concat(s.OnExit ?? []).Concat((s.Timers ?? []).SelectMany(t => t.Actions ?? []));
            foreach (var a in invocations) Ref(actions, a.ActionId, "action", p + ".actions");
            foreach (var t in s.Timers ?? []) Ref(stepIds, t.TargetStepId, "step", p + $".timers[{t.Id}].targetStepId");

            if (s.SubProcess?.SubProcessId is { } spId)
            {
                if (!subProcesses.TryGetValue(spId, out var sp))
                    Error("unknownRef", p + ".subProcess.subProcessId", $"Unknown sub-process '{spId}'.");
                else if (IsEmpty(sp))
                    Warn("emptySubProcess", p + ".subProcess.subProcessId", $"Sub-process '{spId}' has no steps between its start and end.");
            }

            switch (s.Type)
            {
                case StepType.Approval when s.ApprovalPolicyId is null:
                    Error("missingConfig", p, "Approval step needs approvalPolicyId."); break;
                case StepType.ParallelJoin when s.Join is null:
                    Error("missingConfig", p, "Parallel join needs join config."); break;
                case StepType.Payment when s.Payment is null:
                    Error("missingConfig", p, "Payment step needs payment config."); break;
                case StepType.SubProcess when s.SubProcess is null:
                    Error("missingConfig", p, "Sub-process step needs subProcess config."); break;
                case StepType.Task when s.FormId is null:
                    Warn("noForm", p, "Task step has no form."); break;
            }

            if (s.Join is { Mode: JoinMode.Quorum, Quorum: null })
                Error("missingConfig", p + ".join.quorum", "Quorum join needs a quorum count.");

            var outgoing = transitions.Where(t => t.From == s.Id).ToList();
            if (s.Type != StepType.End && outgoing.Count == 0)
                Error("deadEnd", p, $"Step '{s.Id}' has no outgoing transition and is not an end step.");
            if (s.Type == StepType.Decision && outgoing.Count(t => t.IsDefault == true) != 1)
                Warn("decisionDefault", p, "Decision should have exactly one default transition.");
        }

        var outcomes = steps.Where(s => s.Id is not null).GroupBy(s => s.Id)
            .ToDictionary(g => g.Key, g => Ids(g.First().Outcomes, o => o.Id), StringComparer.Ordinal);
        foreach (var t in transitions)
        {
            var p = $"journey.transitions[{t.Id}]";
            Ref(stepIds, t.From, "step", p + ".from");
            Ref(stepIds, t.To, "step", p + ".to");
            if (t.OutcomeId is not null && t.From is not null && outcomes.TryGetValue(t.From, out var outs))
                Ref(outs, t.OutcomeId, "outcome", p + ".outcomeId");
        }

        // Reachability from start.
        if (def.Journey.StartStepId is { } start && stepIds.Contains(start))
        {
            var seen = new HashSet<string> { start };
            var queue = new Queue<string>([start]);
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                foreach (var t in transitions.Where(x => x.From == current && x.To is not null))
                    if (seen.Add(t.To)) queue.Enqueue(t.To);
            }
            foreach (var s in steps.Where(s => !seen.Contains(s.Id)))
                Warn("unreachable", $"journey.steps[{s.Id}]", $"Step '{s.Id}' is not reachable from the start step.");
        }

        foreach (var a in def.ApprovalPolicies ?? [])
            foreach (var l in a.Levels ?? [])
                Ref(strategies, l.AssignmentStrategyId, "assignment strategy", $"approvalPolicies[{a.Id}].levels[{l.Id}]");

        foreach (var a in def.AssignmentStrategies ?? [])
        {
            foreach (var v in a.ValueMap ?? []) Ref(strategies, v.StrategyId, "assignment strategy", $"assignmentStrategies[{a.Id}].valueMap");
            Ref(strategies, a.FallbackStrategyId, "assignment strategy", $"assignmentStrategies[{a.Id}].fallbackStrategyId");
        }

        foreach (var sp in def.SubProcesses ?? [])
            if (IsEmpty(sp) && !steps.Any(x => x.SubProcess?.SubProcessId == sp.Id))
                Warn("emptySubProcess", $"subProcesses[{sp.Id}]", $"Sub-process '{sp.Id}' has no steps between its start and end.");

        // Choice fields that point to a shared choice list that does not exist.
        var choiceSets = Ids(def.Data?.Choices, c => c.Name);
        foreach (var f in def.Forms ?? [])
            foreach (var sec in f.Sections ?? [])
                foreach (var fld in sec.Fields ?? [])
                    if (fld.OptionSetRef is { } cs && !choiceSets.Contains(cs))
                        Warn("unknownChoice", $"forms[{f.Id}].fields[{fld.Id}].optionSetRef", $"Field '{fld.Id}' uses unknown choice list '{cs}'.");

        // var.<id> used anywhere (conditions, expressions, mappings) must be a declared variable.
        var variables = Ids(def.Variables, v => v.Id);
        var used = VarRef().Matches(def.ToJson()).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        foreach (var v in used.Where(v => !variables.Contains(v)).Order(StringComparer.Ordinal))
            Warn("unknownVariable", "variables", $"'var.{v}' is used but no variable '{v}' is defined.");

        return issues;
    }

    [GeneratedRegex(@"\bvar\.([A-Za-z][A-Za-z0-9_]*)")]
    private static partial Regex VarRef();
}
