import type { DeploymentPlan, PlannedChange } from './deployApi';
import { canDeploy, describeChange, groupByTarget, kindCounts, visibleChanges } from './planView';

const change = (target: string, kind: string, key: string, action: PlannedChange['action'] = 'Create'): PlannedChange => ({
  action,
  target,
  kind,
  key,
  displayName: key,
  changes: [],
});

const plan = (over: Partial<DeploymentPlan> = {}): DeploymentPlan => ({
  serviceKey: 's',
  version: '1.0.0',
  environment: 'Dev',
  liveStateRead: true,
  changes: [
    change('powerpages', 'webPage', '/a/'),
    change('dataverse', 'table', 'vsd_a'),
    change('dataverse', 'column', 'vsd_a.x'),
    change('dataverse', 'column', 'vsd_a.y', 'NoChange'),
    change('runtime', 'configRecord', 'r@1', 'Retain'),
  ],
  warnings: [],
  summary: { create: 3, update: 0, delete: 0, unchanged: 1, retained: 1, warnings: 0, blocking: 0, drifted: 0, hasChanges: true },
  canDeploy: true,
  requiresAcknowledgement: false,
  ...over,
});

describe('planView', () => {
  it('shows only real changes, grouped in deploy order', () => {
    const groups = groupByTarget(visibleChanges(plan()));
    expect(groups.map((g) => g.target)).toEqual(['dataverse', 'powerpages']);
    expect(kindCounts(groups[0].items)).toBe('1 table, 1 column');
  });

  it('describes property changes', () => {
    expect(describeChange({ ...change('dataverse', 'column', 'vsd_a.x', 'Update'), changes: [{ property: 'maxLength', from: '50', to: '80' }] })).toBe(
      '~ column vsd_a.x · maxLength',
    );
  });

  it('requires acknowledgement of warnings and no blockers', () => {
    expect(canDeploy(plan(), false)).toBe(true);
    const warned = plan({ requiresAcknowledgement: true });
    expect(canDeploy(warned, false)).toBe(false);
    expect(canDeploy(warned, true)).toBe(true);
    expect(canDeploy(plan({ summary: { ...plan().summary, blocking: 1 } }), true)).toBe(false);
    expect(canDeploy(undefined, true)).toBe(false);
  });
});
