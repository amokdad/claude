import { bundledSample } from '@/state/DefinitionContext';
import { blankService } from '@/state/newService';
import { evaluate, stepForPath, WIZARD } from './steps';

const blank = blankService({ id: 'contactUs', code: 'CU', nameEn: 'Contact us' });
const ctx = { saved: true };
const run = (d = bundledSample, acks: string[] = []) => WIZARD.map((s, i) => evaluate(s, i, d, ctx, new Set(acks)));
const byId = (results: ReturnType<typeof run>, id: string) => results.find((r) => r.step.id === id)!;

describe('wizard checks', () => {
  it('covers the whole path from basics to deploy, each step on a real route', () => {
    expect(WIZARD.map((s) => s.id)).toEqual(['basics', 'statuses', 'org', 'data', 'forms', 'journey', 'rules', 'channels', 'simulate', 'publish', 'deploy']);
    expect(stepForPath('/versions')).toBe(WIZARD.findIndex((s) => s.id === 'publish'));
    expect(stepForPath('/settings')).toBe(-1);
  });

  it('finds the reference sample complete through the design steps', () => {
    const r = run();
    for (const id of ['basics', 'statuses', 'org', 'data', 'forms', 'rules', 'channels']) expect(byId(r, id).requiredLeft, id).toBe(0);
  });

  it('lists what a blank service still needs', () => {
    const r = run(blank);
    expect(byId(r, 'basics').state).toBe('done'); // name, code and channel come from the New service dialog
    expect(byId(r, 'basics').recommendedLeft).toBeGreaterThan(0);
    expect(byId(r, 'statuses').items.find((i) => i.id === 'any')?.done).toBe(false);
    expect(byId(r, 'org').items.find((i) => i.id === 'external')?.done).toBe(false);
    expect(byId(r, 'forms').items.find((i) => i.id === 'startForm')?.done).toBe(false);
    expect(byId(r, 'journey').items.find((i) => i.id === 'steps')?.done).toBe(false);
    expect(byId(r, 'forms').state).toBe('todo');
  });

  it('counts human steps without a role', () => {
    const d = structuredClone(bundledSample);
    d.journey.steps.find((s) => s.id === 'review')!.actorRoleId = undefined;
    const actors = byId(run(d), 'org').items.find((i) => i.id === 'actors')!;
    expect(actors.done).toBe(false);
    expect(actors.detail?.en).toBe('1 missing');
  });

  it('ticks acknowledged items', () => {
    expect(byId(run(), 'simulate').requiredLeft).toBe(1);
    expect(byId(run(bundledSample, ['simHappy']), 'simulate').requiredLeft).toBe(0);
  });

  it('only asks for publish approval once the version is approved', () => {
    const d = structuredClone(bundledSample);
    expect(byId(run(d), 'publish').items.find((i) => i.id === 'review')?.done).toBe(false);
    d.versioning.status = 'approved';
    expect(byId(run(d), 'publish').items.find((i) => i.id === 'review')?.done).toBe(true);
  });
});
