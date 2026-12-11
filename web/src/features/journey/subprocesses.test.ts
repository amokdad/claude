import { bundledSample } from '@/state/DefinitionContext';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import { addStep, createStep, updateStep } from './model';
import { addStatus } from './statuses';
import { addSubProcess, callersOf, deleteSubProcess, isEmptySubProcess, renameSubProcessId, scopeTo, unscope } from './subprocesses';
import { validateJourney } from './validate';

const sample = () => structuredClone(bundledSample) as ServiceDefinition;

describe('sub-processes', () => {
  it('creates a runnable start -> end sub-process', () => {
    const r = addSubProcess(sample(), { en: 'Site inspection' });
    expect(r.id).toBe('siteInspection');
    const sp = r.definition.subProcesses!.find((x) => x.id === r.id)!;
    expect(sp.journey.steps.map((s) => s.type)).toEqual(['start', 'end']);
    expect(isEmptySubProcess(sp)).toBe(true);
    expect(validateJourney(scopeTo(r.definition, r.id)).filter((i) => i.severity === 'error')).toEqual([]);
  });

  it('edits a sub-process flow through scoping, keeping the main journey and statuses', () => {
    const base = addSubProcess(sample(), { en: 'Inspection' });
    const scoped = scopeTo(base.definition, base.id);
    expect(scoped.journey.statusModel).toBe(base.definition.journey.statusModel);
    const task = createStep(scoped, 'task');
    let edited = addStep(scoped, task);
    edited = updateStep(edited, task.id, { status: 'inspection' });
    edited = addStatus(edited, { en: 'On site' }).definition;
    const back = unscope(base.definition, edited, base.id);
    expect(back.journey.steps).toEqual(base.definition.journey.steps);
    expect(back.journey.statusModel!.at(-1)!.id).toBe('onSite');
    const sp = back.subProcesses!.find((x) => x.id === base.id)!;
    expect(sp.journey.steps.some((s) => s.id === task.id && s.status === 'inspection')).toBe(true);
    expect(sp.journey.statusModel).toBeUndefined();
    expect(isEmptySubProcess(sp)).toBe(false);
  });

  it('renames and deletes while keeping calling steps consistent', () => {
    const base = addSubProcess(sample(), { en: 'Inspection' });
    const call = { ...createStep(base.definition, 'subProcess'), subProcess: { subProcessId: base.id, waitForCompletion: true } };
    let d = addStep(base.definition, call);
    d = renameSubProcessId(d, base.id, 'fieldVisit');
    expect(callersOf(d, 'fieldVisit').map((x) => x.step.id)).toEqual([call.id]);
    d = deleteSubProcess(d, 'fieldVisit');
    expect(d.journey.steps.find((s) => s.id === call.id)!.subProcess).toEqual({ waitForCompletion: true });
    expect(validateJourney(d).some((i) => i.code === 'subProcessTarget' && i.stepId === call.id)).toBe(true);
  });
});
