import { bundledSample } from '@/state/DefinitionContext';
import {
  addAction,
  addCalendar,
  addFee,
  addPolicyForStep,
  addStepNotification,
  addStrategyForStep,
  addTimer,
  addWarning,
  describeDuration,
  effectiveAssignee,
  escalationChain,
  evaluateArithmetic,
  evaluateFees,
  feeInputs,
  formatDuration,
  hoursPerDay,
  newEscalateAction,
  parseDuration,
  removeCalendar,
  removeFee,
  removeStepNotification,
  removeTimer,
  roleAccess,
  ruleIssues,
  ruleSteps,
  setBreachActions,
  setRoleAccess,
  setStrategyType,
  stepNotifications,
  uniqueId,
  updateTimer,
  updateUserOutOfOffice,
  updateWarning,
  type Def,
} from './model';

const sample = (): Def => structuredClone(bundledSample);
const step = (d: Def, id: string) => d.journey.steps.find((s) => s.id === id)!;

describe('durations', () => {
  it.each([
    ['P3D', { days: 3, hours: 0, minutes: 0 }],
    ['PT4H', { days: 0, hours: 4, minutes: 0 }],
    ['P1DT2H30M', { days: 1, hours: 2, minutes: 30 }],
    ['P2W', { days: 14, hours: 0, minutes: 0 }],
  ])('parses %s', (iso, parts) => expect(parseDuration(iso)).toEqual(parts));

  it.each(['', 'P', 'PT', '3D', 'P1Y', 'abc'])('rejects %s', (iso) => expect(parseDuration(iso)).toBeUndefined());

  it('round-trips and describes', () => {
    expect(formatDuration({ days: 1, hours: 2, minutes: 0 })).toBe('P1DT2H');
    expect(formatDuration({ days: 0, hours: 0, minutes: 0 })).toBe('PT0M');
    expect(describeDuration('P1DT2H')).toBe('1d 2h');
  });
});

describe('sample definition', () => {
  it('has no rule issues', () => {
    expect(ruleIssues(sample())).toEqual([]);
  });

  it('lists only steps that carry rules', () => {
    const ids = ruleSteps(sample()).map((s) => s.id);
    expect(ids).toContain('review');
    expect(ids).toContain('pay');
    expect(ids).not.toContain('needsInspection');
    expect(ids).not.toContain('completed');
  });
});

describe('escalation chain', () => {
  it('orders warnings, breach, then timers for the review step', () => {
    const d = sample();
    const rows = escalationChain(d, step(d, 'review'));
    expect(rows.map((r) => r.kind)).toEqual(['warning', 'breach', 'timer']);
    expect(rows[0]).toMatchObject({ atPercent: 75, actionIds: ['notifyAssigneeReminder'] });
    expect(rows[1]).toMatchObject({ actionIds: ['escalateToManagers'] });
    expect(rows[2]).toMatchObject({ after: 'P2D', interrupting: false });
  });

  it('edits warnings, breach actions and timers immutably', () => {
    const d0 = sample();
    let d = addWarning(d0, 'slaReview', 50, ['notifyManagerWarning']);
    d = updateWarning(d, 'slaReview', 0, { atPercent: 140 });
    d = setBreachActions(d, 'slaReview', ['escalateToManagers', 'notifyManagerWarning']);
    d = addTimer(d, 'review', { after: 'P5D' });
    const rows = escalationChain(d, step(d, 'review'));
    expect(rows.filter((r) => r.kind === 'warning').map((r) => r.atPercent)).toEqual([50, 99]);
    expect(rows.find((r) => r.kind === 'breach')?.actionIds).toEqual(['escalateToManagers', 'notifyManagerWarning']);
    expect(rows.filter((r) => r.kind === 'timer').map((r) => r.after)).toEqual(['P2D', 'P5D']);
    expect(escalationChain(d0, step(d0, 'review'))).toHaveLength(3);
  });

  it('drops targetStepId when a timer stops interrupting', () => {
    let d = updateTimer(sample(), 'info', 'infoTimeout', { interrupting: false });
    expect(step(d, 'info').timers?.[0]?.targetStepId).toBeUndefined();
    d = removeTimer(d, 'info', 'infoTimeout');
    expect(step(d, 'info').timers).toBeUndefined();
  });

  it('creates and links a policy for a step without SLA', () => {
    const d = addPolicyForStep(sample(), 'pay');
    const id = step(d, 'pay').slaPolicyId!;
    expect(d.sla?.policies?.find((p) => p.id === id)).toMatchObject({ target: 'P3D', calendarId: 'uaeGov' });
    expect(ruleIssues(d)).toEqual([]);
  });

  it('flags missing references', () => {
    let d = setBreachActions(sample(), 'slaReview', ['nope']);
    d = updateTimer(d, 'review', 'reviewReminder', { after: 'soon' });
    const msgs = ruleIssues(d).map((i) => i.message);
    expect(msgs).toEqual(expect.arrayContaining([expect.stringContaining('missing action "nope"'), expect.stringContaining('invalid duration "soon"')]));
  });
});

describe('notifications', () => {
  it('adds an outcome-triggered notification and reads it back', () => {
    let d = addStepNotification(sample(), 'review', 'notifyReceipt', { on: 'exit', outcomeId: 'returned' });
    const rows = stepNotifications(d, step(d, 'review'));
    const row = rows.find((r) => r.actionId === 'notifyReceipt')!;
    expect(row.trigger).toEqual({ on: 'exit', outcomeId: 'returned' });
    expect(step(d, 'review').onExit?.at(-1)?.when).toEqual({ op: 'compare', left: 'step.review.outcome', operator: 'eq', right: 'returned' });
    d = removeStepNotification(d, 'review', row.hook, row.index);
    expect(stepNotifications(d, step(d, 'review')).some((r) => r.actionId === 'notifyReceipt')).toBe(false);
  });

  it('creates escalation actions with unique ids', () => {
    const a = addAction(sample(), newEscalateAction(sample(), 'asgDirector'));
    const b = addAction(a.def, newEscalateAction(a.def, 'asgDirector'));
    expect(a.id).toBe('escalateToAsgDirector');
    expect(b.id).toBe('escalateToAsgDirector2');
    expect(b.def.actions?.find((x) => x.id === a.id)?.params).toEqual({ toStrategyId: 'asgDirector' });
  });
});

describe('visibility', () => {
  it('stores edit as read + edit and hidden as neither', () => {
    let d = setRoleAccess(sample(), 'review', 'reviewer', 'edit');
    expect(step(d, 'review').permissions).toEqual({ readRoleIds: ['reviewer'], editRoleIds: ['reviewer'] });
    expect(roleAccess(step(d, 'review'), 'reviewer')).toBe('edit');
    d = setRoleAccess(d, 'review', 'reviewer', 'read');
    expect(roleAccess(step(d, 'review'), 'reviewer')).toBe('read');
    d = setRoleAccess(d, 'review', 'reviewer', 'hidden');
    expect(step(d, 'review').permissions).toBeUndefined();
  });
});

describe('assignment', () => {
  it('clears fields that do not belong to the new type', () => {
    const d = setStrategyType(sample(), 'asgManagersQueue', 'specificUser');
    const s = d.assignmentStrategies!.find((x) => x.id === 'asgManagersQueue')!;
    expect(s).toMatchObject({ type: 'specificUser' });
    expect(s.teamId).toBeUndefined();
    expect(s.claimMode).toBeUndefined();
    expect(ruleIssues(d).map((i) => i.message)).toContain('Strategy "Licensing managers queue" needs an existing user');
  });

  it('creates a strategy for a step', () => {
    const d = addStrategyForStep(sample(), 'issue', 'roundRobin');
    expect(step(d, 'issue').assignmentStrategyId).toBe('asgIssue');
  });
});

describe('delegation', () => {
  it('follows out-of-office delegates within the date range', () => {
    const d = sample();
    expect(effectiveAssignee(d, 'uLayla', '2026-12-10')).toEqual({ userId: 'uYousef', via: ['uLayla'] });
    expect(effectiveAssignee(d, 'uLayla', '2026-12-25')).toEqual({ userId: 'uLayla', via: [] });
  });

  it('stops on delegate cycles and reports self-delegation', () => {
    let d = updateUserOutOfOffice(sample(), 'uYousef', { delegateUserId: 'uLayla' });
    expect(effectiveAssignee(d, 'uLayla', '2026-12-10').userId).toBe('uLayla');
    d = updateUserOutOfOffice(d, 'uOmar', { delegateUserId: 'uOmar' });
    expect(ruleIssues(d).map((i) => i.message)).toContain('Omar Saleh delegates to themselves');
    d = updateUserOutOfOffice(d, 'uOmar', undefined);
    expect(d.org?.users?.find((u) => u.id === 'uOmar')?.outOfOffice).toBeUndefined();
  });
});

describe('fees', () => {
  it('evaluates sample fees', () => {
    const d = sample();
    const r = evaluateFees(d.fees!, { 'form.renewalPeriodYears': 2, 'form.activity.riskLevel': 'high' });
    expect(r.map((x) => [x.id, x.applies, x.amount])).toEqual([
      ['renewalFee', true, 3000],
      ['highRiskSurcharge', true, 750],
      ['knowledgeFee', true, 10],
    ]);
    expect(evaluateFees(d.fees!, { 'form.activity.riskLevel': 'low' })[1]!.applies).toBe(false);
    expect(feeInputs(d.fees!)).toEqual(['form.renewalPeriodYears', 'form.activity.riskLevel']);
  });

  it('handles arithmetic edge cases', () => {
    expect(evaluateArithmetic('a * 2 + 1', { a: '3' })).toBe(7);
    expect(evaluateArithmetic('a / 0', { a: 1 })).toBeUndefined();
    expect(evaluateArithmetic('missing * 2', {})).toBeUndefined();
  });

  it('removing a fee also removes it from payment steps', () => {
    const d = removeFee(sample(), 'knowledgeFee');
    expect(step(d, 'pay').payment?.feeIds).toEqual(['renewalFee', 'highRiskSurcharge']);
    const e = addFee(d);
    expect(e.fees?.at(-1)).toMatchObject({ id: 'fee', currency: 'AED' });
    expect(ruleIssues(e)).toEqual([]);
  });
});

describe('calendars', () => {
  it('computes hours and adds / removes calendars', () => {
    const d = addCalendar(sample());
    expect(d.sla?.calendars).toHaveLength(2);
    expect(hoursPerDay(d.sla!.calendars![0]!)).toBe(8);
    expect(removeCalendar(d, 'calendar').sla?.calendars).toHaveLength(1);
  });

  it('uniqueId skips taken ids', () => {
    expect(uniqueId('a-b', ['ab', 'ab2'])).toBe('ab3');
  });
});
