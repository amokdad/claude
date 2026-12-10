import type { Condition, ConditionOperator, LocalizedText, ServiceDefinition } from '@/generated/serviceDefinition';
import { t, type Lang } from '@/shared/i18n';

/** Value kinds the rule builder knows how to edit. */
export type FieldKind = 'text' | 'number' | 'boolean' | 'date' | 'choice' | 'multiChoice' | 'lookup';

export interface FieldOptionRef {
  value: string | number;
  label: LocalizedText;
}

/** One pickable left-hand side in the rule builder. */
export interface FieldRef {
  path: string;
  label: LocalizedText;
  group: 'form' | 'var' | 'case' | 'step' | 'user';
  kind: FieldKind;
  options?: FieldOptionRef[];
  /** Dataverse table for lookups. */
  lookupTable?: string;
}

const FIELD_KIND: Record<string, FieldKind> = {
  text: 'text',
  multiline: 'text',
  email: 'text',
  phone: 'text',
  url: 'text',
  address: 'text',
  number: 'number',
  decimal: 'number',
  currency: 'number',
  date: 'date',
  datetime: 'date',
  boolean: 'boolean',
  choice: 'choice',
  multiChoice: 'multiChoice',
  lookup: 'lookup',
};

const VAR_KIND: Record<string, FieldKind> = {
  string: 'text',
  number: 'number',
  money: 'number',
  boolean: 'boolean',
  date: 'date',
  datetime: 'date',
  lookup: 'lookup',
  json: 'text',
};

/**
 * Every path a condition can test: form fields (de-duplicated across forms, with choice
 * options and lookup tables), variables, case status, step outcomes and the current user.
 */
export function fieldCatalog(def: ServiceDefinition): FieldRef[] {
  const out: FieldRef[] = [];
  const seen = new Set<string>();
  const push = (f: FieldRef) => {
    if (seen.has(f.path)) return;
    seen.add(f.path);
    out.push(f);
  };
  const choiceSets = new Map((def.data?.choices ?? []).map((c) => [c.name, c.options]));

  for (const form of def.forms ?? []) {
    for (const section of form.sections) {
      for (const field of section.fields) {
        const kind = FIELD_KIND[field.type];
        if (!kind) continue; // files, repeaters, signatures, info blocks are not comparable
        const options = field.options?.length
          ? field.options.map((o) => ({ value: o.value, label: o.label }))
          : field.optionSetRef
            ? choiceSets.get(field.optionSetRef)?.map((o) => ({ value: o.value, label: o.label }))
            : undefined;
        push({
          path: `form.${field.id}`,
          label: field.label,
          group: 'form',
          kind,
          ...(options ? { options } : {}),
          ...(field.lookup?.table ? { lookupTable: field.lookup.table } : {}),
        });
      }
    }
  }
  for (const v of def.variables ?? []) {
    push({ path: `var.${v.id}`, label: v.label ?? { en: v.id }, group: 'var', kind: VAR_KIND[v.type] ?? 'text' });
  }
  const statuses = def.journey.statusModel ?? [];
  push({
    path: 'case.status',
    label: { en: 'Case status', ar: 'حالة الطلب' },
    group: 'case',
    kind: 'choice',
    options: statuses.map((s) => ({ value: s.id, label: s.label })),
  });
  push({ path: 'case.createdOn', label: { en: 'Case created on', ar: 'تاريخ إنشاء الطلب' }, group: 'case', kind: 'date' });
  for (const s of def.journey.steps) {
    if (!s.outcomes?.length) continue;
    push({
      path: `step.${s.id}.outcome`,
      label: { en: `${s.name.en} · outcome`, ar: s.name.ar ? `${s.name.ar} · النتيجة` : undefined },
      group: 'step',
      kind: 'choice',
      options: s.outcomes.map((o) => ({ value: o.id, label: o.label })),
    });
    push({ path: `step.${s.id}.iterations`, label: { en: `${s.name.en} · times entered`, ar: s.name.ar ? `${s.name.ar} · مرات الدخول` : undefined }, group: 'step', kind: 'number' });
  }
  const roles = def.org?.roles ?? [];
  push({
    path: 'user.roles',
    label: { en: 'User roles', ar: 'أدوار المستخدم' },
    group: 'user',
    kind: 'multiChoice',
    options: roles.map((r) => ({ value: r.id, label: r.name })),
  });
  return out;
}

export const OPERATOR_LABEL: Record<ConditionOperator, LocalizedText> = {
  eq: { en: 'equals', ar: 'يساوي' },
  ne: { en: 'not equal', ar: 'لا يساوي' },
  gt: { en: '>', ar: '>' },
  ge: { en: '≥', ar: '≥' },
  lt: { en: '<', ar: '<' },
  le: { en: '≤', ar: '≤' },
  in: { en: 'is one of', ar: 'أحد' },
  notIn: { en: 'is none of', ar: 'ليس أحد' },
  contains: { en: 'contains', ar: 'يحتوي' },
  startsWith: { en: 'starts with', ar: 'يبدأ بـ' },
  endsWith: { en: 'ends with', ar: 'ينتهي بـ' },
  isEmpty: { en: 'is empty', ar: 'فارغ' },
  isNotEmpty: { en: 'is not empty', ar: 'غير فارغ' },
  between: { en: 'between', ar: 'بين' },
  matches: { en: 'matches', ar: 'يطابق' },
};

/** Operators that make sense for a field kind. */
export function operatorsFor(kind: FieldKind | undefined): ConditionOperator[] {
  switch (kind) {
    case 'number':
    case 'date':
      return ['eq', 'ne', 'gt', 'ge', 'lt', 'le', 'between', 'isEmpty', 'isNotEmpty'];
    case 'boolean':
      return ['eq', 'ne', 'isEmpty', 'isNotEmpty'];
    case 'choice':
      return ['eq', 'ne', 'in', 'notIn', 'isEmpty', 'isNotEmpty'];
    case 'multiChoice':
      return ['contains', 'in', 'notIn', 'isEmpty', 'isNotEmpty'];
    case 'lookup':
      return ['eq', 'ne', 'in', 'notIn', 'isEmpty', 'isNotEmpty'];
    case 'text':
      return ['eq', 'ne', 'contains', 'startsWith', 'endsWith', 'matches', 'in', 'notIn', 'isEmpty', 'isNotEmpty'];
    default:
      return Object.keys(OPERATOR_LABEL) as ConditionOperator[];
  }
}

export const isUnary = (op?: ConditionOperator) => op === 'isEmpty' || op === 'isNotEmpty';
export const isMulti = (op?: ConditionOperator) => op === 'in' || op === 'notIn';

/** Coerces a typed-in string to the literal stored in the definition. */
export function parseLiteral(raw: string, kind: FieldKind | undefined): unknown {
  const s = raw.trim();
  if (kind === 'number') {
    const n = Number(s);
    return s !== '' && !Number.isNaN(n) ? n : s;
  }
  if (kind === 'boolean') return s === 'true' ? true : s === 'false' ? false : s;
  return raw;
}

export const newCompare = (left = ''): Condition => ({ op: 'compare', left, operator: 'eq', right: '' });
export const newGroup = (op: 'and' | 'or' = 'and'): Condition => ({ op, conditions: [newCompare()] });

function fmtValue(v: unknown, field: FieldRef | undefined, lang: Lang): string {
  if (Array.isArray(v)) return `[${v.map((x) => fmtValue(x, field, lang)).join(', ')}]`;
  const opt = field?.options?.find((o) => String(o.value) === String(v));
  if (opt) return t(opt.label, lang);
  if (typeof v === 'string') return `'${v}'`;
  return String(v);
}

/** Human-readable one-liner for a condition, used as edge labels and summaries. */
export function describeCondition(c: Condition | undefined, def: ServiceDefinition, lang: Lang, catalog = fieldCatalog(def)): string {
  if (!c) return '';
  switch (c.op) {
    case 'always':
      return lang === 'ar' ? 'دائماً' : 'always';
    case 'expr':
      return c.expression ?? '';
    case 'not':
      return `NOT (${(c.conditions ?? []).map((x) => describeCondition(x, def, lang, catalog)).join(' AND ')})`;
    case 'and':
    case 'or': {
      const parts = (c.conditions ?? []).map((x) => {
        const s = describeCondition(x, def, lang, catalog);
        return x.op === 'and' || x.op === 'or' ? `(${s})` : s;
      });
      return parts.join(c.op === 'and' ? ' AND ' : ' OR ');
    }
    case 'compare': {
      const field = catalog.find((f) => f.path === c.left);
      const left = field ? t(field.label, lang) : (c.left ?? '?');
      const op = c.operator ? t(OPERATOR_LABEL[c.operator], lang) : '?';
      if (isUnary(c.operator)) return `${left} ${op}`;
      const right = c.rightRef ? c.rightRef : fmtValue(c.right, field, lang);
      return `${left} ${op} ${right}`;
    }
    default:
      return '';
  }
}

/** Every path referenced by a condition tree (for validation). */
export function conditionPaths(c: Condition | undefined): string[] {
  if (!c) return [];
  if (c.op === 'compare') return [c.left, c.rightRef].filter((x): x is string => !!x);
  return (c.conditions ?? []).flatMap(conditionPaths);
}

/** True when a group has no leaves or a compare is missing its left side / value. */
export function isIncomplete(c: Condition | undefined): boolean {
  if (!c) return true;
  if (c.op === 'always') return false;
  if (c.op === 'expr') return !c.expression?.trim();
  if (c.op === 'compare') {
    if (!c.left || !c.operator) return true;
    if (isUnary(c.operator)) return false;
    if (c.rightRef) return false;
    return c.right === undefined || c.right === '' || (Array.isArray(c.right) && c.right.length === 0);
  }
  const kids = c.conditions ?? [];
  return kids.length === 0 || kids.some(isIncomplete);
}
