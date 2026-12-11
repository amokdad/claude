import type { Condition, ServiceDefinition, Step, Transition } from '@/generated/serviceDefinition';
import { adjacency, isGateway, lanesOf } from './model';
import { conditionPaths, isIncomplete } from './conditions';
import { isEmptySubProcess, scopeTo } from './subprocesses';
import { statusIdsInConditions } from './statuses';

export type Severity = 'error' | 'warning';

export interface JourneyIssue {
  code: string;
  severity: Severity;
  message: string;
  stepId?: string;
  transitionId?: string;
}

/**
 * Structural validation of the journey graph, run live in the designer. The API's semantic
 * validator remains the authority before compile; this catches modelling mistakes early.
 */
export function validateJourney(def: ServiceDefinition, opts: { nested?: boolean } = {}): JourneyIssue[] {
  const issues: JourneyIssue[] = [];
  const add = (severity: Severity, code: string, message: string, ref: { stepId?: string; transitionId?: string } = {}) =>
    issues.push({ severity, code, message, ...ref });

  const { journey } = def;
  const steps = new Map<string, Step>();
  for (const s of journey.steps) {
    if (steps.has(s.id)) add('error', 'duplicateStepId', `Step id "${s.id}" is used more than once.`, { stepId: s.id });
    steps.set(s.id, s);
  }
  const trIds = new Set<string>();
  for (const t of journey.transitions) {
    if (trIds.has(t.id)) add('error', 'duplicateTransitionId', `Transition id "${t.id}" is used more than once.`, { transitionId: t.id });
    trIds.add(t.id);
  }

  // ----- service-wide: statuses, variables, sub-processes (once, not per nested journey) -----
  const statusIds = new Set((def.journey.statusModel ?? []).map((x) => x.id));
  if (!opts.nested) {
    if (!statusIds.size && journey.steps.length)
      add('warning', 'noStatuses', 'The service has no case statuses yet. Add them under Statuses so steps can show applicants and staff where a case is.');
    for (const id of statusIdsInConditions(def))
      if (statusIds.size && !statusIds.has(id)) add('warning', 'unknownStatus', `A condition compares the case status with "${id}", which is not in the status list.`);
    const declared = new Set((def.variables ?? []).map((v) => v.id));
    const used = new Set([...JSON.stringify(def).matchAll(/\bvar\.([A-Za-z][A-Za-z0-9_]*)/g)].map((m) => m[1]));
    for (const v of [...used].sort()) if (!declared.has(v)) add('warning', 'unknownVariable', `"var.${v}" is used but no variable "${v}" is defined (Rules & SLA → Variables).`);
    const called = new Set([...journey.steps, ...(def.subProcesses ?? []).flatMap((p) => p.journey.steps)].map((s) => s.subProcess?.subProcessId));
    for (const p of def.subProcesses ?? [])
      if (isEmptySubProcess(p) && !called.has(p.id)) add('warning', 'emptySubProcess', `Sub-process "${p.name.en || p.id}" has no steps yet.`);
  }

  // ----- start / end -----
  const starts = journey.steps.filter((s) => s.type === 'start');
  if (!steps.has(journey.startStepId)) add('error', 'noStart', 'The journey has no valid start step.');
  else if (steps.get(journey.startStepId)!.type !== 'start')
    add('warning', 'startType', 'The start step should be of type "start".', { stepId: journey.startStepId });
  if (starts.length > 1) for (const s of starts.slice(1)) add('error', 'multipleStarts', `Only one start step is allowed ("${s.id}").`, { stepId: s.id });
  if (!journey.steps.some((s) => s.type === 'end')) add('error', 'noEnd', 'The journey has no end step.');

  // ----- transitions reference real steps -----
  const valid: Transition[] = [];
  for (const t of journey.transitions) {
    const okFrom = steps.has(t.from);
    const okTo = steps.has(t.to);
    if (!okFrom) add('error', 'danglingFrom', `Transition "${t.id}" starts at unknown step "${t.from}".`, { transitionId: t.id });
    if (!okTo) add('error', 'danglingTo', `Transition "${t.id}" points to unknown step "${t.to}".`, { transitionId: t.id });
    if (okFrom && okTo) valid.push(t);
  }
  const out = (id: string) => valid.filter((t) => t.from === id);
  const inc = (id: string) => valid.filter((t) => t.to === id);

  // ----- reachability -----
  const reachable = new Set<string>();
  if (steps.has(journey.startStepId)) {
    const adj = adjacency({ ...journey, transitions: valid });
    const stack = [journey.startStepId];
    while (stack.length) {
      const n = stack.pop()!;
      if (reachable.has(n)) continue;
      reachable.add(n);
      stack.push(...(adj.get(n) ?? []));
      // boundary timers and fallbacks are also edges at runtime
      const s = steps.get(n);
      for (const timer of s?.timers ?? []) if (timer.targetStepId) stack.push(timer.targetStepId);
      if (s?.automated?.fallbackStepId) stack.push(s.automated.fallbackStepId);
      if (s?.loop?.onExceededStepId) stack.push(s.loop.onExceededStepId);
    }
    for (const s of journey.steps)
      if (!reachable.has(s.id)) add('warning', 'unreachable', `"${s.name.en}" cannot be reached from the start.`, { stepId: s.id });
  }

  // can every reachable step still reach an end?
  const reverse = new Map<string, string[]>();
  for (const t of valid) reverse.set(t.to, [...(reverse.get(t.to) ?? []), t.from]);
  const canFinish = new Set<string>();
  const stack = journey.steps.filter((s) => s.type === 'end').map((s) => s.id);
  while (stack.length) {
    const n = stack.pop()!;
    if (canFinish.has(n)) continue;
    canFinish.add(n);
    stack.push(...(reverse.get(n) ?? []));
  }
  for (const s of journey.steps)
    if (reachable.has(s.id) && !canFinish.has(s.id) && s.type !== 'end' && out(s.id).length > 0)
      add('warning', 'noPathToEnd', `"${s.name.en}" has no path to an end step.`, { stepId: s.id });

  // ----- loops must be marked and guarded -----
  for (const t of findUnmarkedCycleEdges(journey.startStepId, valid))
    add('warning', 'unmarkedLoop', `Transition "${t.id}" closes a loop; mark it as a loop-back.`, { transitionId: t.id });
  for (const t of valid.filter((x) => x.isLoopBack)) {
    const target = steps.get(t.to)!;
    if (!target.loop) add('warning', 'unguardedLoop', `"${target.name.en}" is re-entered by a loop but has no max-iterations guard.`, { stepId: target.id });
  }
  for (const s of journey.steps) {
    if (s.loop) {
      if (!(s.loop.maxIterations >= 1)) add('error', 'loopMax', `"${s.name.en}": max iterations must be at least 1.`, { stepId: s.id });
      if (s.loop.onExceededStepId && !steps.has(s.loop.onExceededStepId))
        add('error', 'loopTarget', `"${s.name.en}": loop overflow step "${s.loop.onExceededStepId}" does not exist.`, { stepId: s.id });
    }
  }

  // ----- per step -----
  const policies = new Map((def.approvalPolicies ?? []).map((p) => [p.id, p]));
  const actions = new Set((def.actions ?? []).map((a) => a.id));
  const subProcesses = new Set((def.subProcesses ?? []).map((p) => p.id));
  const lanes = new Set(lanesOf(journey).map((l) => l.channel));
  const pathOk = pathChecker(def);

  for (const s of journey.steps) {
    const o = out(s.id);
    const name = s.name.en || s.id;
    if (!s.name.en?.trim()) add('error', 'noName', `Step "${s.id}" needs an English name.`, { stepId: s.id });
    if (s.status && !statusIds.has(s.status)) add('error', 'unknownStatus', `"${name}" sets case status "${s.status}", which is not in the status list.`, { stepId: s.id });
    if (s.channel && !lanes.has(s.channel)) add('warning', 'noLane', `"${name}" uses channel "${s.channel}" which has no lane.`, { stepId: s.id });

    if (s.type === 'end') {
      if (o.length) add('error', 'endHasOutgoing', `End step "${name}" cannot have outgoing transitions.`, { stepId: s.id });
    } else if (o.length === 0 && !(s.timers ?? []).some((x) => x.interrupting && x.targetStepId)) {
      add('error', 'deadEnd', `"${name}" has no outgoing transition.`, { stepId: s.id });
    }
    if (s.type === 'start' && inc(s.id).length) add('warning', 'startHasIncoming', 'The start step should not have incoming transitions.', { stepId: s.id });

    // outcomes
    const outcomeIds = new Set<string>();
    for (const oc of s.outcomes ?? []) {
      if (outcomeIds.has(oc.id)) add('error', 'duplicateOutcome', `"${name}" has duplicate outcome "${oc.id}".`, { stepId: s.id });
      outcomeIds.add(oc.id);
    }
    if (!isGateway(s.type) && s.type !== 'end') {
      for (const oc of s.outcomes ?? [])
        if (!o.some((t) => t.outcomeId === oc.id) && !(s.type === 'automated' && o.some((t) => !t.outcomeId)))
          add('warning', 'unroutedOutcome', `"${name}": outcome "${oc.label.en}" has no transition.`, { stepId: s.id });
      if ((s.outcomes?.length ?? 0) > 1 && o.some((t) => !t.outcomeId && !t.condition && !t.isDefault))
        add('warning', 'ambiguousTransition', `"${name}" has several outcomes; each transition should name the outcome it fires on.`, { stepId: s.id });
    }
    for (const t of o)
      if (t.outcomeId && !outcomeIds.has(t.outcomeId))
        add('error', 'unknownOutcome', `Transition "${t.id}" fires on outcome "${t.outcomeId}" which "${name}" does not have.`, { transitionId: t.id });

    // decisions
    if (s.type === 'decision') {
      if (o.length < 2) add('error', 'decisionBranches', `Decision "${name}" needs at least two outgoing paths.`, { stepId: s.id });
      const defaults = o.filter((t) => t.isDefault);
      if (defaults.length === 0) add('warning', 'noDefault', `Decision "${name}" has no default (else) path.`, { stepId: s.id });
      if (defaults.length > 1) add('error', 'multipleDefaults', `Decision "${name}" has more than one default path.`, { stepId: s.id });
      for (const t of o.filter((x) => !x.isDefault)) {
        if (!t.condition || isIncomplete(t.condition))
          add('error', 'missingCondition', `Path "${t.label?.en ?? t.id}" from "${name}" needs a complete condition.`, { transitionId: t.id });
      }
      const prios = o.filter((t) => !t.isDefault).map((t) => t.priority);
      if (new Set(prios).size !== prios.length)
        add('warning', 'samePriority', `Decision "${name}" has paths with the same priority; evaluation order is ambiguous.`, { stepId: s.id });
    }

    // parallel
    if (s.type === 'parallelSplit') {
      if (o.length < 2) add('error', 'splitBranches', `Split "${name}" needs at least two branches.`, { stepId: s.id });
      if (!journey.steps.some((j) => j.type === 'parallelJoin' && j.join?.splitStepId === s.id))
        add('warning', 'splitNoJoin', `Split "${name}" has no matching join.`, { stepId: s.id });
    }
    if (s.type === 'parallelJoin') {
      const n = inc(s.id).filter((t) => !t.isLoopBack).length;
      if (n < 2) add('error', 'joinBranches', `Join "${name}" needs at least two incoming branches.`, { stepId: s.id });
      if (!s.join) add('error', 'joinConfig', `Join "${name}" needs a join mode.`, { stepId: s.id });
      else {
        if (s.join.mode === 'quorum') {
          if (!s.join.quorum) add('error', 'joinQuorum', `Join "${name}" uses quorum but no quorum is set.`, { stepId: s.id });
          else if (s.join.quorum > n) add('error', 'joinQuorumTooHigh', `Join "${name}" needs ${s.join.quorum} branches but only ${n} arrive.`, { stepId: s.id });
        }
        const split = s.join.splitStepId ? steps.get(s.join.splitStepId) : undefined;
        if (!s.join.splitStepId) add('warning', 'joinNoSplit', `Join "${name}" is not paired with a split.`, { stepId: s.id });
        else if (!split || split.type !== 'parallelSplit')
          add('error', 'joinBadSplit', `Join "${name}" is paired with "${s.join.splitStepId}", which is not a split.`, { stepId: s.id });
      }
    }

    // sub-process
    if (s.type === 'subProcess') {
      const call = s.subProcess;
      if (!call?.subProcessId && !call?.serviceId)
        add('error', 'subProcessTarget', `Sub-process "${name}" must point to an embedded sub-process or another service.`, { stepId: s.id });
      else if (call.subProcessId && !subProcesses.has(call.subProcessId))
        add('error', 'subProcessMissing', `Sub-process "${call.subProcessId}" does not exist.`, { stepId: s.id });
      else if (call.subProcessId) {
        const sp = def.subProcesses!.find((x) => x.id === call.subProcessId)!;
        if (isEmptySubProcess(sp)) add('warning', 'emptySubProcess', `Sub-process "${sp.name.en || sp.id}" has no steps yet; open its flow to build it.`, { stepId: s.id });
        else if (!opts.nested && sp.journey !== journey) {
          const errs = validateJourney(scopeTo(def, sp.id), { nested: true }).filter((i) => i.severity === 'error').length;
          if (errs) add('warning', 'subProcessErrors', `Sub-process "${sp.name.en || sp.id}" has ${errs} error(s) in its flow.`, { stepId: s.id });
        }
      }
    }

    // approvals
    if (s.type === 'approval') {
      const p = s.approvalPolicyId ? policies.get(s.approvalPolicyId) : undefined;
      if (!s.approvalPolicyId) add('error', 'approvalPolicy', `Approval "${name}" needs an approval policy.`, { stepId: s.id });
      else if (!p) add('error', 'approvalPolicyMissing', `Approval policy "${s.approvalPolicyId}" does not exist.`, { stepId: s.id });
      else {
        for (const [k, v] of [
          ['approve', p.approveOutcomeId],
          ['reject', p.rejectOutcomeId],
          ['return', p.returnOutcomeId],
        ] as const)
          if (v && !outcomeIds.has(v)) add('error', 'approvalOutcome', `Policy "${p.id}" maps ${k} to "${v}", which "${name}" does not have.`, { stepId: s.id });
        if ((p.mode === 'single' || p.mode === 'sequential' || p.mode === 'parallel') && !p.levels?.length)
          add('error', 'approvalLevels', `Policy "${p.id}" needs at least one level.`, { stepId: s.id });
        if (p.mode === 'single' && (p.levels?.length ?? 0) > 1)
          add('warning', 'approvalSingle', `Policy "${p.id}" is single-level but has ${p.levels!.length} levels.`, { stepId: s.id });
        for (const l of p.levels ?? []) {
          if (!l.assignmentStrategyId) add('error', 'approvalLevelAssignee', `Policy "${p.id}" level "${l.id}" has no assignee.`, { stepId: s.id });
          if (l.when) checkCondition(l.when, `level "${l.id}" threshold`, { stepId: s.id });
        }
        if (p.mode === 'committee') {
          const c = p.committee;
          if (!c || (!c.teamId && !c.memberUserIds?.length))
            add('error', 'committeeMembers', `Committee policy "${p.id}" needs a team or members.`, { stepId: s.id });
          if (c?.quorumType && (c.quorumType === 'count' || c.quorumType === 'percent') && !c.quorumValue)
            add('error', 'committeeQuorum', `Committee policy "${p.id}" needs a quorum value.`, { stepId: s.id });
          if (c?.quorumType === 'percent' && (c.quorumValue ?? 0) > 100)
            add('error', 'committeeQuorumPercent', `Committee policy "${p.id}" quorum cannot exceed 100%.`, { stepId: s.id });
          if (c?.quorumType === 'count' && c.memberUserIds?.length && (c.quorumValue ?? 0) > c.memberUserIds.length)
            add('error', 'committeeQuorumCount', `Committee policy "${p.id}" quorum is larger than the committee.`, { stepId: s.id });
        }
      }
    }

    // actions
    for (const inv of [...(s.onEnter ?? []), ...(s.onExit ?? [])]) {
      if (!actions.has(inv.actionId)) add('error', 'unknownAction', `"${name}" runs unknown action "${inv.actionId}".`, { stepId: s.id });
      if (inv.when) checkCondition(inv.when, `action "${inv.actionId}" condition`, { stepId: s.id });
    }
    for (const id of s.automated?.actionIds ?? [])
      if (!actions.has(id)) add('error', 'unknownAction', `"${name}" runs unknown action "${id}".`, { stepId: s.id });
  }

  // ----- per transition -----
  for (const t of valid) {
    const src = steps.get(t.from)!;
    if (t.condition && src.type !== 'decision') checkCondition(t.condition, 'condition', { transitionId: t.id });
    if (t.condition && src.type === 'decision') checkPaths(t.condition, { transitionId: t.id });
    for (const inv of t.actions ?? []) {
      if (!actions.has(inv.actionId)) add('error', 'unknownAction', `Transition "${t.id}" runs unknown action "${inv.actionId}".`, { transitionId: t.id });
      if (inv.when) checkCondition(inv.when, `action "${inv.actionId}" condition`, { transitionId: t.id });
    }
    if (t.isDefault && src.type !== 'decision' && t.condition)
      add('warning', 'defaultWithCondition', `Default transition "${t.id}" also has a condition, which is ignored.`, { transitionId: t.id });
  }

  return issues;

  function checkCondition(c: Condition, what: string, ref: { stepId?: string; transitionId?: string }) {
    if (isIncomplete(c)) add('error', 'incompleteCondition', `Incomplete ${what}.`, ref);
    checkPaths(c, ref);
  }
  function checkPaths(c: Condition, ref: { stepId?: string; transitionId?: string }) {
    for (const p of conditionPaths(c)) if (!pathOk(p)) add('warning', 'unknownPath', `Condition uses unknown field "${p}".`, ref);
  }
}

/** Paths resolvable against the definition: form fields, variables, steps, case.* and user.*. */
function pathChecker(def: ServiceDefinition): (path: string) => boolean {
  const formFields = new Set((def.forms ?? []).flatMap((f) => f.sections.flatMap((s) => s.fields.map((x) => x.id))));
  const vars = new Set((def.variables ?? []).map((v) => v.id));
  const steps = new Set(def.journey.steps.map((s) => s.id));
  return (path) => {
    const [root, first] = path.split('.');
    switch (root) {
      case 'form':
        return formFields.has(first);
      case 'var':
        return vars.has(first);
      case 'step':
        return steps.has(first);
      case 'case':
      case 'user':
      case 'record':
      case 'fees':
        return true;
      default:
        return false;
    }
  };
}

/** Back edges (in DFS from start) that are not flagged isLoopBack. */
function findUnmarkedCycleEdges(start: string, transitions: Transition[]): Transition[] {
  const byFrom = new Map<string, Transition[]>();
  for (const t of transitions) byFrom.set(t.from, [...(byFrom.get(t.from) ?? []), t]);
  const state = new Map<string, 1 | 2>();
  const found: Transition[] = [];
  const visit = (n: string) => {
    state.set(n, 1);
    for (const t of byFrom.get(n) ?? []) {
      const st = state.get(t.to);
      if (st === 1) {
        if (!t.isLoopBack) found.push(t);
      } else if (!st) visit(t.to);
    }
    state.set(n, 2);
  };
  if (start) visit(start);
  for (const t of transitions) if (!state.has(t.from)) visit(t.from);
  return found;
}

export const issuesFor = (issues: JourneyIssue[], ref: { stepId?: string; transitionId?: string }) =>
  issues.filter((i) => (ref.stepId && i.stepId === ref.stepId) || (ref.transitionId && i.transitionId === ref.transitionId));
