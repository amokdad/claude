import { compareVersions, describeChange, groupChanges } from './versionLogic';

describe('versionLogic', () => {
  it('describes changes with a symbol, area and changed properties', () => {
    expect(describeChange({ area: 'step', id: 'noc', change: 'Added', label: 'Municipality NOC', properties: [] })).toBe(
      '+ step Municipality NOC (noc)',
    );
    expect(describeChange({ area: 'fee', id: 'renewalFee', change: 'Changed', properties: ['amount', 'when'] })).toBe(
      '~ fee renewalFee · amount, when',
    );
  });

  it('groups by area in first-seen order', () => {
    const groups = groupChanges([
      { area: 'step', id: 'a', change: 'Added', properties: [] },
      { area: 'fee', id: 'b', change: 'Removed', properties: [] },
      { area: 'step', id: 'c', change: 'Changed', properties: ['x'] },
    ]);
    expect(groups.map(([a, items]) => [a, items.length])).toEqual([
      ['step', 2],
      ['fee', 1],
    ]);
  });

  it('compares versions numerically', () => {
    expect(['1.10.0', '1.2.0', '1.9.1'].sort(compareVersions)).toEqual(['1.2.0', '1.9.1', '1.10.0']);
  });
});
