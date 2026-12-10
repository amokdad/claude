import { bundledSample } from '@/state/DefinitionContext';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import { validateJourney } from './validate';
import { addStep, createStep, deleteTransitions, updateStep, updateTransition, upsertApprovalPolicy } from './model';

const codes = (d: ServiceDefinition) => validateJourney(d).map((i) => i.code);
const clone = (): ServiceDefinition => structuredClone(bundledSample);

describe('validateJourney', () => {
  it('accepts the reference sample without issues', () => {
    expect(validateJourney(bundledSample)).toEqual([]);
  });

  it('flags dead ends, unrouted outcomes and unreachable steps', () => {
    const d = addStep(clone(), { ...createStep(bundledSample, 'task'), id: 'orphan' });
    const c = codes(d);
    expect(c).toContain('deadEnd');
    expect(c).toContain('unreachable');
    expect(c).toContain('unroutedOutcome');
  });

  it('requires a start and an end', () => {
    const d = clone();
    d.journey.startStepId = 'nope';
    d.journey.steps = d.journey.steps.filter((s) => s.type !== 'end');
    d.journey.transitions = d.journey.transitions.filter((t) => d.journey.steps.some((s) => s.id === t.to));
    expect(codes(d)).toEqual(expect.arrayContaining(['noStart', 'noEnd']));
  });

  it('checks decisions: default path and complete conditions', () => {
    let d = updateTransition(clone(), 't7', { isDefault: false });
    expect(codes(d)).toContain('noDefault');
    expect(codes(d)).toContain('missingCondition'); // t7 now non-default without condition
    d = updateTransition(clone(), 't6', { isDefault: true });
    d.journey.transitions.find((t) => t.id === 't7')!.isDefault = true;
    expect(codes(d)).toContain('multipleDefaults');
    d = updateTransition(clone(), 't6', { condition: { op: 'and', conditions: [{ op: 'compare', left: 'form.companyName', operator: 'eq', right: '' }] } });
    expect(codes(d)).toContain('missingCondition');
  });

  it('checks parallel join quorum against incoming branches and split pairing', () => {
    let d = updateStep(clone(), 'join', { join: { mode: 'quorum', quorum: 3, splitStepId: 'split' } });
    expect(codes(d)).toContain('joinQuorumTooHigh');
    d = updateStep(clone(), 'join', { join: { mode: 'quorum', splitStepId: 'review' } });
    expect(codes(d)).toEqual(expect.arrayContaining(['joinQuorum', 'joinBadSplit']));
    d = deleteTransitions(clone(), ['t9']);
    expect(codes(d)).toEqual(expect.arrayContaining(['splitBranches', 'unreachable']));
  });

  it('requires loops to be marked and guarded', () => {
    let d = updateTransition(clone(), 't3', { isLoopBack: false });
    expect(validateJourney(d).find((i) => i.code === 'unmarkedLoop')?.transitionId).toBe('t3');
    d = updateStep(clone(), 'review', { loop: undefined });
    expect(codes(d)).toContain('unguardedLoop');
  });

  it('checks approval policy wiring, levels and committee quorum', () => {
    let d = updateStep(clone(), 'approve', { approvalPolicyId: undefined });
    expect(codes(d)).toContain('approvalPolicy');
    d = upsertApprovalPolicy(clone(), { id: 'apRenewal', mode: 'sequential', levels: [], approveOutcomeId: 'ok' });
    expect(codes(d)).toEqual(expect.arrayContaining(['approvalLevels', 'approvalOutcome']));
    d = upsertApprovalPolicy(clone(), { id: 'apRenewal', mode: 'committee', committee: { quorumType: 'count' } });
    expect(codes(d)).toEqual(expect.arrayContaining(['committeeMembers', 'committeeQuorum']));
    d = upsertApprovalPolicy(clone(), { id: 'apRenewal', mode: 'committee', committee: { memberUserIds: ['a', 'b'], quorumType: 'count', quorumValue: 3 } });
    expect(codes(d)).toContain('committeeQuorumCount');
  });

  it('checks sub-process targets', () => {
    let d = addStep(clone(), { ...createStep(bundledSample, 'subProcess'), id: 'sp' });
    expect(codes(d)).toContain('subProcessTarget');
    d = updateStep(d, 'sp', { subProcess: { subProcessId: 'missing' } });
    expect(codes(d)).toContain('subProcessMissing');
  });

  it('checks actions on steps and transitions, and condition field paths', () => {
    let d = updateTransition(clone(), 't13', { actions: [{ actionId: 'ghost' }] });
    expect(validateJourney(d).find((i) => i.code === 'unknownAction')?.transitionId).toBe('t13');
    d = updateTransition(clone(), 't6', { condition: { op: 'compare', left: 'form.nope', operator: 'eq', right: 1 } });
    expect(codes(d)).toContain('unknownPath');
    d = updateTransition(clone(), 't13', { actions: [{ actionId: 'notifyCompleted', when: { op: 'and', conditions: [] } }] });
    expect(codes(d)).toContain('incompleteCondition');
  });

  it('forbids outgoing transitions from end steps and unknown outcomes', () => {
    const d = clone();
    d.journey.transitions.push({ id: 'x', from: 'completed', to: 'review' }, { id: 'y', from: 'review', to: 'approve', outcomeId: 'ghost' });
    expect(codes(d)).toEqual(expect.arrayContaining(['endHasOutgoing', 'unknownOutcome']));
  });
});
