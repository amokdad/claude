import { bundledSample } from '@/state/DefinitionContext';
import type { ServiceDefinition } from '@/generated/serviceDefinition';
import { addChoiceSet, addOption, choiceUsage, deleteChoiceSet, FIRST_OPTION_VALUE, moveOption, renameChoiceSet } from './choiceSets';

const sample = () => structuredClone(bundledSample) as ServiceDefinition;

describe('choice lists', () => {
  it('adds a list with Dataverse-style option values and appends options', () => {
    const r = addChoiceSet(sample());
    const set = () => d.data!.choices!.find((c) => c.name === r.name)!;
    let d = r.definition;
    expect(set().options.map((o) => o.value)).toEqual([FIRST_OPTION_VALUE, FIRST_OPTION_VALUE + 1]);
    d = addOption(d, r.name, { en: 'Third' });
    expect(set().options.at(-1)).toEqual({ value: FIRST_OPTION_VALUE + 2, label: { en: 'Third' } });
    d = moveOption(d, r.name, 2, -2);
    expect(set().options[0].label.en).toBe('Third');
  });

  it('renames a list and the fields that use it', () => {
    const before = sample();
    const n = choiceUsage(before, 'vsd_renewalperiod').length;
    expect(n).toBeGreaterThan(0);
    const d = renameChoiceSet(before, 'vsd_renewalperiod', 'vsd_period');
    expect(choiceUsage(d, 'vsd_period')).toHaveLength(n);
    expect(choiceUsage(d, 'vsd_renewalperiod')).toHaveLength(0);
  });

  it('deletes a list and copies its options inline into the fields', () => {
    const before = sample();
    const options = before.data!.choices!.find((c) => c.name === 'vsd_renewalperiod')!.options;
    const d = deleteChoiceSet(before, 'vsd_renewalperiod');
    expect(d.data!.choices?.some((c) => c.name === 'vsd_renewalperiod') ?? false).toBe(false);
    const field = d.forms!.flatMap((f) => f.sections.flatMap((s) => s.fields)).find((f) => f.id === 'renewalPeriodYears')!;
    expect(field.optionSetRef).toBeUndefined();
    expect(field.options).toEqual(options.map((o) => ({ value: o.value, label: o.label })));
  });
});
