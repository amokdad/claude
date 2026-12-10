import type {
  ApprovalPolicy,
  Channel,
  Journey,
  Outcome,
  Position,
  ServiceDefinition,
  Step,
  StepType,
  Transition,
} from '@/generated/serviceDefinition';

/**
 * Pure, immutable edit operations on the journey part of a ServiceDefinition.
 * Every function takes a definition and returns a new one, so they plug straight into
 * `useDefinition().update(d => op(d, ...))` and are trivially unit-testable.
 */

export const STEP_TYPES: StepType[] = [
  'start',
  'task',
  'approval',
  'decision',
  'parallelSplit',
  'parallelJoin',
  'subProcess',
  'payment',
  'automated',
  'timer',
  'notification',
  'end',
];

export const CHANNELS: Channel[] = ['portal', 'backoffice', 'system'];

/** Gateways route by condition / fan-out and have no outcomes of their own. */
export const GATEWAY_TYPES: StepType[] = ['decision', 'parallelSplit', 'parallelJoin'];
export const isGateway = (type: StepType) => GATEWAY_TYPES.includes(type);

export const LANE_HEIGHT = 200;

/** Lanes in display order; falls back to the three channels when the definition has none. */
export function lanesOf(journey: Journey): { channel: Channel; label: { en: string; ar?: string } }[] {
  if (journey.lanes && journey.lanes.length > 0) return journey.lanes;
  return [
    { channel: 'portal', label: { en: 'Portal', ar: 'البوابة' } },
    { channel: 'backoffice', label: { en: 'Back office', ar: 'المكتب الخلفي' } },
    { channel: 'system', label: { en: 'Automated', ar: 'آلي' } },
  ];
}

/** Which lane a canvas y coordinate falls into. */
export function channelAtY(journey: Journey, y: number): Channel {
  const lanes = lanesOf(journey);
  const i = Math.min(lanes.length - 1, Math.max(0, Math.floor(y / LANE_HEIGHT)));
  return lanes[i].channel;
}

export function laneIndex(journey: Journey, channel: Channel | undefined): number {
  const i = lanesOf(journey).findIndex((l) => l.channel === (channel ?? 'system'));
  return i < 0 ? 0 : i;
}

/** Unique id with a readable prefix, not colliding with any id in `taken`. */
export function uniqueId(prefix: string, taken: Iterable<string>): string {
  const set = new Set(taken);
  if (!set.has(prefix)) return prefix;
  for (let i = 2; ; i++) if (!set.has(`${prefix}${i}`)) return `${prefix}${i}`;
}

const DEFAULT_NAMES: Record<StepType, { en: string; ar: string }> = {
  start: { en: 'Start', ar: 'البداية' },
  task: { en: 'New task', ar: 'مهمة جديدة' },
  approval: { en: 'Approval', ar: 'اعتماد' },
  decision: { en: 'Decision', ar: 'قرار' },
  parallelSplit: { en: 'Split', ar: 'تفرع' },
  parallelJoin: { en: 'Join', ar: 'دمج' },
  subProcess: { en: 'Sub-process', ar: 'عملية فرعية' },
  payment: { en: 'Payment', ar: 'الدفع' },
  automated: { en: 'Automated', ar: 'آلي' },
  timer: { en: 'Wait', ar: 'انتظار' },
  notification: { en: 'Notify', ar: 'إشعار' },
  end: { en: 'End', ar: 'النهاية' },
};

const DEFAULT_CHANNEL: Partial<Record<StepType, Channel>> = {
  start: 'portal',
  payment: 'portal',
  automated: 'system',
  timer: 'system',
  notification: 'system',
  end: 'system',
};

function defaultOutcomes(type: StepType): Outcome[] | undefined {
  switch (type) {
    case 'start':
      return [{ id: 'submitted', label: { en: 'Submit', ar: 'تقديم' }, style: 'positive' }];
    case 'task':
    case 'subProcess':
    case 'automated':
    case 'timer':
    case 'notification':
      return [{ id: 'done', label: { en: 'Done', ar: 'تم' }, style: 'positive' }];
    case 'approval':
      return [
        { id: 'approved', label: { en: 'Approve', ar: 'اعتماد' }, style: 'positive' },
        { id: 'rejected', label: { en: 'Reject', ar: 'رفض' }, style: 'negative', requiresComment: true },
        { id: 'returned', label: { en: 'Return', ar: 'إعادة' }, style: 'neutral', requiresComment: true },
      ];
    case 'payment':
      return [
        { id: 'paid', label: { en: 'Paid', ar: 'مدفوع' }, style: 'positive' },
        { id: 'paymentFailed', label: { en: 'Payment failed', ar: 'فشل الدفع' }, style: 'negative' },
      ];
    default:
      return undefined;
  }
}

/** A sensible new step of the given type, with type-specific config blocks pre-filled. */
export function createStep(def: ServiceDefinition, type: StepType, position?: Position, channel?: Channel): Step {
  const id = uniqueId(type === 'parallelSplit' ? 'split' : type === 'parallelJoin' ? 'join' : type, def.journey.steps.map((s) => s.id));
  const ch = channel ?? DEFAULT_CHANNEL[type] ?? 'backoffice';
  const step: Step = {
    id,
    type,
    name: { ...DEFAULT_NAMES[type] },
    channel: ch,
    position: position ?? { x: 40 + def.journey.steps.length * 40, y: laneIndex(def.journey, ch) * LANE_HEIGHT + 68 },
  };
  const outcomes = defaultOutcomes(type);
  if (outcomes) step.outcomes = outcomes;
  if (type === 'decision') step.decision = { mode: 'firstMatch' };
  if (type === 'parallelJoin') {
    const split = def.journey.steps.find((s) => s.type === 'parallelSplit');
    step.join = { mode: 'all', ...(split ? { splitStepId: split.id } : {}) };
  }
  if (type === 'subProcess') step.subProcess = { waitForCompletion: true };
  if (type === 'end') step.end = { result: 'success' };
  if (type === 'timer') step.timer = { duration: 'P1D' };
  if (type === 'payment') step.payment = { feeIds: [], successOutcomeId: 'paid', failureOutcomeId: 'paymentFailed' };
  if (type === 'approval') {
    const policy = def.approvalPolicies?.[0];
    if (policy) step.approvalPolicyId = policy.id;
  }
  return step;
}

const withJourney = (def: ServiceDefinition, fn: (j: Journey) => Journey): ServiceDefinition => ({ ...def, journey: fn(def.journey) });

export function addStep(def: ServiceDefinition, step: Step): ServiceDefinition {
  return withJourney(def, (j) => ({
    ...j,
    steps: [...j.steps, step],
    startStepId: j.startStepId || step.id,
  }));
}

export function updateStep(def: ServiceDefinition, id: string, patch: Partial<Step> | ((s: Step) => Step)): ServiceDefinition {
  return withJourney(def, (j) => ({
    ...j,
    steps: j.steps.map((s) => (s.id === id ? (typeof patch === 'function' ? patch(s) : { ...s, ...patch }) : s)),
  }));
}

/** Moves a step on the canvas; the lane it lands in decides its channel. */
export function moveStep(def: ServiceDefinition, id: string, position: Position): ServiceDefinition {
  const channel = channelAtY(def.journey, position.y + 20);
  return updateStep(def, id, { position: { x: Math.round(position.x), y: Math.round(position.y) }, channel });
}

/** Deletes steps and every transition touching them; clears dangling references. */
export function deleteSteps(def: ServiceDefinition, ids: string[]): ServiceDefinition {
  const gone = new Set(ids);
  return withJourney(def, (j) => {
    const steps = j.steps
      .filter((s) => !gone.has(s.id))
      .map((s) => {
        let next = s;
        if (s.loop?.onExceededStepId && gone.has(s.loop.onExceededStepId)) next = { ...next, loop: { ...s.loop, onExceededStepId: undefined } };
        if (s.join?.splitStepId && gone.has(s.join.splitStepId)) next = { ...next, join: { ...s.join, splitStepId: undefined } };
        if (s.automated?.fallbackStepId && gone.has(s.automated.fallbackStepId))
          next = { ...next, automated: { ...s.automated, fallbackStepId: undefined } };
        return next;
      });
    return {
      ...j,
      steps,
      transitions: j.transitions.filter((t) => !gone.has(t.from) && !gone.has(t.to)),
      startStepId: gone.has(j.startStepId) ? (steps.find((s) => s.type === 'start')?.id ?? steps[0]?.id ?? '') : j.startStepId,
    };
  });
}

/** Renames a step id and rewires transitions and references. */
export function renameStepId(def: ServiceDefinition, from: string, to: string): ServiceDefinition {
  if (!to || from === to || def.journey.steps.some((s) => s.id === to)) return def;
  const r = (x?: string) => (x === from ? to : x);
  return withJourney(def, (j) => ({
    ...j,
    startStepId: r(j.startStepId) ?? '',
    steps: j.steps.map((s) => ({
      ...s,
      id: r(s.id) ?? s.id,
      ...(s.loop ? { loop: { ...s.loop, onExceededStepId: r(s.loop.onExceededStepId) } } : {}),
      ...(s.join ? { join: { ...s.join, splitStepId: r(s.join.splitStepId) } } : {}),
      ...(s.automated ? { automated: { ...s.automated, fallbackStepId: r(s.automated.fallbackStepId) } } : {}),
    })),
    transitions: j.transitions.map((t) => ({ ...t, from: r(t.from) ?? t.from, to: r(t.to) ?? t.to })),
  }));
}

export function setStartStep(def: ServiceDefinition, id: string): ServiceDefinition {
  return withJourney(def, (j) => ({ ...j, startStepId: id }));
}

// ---------- outcomes ----------

export function addOutcome(def: ServiceDefinition, stepId: string): ServiceDefinition {
  return updateStep(def, stepId, (s) => {
    const id = uniqueId('outcome', (s.outcomes ?? []).map((o) => o.id));
    return { ...s, outcomes: [...(s.outcomes ?? []), { id, label: { en: 'New outcome', ar: 'نتيجة جديدة' }, style: 'neutral' }] };
  });
}

export function updateOutcome(def: ServiceDefinition, stepId: string, outcomeId: string, patch: Partial<Outcome>): ServiceDefinition {
  let next = updateStep(def, stepId, (s) => ({
    ...s,
    outcomes: (s.outcomes ?? []).map((o) => (o.id === outcomeId ? { ...o, ...patch } : o)),
  }));
  // Keep transitions wired when the outcome id changes.
  if (patch.id && patch.id !== outcomeId) {
    next = withJourney(next, (j) => ({
      ...j,
      transitions: j.transitions.map((t) => (t.from === stepId && t.outcomeId === outcomeId ? { ...t, outcomeId: patch.id } : t)),
    }));
  }
  return next;
}

/** Removes an outcome; transitions that fired on it lose their outcome trigger. */
export function deleteOutcome(def: ServiceDefinition, stepId: string, outcomeId: string): ServiceDefinition {
  const next = updateStep(def, stepId, (s) => ({ ...s, outcomes: (s.outcomes ?? []).filter((o) => o.id !== outcomeId) }));
  return withJourney(next, (j) => ({
    ...j,
    transitions: j.transitions.map((t) => (t.from === stepId && t.outcomeId === outcomeId ? { ...t, outcomeId: undefined } : t)),
  }));
}

// ---------- transitions ----------

/**
 * Connects two steps. For steps with outcomes, the new transition fires on the first outcome
 * that is not routed yet; for decisions, the first edge becomes the default path.
 */
export function connect(def: ServiceDefinition, from: string, to: string): { definition: ServiceDefinition; transition?: Transition } {
  const source = def.journey.steps.find((s) => s.id === from);
  if (!source || !def.journey.steps.some((s) => s.id === to)) return { definition: def };
  const outgoing = def.journey.transitions.filter((t) => t.from === from);
  const tr: Transition = { id: uniqueId('t', def.journey.transitions.map((t) => t.id)), from, to };
  if (!isGateway(source.type) && source.outcomes?.length) {
    const used = new Set(outgoing.map((t) => t.outcomeId));
    const free = source.outcomes.find((o) => !used.has(o.id)) ?? source.outcomes[0];
    tr.outcomeId = free.id;
    tr.label = { ...free.label };
  }
  if (source.type === 'decision') {
    if (outgoing.length === 0) {
      tr.isDefault = true;
      tr.label = { en: 'Else (default)', ar: 'خلاف ذلك' };
    } else {
      tr.priority = Math.max(0, ...outgoing.map((t) => t.priority ?? 0)) + 1;
      tr.condition = { op: 'and', conditions: [] };
    }
  }
  if (createsCycle(def.journey, from, to)) tr.isLoopBack = true;
  return { definition: withJourney(def, (j) => ({ ...j, transitions: [...j.transitions, tr] })), transition: tr };
}

/** Routes one outcome of a step to a target step (the inspector's "Route to" picker, no canvas drag needed). */
export function routeOutcome(def: ServiceDefinition, from: string, outcomeId: string, to: string): ServiceDefinition {
  const source = def.journey.steps.find((s) => s.id === from);
  const outcome = source?.outcomes?.find((o) => o.id === outcomeId);
  if (!source || !outcome || !def.journey.steps.some((s) => s.id === to)) return def;
  const existing = def.journey.transitions.find((t) => t.from === from && t.outcomeId === outcomeId);
  if (existing) return reconnect(def, existing.id, from, to);
  const tr: Transition = {
    id: uniqueId('t', def.journey.transitions.map((t) => t.id)),
    from,
    to,
    outcomeId,
    label: { ...outcome.label },
  };
  if (createsCycle(def.journey, from, to)) tr.isLoopBack = true;
  return withJourney(def, (j) => ({ ...j, transitions: [...j.transitions, tr] }));
}

/** True when `to` already reaches `from`, i.e. the new edge would close a loop. */
export function createsCycle(journey: Journey, from: string, to: string): boolean {
  if (from === to) return true;
  const adj = adjacency(journey);
  const seen = new Set<string>();
  const stack = [to];
  while (stack.length) {
    const n = stack.pop()!;
    if (n === from) return true;
    if (seen.has(n)) continue;
    seen.add(n);
    stack.push(...(adj.get(n) ?? []));
  }
  return false;
}

export function adjacency(journey: Journey, skipLoopBacks = false): Map<string, string[]> {
  const adj = new Map<string, string[]>();
  for (const t of journey.transitions) {
    if (skipLoopBacks && t.isLoopBack) continue;
    adj.set(t.from, [...(adj.get(t.from) ?? []), t.to]);
  }
  return adj;
}

export function updateTransition(def: ServiceDefinition, id: string, patch: Partial<Transition>): ServiceDefinition {
  return withJourney(def, (j) => {
    const target = j.transitions.find((t) => t.id === id);
    return {
      ...j,
      transitions: j.transitions.map((t) => {
        if (t.id === id) return { ...t, ...patch };
        // Only one default path per source step.
        if (patch.isDefault && target && t.from === target.from && t.isDefault) return { ...t, isDefault: false };
        return t;
      }),
    };
  });
}

export function deleteTransitions(def: ServiceDefinition, ids: string[]): ServiceDefinition {
  const gone = new Set(ids);
  return withJourney(def, (j) => ({ ...j, transitions: j.transitions.filter((t) => !gone.has(t.id)) }));
}

/** Re-points an existing transition to new endpoints (edge drag on the canvas). */
export function reconnect(def: ServiceDefinition, id: string, from: string, to: string): ServiceDefinition {
  return updateTransition(def, id, { from, to, isLoopBack: createsCycle({ ...def.journey, transitions: def.journey.transitions.filter((t) => t.id !== id) }, from, to) || undefined });
}

// ---------- approvals ----------

export function upsertApprovalPolicy(def: ServiceDefinition, policy: ApprovalPolicy): ServiceDefinition {
  const list = def.approvalPolicies ?? [];
  const exists = list.some((p) => p.id === policy.id);
  return { ...def, approvalPolicies: exists ? list.map((p) => (p.id === policy.id ? policy : p)) : [...list, policy] };
}

/** Creates an approval policy matched to a step's outcomes and links it to the step. */
export function createApprovalPolicyForStep(def: ServiceDefinition, stepId: string): ServiceDefinition {
  const step = def.journey.steps.find((s) => s.id === stepId);
  const id = uniqueId(`ap${stepId.charAt(0).toUpperCase()}${stepId.slice(1)}`, (def.approvalPolicies ?? []).map((p) => p.id));
  const has = (o: string) => step?.outcomes?.some((x) => x.id === o);
  const strategy = def.assignmentStrategies?.[0]?.id ?? '';
  const policy: ApprovalPolicy = {
    id,
    name: `${step?.name.en ?? stepId} approval`,
    mode: 'single',
    levels: [{ id: 'l1', name: { en: 'Level 1', ar: 'المستوى 1' }, assignmentStrategyId: strategy }],
    ...(has('approved') ? { approveOutcomeId: 'approved' } : {}),
    ...(has('rejected') ? { rejectOutcomeId: 'rejected' } : {}),
    ...(has('returned') ? { returnOutcomeId: 'returned' } : {}),
  };
  return updateStep(upsertApprovalPolicy(def, policy), stepId, { approvalPolicyId: id });
}
