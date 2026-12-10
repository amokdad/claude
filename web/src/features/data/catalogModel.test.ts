import { bundledSample } from '@/state/DefinitionContext';
import { catalogFixture, driftFixture } from './testFixtures';
import {
  addOwnedColumn,
  addOwnedTable,
  bindColumn,
  bindTable,
  columnRows,
  newStatusOptions,
  ownedName,
  removeColumn,
  setStatusMapping,
  statusTargets,
  tableRows,
  validateNewName,
} from './catalogModel';

const live = (name: string) => catalogFixture.tables.find((t) => t.logicalName === name)!;

describe('catalogModel', () => {
  it('lists design tables first, then unused environment tables as read only', () => {
    const rows = tableRows(bundledSample, catalogFixture);
    const designCount = bundledSample.data!.tables!.length;
    expect(rows.slice(0, designCount).every((r) => r.design)).toBe(true);
    expect(rows.find((r) => r.logicalName === 'vsd_payment')?.state).toBe('readOnly');
    expect(rows.find((r) => r.logicalName === 'vsd_licenserenewal')).toMatchObject({ state: 'owned', exists: false });
  });

  it('marks drifted bound tables and columns', () => {
    const rows = tableRows(bundledSample, catalogFixture, driftFixture.items);
    const license = rows.find((r) => r.logicalName === 'vsd_tradelicense')!;
    expect(license.state).toBe('drift');
    const cols = columnRows(license, driftFixture.items);
    expect(cols.find((c) => c.logicalName === 'vsd_expirydate')?.state).toBe('drift');
    expect(cols.find((c) => c.logicalName === 'vsd_licensenumber')?.state).toBe('bound');
    expect(cols.find((c) => c.logicalName === 'vsd_lastinspection')?.state).toBe('readOnly');
  });

  it('binds an existing table and column additively', () => {
    let def = bindTable(bundledSample, live('vsd_payment'));
    expect(def.data!.tables!.find((t) => t.logicalName === 'vsd_payment')).toMatchObject({ mode: 'bound', displayName: { en: 'Payment', ar: 'الدفع' } });
    expect(bindTable(def, live('vsd_payment'))).toBe(def);

    def = bindColumn(def, live('vsd_tradelicense'), live('vsd_tradelicense').columns.find((c) => c.logicalName === 'vsd_lastinspection')!);
    const col = def.data!.tables!.find((t) => t.logicalName === 'vsd_tradelicense')!.columns!.find((c) => c.logicalName === 'vsd_lastinspection');
    expect(col).toMatchObject({ type: 'date', mode: 'bound' });

    def = removeColumn(def, 'vsd_tradelicense', 'vsd_lastinspection');
    expect(def.data!.tables!.find((t) => t.logicalName === 'vsd_tradelicense')!.columns!.some((c) => c.logicalName === 'vsd_lastinspection')).toBe(false);
    expect(bundledSample.data!.tables!.some((t) => t.logicalName === 'vsd_payment')).toBe(false);
  });

  it('names and validates owned tables and columns', () => {
    expect(ownedName('vsd', 'Visit Notes!')).toBe('vsd_visitnotes');
    expect(ownedName('vsd', 'vsd_x1')).toBe('vsd_x1');
    expect(validateNewName(bundledSample, catalogFixture, 'vsd_payment')).toMatch(/Bind it instead/);
    expect(validateNewName(bundledSample, catalogFixture, 'vsd_inspection')).toMatch(/already in the design/);
    expect(validateNewName(bundledSample, catalogFixture, 'vsd_lastinspection', 'vsd_tradelicense')).toMatch(/Bind it instead/);
    expect(validateNewName(bundledSample, catalogFixture, 'vsd_newthing')).toBeUndefined();

    let def = addOwnedTable(bundledSample, 'vsd_visit', { en: 'Visit' });
    def = addOwnedColumn(def, 'vsd_tradelicense', { logicalName: 'vsd_renewedon', type: 'date' });
    expect(def.data!.tables!.at(-1)).toMatchObject({ logicalName: 'vsd_visit', mode: 'owned' });
    expect(def.data!.tables!.find((t) => t.logicalName === 'vsd_tradelicense')!.columns!.at(-1)).toMatchObject({ logicalName: 'vsd_renewedon', mode: 'owned' });
  });

  it('maps statuses onto existing status fields', () => {
    const targets = statusTargets(bundledSample, catalogFixture);
    expect(targets.map((x) => x.table)).toEqual(['vsd_tradelicense']);
    expect(newStatusOptions(bundledSample, 'vsd_tradelicense')).toEqual([{ en: 'Renewal in progress', ar: 'التجديد قيد التنفيذ' }]);

    let def = setStatusMapping(bundledSample, 'rejected', 'vsd_tradelicense', { mode: 'bound', value: 100000001 });
    expect(def.data!.statusMappings!.filter((m) => m.statusId === 'rejected')).toEqual([
      { statusId: 'rejected', table: 'vsd_tradelicense', column: 'statuscode', mode: 'bound', value: 100000001 },
    ]);
    def = setStatusMapping(def, 'rejected', 'vsd_tradelicense', null);
    expect(def.data!.statusMappings!.some((m) => m.statusId === 'rejected')).toBe(false);
  });
});
