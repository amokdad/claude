import { bundledSample } from '@/state/DefinitionContext';
import { describeCondition, fieldCatalog, isIncomplete, operatorsFor, parseLiteral } from './conditions';

describe('rule builder helpers', () => {
  const catalog = fieldCatalog(bundledSample);

  it('lists form fields with choice options and lookup tables, variables, steps and user', () => {
    const period = catalog.find((f) => f.path === 'form.renewalPeriodYears')!;
    expect(period.kind).toBe('choice');
    expect(period.options?.length).toBeGreaterThan(0);
    expect(catalog.find((f) => f.path === 'form.activity')).toMatchObject({ kind: 'lookup', lookupTable: 'vsd_activity' });
    expect(catalog.find((f) => f.path === 'form.missingDocs')?.options).toHaveLength(3);
    expect(catalog.find((f) => f.path === 'var.totalFee')?.kind).toBe('number');
    expect(catalog.find((f) => f.path === 'step.review.outcome')?.options?.map((o) => o.value)).toContain('reject');
    expect(catalog.some((f) => f.path === 'form.tenancyContract')).toBe(false); // files are not comparable
    expect(new Set(catalog.map((f) => f.path)).size).toBe(catalog.length);
  });

  it('describes nested AND/OR conditions', () => {
    const t6 = bundledSample.journey.transitions.find((t) => t.id === 't6')!;
    const text = describeCondition(t6.condition, bundledSample, 'en');
    expect(text).toMatch(/OR \(.* AND .*\)/);
    expect(text).toContain("region equals 'North'");
    expect(text).toContain('Renewal period');
  });

  it('offers operators by field kind', () => {
    expect(operatorsFor('boolean')).not.toContain('gt');
    expect(operatorsFor('number')).toContain('between');
    expect(operatorsFor('choice')).toContain('in');
  });

  it('parses literals and detects incomplete rules', () => {
    expect(parseLiteral('3', 'number')).toBe(3);
    expect(parseLiteral('true', 'boolean')).toBe(true);
    expect(isIncomplete({ op: 'and', conditions: [] })).toBe(true);
    expect(isIncomplete({ op: 'compare', left: 'form.x', operator: 'isEmpty' })).toBe(false);
    expect(isIncomplete({ op: 'compare', left: 'form.x', operator: 'in', right: [] })).toBe(true);
    expect(isIncomplete({ op: 'compare', left: 'form.x', operator: 'eq', rightRef: 'var.y' })).toBe(false);
  });
});
