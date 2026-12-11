import { bundledSample } from '@/state/DefinitionContext';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import { addVariable, deleteVariable, parseDefault, renameVariable, updateVariable, variableUsage } from './variables';
import { validateJourney } from '../journey/validate';

const sample = () => structuredClone(bundledSample) as ServiceDefinition;

describe('variables', () => {
  it('adds, updates and parses defaults by type', () => {
    const r = addVariable(sample(), 'number');
    expect(r.definition.variables!.at(-1)).toMatchObject({ id: 'newVariable', type: 'number' });
    const d = updateVariable(r.definition, r.id, { defaultValue: parseDefault('number', '12.5'), expression: undefined });
    expect(d.variables!.at(-1)).toEqual({ id: 'newVariable', type: 'number', label: { en: 'New variable', ar: 'متغير جديد' }, defaultValue: 12.5 });
    expect(parseDefault('boolean', 'true')).toBe(true);
    expect(parseDefault('json', '{"a":1}')).toEqual({ a: 1 });
    expect(parseDefault('string', '')).toBeUndefined();
  });

  it('renames a variable and every var.<id> reference', () => {
    const before = sample();
    const uses = variableUsage(before, 'region');
    expect(uses).toBeGreaterThan(0);
    const d = renameVariable(before, 'region', 'applicantRegion');
    expect(variableUsage(d, 'region')).toBe(0);
    expect(variableUsage(d, 'applicantRegion')).toBe(uses);
    expect(d.variables!.some((v) => v.id === 'applicantRegion')).toBe(true);
    expect(validateJourney(d).filter((i) => i.code === 'unknownVariable')).toEqual([]);
  });

  it('warns about references left behind by a delete', () => {
    const d = deleteVariable(sample(), 'region');
    expect(validateJourney(d).find((i) => i.code === 'unknownVariable')?.message).toContain('var.region');
  });
});
