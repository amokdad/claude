import type { Condition, Field, LocalizedText, ServiceDefinition, Step } from '@/generated/serviceDefinition';
import type { SimulationInput } from './types';

/** A sample-data input the simulation needs, derived from every rule and expression in the definition. */
export interface SampleField {
  /** Rule path, e.g. form.activity.riskLevel or applicant.account.region. */
  path: string;
  label: LocalizedText;
  kind: 'boolean' | 'number' | 'choice' | 'text';
  /** Known values: field options, or literals the rules compare this path with. */
  options: { value: string | number | boolean; label: LocalizedText }[];
  defaultValue: unknown;
  /** Rules that read this path (transition ids, fee ids, strategy ids, ...). */
  usedBy: string[];
}

export interface OutcomeOption {
  id: string;
  label: LocalizedText;
  style?: 'positive' | 'negative' | 'neutral';
}

/** A step whose outcome the user can choose, per visit. */
export interface OutcomeChoice {
  stepId: string;
  name: LocalizedText;
  options: OutcomeOption[];
  defaultId: string;
}

/** Special outcome understood by the engine: the automated step's integration fails. */
export const FALLBACK = '@fallback';

const COMPUTED_ROOTS = new Set(['var', 'case', 'step', 'fees', 'now', 'today', 'value', 'record']);
const KEYWORDS = new Set(['true', 'false', 'null', 'and', 'or', 'not']);
const DURATION = /^-?P(?=\d|T\d)(\d+Y)?(\d+M)?(\d+W)?(\d+D)?(T(\d+H)?(\d+M)?(\d+(\.\d+)?S)?)?$/;

/** Dotted paths referenced by an expression (same rules as RuleExpression.ReferencedPaths on the server). */
export function expressionPaths(expression: string): string[] {
  const out: string[] = [];
  const re = /'(?:[^'\\]|\\.)*'|"(?:[^"\\]|\\.)*"|([A-Za-z_$][\w$.]*)(\s*\()?/g;
  for (const m of expression.matchAll(re)) {
    const id = m[1]?.replace(/\.+$/, '');
    if (!id || m[2] || KEYWORDS.has(id) || DURATION.test(id)) continue;
    if (!out.includes(id)) out.push(id);
  }
  return out;
}

/** `path == literal` pairs inside expressions, used as value suggestions. */
function expressionLiterals(expression: string): [string, unknown][] {
  const out: [string, unknown][] = [];
  const re = /([A-Za-z_$][\w$.]*)\s*(?:==|!=)\s*('([^']*)'|"([^"]*)"|true|false|-?\d+(?:\.\d+)?)/g;
  for (const m of expression.matchAll(re)) {
    const raw = m[2];
    const value = m[3] ?? m[4] ?? (raw === 'true' ? true : raw === 'false' ? false : Number(raw));
    out.push([m[1], value]);
  }
  return out;
}

interface Collected {
  usedBy: Map<string, Set<string>>;
  literals: Map<string, unknown[]>;
}

function collect(def: ServiceDefinition): Collected {
  const usedBy = new Map<string, Set<string>>();
  const literals = new Map<string, unknown[]>();
  const expanding = new Set<string>();

  const addLiteral = (path: string, v: unknown) => {
    if (v === null || v === undefined || typeof v === 'object') return;
    const list = literals.get(path) ?? [];
    if (!list.some((x) => x === v)) list.push(v);
    literals.set(path, list);
  };

  /** Records a path; var.x is expanded into the inputs it is computed from. Returns the input paths. */
  const use = (path: string, by: string): string[] => {
    const root = path.split('.')[0];
    if (root === 'var') {
      const id = path.slice(4);
      const v = def.variables?.find((x) => x.id === id);
      if (!v || expanding.has(id)) return [];
      expanding.add(id);
      const paths: string[] = [];
      if (v.expression) {
        for (const p of expressionPaths(v.expression)) paths.push(...use(p, by));
        for (const [p, lit] of expressionLiterals(v.expression)) for (const q of use(p, by)) addLiteral(q, lit);
      } else if (v.binding?.path) paths.push(...use(v.binding.path, by));
      expanding.delete(id);
      return paths;
    }
    if (COMPUTED_ROOTS.has(root) || !path.includes('.')) return [];
    const set = usedBy.get(path) ?? new Set<string>();
    set.add(by);
    usedBy.set(path, set);
    return [path];
  };

  const walk = (c: Condition | undefined, by: string) => {
    if (!c) return;
    c.conditions?.forEach((x) => walk(x, by));
    if (c.op === 'expr' && c.expression) {
      expressionPaths(c.expression).forEach((p) => use(p, by));
      for (const [p, lit] of expressionLiterals(c.expression)) for (const q of use(p, by)) addLiteral(q, lit);
    }
    if (c.op === 'compare' && c.left) {
      const targets = use(c.left, by);
      if (c.rightRef) use(c.rightRef, by);
      if (c.operator !== 'between') {
        const rights = Array.isArray(c.right) ? c.right : [c.right];
        for (const t of targets) rights.forEach((r) => addLiteral(t, r));
      }
    }
  };

  const steps = def.journey.steps;
  walk(def.metadata.eligibility, 'eligibility');
  def.journey.transitions.forEach((t) => walk(t.condition, t.id));
  def.approvalPolicies?.forEach((p) => p.levels?.forEach((l) => walk(l.when, `${p.id}.${l.id}`)));
  def.fees?.forEach((f) => {
    walk(f.when, f.id);
    if (f.amountExpression) expressionPaths(f.amountExpression).forEach((p) => use(p, f.id));
  });
  def.sla?.policies?.forEach((p) => walk(p.pauseWhen, p.id));
  steps.forEach((s) =>
    [...(s.onEnter ?? []), ...(s.onExit ?? []), ...(s.timers ?? []).flatMap((t) => t.actions ?? [])].forEach((a) => walk(a.when, a.actionId)),
  );
  def.assignmentStrategies?.forEach((s) => {
    if (s.type === 'byFieldValue' && s.field) {
      const targets = use(s.field, s.id);
      for (const t of targets) s.valueMap?.forEach((m) => !m.isDefault && addLiteral(t, m.value));
    }
    if (s.type === 'expression' && s.expression) expressionPaths(s.expression).forEach((p) => use(p, s.id));
  });
  return { usedBy, literals };
}

function findField(def: ServiceDefinition, id: string): Field | undefined {
  for (const form of def.forms ?? []) for (const section of form.sections) {
    const f = section.fields.find((x) => x.id === id);
    if (f) return f;
  }
  return undefined;
}

function humanize(path: string): LocalizedText {
  const text = path.split('.').join(' · ');
  return { en: text, ar: text };
}

/** Every sample-data input the definition's rules read, with a type, known values and a default. */
export function deriveSampleFields(def: ServiceDefinition): SampleField[] {
  const { usedBy, literals } = collect(def);
  const fields: SampleField[] = [];
  for (const [path, by] of usedBy) {
    const parts = path.split('.');
    const lits = literals.get(path) ?? [];
    const suggestions = lits.map((v) => ({ value: v as string | number | boolean, label: { en: String(v), ar: String(v) } }));
    let label = humanize(path);
    let kind: SampleField['kind'] = 'text';
    let options: SampleField['options'] = suggestions;
    let defaultValue: unknown = undefined;

    const formField = parts[0] === 'form' ? findField(def, parts[1]) : undefined;
    if (formField) {
      const sub = parts.slice(2).join('.');
      label = sub
        ? { en: `${formField.label.en} · ${sub}`, ar: `${formField.label.ar ?? formField.label.en} · ${sub}` }
        : formField.label;
      if (!sub) {
        defaultValue = formField.defaultValue;
        if (formField.type === 'boolean') kind = 'boolean';
        else if (formField.type === 'number' || formField.type === 'decimal' || formField.type === 'currency') kind = 'number';
        else if (formField.type === 'choice') {
          const set = formField.optionSetRef ? def.data?.choices?.find((c) => c.name === formField.optionSetRef) : undefined;
          const opts = formField.options ?? set?.options ?? [];
          if (opts.length) {
            kind = 'choice';
            options = opts.map((o) => ({ value: o.value, label: o.label }));
          }
        }
      }
    } else {
      const bound = def.variables?.find((v) => v.binding?.path === path && v.label);
      if (bound?.label) label = bound.label;
    }

    if (kind === 'text' && lits.length) {
      if (lits.every((v) => typeof v === 'boolean')) kind = 'boolean';
      else if (lits.every((v) => typeof v === 'number')) kind = 'number';
      else kind = 'choice';
    }
    if (defaultValue === undefined) {
      if (kind === 'boolean') defaultValue = false;
      else if (options.length) defaultValue = options[0].value;
      else if (kind === 'number') defaultValue = 0;
      else defaultValue = '';
    }
    fields.push({ path, label, kind, options: kind === 'boolean' ? [] : options, defaultValue, usedBy: [...by] });
  }
  const rank = (p: string) => ['form', 'applicant', 'user'].indexOf(p.split('.')[0]) + 1 || 9;
  return fields.sort((a, b) => rank(a.path) - rank(b.path));
}

const CHOOSABLE: Step['type'][] = ['start', 'task', 'approval', 'payment', 'automated', 'notification', 'subProcess'];

/** Steps where the user picks what happens (more than one outcome, or an automated step with a fallback). */
export function deriveOutcomeChoices(def: ServiceDefinition): OutcomeChoice[] {
  return def.journey.steps
    .filter((s) => CHOOSABLE.includes(s.type))
    .map((s) => {
      const options: OutcomeOption[] = (s.outcomes ?? []).map((o) => ({ id: o.id, label: o.label, style: o.style }));
      if (s.type === 'automated' && s.automated?.fallbackStepId)
        options.push({ id: FALLBACK, label: { en: 'Integration fails (fallback)', ar: 'فشل التكامل (مسار بديل)' }, style: 'negative' });
      return { stepId: s.id, name: s.name, options, defaultId: defaultOutcome(s) ?? '' };
    })
    .filter((c) => c.options.length > 1);
}

export function defaultOutcome(step: Step): string | undefined {
  if (step.type === 'payment' && step.payment?.successOutcomeId) return step.payment.successOutcomeId;
  return step.outcomes?.find((o) => o.style === 'positive')?.id ?? step.outcomes?.[0]?.id;
}

/** Steps a person works on; their duration drives SLA results. */
export function humanSteps(def: ServiceDefinition): Step[] {
  return def.journey.steps.filter((s) => s.type === 'task' || s.type === 'approval' || s.type === 'payment');
}

export function defaultValues(fields: SampleField[]): Record<string, unknown> {
  return Object.fromEntries(fields.map((f) => [f.path, f.defaultValue]));
}

/** Turns flat path → value pairs into the nested data object the engine reads. */
export function buildData(values: Record<string, unknown>): Record<string, unknown> {
  const root: Record<string, unknown> = {};
  for (const [path, value] of Object.entries(values)) {
    if (value === undefined || value === '') continue;
    const parts = path.split('.');
    let node = root;
    for (let i = 0; i < parts.length - 1; i++) {
      const next = node[parts[i]];
      if (typeof next !== 'object' || next === null) node[parts[i]] = {};
      node = node[parts[i]] as Record<string, unknown>;
    }
    node[parts[parts.length - 1]] = value;
  }
  return root;
}

export interface ScenarioState {
  values: Record<string, unknown>;
  applicantName: string;
  outcomes: Record<string, string[]>;
  startAt: string;
  defaultStepDuration: string;
  durations: Record<string, string>;
  outOfOffice: string[];
  workload: Record<string, number>;
}

export function buildInput(s: ScenarioState): SimulationInput {
  const data = buildData(s.values);
  if (s.applicantName) {
    const applicant = (data.applicant as Record<string, unknown> | undefined) ?? {};
    data.applicant = { ...applicant, name: s.applicantName };
  }
  const outcomes = Object.fromEntries(
    Object.entries(s.outcomes)
      .map(([k, v]) => [k, v.filter(Boolean)] as const)
      .filter(([, v]) => v.length > 0),
  );
  const durations = Object.fromEntries(Object.entries(s.durations).filter(([, v]) => v.trim().length > 0));
  const start = new Date(s.startAt);
  return {
    data,
    outcomes,
    durations,
    defaultStepDuration: s.defaultStepDuration,
    startAt: Number.isNaN(start.getTime()) ? undefined : start.toISOString(),
    outOfOfficeUserIds: s.outOfOffice,
    workload: Object.fromEntries(Object.entries(s.workload).filter(([, v]) => v > 0)),
  };
}

/** Next Monday 09:00 in local time, as a datetime-local value. */
export function defaultStart(now = new Date()): string {
  const d = new Date(now);
  d.setDate(d.getDate() + ((8 - d.getDay()) % 7 || 7));
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T09:00`;
}
