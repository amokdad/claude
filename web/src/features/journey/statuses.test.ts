import { bundledSample } from '@/state/DefinitionContext';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import { addStarterStatuses, addStatus, deleteStatus, idFromLabel, moveStatus, renameStatusId, stepsUsingStatus, updateStatus } from './statuses';

const sample = () => structuredClone(bundledSample) as ServiceDefinition;
const empty = (): ServiceDefinition => {
  const d = sample();
  delete d.journey.statusModel;
  for (const s of d.journey.steps) delete s.status;
  return d;
};

describe('status model editing', () => {
  it('derives camelCase ids from English labels', () => {
    expect(idFromLabel('Under review')).toBe('underReview');
    expect(idFromLabel('  pending   payment! ')).toBe('pendingPayment');
    expect(idFromLabel('2nd check')).toBe('status2ndCheck');
  });

  it('adds a status with a unique id to an empty service, and a starter set', () => {
    const r = addStatus(empty(), { en: 'Submitted', ar: 'مقدم' });
    expect(r.id).toBe('submitted');
    expect(r.definition.journey.statusModel).toEqual([{ id: 'submitted', label: { en: 'Submitted', ar: 'مقدم' }, category: 'open', visibleToApplicant: true }]);
    expect(addStatus(r.definition, { en: 'Submitted' }).id).toBe('submitted2');
    const starter = addStarterStatuses(r.definition).journey.statusModel!.map((x) => x.id);
    expect(starter).toEqual(['submitted', 'underReview', 'infoRequested', 'completed', 'rejected']);
  });

  it('updates, hides from applicant and reorders', () => {
    let d = updateStatus(sample(), 'inspection', { label: { en: 'Site visit', ar: 'زيارة الموقع' }, visibleToApplicant: false, category: 'pending' });
    expect(d.journey.statusModel!.find((x) => x.id === 'inspection')).toMatchObject({ label: { en: 'Site visit' }, visibleToApplicant: false, category: 'pending' });
    d = moveStatus(d, 'rejected', -1);
    expect(d.journey.statusModel!.slice(-2).map((x) => x.id)).toEqual(['rejected', 'completed']);
    expect(moveStatus(d, 'submitted', -1)).toBe(d);
  });

  it('renames an id everywhere it is referenced', () => {
    const before = sample();
    const users = stepsUsingStatus(before, 'infoRequested').map((x) => x.step.id);
    expect(users.length).toBeGreaterThan(0);
    const d = renameStatusId(before, 'infoRequested', 'waitingOnApplicant');
    expect(d.journey.statusModel!.some((x) => x.id === 'infoRequested')).toBe(false);
    expect(stepsUsingStatus(d, 'waitingOnApplicant').map((x) => x.step.id)).toEqual(users);
    expect(JSON.stringify(d.sla)).toContain('waitingOnApplicant');
    expect(JSON.stringify(d.sla)).not.toContain('"infoRequested"');
    // invalid or taken ids are refused
    expect(renameStatusId(before, 'infoRequested', 'completed')).toBe(before);
    expect(renameStatusId(before, 'infoRequested', '1bad')).toBe(before);
  });

  it('deletes a status and clears steps, SLA pauses and mappings that used it', () => {
    const d = deleteStatus(sample(), 'pendingPayment');
    expect(d.journey.statusModel!.some((x) => x.id === 'pendingPayment')).toBe(false);
    expect(stepsUsingStatus(d, 'pendingPayment')).toEqual([]);
    expect(JSON.stringify(d)).not.toContain('"pendingPayment"');
  });
});
