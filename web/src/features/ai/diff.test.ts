import { describe, expect, it } from 'vitest';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import sample from '@samples/trade-license-renewal.json';
import { readablePath, summarizeDiff } from './diff';

const base = sample as unknown as ServiceDefinition;

describe('summarizeDiff', () => {
  it('is empty for identical definitions', () => {
    expect(summarizeDiff(base, structuredClone(base))).toEqual([]);
  });

  it('groups added, removed and changed items by section', () => {
    const next = structuredClone(base);
    next.journey.steps = next.journey.steps.filter((s) => s.id !== 'info');
    next.journey.steps[1] = { ...next.journey.steps[1], name: { en: 'Check', ar: 'فحص' } };
    next.forms = [...(next.forms ?? []), { ...next.forms![0], id: 'extra', name: { en: 'Extra', ar: 'إضافي' } }];
    next.metadata = { ...next.metadata, description: { en: 'New', ar: 'جديد' } };

    const groups = summarizeDiff(base, next);
    const steps = groups.find((g) => g.id === 'steps')!;
    expect(steps.items).toContainEqual(expect.objectContaining({ key: 'info', kind: 'removed' }));
    expect(steps.items).toContainEqual(expect.objectContaining({ key: next.journey.steps[1].id, kind: 'changed' }));
    expect(groups.find((g) => g.id === 'forms')!.items).toEqual([{ key: 'extra', label: { en: 'Extra', ar: 'إضافي' }, kind: 'added' }]);
    expect(groups.find((g) => g.id === 'other')!.items).toEqual([{ key: 'metadata', kind: 'changed' }]);
  });

  it('keys data tables by logical name', () => {
    const next = structuredClone(base);
    next.data!.tables = [...(next.data!.tables ?? []), { ...next.data!.tables![0], logicalName: 'vsd_new' }];
    expect(summarizeDiff(base, next).find((g) => g.id === 'tables')!.items[0]).toMatchObject({ key: 'vsd_new', kind: 'added' });
  });
});

describe('readablePath', () => {
  it('drops selectors and slashes', () => {
    expect(readablePath('/journey/steps/@review/name/en')).toBe('journey › steps › review › name › en');
  });
});
