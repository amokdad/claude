import type { DataBinding, ServiceDefinition, Variable, VariableType } from '@/generated/serviceDefinition';

/**
 * Case-level variables (def.variables): values a case carries besides form fields, used as
 * `var.<id>` in conditions, fee expressions, assignment rules and action mappings.
 */

export const VARIABLE_TYPES: { value: VariableType; en: string; ar: string }[] = [
  { value: 'string', en: 'Text', ar: 'نص' },
  { value: 'number', en: 'Number', ar: 'رقم' },
  { value: 'money', en: 'Money', ar: 'مبلغ' },
  { value: 'boolean', en: 'Yes / no', ar: 'نعم / لا' },
  { value: 'date', en: 'Date', ar: 'تاريخ' },
  { value: 'datetime', en: 'Date and time', ar: 'تاريخ ووقت' },
  { value: 'lookup', en: 'Record (lookup)', ar: 'سجل (بحث)' },
  { value: 'json', en: 'JSON', ar: 'JSON' },
];

export const isValidVariableId = (id: string) => /^[a-zA-Z][a-zA-Z0-9_]*$/.test(id);

const varRef = (id: string) => new RegExp(`\\bvar\\.${id}\\b`, 'g');

function uniqueId(prefix: string, taken: Iterable<string>): string {
  const set = new Set(taken);
  if (!set.has(prefix)) return prefix;
  for (let i = 2; ; i++) if (!set.has(`${prefix}${i}`)) return `${prefix}${i}`;
}

export function addVariable(def: ServiceDefinition, type: VariableType = 'string'): { definition: ServiceDefinition; id: string } {
  const list = def.variables ?? [];
  const id = uniqueId('newVariable', list.map((v) => v.id));
  const v: Variable = { id, type, label: { en: 'New variable', ar: 'متغير جديد' } };
  return { definition: { ...def, variables: [...list, v] }, id };
}

export function updateVariable(def: ServiceDefinition, id: string, patch: Partial<Omit<Variable, 'id'>>): ServiceDefinition {
  return {
    ...def,
    variables: (def.variables ?? []).map((v) => {
      if (v.id !== id) return v;
      const next: Variable = { ...v, ...patch };
      for (const k of ['label', 'defaultValue', 'expression', 'binding'] as const) if (next[k] === undefined) delete next[k];
      return next;
    }),
  };
}

/** Number of `var.<id>` references anywhere in the definition. */
export function variableUsage(def: ServiceDefinition, id: string): number {
  return JSON.stringify(def).match(varRef(id))?.length ?? 0;
}

/** Renames a variable and rewrites every `var.<old>` reference in the definition. */
export function renameVariable(def: ServiceDefinition, from: string, to: string): ServiceDefinition {
  const list = def.variables ?? [];
  if (from === to || !isValidVariableId(to) || list.some((v) => v.id === to)) return def;
  const renamed: ServiceDefinition = { ...def, variables: list.map((v) => (v.id === from ? { ...v, id: to } : v)) };
  return JSON.parse(JSON.stringify(renamed).replace(varRef(from), `var.${to}`)) as ServiceDefinition;
}

export function deleteVariable(def: ServiceDefinition, id: string): ServiceDefinition {
  const variables = (def.variables ?? []).filter((v) => v.id !== id);
  const next: ServiceDefinition = { ...def, variables };
  if (!variables.length) delete next.variables;
  return next;
}

/** Parses the default value typed in the editor into the variable's type. */
export function parseDefault(type: VariableType, text: string): unknown {
  if (text.trim() === '') return undefined;
  switch (type) {
    case 'number':
    case 'money': {
      const n = Number(text);
      return Number.isFinite(n) ? n : text;
    }
    case 'boolean':
      return text === 'true';
    case 'json':
      try {
        return JSON.parse(text);
      } catch {
        return text;
      }
    default:
      return text;
  }
}

export const formatDefault = (v: unknown) => (v === undefined ? '' : typeof v === 'string' ? v : JSON.stringify(v));

export const bindingModes: DataBinding['mode'][] = ['owned', 'bound', 'unbound'];
