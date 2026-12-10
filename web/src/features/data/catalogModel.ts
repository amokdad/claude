import type {
  BindingMode,
  DataColumn,
  DataTable,
  LocalizedText,
  ServiceDefinition,
  StatusMapping,
} from '@/generated/serviceDefinition';
import type { Catalog, CatalogColumn, CatalogTable, DriftItem } from './dataverseApi';

/**
 * Pure helpers that merge the design (definition.data) with the imported catalog.
 * Rule: read everything, own only what we create, extend additively.
 */

/** bound/owned come from the design; readOnly = read from the environment but not used; drift = bound but changed. */
export type CatalogState = 'bound' | 'owned' | 'readOnly' | 'drift';

export interface TableRow {
  logicalName: string;
  displayName: LocalizedText;
  state: CatalogState;
  /** Present in the environment. */
  exists: boolean;
  design?: DataTable;
  live?: CatalogTable;
}

export interface ColumnRow {
  logicalName: string;
  displayName?: LocalizedText;
  type?: string;
  state: CatalogState;
  exists: boolean;
  design?: DataColumn;
  live?: CatalogColumn;
  drift?: DriftItem;
}

const eq = (a?: string | null, b?: string | null) => (a ?? '').toLowerCase() === (b ?? '').toLowerCase();

export function toLocalized(label: { en?: string | null; ar?: string | null } | undefined, fallback: string): LocalizedText {
  const en = label?.en || fallback;
  return label?.ar ? { en, ar: label.ar } : { en };
}

/** All tables: the design's first (bound and owned), then everything else read from the environment. */
export function tableRows(def: ServiceDefinition, catalog: Catalog | undefined, drift: DriftItem[] = []): TableRow[] {
  const designTables = def.data?.tables ?? [];
  const rows: TableRow[] = designTables.map((t) => {
    const live = catalog?.tables.find((c) => eq(c.logicalName, t.logicalName));
    const drifted = t.mode === 'bound' && drift.some((d) => d.area === 'data' && d.severity !== 'info' && d.target.split('.')[0] === t.logicalName);
    return { logicalName: t.logicalName, displayName: t.displayName, state: drifted ? 'drift' : t.mode, exists: !!live, design: t, live };
  });
  for (const live of catalog?.tables ?? []) {
    if (designTables.some((t) => eq(t.logicalName, live.logicalName))) continue;
    rows.push({ logicalName: live.logicalName, displayName: toLocalized(live.displayName, live.logicalName), state: 'readOnly', exists: true, live });
  }
  return rows;
}

/** Columns of one table: designed columns plus every live column not yet used. */
export function columnRows(row: TableRow, drift: DriftItem[] = []): ColumnRow[] {
  const design = row.design?.columns ?? [];
  const live = row.live?.columns ?? [];
  const out: ColumnRow[] = design.map((c) => {
    const lc = live.find((l) => eq(l.logicalName, c.logicalName));
    const d = drift.find((x) => x.area === 'data' && x.severity !== 'info' && eq(x.target, `${row.logicalName}.${c.logicalName}`));
    const mode: BindingMode = c.mode ?? row.design?.mode ?? 'owned';
    return {
      logicalName: c.logicalName,
      displayName: c.displayName ?? (lc ? toLocalized(lc.displayName, c.logicalName) : undefined),
      type: c.type,
      state: d && mode === 'bound' ? 'drift' : mode,
      exists: !!lc,
      design: c,
      live: lc,
      drift: d,
    };
  });
  for (const lc of live) {
    if (design.some((c) => eq(c.logicalName, lc.logicalName))) continue;
    out.push({ logicalName: lc.logicalName, displayName: toLocalized(lc.displayName, lc.logicalName), type: lc.type ?? lc.dataverseType, state: 'readOnly', exists: true, live: lc });
  }
  return out;
}

/** Definition column for an existing Dataverse column (bound). Returns null when the designer has no equivalent type. */
export function boundColumn(lc: CatalogColumn): DataColumn | null {
  if (!lc.type) return null;
  const c: DataColumn = { logicalName: lc.logicalName, type: lc.type, mode: 'bound', displayName: toLocalized(lc.displayName, lc.logicalName) };
  if (lc.required) c.required = true;
  if (lc.maxLength) c.maxLength = lc.maxLength;
  if (lc.type === 'lookup' && lc.targets?.length) c.lookupTable = lc.targets[0];
  if (lc.type === 'autoNumber' && lc.autoNumberFormat) c.autoNumberFormat = lc.autoNumberFormat;
  return c;
}

function withTables(def: ServiceDefinition, fn: (tables: DataTable[]) => DataTable[]): ServiceDefinition {
  return { ...def, data: { ...def.data, tables: fn(def.data?.tables ?? []) } };
}

/** Adds an existing table to the design as bound (no columns yet). No-op when already in the design. */
export function bindTable(def: ServiceDefinition, live: CatalogTable): ServiceDefinition {
  if ((def.data?.tables ?? []).some((t) => eq(t.logicalName, live.logicalName))) return def;
  return withTables(def, (ts) => [...ts, { logicalName: live.logicalName, displayName: toLocalized(live.displayName, live.logicalName), mode: 'bound' }]);
}

/** Uses an existing column (bound). Binds the table first when needed. */
export function bindColumn(def: ServiceDefinition, live: CatalogTable, lc: CatalogColumn): ServiceDefinition {
  const col = boundColumn(lc);
  if (!col) return def;
  return withTables(bindTable(def, live), (ts) =>
    ts.map((t) =>
      eq(t.logicalName, live.logicalName) && !(t.columns ?? []).some((c) => eq(c.logicalName, lc.logicalName))
        ? { ...t, columns: [...(t.columns ?? []), col] }
        : t,
    ),
  );
}

/** Stops using a column. Only removes it from the design; nothing in Dataverse is deleted. */
export function removeColumn(def: ServiceDefinition, table: string, column: string): ServiceDefinition {
  return withTables(def, (ts) => ts.map((t) => (eq(t.logicalName, table) ? { ...t, columns: (t.columns ?? []).filter((c) => !eq(c.logicalName, column)) } : t)));
}

/** Stops using a table. Only removes it from the design. */
export function removeTable(def: ServiceDefinition, table: string): ServiceDefinition {
  return withTables(def, (ts) => ts.filter((t) => !eq(t.logicalName, table)));
}

/** Prefixed, lower-case logical name, e.g. ("vsd", "Visit notes") => "vsd_visitnotes". */
export function ownedName(prefix: string | undefined, name: string): string {
  const p = prefix || 'vsd';
  const clean = name.toLowerCase().replace(/[^a-z0-9_]/g, '');
  return clean.startsWith(`${p}_`) ? clean : `${p}_${clean}`;
}

export function validateNewName(def: ServiceDefinition, catalog: Catalog | undefined, logicalName: string, table?: string): string | undefined {
  if (!/^[a-z][a-z0-9_]{2,49}$/.test(logicalName)) return 'Use 3 to 50 lower-case letters, digits or underscores.';
  if (table) {
    const design = def.data?.tables?.find((t) => eq(t.logicalName, table));
    if (design?.columns?.some((c) => eq(c.logicalName, logicalName))) return 'This column is already in the design.';
    if (catalog?.tables.find((t) => eq(t.logicalName, table))?.columns.some((c) => eq(c.logicalName, logicalName)))
      return 'A column with this name already exists. Bind it instead.';
  } else {
    if (def.data?.tables?.some((t) => eq(t.logicalName, logicalName))) return 'This table is already in the design.';
    if (catalog?.tables.some((t) => eq(t.logicalName, logicalName))) return 'A table with this name already exists. Bind it instead.';
  }
  return undefined;
}

/** Adds a new table the service creates and owns. */
export function addOwnedTable(def: ServiceDefinition, logicalName: string, displayName: LocalizedText): ServiceDefinition {
  return withTables(def, (ts) => [...ts, { logicalName, displayName, mode: 'owned', ownership: 'userOrTeam', columns: [] }]);
}

/** Adds a new owned column. On a bound table this is an additive change to an existing table. */
export function addOwnedColumn(def: ServiceDefinition, table: string, column: DataColumn): ServiceDefinition {
  return withTables(def, (ts) =>
    ts.map((t) => (eq(t.logicalName, table) ? { ...t, columns: [...(t.columns ?? []), { ...column, mode: 'owned' as const }] } : t)),
  );
}

// ---------- status mapping ----------

/** Tables whose status (or another choice column) can carry journey statuses: bound tables with a statuscode in the catalog. */
export function statusTargets(def: ServiceDefinition, catalog: Catalog | undefined): { table: string; column: string; live?: CatalogColumn }[] {
  const out: { table: string; column: string; live?: CatalogColumn }[] = [];
  for (const t of def.data?.tables ?? []) {
    if (t.isCaseTable) continue; // the case table's statuses are generated from journey.statusModel
    const live = catalog?.tables.find((c) => eq(c.logicalName, t.logicalName))?.columns.find((c) => c.logicalName === 'statuscode');
    const used = (def.data?.statusMappings ?? []).some((m) => eq(m.table, t.logicalName));
    if (live || used) out.push({ table: t.logicalName, column: 'statuscode', live });
  }
  return out;
}

export function mappingFor(def: ServiceDefinition, statusId: string, table: string, column = 'statuscode'): StatusMapping | undefined {
  return def.data?.statusMappings?.find((m) => m.statusId === statusId && eq(m.table, table) && eq(m.column ?? 'statuscode', column));
}

/** Sets (or clears, with null) how one journey status maps onto one table's status column. */
export function setStatusMapping(
  def: ServiceDefinition,
  statusId: string,
  table: string,
  mapping: { mode: 'bound'; value: number } | { mode: 'owned'; label: LocalizedText; value?: number } | null,
  column = 'statuscode',
): ServiceDefinition {
  const others = (def.data?.statusMappings ?? []).filter((m) => !(m.statusId === statusId && eq(m.table, table) && eq(m.column ?? 'statuscode', column)));
  const next: StatusMapping[] = mapping ? [...others, { statusId, table, column, ...mapping }] : others;
  return { ...def, data: { ...def.data, statusMappings: next } };
}

/** New options the design adds to a column (distinct by label), in first-use order. */
export function newStatusOptions(def: ServiceDefinition, table: string, column = 'statuscode'): LocalizedText[] {
  const seen = new Map<string, LocalizedText>();
  for (const m of def.data?.statusMappings ?? [])
    if (m.mode === 'owned' && m.label && eq(m.table, table) && eq(m.column ?? 'statuscode', column) && !seen.has(m.label.en)) seen.set(m.label.en, m.label);
  return [...seen.values()];
}
