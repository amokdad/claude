/**
 * Pure helpers for the Rules & SLA tab. Every edit is an immutable updater over the shared
 * ServiceDefinition (see `useDefinition().update`). No React here so it is easy to unit test.
 *
 * How the mockup concepts map onto the contract (no schema change needed):
 * - Step SLA ............ step.slaPolicyId -> sla.policies[] (target, calendar, pause rules)
 * - Reminders ........... policy.warnings[] (at % of target) and non-interrupting step.timers[]
 * - Escalation chain .... warnings + policy.onBreach[] + step.timers[], each invoking actions
 * - Auto-action timeout . interrupting step.timers[] (leave the step, optionally to targetStepId)
 * - Notifications ....... notify actions (templates, en/ar subject+body) invoked from step.onEnter/onExit
 * - Visibility per role . step.permissions.readRoleIds / editRoleIds
 * - Assignment .......... step.assignmentStrategyId -> assignmentStrategies[]
 * - Delegation .......... org.users[].outOfOffice + strategy.useOutOfOfficeDelegates + approval.allowDelegation
 * - Fees / payment ...... fees[] (amount or amountExpression, when) + step.payment
 */
import type {
  ActionInvocation,
  ApprovalPolicy,
  AssignmentStrategy,
  AssignmentType,
  BoundaryTimer,
  BusinessCalendar,
  Condition,
  Fee,
  OutOfOffice,
  ServiceAction,
  ServiceDefinition,
  SlaPolicy,
  Step,
  User,
} from '@/generated/serviceDefinition';

export type Def = ServiceDefinition;

// ---------------------------------------------------------------- durations (ISO 8601 subset)

export interface DurationParts {
  days: number;
  hours: number;
  minutes: number;
}

const DURATION_RE = /^P(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?)?$/;

/** Parses PnW / PnD / PTnH / PTnM combinations. Returns undefined for anything else. */
export function parseDuration(iso: string | undefined): DurationParts | undefined {
  if (!iso) return undefined;
  const m = DURATION_RE.exec(iso.trim().toUpperCase());
  if (!m || iso.trim().toUpperCase() === 'P' || iso.trim().toUpperCase().endsWith('T')) return undefined;
  const [, w, d, h, min] = m;
  return { days: Number(w ?? 0) * 7 + Number(d ?? 0), hours: Number(h ?? 0), minutes: Number(min ?? 0) };
}

export function formatDuration({ days, hours, minutes }: DurationParts): string {
  const time = (hours ? `${hours}H` : '') + (minutes ? `${minutes}M` : '');
  const out = `P${days ? `${days}D` : ''}${time ? `T${time}` : ''}`;
  return out === 'P' ? 'PT0M' : out;
}

export function isValidDuration(iso: string | undefined): boolean {
  return parseDuration(iso) !== undefined;
}

/** Human text such as "3 days 4 h". `units` lets callers pass localized unit labels. */
export function describeDuration(iso: string | undefined, units = { d: 'd', h: 'h', m: 'min' }): string {
  const p = parseDuration(iso);
  if (!p) return iso ?? '';
  const parts = [p.days && `${p.days}${units.d}`, p.hours && `${p.hours}${units.h}`, p.minutes && `${p.minutes}${units.m}`].filter(Boolean);
  return parts.length ? parts.join(' ') : `0${units.m}`;
}

/** Total minutes, used for ordering escalation rows. */
export function durationMinutes(iso: string | undefined): number {
  const p = parseDuration(iso);
  return p ? p.days * 1440 + p.hours * 60 + p.minutes : Number.POSITIVE_INFINITY;
}

// ---------------------------------------------------------------- ids and small utils

/** Returns `base`, or `base2`, `base3`... so the id is unique in `taken`. */
export function uniqueId(base: string, taken: Iterable<string>): string {
  const set = new Set(taken);
  const clean = base.replace(/[^A-Za-z0-9_]/g, '') || 'item';
  if (!set.has(clean)) return clean;
  let i = 2;
  while (set.has(`${clean}${i}`)) i++;
  return `${clean}${i}`;
}

function replaceById<T extends { id: string }>(list: T[] | undefined, id: string, fn: (x: T) => T): T[] {
  return (list ?? []).map((x) => (x.id === id ? fn(x) : x));
}

/** JSON keeps dates as ISO strings even though the generated type says Date. */
export function dateText(d: Date | string | undefined): string {
  if (!d) return '';
  if (typeof d === 'string') return d.slice(0, 10);
  return Number.isNaN(d.getTime()) ? '' : d.toISOString().slice(0, 10);
}
export const asDate = (s: string) => s as unknown as Date;

/** Drops keys whose value is undefined, '' or an empty array so the JSON stays tidy. */
export function compact<T extends object>(o: T): T {
  const out: Record<string, unknown> = {};
  for (const [k, v] of Object.entries(o)) {
    if (v === undefined || v === '' || (Array.isArray(v) && v.length === 0)) continue;
    out[k] = v;
  }
  return out as T;
}

// ---------------------------------------------------------------- steps

/** Steps that people or the system work on, i.e. the ones that can carry rules and SLA. */
export const RULE_STEP_TYPES = new Set<Step['type']>(['start', 'task', 'approval', 'payment', 'automated', 'subProcess', 'timer', 'notification']);

export function ruleSteps(def: Def): Step[] {
  return def.journey.steps.filter((s) => RULE_STEP_TYPES.has(s.type));
}

export function updateStep(def: Def, stepId: string, fn: (s: Step) => Step): Def {
  return { ...def, journey: { ...def.journey, steps: def.journey.steps.map((s) => (s.id === stepId ? compact(fn(s)) : s)) } };
}

// ---------------------------------------------------------------- SLA policies + calendars

export function slaPolicy(def: Def, id: string | undefined): SlaPolicy | undefined {
  return id ? def.sla?.policies?.find((p) => p.id === id) : undefined;
}

export function stepsUsingPolicy(def: Def, policyId: string): Step[] {
  return def.journey.steps.filter((s) => s.slaPolicyId === policyId);
}

export function updatePolicy(def: Def, id: string, fn: (p: SlaPolicy) => SlaPolicy): Def {
  return { ...def, sla: { ...def.sla, policies: replaceById(def.sla?.policies, id, (p) => compact(fn(p))) } };
}

/** Creates a policy for the step (default 3 working days on the first calendar) and links it. */
export function addPolicyForStep(def: Def, stepId: string): Def {
  const id = uniqueId(`sla${capitalize(stepId)}`, (def.sla?.policies ?? []).map((p) => p.id));
  const policy: SlaPolicy = compact({ id, name: stepName(def, stepId), target: 'P3D', calendarId: def.sla?.calendars?.[0]?.id, warnings: [{ atPercent: 75 }] });
  const withPolicy: Def = { ...def, sla: { ...def.sla, policies: [...(def.sla?.policies ?? []), policy] } };
  return updateStep(withPolicy, stepId, (s) => ({ ...s, slaPolicyId: id }));
}

export function setStepPolicy(def: Def, stepId: string, policyId: string | undefined): Def {
  return updateStep(def, stepId, (s) => ({ ...s, slaPolicyId: policyId }));
}

export function updateCalendar(def: Def, id: string, fn: (c: BusinessCalendar) => BusinessCalendar): Def {
  return { ...def, sla: { ...def.sla, calendars: replaceById(def.sla?.calendars, id, (c) => compact(fn(c))) } };
}

export function addCalendar(def: Def): Def {
  const id = uniqueId('calendar', (def.sla?.calendars ?? []).map((c) => c.id));
  const cal: BusinessCalendar = { id, name: 'New calendar', timeZone: 'Asia/Dubai', workingDays: ['mon', 'tue', 'wed', 'thu', 'fri'], workingHours: { start: '08:00', end: '16:00' } };
  return { ...def, sla: { ...def.sla, calendars: [...(def.sla?.calendars ?? []), cal] } };
}

export function removeCalendar(def: Def, id: string): Def {
  return { ...def, sla: { ...def.sla, calendars: (def.sla?.calendars ?? []).filter((c) => c.id !== id) } };
}

export function calendarUsage(def: Def, id: string): number {
  const policies = (def.sla?.policies ?? []).filter((p) => p.calendarId === id).length;
  const timers = def.journey.steps.reduce((n, s) => n + (s.timers ?? []).filter((t) => t.calendarId === id).length + (s.timer?.calendarId === id ? 1 : 0), 0);
  return policies + timers;
}

/** Working hours per day, e.g. 07:30-15:30 -> 8. */
export function hoursPerDay(cal: BusinessCalendar): number {
  const wh = cal.workingHours;
  if (!wh) return 24;
  const toMin = (t: string) => {
    const [h, m] = t.split(':').map(Number);
    return (h ?? 0) * 60 + (m ?? 0);
  };
  return Math.max(0, (toMin(wh.end) - toMin(wh.start)) / 60);
}

// ---------------------------------------------------------------- escalation chain

export type EscalationKind = 'warning' | 'breach' | 'timer';

/** One row of the per-step escalation chain, regardless of where it is stored. */
export interface EscalationRow {
  kind: EscalationKind;
  /** warnings index, 'breach', or timer id. */
  key: string;
  atPercent?: number;
  after?: string;
  interrupting?: boolean;
  targetStepId?: string;
  actionIds: string[];
}

/** Rows in the order they fire: warnings by %, breach, then timers by duration. */
export function escalationChain(def: Def, step: Step): EscalationRow[] {
  const policy = slaPolicy(def, step.slaPolicyId);
  const warnings: EscalationRow[] = (policy?.warnings ?? [])
    .map((w, i) => ({ kind: 'warning' as const, key: String(i), atPercent: w.atPercent, actionIds: (w.actions ?? []).map((a) => a.actionId) }))
    .sort((a, b) => (a.atPercent ?? 0) - (b.atPercent ?? 0));
  // One breach row whenever the step has an SLA, so people can add breach actions to it.
  const breach: EscalationRow[] = policy ? [{ kind: 'breach', key: 'breach', actionIds: (policy.onBreach ?? []).map((a) => a.actionId) }] : [];
  const timers: EscalationRow[] = (step.timers ?? [])
    .map((t) => ({ kind: 'timer' as const, key: t.id, after: t.after, interrupting: t.interrupting ?? false, targetStepId: t.targetStepId, actionIds: (t.actions ?? []).map((a) => a.actionId) }))
    .sort((a, b) => durationMinutes(a.after) - durationMinutes(b.after));
  return [...warnings, ...breach, ...timers];
}

const inv = (ids: string[]): ActionInvocation[] => ids.map((actionId) => ({ actionId }));

export function addWarning(def: Def, policyId: string, atPercent = 75, actionIds: string[] = []): Def {
  return updatePolicy(def, policyId, (p) => ({ ...p, warnings: [...(p.warnings ?? []), compact({ atPercent, actions: inv(actionIds) })] }));
}

export function updateWarning(def: Def, policyId: string, index: number, patch: { atPercent?: number; actionIds?: string[] }): Def {
  return updatePolicy(def, policyId, (p) => ({
    ...p,
    warnings: (p.warnings ?? []).map((w, i) =>
      i === index ? compact({ ...w, atPercent: clampPercent(patch.atPercent ?? w.atPercent), actions: patch.actionIds ? inv(patch.actionIds) : w.actions }) : w,
    ),
  }));
}

export function removeWarning(def: Def, policyId: string, index: number): Def {
  return updatePolicy(def, policyId, (p) => ({ ...p, warnings: (p.warnings ?? []).filter((_, i) => i !== index) }));
}

/** Replaces the actions run when the SLA is breached (stored as policy.onBreach, in order). */
export function setBreachActions(def: Def, policyId: string, actionIds: string[]): Def {
  return updatePolicy(def, policyId, (p) => ({ ...p, onBreach: inv(actionIds) }));
}

export function addTimer(def: Def, stepId: string, init: Partial<BoundaryTimer> = {}): Def {
  const step = def.journey.steps.find((s) => s.id === stepId);
  const id = uniqueId(`${stepId}Timer`, (step?.timers ?? []).map((t) => t.id));
  const timer: BoundaryTimer = compact({ id, after: 'P1D', interrupting: false, ...init });
  return updateStep(def, stepId, (s) => ({ ...s, timers: [...(s.timers ?? []), timer] }));
}

export function updateTimer(def: Def, stepId: string, timerId: string, patch: Partial<BoundaryTimer> & { actionIds?: string[] }): Def {
  const { actionIds, ...rest } = patch;
  return updateStep(def, stepId, (s) => ({
    ...s,
    timers: (s.timers ?? []).map((t) => {
      if (t.id !== timerId) return t;
      const next: BoundaryTimer = { ...t, ...rest, actions: actionIds ? inv(actionIds) : t.actions };
      if (!next.interrupting) delete next.targetStepId;
      return compact(next);
    }),
  }));
}

export function removeTimer(def: Def, stepId: string, timerId: string): Def {
  return updateStep(def, stepId, (s) => ({ ...s, timers: (s.timers ?? []).filter((t) => t.id !== timerId) }));
}

const clampPercent = (n: number) => Math.max(1, Math.min(99, Math.round(n)));

// ---------------------------------------------------------------- actions (notification templates, escalations)

export function action(def: Def, id: string): ServiceAction | undefined {
  return def.actions?.find((a) => a.id === id);
}

export function updateAction(def: Def, id: string, fn: (a: ServiceAction) => ServiceAction): Def {
  return { ...def, actions: replaceById(def.actions, id, (a) => compact(fn(a))) };
}

export function addAction(def: Def, a: Omit<ServiceAction, 'id'> & { id?: string }): { def: Def; id: string } {
  const id = uniqueId(a.id ?? a.type, (def.actions ?? []).map((x) => x.id));
  return { def: { ...def, actions: [...(def.actions ?? []), compact({ ...a, id } as ServiceAction)] }, id };
}

/** Quick-create presets used by the escalation chain "+ Add" menu. */
export function newNotifyAction(recipient: string, templateId: string): Omit<ServiceAction, 'id'> & { id: string } {
  return {
    id: `notify${capitalize(templateId)}`,
    type: 'notify',
    name: `Notify ${recipient}`,
    notify: { channels: ['email'], recipients: [recipient], templateId, subject: { en: '', ar: '' }, body: { en: '', ar: '' } },
  };
}

export function newEscalateAction(def: Def, toStrategyId: string): Omit<ServiceAction, 'id'> & { id: string } {
  const strategy = def.assignmentStrategies?.find((s) => s.id === toStrategyId);
  return { id: `escalateTo${capitalize(toStrategyId)}`, type: 'escalate', name: `Escalate to ${strategy?.name ?? toStrategyId}`, params: { toStrategyId } };
}

export function actionUsage(def: Def, actionId: string): string[] {
  const where: string[] = [];
  for (const s of def.journey.steps) {
    if (s.onEnter?.some((a) => a.actionId === actionId)) where.push(`${s.id}.onEnter`);
    if (s.onExit?.some((a) => a.actionId === actionId)) where.push(`${s.id}.onExit`);
    if (s.timers?.some((t) => t.actions?.some((a) => a.actionId === actionId))) where.push(`${s.id}.timers`);
    if (s.automated?.actionIds?.includes(actionId)) where.push(`${s.id}.automated`);
  }
  for (const p of def.sla?.policies ?? []) {
    if (p.warnings?.some((w) => w.actions?.some((a) => a.actionId === actionId))) where.push(`sla.${p.id}.warnings`);
    if (p.onBreach?.some((a) => a.actionId === actionId)) where.push(`sla.${p.id}.onBreach`);
  }
  return where;
}

// ---------------------------------------------------------------- step notifications (onEnter / onExit)

export type NotificationTrigger = { on: 'enter' } | { on: 'exit'; outcomeId?: string };

export interface StepNotification {
  hook: 'onEnter' | 'onExit';
  index: number;
  actionId: string;
  trigger: NotificationTrigger;
}

/** Condition used for "on outcome X": step.<id>.outcome eq X. */
export const outcomeCondition = (stepId: string, outcomeId: string): Condition => ({ op: 'compare', left: `step.${stepId}.outcome`, operator: 'eq', right: outcomeId });

function outcomeOf(stepId: string, when: Condition | undefined): string | undefined {
  if (when?.op === 'compare' && when.left === `step.${stepId}.outcome` && when.operator === 'eq' && typeof when.right === 'string') return when.right;
  return undefined;
}

export function stepNotifications(def: Def, step: Step): StepNotification[] {
  const isNotify = (id: string) => action(def, id)?.type === 'notify';
  const enter = (step.onEnter ?? []).map((a, index) => ({ a, index })).filter(({ a }) => isNotify(a.actionId));
  const exit = (step.onExit ?? []).map((a, index) => ({ a, index })).filter(({ a }) => isNotify(a.actionId));
  return [
    ...enter.map(({ a, index }) => ({ hook: 'onEnter' as const, index, actionId: a.actionId, trigger: { on: 'enter' } as NotificationTrigger })),
    ...exit.map(({ a, index }) => ({ hook: 'onExit' as const, index, actionId: a.actionId, trigger: { on: 'exit', outcomeId: outcomeOf(step.id, a.when) } as NotificationTrigger })),
  ];
}

export function addStepNotification(def: Def, stepId: string, actionId: string, trigger: NotificationTrigger): Def {
  return updateStep(def, stepId, (s) => {
    if (trigger.on === 'enter') return { ...s, onEnter: [...(s.onEnter ?? []), { actionId }] };
    const invocation: ActionInvocation = trigger.outcomeId ? { actionId, when: outcomeCondition(stepId, trigger.outcomeId) } : { actionId };
    return { ...s, onExit: [...(s.onExit ?? []), invocation] };
  });
}

export function removeStepNotification(def: Def, stepId: string, hook: 'onEnter' | 'onExit', index: number): Def {
  return updateStep(def, stepId, (s) => ({ ...s, [hook]: (s[hook] ?? []).filter((_, i) => i !== index) }));
}

// ---------------------------------------------------------------- visibility per role

export type Access = 'hidden' | 'read' | 'edit';

export function roleAccess(step: Step, roleId: string): Access {
  if (step.permissions?.editRoleIds?.includes(roleId)) return 'edit';
  if (step.permissions?.readRoleIds?.includes(roleId)) return 'read';
  return 'hidden';
}

/** Edit implies read, so an edit role is stored in both lists. */
export function setRoleAccess(def: Def, stepId: string, roleId: string, access: Access): Def {
  return updateStep(def, stepId, (s) => {
    const read = (s.permissions?.readRoleIds ?? []).filter((r) => r !== roleId);
    const edit = (s.permissions?.editRoleIds ?? []).filter((r) => r !== roleId);
    if (access !== 'hidden') read.push(roleId);
    if (access === 'edit') edit.push(roleId);
    const permissions = compact({ readRoleIds: read, editRoleIds: edit });
    return { ...s, permissions: Object.keys(permissions).length ? permissions : undefined };
  });
}

// ---------------------------------------------------------------- assignment

export const ASSIGNMENT_TYPES: AssignmentType[] = ['specificUser', 'teamQueue', 'roundRobin', 'leastLoaded', 'byFieldValue', 'managerOfSubmitter', 'previousAssignee', 'submitter', 'approvalChain', 'system', 'expression'];

/** Which strategy fields each type uses. Other type-specific fields are cleared on type change. */
export const ASSIGNMENT_FIELDS: Record<AssignmentType, (keyof AssignmentStrategy)[]> = {
  specificUser: ['userId'],
  teamQueue: ['teamId', 'queue', 'claimMode'],
  roundRobin: ['teamId', 'roleId'],
  leastLoaded: ['teamId', 'roleId'],
  byFieldValue: ['field', 'valueMap'],
  managerOfSubmitter: [],
  previousAssignee: ['previousStepId'],
  submitter: [],
  approvalChain: [],
  system: [],
  expression: ['expression'],
};

const TYPE_SPECIFIC: (keyof AssignmentStrategy)[] = ['userId', 'teamId', 'queue', 'claimMode', 'roleId', 'field', 'valueMap', 'previousStepId', 'expression'];

export function strategy(def: Def, id: string | undefined): AssignmentStrategy | undefined {
  return id ? def.assignmentStrategies?.find((s) => s.id === id) : undefined;
}

export function updateStrategy(def: Def, id: string, fn: (s: AssignmentStrategy) => AssignmentStrategy): Def {
  return { ...def, assignmentStrategies: replaceById(def.assignmentStrategies, id, (s) => compact(fn(s))) };
}

export function setStrategyType(def: Def, id: string, type: AssignmentType): Def {
  return updateStrategy(def, id, (s) => {
    const keep = new Set(ASSIGNMENT_FIELDS[type]);
    const next: AssignmentStrategy = { ...s, type };
    for (const k of TYPE_SPECIFIC) if (!keep.has(k)) delete next[k];
    if (type === 'byFieldValue' && !next.valueMap) next.valueMap = [];
    return next;
  });
}

export function addStrategyForStep(def: Def, stepId: string, type: AssignmentType = 'teamQueue'): Def {
  const id = uniqueId(`asg${capitalize(stepId)}`, (def.assignmentStrategies ?? []).map((s) => s.id));
  const s: AssignmentStrategy = { id, name: `${stepName(def, stepId)} assignment`, type };
  const next: Def = { ...def, assignmentStrategies: [...(def.assignmentStrategies ?? []), s] };
  return updateStep(next, stepId, (st) => ({ ...st, assignmentStrategyId: id }));
}

/** One-line explanation of who gets the work, for the step list and summaries. */
export function describeStrategy(def: Def, s: AssignmentStrategy | undefined): string {
  if (!s) return 'Unassigned';
  const team = s.teamId ? def.org?.teams?.find((t) => t.id === s.teamId)?.name ?? s.teamId : undefined;
  const user = s.userId ? def.org?.users?.find((u) => u.id === s.userId)?.name ?? s.userId : undefined;
  switch (s.type) {
    case 'specificUser':
      return user ?? 'Specific user';
    case 'teamQueue':
      return `${team ?? 'Team'} queue${s.claimMode === 'claim' ? ' (claim)' : ''}`;
    case 'roundRobin':
      return `Round-robin in ${team ?? 'team'}`;
    case 'leastLoaded':
      return `Least loaded in ${team ?? 'team'}`;
    case 'byFieldValue':
      return `By ${s.field ?? 'field'} (${s.valueMap?.length ?? 0} rules)`;
    case 'managerOfSubmitter':
      return "Submitter's manager";
    case 'previousAssignee':
      return `Same person as ${s.previousStepId ?? 'previous step'}`;
    case 'submitter':
      return 'Applicant';
    case 'approvalChain':
      return 'Approval chain';
    case 'system':
      return 'System';
    case 'expression':
      return `Formula: ${s.expression ?? ''}`;
  }
}

// ---------------------------------------------------------------- approvals

export function updateApproval(def: Def, id: string, fn: (p: ApprovalPolicy) => ApprovalPolicy): Def {
  return { ...def, approvalPolicies: replaceById(def.approvalPolicies, id, (p) => compact(fn(p))) };
}

// ---------------------------------------------------------------- delegation

export function updateUserOutOfOffice(def: Def, userId: string, ooo: OutOfOffice | undefined): Def {
  const users = (def.org?.users ?? []).map((u): User => (u.id === userId ? compact({ ...u, outOfOffice: ooo && Object.keys(compact(ooo)).length ? compact(ooo) : undefined }) : u));
  return { ...def, org: { ...def.org, users } };
}

/** Who actually receives work for `userId` on `onDate` (YYYY-MM-DD), following delegate chains. */
export function effectiveAssignee(def: Def, userId: string, onDate: string): { userId: string; via: string[] } {
  const via: string[] = [];
  let current = userId;
  const seen = new Set<string>();
  while (!seen.has(current)) {
    seen.add(current);
    const u = def.org?.users?.find((x) => x.id === current);
    const o = u?.outOfOffice;
    if (!o?.delegateUserId) break;
    const from = dateText(o.from);
    const until = dateText(o.until);
    const away = (!from || from <= onDate) && (!until || onDate <= until);
    if (!away) break;
    via.push(current);
    current = o.delegateUserId;
  }
  return { userId: current, via };
}

// ---------------------------------------------------------------- fees

export function updateFee(def: Def, id: string, fn: (f: Fee) => Fee): Def {
  return { ...def, fees: replaceById(def.fees, id, (f) => compact(fn(f))) };
}

export function addFee(def: Def): Def {
  const id = uniqueId('fee', (def.fees ?? []).map((f) => f.id));
  const currency = def.fees?.[0]?.currency ?? 'AED';
  return { ...def, fees: [...(def.fees ?? []), { id, name: { en: 'New fee', ar: 'رسوم جديدة' }, amount: 0, currency }] };
}

export function removeFee(def: Def, id: string): Def {
  const steps = def.journey.steps.map((s) => (s.payment ? { ...s, payment: { ...s.payment, feeIds: s.payment.feeIds.filter((f) => f !== id) } } : s));
  return { ...def, fees: (def.fees ?? []).filter((f) => f.id !== id), journey: { ...def.journey, steps } };
}

/**
 * Evaluates the fee lines for sample values. Supports `path * n`, `path + n`, plain numbers and
 * paths; anything else returns undefined (the real engine evaluates on the server).
 */
export function evaluateFees(fees: Fee[], values: Record<string, unknown>): { id: string; amount: number | undefined; applies: boolean; vat: number }[] {
  return fees.map((f) => {
    const applies = f.when ? evaluateCondition(f.when, values) : true;
    const amount = f.amountExpression ? evaluateArithmetic(f.amountExpression, values) : f.amount;
    const vat = amount !== undefined && f.vatPercent ? (amount * f.vatPercent) / 100 : 0;
    return { id: f.id, amount, applies, vat };
  });
}

export function evaluateArithmetic(expr: string, values: Record<string, unknown>): number | undefined {
  const tokens = expr.trim().split(/\s*([*+\-/])\s*/);
  const val = (t: string): number | undefined => {
    if (/^-?\d+(\.\d+)?$/.test(t)) return Number(t);
    const v = values[t];
    const n = typeof v === 'number' ? v : typeof v === 'string' && v !== '' ? Number(v) : NaN;
    return Number.isFinite(n) ? n : undefined;
  };
  let acc = val(tokens[0] ?? '');
  for (let i = 1; i < tokens.length; i += 2) {
    const rhs = val(tokens[i + 1] ?? '');
    if (acc === undefined || rhs === undefined) return undefined;
    switch (tokens[i]) {
      case '*': acc *= rhs; break;
      case '+': acc += rhs; break;
      case '-': acc -= rhs; break;
      case '/': acc = rhs === 0 ? undefined : acc / rhs; break;
    }
  }
  return acc;
}

export function evaluateCondition(c: Condition, values: Record<string, unknown>): boolean {
  switch (c.op) {
    case 'always':
      return true;
    case 'and':
      return (c.conditions ?? []).every((x) => evaluateCondition(x, values));
    case 'or':
      return (c.conditions ?? []).some((x) => evaluateCondition(x, values));
    case 'not':
      return !evaluateCondition(c.conditions?.[0] ?? { op: 'always' }, values);
    case 'expr':
      return false;
    case 'compare': {
      const left = values[c.left ?? ''];
      const right = c.rightRef ? values[c.rightRef] : c.right;
      const num = (x: unknown) => (typeof x === 'number' ? x : Number(x));
      switch (c.operator) {
        case 'eq': return String(left) === String(right);
        case 'ne': return String(left) !== String(right);
        case 'gt': return num(left) > num(right);
        case 'ge': return num(left) >= num(right);
        case 'lt': return num(left) < num(right);
        case 'le': return num(left) <= num(right);
        case 'in': return Array.isArray(right) && right.map(String).includes(String(left));
        case 'notIn': return Array.isArray(right) && !right.map(String).includes(String(left));
        case 'isEmpty': return left === undefined || left === null || left === '';
        case 'isNotEmpty': return !(left === undefined || left === null || left === '');
        case 'contains': return String(left ?? '').includes(String(right));
        default: return false;
      }
    }
  }
}

/** Paths referenced by fee expressions and conditions, for the "try it" calculator inputs. */
export function feeInputs(fees: Fee[]): string[] {
  const out = new Set<string>();
  const walk = (c: Condition | undefined) => {
    if (!c) return;
    if (c.left) out.add(c.left);
    if (c.rightRef) out.add(c.rightRef);
    c.conditions?.forEach(walk);
  };
  for (const f of fees) {
    f.amountExpression?.split(/[^A-Za-z0-9_.]+/).filter((t) => /^[A-Za-z]/.test(t)).forEach((t) => out.add(t));
    walk(f.when);
  }
  return [...out];
}

// ---------------------------------------------------------------- validation

export interface RuleIssue {
  stepId?: string;
  message: string;
}

/** Reference and value checks for everything this tab edits. Empty list = consistent. */
export function ruleIssues(def: Def): RuleIssue[] {
  const issues: RuleIssue[] = [];
  const ids = <T extends { id: string }>(xs: T[] | undefined) => new Set((xs ?? []).map((x) => x.id));
  const policies = ids(def.sla?.policies);
  const calendars = ids(def.sla?.calendars);
  const strategies = ids(def.assignmentStrategies);
  const actions = ids(def.actions);
  const steps = ids(def.journey.steps);
  const fees = ids(def.fees);
  const roles = ids(def.org?.roles);
  const users = ids(def.org?.users);

  for (const s of def.journey.steps) {
    if (s.slaPolicyId && !policies.has(s.slaPolicyId)) issues.push({ stepId: s.id, message: `SLA policy "${s.slaPolicyId}" does not exist` });
    if (s.assignmentStrategyId && !strategies.has(s.assignmentStrategyId)) issues.push({ stepId: s.id, message: `Assignment strategy "${s.assignmentStrategyId}" does not exist` });
    for (const t of s.timers ?? []) {
      if (!isValidDuration(t.after)) issues.push({ stepId: s.id, message: `Timer "${t.id}" has an invalid duration "${t.after}"` });
      if (t.targetStepId && !steps.has(t.targetStepId)) issues.push({ stepId: s.id, message: `Timer "${t.id}" targets missing step "${t.targetStepId}"` });
      if (t.calendarId && !calendars.has(t.calendarId)) issues.push({ stepId: s.id, message: `Timer "${t.id}" uses missing calendar "${t.calendarId}"` });
      for (const a of t.actions ?? []) if (!actions.has(a.actionId)) issues.push({ stepId: s.id, message: `Timer "${t.id}" runs missing action "${a.actionId}"` });
    }
    for (const a of [...(s.onEnter ?? []), ...(s.onExit ?? [])]) if (!actions.has(a.actionId)) issues.push({ stepId: s.id, message: `Step runs missing action "${a.actionId}"` });
    for (const r of [...(s.permissions?.readRoleIds ?? []), ...(s.permissions?.editRoleIds ?? [])]) if (!roles.has(r)) issues.push({ stepId: s.id, message: `Visibility references missing role "${r}"` });
    if (s.payment) {
      if (s.payment.feeIds.length === 0) issues.push({ stepId: s.id, message: 'Payment step has no fees' });
      for (const f of s.payment.feeIds) if (!fees.has(f)) issues.push({ stepId: s.id, message: `Payment references missing fee "${f}"` });
      if (s.payment.paymentWindow && !isValidDuration(s.payment.paymentWindow)) issues.push({ stepId: s.id, message: `Payment window "${s.payment.paymentWindow}" is not a valid duration` });
    }
  }
  for (const p of def.sla?.policies ?? []) {
    if (!isValidDuration(p.target)) issues.push({ message: `SLA "${p.name ?? p.id}" has an invalid target "${p.target}"` });
    if (p.calendarId && !calendars.has(p.calendarId)) issues.push({ message: `SLA "${p.name ?? p.id}" uses missing calendar "${p.calendarId}"` });
    for (const w of p.warnings ?? []) {
      if (w.atPercent <= 0 || w.atPercent >= 100) issues.push({ message: `SLA "${p.name ?? p.id}" warning at ${w.atPercent}% must be between 1 and 99` });
      for (const a of w.actions ?? []) if (!actions.has(a.actionId)) issues.push({ message: `SLA "${p.name ?? p.id}" warning runs missing action "${a.actionId}"` });
    }
    for (const a of p.onBreach ?? []) if (!actions.has(a.actionId)) issues.push({ message: `SLA "${p.name ?? p.id}" breach runs missing action "${a.actionId}"` });
  }
  for (const c of def.sla?.calendars ?? []) {
    if (c.workingDays.length === 0) issues.push({ message: `Calendar "${c.name ?? c.id}" has no working days` });
    if (c.workingHours && hoursPerDay(c) <= 0) issues.push({ message: `Calendar "${c.name ?? c.id}" ends before it starts` });
  }
  for (const s of def.assignmentStrategies ?? []) {
    const label = s.name ?? s.id;
    if (s.type === 'specificUser' && (!s.userId || !users.has(s.userId))) issues.push({ message: `Strategy "${label}" needs an existing user` });
    if ((s.type === 'teamQueue' || s.type === 'roundRobin' || s.type === 'leastLoaded') && !s.teamId && !s.roleId) issues.push({ message: `Strategy "${label}" needs a team` });
    if (s.type === 'byFieldValue' && !s.field) issues.push({ message: `Strategy "${label}" needs a field` });
    if (s.type === 'expression' && !s.expression) issues.push({ message: `Strategy "${label}" needs a formula` });
    if (s.fallbackStrategyId && !strategies.has(s.fallbackStrategyId)) issues.push({ message: `Strategy "${label}" falls back to missing "${s.fallbackStrategyId}"` });
    for (const v of s.valueMap ?? []) if (!strategies.has(v.strategyId)) issues.push({ message: `Strategy "${label}" maps to missing "${v.strategyId}"` });
  }
  for (const f of def.fees ?? []) {
    if (f.amount === undefined && !f.amountExpression) issues.push({ message: `Fee "${f.name.en}" has no amount or formula` });
  }
  for (const u of def.org?.users ?? []) {
    const d = u.outOfOffice?.delegateUserId;
    if (d && !users.has(d)) issues.push({ message: `${u.name} delegates to missing user "${d}"` });
    if (d === u.id) issues.push({ message: `${u.name} delegates to themselves` });
  }
  return issues;
}

// ---------------------------------------------------------------- misc

function capitalize(s: string): string {
  return s.charAt(0).toUpperCase() + s.slice(1);
}

function stepName(def: Def, stepId: string): string {
  return def.journey.steps.find((s) => s.id === stepId)?.name.en ?? stepId;
}
