import type { ChangeAction, DeploymentPlan, PlannedChange } from './deployApi';

type L = { en: string; ar: string };

export const TARGET_LABEL: Record<string, L> = {
  dataverse: { en: 'Dataverse tables, choices and security', ar: 'جداول Dataverse والخيارات والأمان' },
  modeldriven: { en: 'Back-office app', ar: 'تطبيق المكتب الخلفي' },
  powerpages: { en: 'Power Pages portal', ar: 'بوابة Power Pages' },
  alm: { en: 'Environment variables and connections', ar: 'متغيرات البيئة والاتصالات' },
  runtime: { en: 'Workflow runtime configuration', ar: 'إعدادات تشغيل سير العمل' },
};

export const ACTION_SYMBOL: Record<ChangeAction, string> = {
  Create: '+',
  Update: '~',
  Delete: '−',
  NoChange: '=',
  Reference: '↔',
  Retain: '⧗',
};

/** Changes worth showing: creates, updates, deletes and retained rows (unchanged and bound items are summarised). */
export function visibleChanges(plan: DeploymentPlan): PlannedChange[] {
  return plan.changes.filter((c) => c.action === 'Create' || c.action === 'Update' || c.action === 'Delete');
}

/** Groups changes by generator target in deploy order, then by kind with counts. */
export function groupByTarget(changes: PlannedChange[]): { target: string; items: PlannedChange[] }[] {
  const order = Object.keys(TARGET_LABEL);
  const map = new Map<string, PlannedChange[]>();
  for (const c of changes) map.set(c.target, [...(map.get(c.target) ?? []), c]);
  return [...map.entries()]
    .sort(([a], [b]) => (order.indexOf(a) + 100) % 100 - (order.indexOf(b) + 100) % 100)
    .map(([target, items]) => ({ target, items }));
}

/** "3 tables, 12 columns" style summary for a group. */
export function kindCounts(items: PlannedChange[]): string {
  const counts = new Map<string, number>();
  for (const c of items) counts.set(c.kind, (counts.get(c.kind) ?? 0) + 1);
  return [...counts.entries()].map(([k, n]) => `${n} ${k}${n === 1 ? '' : 's'}`).join(', ');
}

export function describeChange(c: PlannedChange): string {
  const detail = c.changes.length ? ` · ${c.changes.map((x) => x.property).join(', ')}` : c.note ? ` · ${c.note}` : '';
  return `${ACTION_SYMBOL[c.action]} ${c.kind} ${c.key}${detail}`;
}

/** Deploy is allowed when nothing blocks and every warning was acknowledged. */
export function canDeploy(plan: DeploymentPlan | undefined, acknowledged: boolean): boolean {
  if (!plan || plan.summary.blocking > 0) return false;
  return !plan.requiresAcknowledgement || acknowledged;
}
