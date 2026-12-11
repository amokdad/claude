import type { LocalizedText, ServiceDefinition, StatusCategory, StatusModel, Step } from '@/generated/serviceDefinition';
import { uniqueId } from './model';

/**
 * Pure edit operations on journey.statusModel (the case statuses a step can set).
 * Renames and deletes keep every reference in step.status, SLA pauseOnStatuses and
 * data.statusMappings consistent.
 */

export const STATUS_CATEGORIES: { value: StatusCategory; en: string; ar: string }[] = [
  { value: 'open', en: 'Open (in progress)', ar: 'مفتوح (قيد التنفيذ)' },
  { value: 'pending', en: 'Pending (waiting on applicant)', ar: 'معلّق (بانتظار مقدم الطلب)' },
  { value: 'closedSuccess', en: 'Closed: success', ar: 'مغلق: ناجح' },
  { value: 'closedFailure', en: 'Closed: failure', ar: 'مغلق: غير ناجح' },
  { value: 'cancelled', en: 'Cancelled', ar: 'ملغى' },
];

/** A sensible starting set for a service that has no statuses yet. */
export const STARTER_STATUSES: StatusModel[] = [
  { id: 'submitted', label: { en: 'Submitted', ar: 'مقدم' }, category: 'open', visibleToApplicant: true },
  { id: 'underReview', label: { en: 'Under review', ar: 'قيد المراجعة' }, category: 'open', visibleToApplicant: true },
  { id: 'infoRequested', label: { en: 'Information requested', ar: 'مطلوب معلومات' }, category: 'pending', visibleToApplicant: true },
  { id: 'completed', label: { en: 'Completed', ar: 'مكتمل' }, category: 'closedSuccess', visibleToApplicant: true },
  { id: 'rejected', label: { en: 'Rejected', ar: 'مرفوض' }, category: 'closedFailure', visibleToApplicant: true },
];

const ID_PATTERN = /^[a-zA-Z][a-zA-Z0-9_-]*$/;
export const isValidStatusId = (id: string) => ID_PATTERN.test(id);

const statusesOf = (def: ServiceDefinition) => def.journey.statusModel ?? [];
const withStatuses = (def: ServiceDefinition, statusModel: StatusModel[]): ServiceDefinition => ({
  ...def,
  journey: { ...def.journey, statusModel },
});

/** camelCase id from an English label, e.g. "Under review" -> "underReview". */
export function idFromLabel(en: string): string {
  const words = en
    .normalize('NFKD')
    .replace(/[^A-Za-z0-9 ]+/g, ' ')
    .trim()
    .split(/\s+/)
    .filter(Boolean);
  const id = words.map((w, i) => (i === 0 ? w.toLowerCase() : w[0].toUpperCase() + w.slice(1).toLowerCase())).join('');
  return /^[a-zA-Z]/.test(id) ? id : `status${id}`;
}

export function addStatus(def: ServiceDefinition, label: LocalizedText = { en: 'New status', ar: 'حالة جديدة' }): { definition: ServiceDefinition; id: string } {
  const list = statusesOf(def);
  const id = uniqueId(idFromLabel(label.en) || 'status', list.map((x) => x.id));
  const status: StatusModel = { id, label, category: 'open', visibleToApplicant: true };
  return { definition: withStatuses(def, [...list, status]), id };
}

export function addStarterStatuses(def: ServiceDefinition): ServiceDefinition {
  const list = statusesOf(def);
  const taken = new Set(list.map((x) => x.id));
  return withStatuses(def, [...list, ...STARTER_STATUSES.filter((x) => !taken.has(x.id)).map((x) => structuredClone(x))]);
}

export function updateStatus(def: ServiceDefinition, id: string, patch: Partial<Omit<StatusModel, 'id'>>): ServiceDefinition {
  return withStatuses(
    def,
    statusesOf(def).map((x) => {
      if (x.id !== id) return x;
      const next: StatusModel = { ...x, ...patch };
      if (next.category === undefined) delete next.category;
      if (next.visibleToApplicant === undefined) delete next.visibleToApplicant;
      return next;
    }),
  );
}

/** Moves a status by `delta` places (-1 = up, +1 = down). Order is the order shown to users. */
export function moveStatus(def: ServiceDefinition, id: string, delta: number): ServiceDefinition {
  const list = [...statusesOf(def)];
  const from = list.findIndex((x) => x.id === id);
  const to = from + delta;
  if (from < 0 || to < 0 || to >= list.length) return def;
  const [item] = list.splice(from, 1);
  list.splice(to, 0, item);
  return withStatuses(def, list);
}

/** Rewrites every reference to a status id. `to = undefined` removes the references. */
function rewriteRefs(def: ServiceDefinition, from: string, to: string | undefined): ServiceDefinition {
  const fixSteps = (steps: Step[]) =>
    steps.map((s) => {
      if (s.status !== from) return s;
      const copy = { ...s };
      if (to) copy.status = to;
      else delete copy.status;
      return copy;
    });
  let next: ServiceDefinition = {
    ...def,
    journey: { ...def.journey, steps: fixSteps(def.journey.steps) },
    ...(def.subProcesses ? { subProcesses: def.subProcesses.map((p) => ({ ...p, journey: { ...p.journey, steps: fixSteps(p.journey.steps) } })) } : {}),
  };
  if (def.sla?.policies?.some((p) => p.pauseOnStatuses?.includes(from))) {
    next = {
      ...next,
      sla: {
        ...def.sla,
        policies: def.sla.policies.map((p) => {
          if (!p.pauseOnStatuses?.includes(from)) return p;
          const list = p.pauseOnStatuses.flatMap((x) => (x === from ? (to ? [to] : []) : [x]));
          const copy: typeof p = { ...p, pauseOnStatuses: list };
          if (!list.length) delete copy.pauseOnStatuses;
          return copy;
        }),
      },
    };
  }
  if (def.data?.statusMappings?.some((m) => m.statusId === from)) {
    next = {
      ...next,
      data: {
        ...def.data,
        statusMappings: def.data.statusMappings.flatMap((m) => (m.statusId === from ? (to ? [{ ...m, statusId: to }] : []) : [m])),
      },
    };
  }
  return to ? renameInConditions(next, from, to) : next;
}

/** Rewrites `case.status` comparisons (conditions anywhere in the definition) from one id to another. */
function renameInConditions(def: ServiceDefinition, from: string, to: string): ServiceDefinition {
  const swap = (v: unknown): unknown => (v === from ? to : Array.isArray(v) ? v.map((x) => (x === from ? to : x)) : v);
  const walk = (node: unknown): unknown => {
    if (Array.isArray(node)) return node.map(walk);
    if (!node || typeof node !== 'object') return node;
    const obj = node as Record<string, unknown>;
    const out: Record<string, unknown> = {};
    for (const [k, v] of Object.entries(obj)) out[k] = walk(v);
    if (obj.op === 'compare' && obj.left === 'case.status' && 'right' in obj) out.right = swap(obj.right);
    return out;
  };
  return JSON.stringify(def).includes('case.status') ? (walk(def) as ServiceDefinition) : def;
}

/** Status ids that `case.status` comparisons in conditions refer to. */
export function statusIdsInConditions(def: ServiceDefinition): string[] {
  const found = new Set<string>();
  const walk = (node: unknown) => {
    if (Array.isArray(node)) return node.forEach(walk);
    if (!node || typeof node !== 'object') return;
    const obj = node as Record<string, unknown>;
    if (obj.op === 'compare' && obj.left === 'case.status') for (const v of [obj.right].flat()) if (typeof v === 'string' && v) found.add(v);
    Object.values(obj).forEach(walk);
  };
  walk(def);
  return [...found];
}

export function renameStatusId(def: ServiceDefinition, from: string, to: string): ServiceDefinition {
  if (from === to || !isValidStatusId(to) || statusesOf(def).some((x) => x.id === to)) return def;
  const renamed = withStatuses(
    def,
    statusesOf(def).map((x) => (x.id === from ? { ...x, id: to } : x)),
  );
  return rewriteRefs(renamed, from, to);
}

export function deleteStatus(def: ServiceDefinition, id: string): ServiceDefinition {
  return rewriteRefs(
    withStatuses(
      def,
      statusesOf(def).filter((x) => x.id !== id),
    ),
    id,
    undefined,
  );
}

/** Steps (main journey and sub-processes) that set this status when a case enters them. */
export function stepsUsingStatus(def: ServiceDefinition, id: string): { step: Step; subProcessId?: string }[] {
  return [
    ...def.journey.steps.filter((s) => s.status === id).map((step) => ({ step })),
    ...(def.subProcesses ?? []).flatMap((p) => p.journey.steps.filter((s) => s.status === id).map((step) => ({ step, subProcessId: p.id }))),
  ];
}
