import type { Condition, Field, Form, FormSection, LocalizedText } from '@/generated/serviceDefinition';

/**
 * Client-side evaluation used by the live previews: conditional visibility / required state
 * and field validation. Mirrors what the generated Power Pages scripts do in the browser.
 * Server-only rules (expression, unique, remote) are reported as such and not evaluated.
 */

export type Values = Record<string, unknown>;

/** Context for paths outside `form.*` (case, user, step…), e.g. preview sample data. */
export type Scope = Record<string, unknown>;

function resolve(path: string, values: Values, scope: Scope): unknown {
  const [root, ...rest] = path.split('.');
  let cur: unknown = root === 'form' ? values : scope[root];
  for (const key of rest) {
    if (cur == null || typeof cur !== 'object') return undefined;
    cur = (cur as Record<string, unknown>)[key];
  }
  return cur;
}

const isEmpty = (v: unknown) => v == null || v === '' || (Array.isArray(v) && v.length === 0);

function num(v: unknown): number | undefined {
  if (typeof v === 'number') return v;
  if (typeof v === 'string' && v.trim() !== '' && !Number.isNaN(Number(v))) return Number(v);
  return undefined;
}

function compare(a: unknown, b: unknown): number {
  const na = num(a);
  const nb = num(b);
  if (na !== undefined && nb !== undefined) return na - nb;
  return String(a ?? '').localeCompare(String(b ?? ''));
}

// eslint-disable-next-line eqeqeq
const loose = (a: unknown, b: unknown) => a === b || String(a) === String(b);

/**
 * Evaluates a condition. Unknown shapes (`op: expr`) return `fallback` so the preview
 * shows the field rather than hiding it on a rule it cannot run.
 */
export function evaluate(cond: Condition | undefined, values: Values, scope: Scope = {}, fallback = true): boolean {
  if (!cond) return true;
  switch (cond.op) {
    case 'always':
      return true;
    case 'and':
      return (cond.conditions ?? []).every((c) => evaluate(c, values, scope, fallback));
    case 'or':
      return (cond.conditions ?? []).some((c) => evaluate(c, values, scope, fallback));
    case 'not':
      return !evaluate(cond.conditions?.[0], values, scope, fallback);
    case 'expr':
      return fallback;
    case 'compare': {
      if (!cond.left) return fallback;
      // Paths the preview has no data for (step.*, case.*…) cannot be decided client-side.
      const root = cond.left.split('.')[0];
      if (root !== 'form' && !(root in scope)) return fallback;
      const left = resolve(cond.left, values, scope);
      const right = cond.rightRef ? resolve(cond.rightRef, values, scope) : cond.right;
      switch (cond.operator) {
        case 'eq':
          return loose(left, right);
        case 'ne':
          return !loose(left, right);
        case 'gt':
          return !isEmpty(left) && compare(left, right) > 0;
        case 'ge':
          return !isEmpty(left) && compare(left, right) >= 0;
        case 'lt':
          return !isEmpty(left) && compare(left, right) < 0;
        case 'le':
          return !isEmpty(left) && compare(left, right) <= 0;
        case 'in':
          return Array.isArray(right) && right.some((r) => loose(left, r));
        case 'notIn':
          return Array.isArray(right) && !right.some((r) => loose(left, r));
        case 'contains':
          return Array.isArray(left) ? left.some((l) => loose(l, right)) : String(left ?? '').includes(String(right ?? ''));
        case 'startsWith':
          return String(left ?? '').startsWith(String(right ?? ''));
        case 'endsWith':
          return String(left ?? '').endsWith(String(right ?? ''));
        case 'isEmpty':
          return isEmpty(left);
        case 'isNotEmpty':
          return !isEmpty(left);
        case 'between':
          return Array.isArray(right) && right.length === 2 && compare(left, right[0]) >= 0 && compare(left, right[1]) <= 0;
        case 'matches':
          try {
            return new RegExp(String(right)).test(String(left ?? ''));
          } catch {
            return false;
          }
        default:
          return fallback;
      }
    }
    default:
      return fallback;
  }
}

export const isVisible = (f: Field | FormSection, values: Values, scope?: Scope) => evaluate(f.visibleWhen, values, scope);

export function isRequired(f: Field, values: Values, scope?: Scope): boolean {
  if (f.required) return true;
  return f.requiredWhen ? evaluate(f.requiredWhen, values, scope, false) : false;
}

export function isReadOnly(f: Field, values: Values, scope?: Scope): boolean {
  if (f.readOnly || f.type === 'readOnlyInfo' || f.binding?.direction === 'read') return true;
  return f.readOnlyWhen ? evaluate(f.readOnlyWhen, values, scope, false) : false;
}

export interface FileValue {
  name: string;
  sizeMb: number;
}

const REQUIRED_MSG: LocalizedText = { en: 'This field is required', ar: 'هذا الحقل مطلوب' };
const BUILTIN: Partial<Record<Field['type'], { re: RegExp; msg: LocalizedText }>> = {
  email: { re: /^[^@\s]+@[^@\s]+\.[^@\s]+$/, msg: { en: 'Enter a valid email address', ar: 'أدخل بريدًا إلكترونيًا صحيحًا' } },
  url: { re: /^https?:\/\/\S+$/, msg: { en: 'Enter a valid URL', ar: 'أدخل رابطًا صحيحًا' } },
};

/** Returns the first failing message for a field value, or undefined when it is valid on the client. */
export function validateField(f: Field, value: unknown, values: Values, scope?: Scope): LocalizedText | undefined {
  if (!isVisible(f, values, scope)) return undefined;
  if (isEmpty(value)) return isRequired(f, values, scope) && !isReadOnly(f, values, scope) ? REQUIRED_MSG : undefined;

  if (f.type === 'file' && Array.isArray(value)) {
    const files = value as FileValue[];
    const cfg = f.file ?? {};
    if (cfg.maxFiles && files.length > cfg.maxFiles) return { en: `Up to ${cfg.maxFiles} file(s)`, ar: `${cfg.maxFiles} ملف كحد أقصى` };
    for (const file of files) {
      const ext = file.name.slice(file.name.lastIndexOf('.')).toLowerCase();
      if (cfg.accept?.length && !cfg.accept.map((a) => a.toLowerCase()).includes(ext)) {
        return { en: `Allowed types: ${cfg.accept.join(', ')}`, ar: `الأنواع المسموحة: ${cfg.accept.join('، ')}` };
      }
      if (cfg.maxSizeMb && file.sizeMb > cfg.maxSizeMb) return { en: `Max ${cfg.maxSizeMb} MB per file`, ar: `الحد الأقصى ${cfg.maxSizeMb} ميغابايت للملف` };
    }
  }

  const builtin = BUILTIN[f.type];
  if (builtin && typeof value === 'string' && !builtin.re.test(value) && !f.validation?.some((v) => v.type === 'pattern')) {
    return builtin.msg;
  }

  for (const rule of f.validation ?? []) {
    if (rule.runOn === 'server') continue;
    const s = String(value);
    switch (rule.type) {
      case 'min':
        if (compare(value, rule.value) < 0) return rule.message;
        break;
      case 'max':
        if (compare(value, rule.value) > 0) return rule.message;
        break;
      case 'minLength':
        if (s.length < Number(rule.value)) return rule.message;
        break;
      case 'maxLength':
        if (s.length > Number(rule.value)) return rule.message;
        break;
      case 'pattern':
        try {
          if (!new RegExp(String(rule.value)).test(s)) return rule.message;
        } catch {
          /* bad pattern is reported by checkForm */
        }
        break;
      case 'dateRange': {
        const [from, to] = Array.isArray(rule.value) ? rule.value : [];
        if ((from && s < String(from)) || (to && s > String(to))) return rule.message;
        break;
      }
      default:
        // expression / unique / remote run on the server (Dataverse plug-in).
        break;
    }
  }
  return undefined;
}

export function validateSection(section: FormSection, values: Values, scope?: Scope): Record<string, LocalizedText> {
  const errors: Record<string, LocalizedText> = {};
  if (!isVisible(section, values, scope)) return errors;
  for (const f of section.fields) {
    const msg = validateField(f, values[f.id], values, scope);
    if (msg) errors[f.id] = msg;
  }
  return errors;
}

export function validateForm(form: Form, values: Values, scope?: Scope): Record<string, LocalizedText> {
  return Object.assign({}, ...form.sections.map((s) => validateSection(s, values, scope)));
}

/** Short human summary of a condition for the designer (e.g. `premisesChanged = true`). */
export function describeCondition(cond: Condition | undefined): string {
  if (!cond) return '';
  const OPS: Record<string, string> = { eq: '=', ne: '≠', gt: '>', ge: '≥', lt: '<', le: '≤' };
  switch (cond.op) {
    case 'and':
    case 'or':
      return (cond.conditions ?? []).map(describeCondition).join(` ${cond.op.toUpperCase()} `);
    case 'not':
      return `NOT (${describeCondition(cond.conditions?.[0])})`;
    case 'expr':
      return cond.expression ?? '';
    case 'always':
      return 'always';
    case 'compare': {
      const left = (cond.left ?? '').replace(/^form\./, '');
      const op = OPS[cond.operator ?? ''] ?? cond.operator;
      if (cond.operator === 'isEmpty' || cond.operator === 'isNotEmpty') return `${left} ${op}`;
      const right = cond.rightRef ?? JSON.stringify(cond.right);
      return `${left} ${op} ${right}`;
    }
    default:
      return '';
  }
}
