import type { ServiceDefinition } from '@/generated/serviceDefinition';

/** A list in the definition whose items have a stable key, shown as its own group in the AI preview. */
interface Collection {
  id: string;
  label: { en: string; ar: string };
  /** Where the list lives, e.g. ['journey', 'steps']. */
  path: string[];
  key: (item: Record<string, unknown>) => string | undefined;
}

type Loose = Record<string, any>; // eslint-disable-line @typescript-eslint/no-explicit-any

const byId = (i: Record<string, unknown>) => (typeof i.id === 'string' ? i.id : undefined);
const byLogical = (i: Record<string, unknown>) => (typeof i.logicalName === 'string' ? i.logicalName : undefined);
const byName = (i: Record<string, unknown>) => (typeof i.name === 'string' ? i.name : undefined);

export const COLLECTIONS: Collection[] = [
  { id: 'steps', label: { en: 'Steps', ar: 'الخطوات' }, path: ['journey', 'steps'], key: byId },
  { id: 'transitions', label: { en: 'Transitions', ar: 'الانتقالات' }, path: ['journey', 'transitions'], key: byId },
  { id: 'forms', label: { en: 'Forms', ar: 'النماذج' }, path: ['forms'], key: byId },
  { id: 'variables', label: { en: 'Variables', ar: 'المتغيرات' }, path: ['variables'], key: byId },
  { id: 'assignment', label: { en: 'Assignment strategies', ar: 'استراتيجيات الإسناد' }, path: ['assignmentStrategies'], key: byId },
  { id: 'approvals', label: { en: 'Approval policies', ar: 'سياسات الموافقة' }, path: ['approvalPolicies'], key: byId },
  { id: 'sla', label: { en: 'SLA policies', ar: 'سياسات مستوى الخدمة' }, path: ['sla', 'policies'], key: byId },
  { id: 'calendars', label: { en: 'Calendars', ar: 'التقاويم' }, path: ['sla', 'calendars'], key: byId },
  { id: 'actions', label: { en: 'Actions', ar: 'الإجراءات' }, path: ['actions'], key: byId },
  { id: 'fees', label: { en: 'Fees', ar: 'الرسوم' }, path: ['fees'], key: byId },
  { id: 'businessUnits', label: { en: 'Business units', ar: 'وحدات الأعمال' }, path: ['org', 'businessUnits'], key: byId },
  { id: 'teams', label: { en: 'Teams', ar: 'الفرق' }, path: ['org', 'teams'], key: byId },
  { id: 'users', label: { en: 'Users', ar: 'المستخدمون' }, path: ['org', 'users'], key: byId },
  { id: 'roles', label: { en: 'Roles', ar: 'الأدوار' }, path: ['org', 'roles'], key: byId },
  { id: 'tables', label: { en: 'Tables', ar: 'الجداول' }, path: ['data', 'tables'], key: byLogical },
  { id: 'choices', label: { en: 'Choices', ar: 'الخيارات' }, path: ['data', 'choices'], key: byName },
];

const at = (d: Loose, path: string[]): unknown => path.reduce<Loose | undefined>((o, k) => o?.[k], d);

export interface ItemChange {
  key: string;
  label?: { en?: string; ar?: string };
  kind: 'added' | 'removed' | 'changed';
}

export interface GroupChange {
  id: string;
  label: { en: string; ar: string };
  items: ItemChange[];
}

const same = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b);

function labelOf(item: Record<string, unknown>): { en?: string; ar?: string } | undefined {
  for (const k of ['name', 'label', 'displayName']) {
    const v = item[k];
    if (v && typeof v === 'object' && 'en' in (v as object)) return v as { en?: string; ar?: string };
    if (typeof v === 'string' && k !== 'name') return { en: v };
  }
  return undefined;
}

/** Groups the differences between two definitions by section: which steps, forms, roles... were added, removed or changed. */
export function summarizeDiff(before: ServiceDefinition, after: ServiceDefinition): GroupChange[] {
  const groups: GroupChange[] = [];
  for (const c of COLLECTIONS) {
    const a = (at(before, c.path) ?? []) as Record<string, unknown>[];
    const b = (at(after, c.path) ?? []) as Record<string, unknown>[];
    const am = new Map<string, Record<string, unknown>>();
    const bm = new Map<string, Record<string, unknown>>();
    a.forEach((i) => c.key(i) !== undefined && am.set(c.key(i)!, i));
    b.forEach((i) => c.key(i) !== undefined && bm.set(c.key(i)!, i));
    const items: ItemChange[] = [];
    for (const [k, item] of bm) {
      const old = am.get(k);
      if (!old) items.push({ key: k, label: labelOf(item), kind: 'added' });
      else if (!same(old, item)) items.push({ key: k, label: labelOf(item), kind: 'changed' });
    }
    for (const [k, item] of am) if (!bm.has(k)) items.push({ key: k, label: labelOf(item), kind: 'removed' });
    if (items.length) groups.push({ id: c.id, label: c.label, items });
  }

  // Everything outside those lists (metadata, versioning, lanes, status model...), by top-level section.
  const strip = (d: ServiceDefinition): Loose => {
    const x = structuredClone(d) as Loose;
    for (const c of COLLECTIONS) {
      const parent = c.path.length === 1 ? x : (at(x, c.path.slice(0, -1)) as Loose | undefined);
      if (parent) delete parent[c.path[c.path.length - 1]];
    }
    return x;
  };
  const sa = strip(before);
  const sb = strip(after);
  const other: ItemChange[] = [];
  for (const k of new Set([...Object.keys(sa), ...Object.keys(sb)])) {
    if (!same(sa[k], sb[k])) other.push({ key: k, kind: sa[k] === undefined ? 'added' : sb[k] === undefined ? 'removed' : 'changed' });
  }
  if (other.length) groups.push({ id: 'other', label: { en: 'Service settings', ar: 'إعدادات الخدمة' }, items: other });
  return groups;
}

/** "/journey/steps/@review/name/en" -> "journey › steps › review › name › en" */
export function readablePath(path: string): string {
  return path
    .split('/')
    .filter(Boolean)
    .map((s) => s.replace(/^@/, '').replace(/~1/g, '/').replace(/~0/g, '~'))
    .join(' › ');
}
