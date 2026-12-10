import { bundledSample } from '@/state/DefinitionContext';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import {
  addOutcome,
  addStep,
  channelAtY,
  connect,
  createApprovalPolicyForStep,
  createStep,
  createsCycle,
  deleteOutcome,
  deleteSteps,
  moveStep,
  renameStepId,
  routeOutcome,
  uniqueId,
  updateOutcome,
  updateTransition,
} from './model';

const def = bundledSample;
const step = (d: ServiceDefinition, id: string) => d.journey.steps.find((s) => s.id === id)!;
const tr = (d: ServiceDefinition, id: string) => d.journey.transitions.find((t) => t.id === id)!;

describe('journey model', () => {
  it('routes an unrouted outcome to a chosen step, and re-points it when routed again', () => {
    const task = createStep(def, 'task');
    const withTask = addStep(def, task);
    const outcome = task.outcomes![0].id;
    const target = def.journey.steps.find((s) => s.type === 'end')!.id;
    const routed = routeOutcome(withTask, task.id, outcome, target);
    const added = routed.journey.transitions.filter((t) => t.from === task.id);
    expect(added).toHaveLength(1);
    expect(added[0]).toMatchObject({ to: target, outcomeId: outcome });
    const other = def.journey.steps.find((s) => s.id !== task.id && s.id !== target)!.id;
    const moved = routeOutcome(routed, task.id, outcome, other);
    expect(moved.journey.transitions.filter((t) => t.from === task.id).map((t) => t.to)).toEqual([other]);
    expect(routeOutcome(withTask, task.id, 'nope', target)).toBe(withTask);
  });

  it('generates unique ids', () => {
    expect(uniqueId('task', ['a'])).toBe('task');
    expect(uniqueId('task', ['task', 'task2'])).toBe('task3');
  });

  it('creates typed steps with sensible defaults and never mutates the input', () => {
    const before = JSON.stringify(def);
    const approval = createStep(def, 'approval');
    expect(approval.outcomes?.map((o) => o.id)).toEqual(['approved', 'rejected', 'returned']);
    expect(approval.approvalPolicyId).toBe('apRenewal');
    const join = createStep(def, 'parallelJoin');
    expect(join.id).toBe('join2');
    expect(join.join).toEqual({ mode: 'all', splitStepId: 'split' });
    const next = addStep(def, createStep(def, 'task'));
    expect(next.journey.steps).toHaveLength(def.journey.steps.length + 1);
    expect(JSON.stringify(def)).toBe(before);
  });

  it('moving a step into another lane changes its channel', () => {
    expect(channelAtY(def.journey, 10)).toBe('portal');
    expect(channelAtY(def.journey, 250)).toBe('backoffice');
    expect(channelAtY(def.journey, 9999)).toBe('system');
    const moved = moveStep(def, 'review', { x: 310.4, y: 460 });
    expect(step(moved, 'review')).toMatchObject({ channel: 'system', position: { x: 310, y: 460 } });
  });

  it('deleting a step removes its transitions and dangling references', () => {
    const next = deleteSteps(def, ['inspection', 'submit']);
    expect(next.journey.transitions.some((t) => t.from === 'inspection' || t.to === 'inspection')).toBe(false);
    expect(step(next, 'noc').automated?.fallbackStepId).toBeUndefined();
    expect(next.journey.startStepId).not.toBe('submit');
  });

  it('renaming a step id rewires transitions and references', () => {
    const next = renameStepId(def, 'review', 'triage');
    expect(next.journey.transitions.filter((t) => t.to === 'triage' || t.from === 'triage').length).toBeGreaterThan(4);
    expect(next.journey.steps.some((s) => s.id === 'review')).toBe(false);
    expect(renameStepId(def, 'review', 'info')).toBe(def); // collision ignored
  });

  it('connect routes the first unrouted outcome and marks loops', () => {
    const withOutcome = addOutcome(def, 'inspection');
    const { definition, transition } = connect(withOutcome, 'inspection', 'review');
    expect(transition?.outcomeId).toBe('outcome');
    expect(transition?.isLoopBack).toBe(true);
    expect(definition.journey.transitions).toHaveLength(def.journey.transitions.length + 1);
  });

  it('connect on a decision makes the first path default and later ones conditional', () => {
    const d0 = addStep(def, { ...createStep(def, 'decision'), id: 'd' });
    const a = connect(d0, 'd', 'approve');
    expect(a.transition).toMatchObject({ isDefault: true });
    const b = connect(a.definition, 'd', 'rejected');
    expect(b.transition).toMatchObject({ priority: 1, condition: { op: 'and', conditions: [] } });
    expect(b.transition?.isDefault).toBeUndefined();
  });

  it('only one default path per source', () => {
    const next = updateTransition(def, 't6', { isDefault: true });
    expect(tr(next, 't6').isDefault).toBe(true);
    expect(tr(next, 't7').isDefault).toBe(false);
  });

  it('detects cycles', () => {
    expect(createsCycle(def.journey, 'approve', 'review')).toBe(true);
    expect(createsCycle(def.journey, 'submit', 'completed')).toBe(false);
  });

  it('renaming or deleting an outcome keeps transitions consistent', () => {
    const renamed = updateOutcome(def, 'review', 'reject', { id: 'decline' });
    expect(tr(renamed, 't4').outcomeId).toBe('decline');
    const removed = deleteOutcome(def, 'review', 'reject');
    expect(tr(removed, 't4').outcomeId).toBeUndefined();
  });

  it('creates an approval policy matched to the step outcomes', () => {
    const d0 = addStep(def, { ...createStep(def, 'approval'), id: 'finalSignOff', approvalPolicyId: undefined });
    const next = createApprovalPolicyForStep(d0, 'finalSignOff');
    const p = next.approvalPolicies!.find((x) => x.id === step(next, 'finalSignOff').approvalPolicyId)!;
    expect(p).toMatchObject({ mode: 'single', approveOutcomeId: 'approved', rejectOutcomeId: 'rejected', returnOutcomeId: 'returned' });
    expect(p.levels).toHaveLength(1);
  });
});
