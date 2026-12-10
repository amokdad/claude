import type {
  DataBinding,
  DataBindingMode,
  Field,
  FieldType,
  Form,
  FormSection,
  LocalizedText,
  ServiceDefinition,
  Step,
} from '@/generated/serviceDefinition';

/**
 * Pure, immutable helpers for the forms designer. Every function takes a ServiceDefinition
 * (or a part of it) and returns a new one, so they plug straight into `useDefinition().update`.
 */

/** Step types that a person fills in, so they can carry a form. */
const INTERACTIVE: Step['type'][] = ['start', 'task', 'approval', 'payment'];

export function formSteps(def: ServiceDefinition): Step[] {
  return def.journey.steps.filter((s) => INTERACTIVE.includes(s.type) && s.channel !== 'system');
}

export function formForStep(def: ServiceDefinition, step: Step | undefined): Form | undefined {
  if (!step?.formId) return undefined;
  return def.forms?.find((f) => f.id === step.formId);
}

/** Field palette: what can be dragged onto a section, with a default Dataverse column type. */
export interface PaletteItem {
  type: FieldType;
  label: LocalizedText;
  column: string;
}

export const PALETTE: PaletteItem[] = [
  { type: 'text', label: { en: 'Text', ar: 'نص' }, column: 'string' },
  { type: 'multiline', label: { en: 'Multiline text', ar: 'نص متعدد الأسطر' }, column: 'memo' },
  { type: 'number', label: { en: 'Whole number', ar: 'رقم صحيح' }, column: 'integer' },
  { type: 'decimal', label: { en: 'Decimal', ar: 'رقم عشري' }, column: 'decimal' },
  { type: 'currency', label: { en: 'Currency', ar: 'عملة' }, column: 'money' },
  { type: 'date', label: { en: 'Date', ar: 'تاريخ' }, column: 'date' },
  { type: 'datetime', label: { en: 'Date and time', ar: 'تاريخ ووقت' }, column: 'datetime' },
  { type: 'boolean', label: { en: 'Yes / No', ar: 'نعم / لا' }, column: 'boolean' },
  { type: 'choice', label: { en: 'Choice', ar: 'اختيار' }, column: 'choice' },
  { type: 'multiChoice', label: { en: 'Multi choice', ar: 'اختيار متعدد' }, column: 'multiChoice' },
  { type: 'lookup', label: { en: 'Lookup', ar: 'بحث' }, column: 'lookup' },
  { type: 'file', label: { en: 'Attachment', ar: 'مرفق' }, column: 'file' },
  { type: 'email', label: { en: 'Email', ar: 'بريد إلكتروني' }, column: 'string' },
  { type: 'phone', label: { en: 'Phone', ar: 'هاتف' }, column: 'string' },
  { type: 'url', label: { en: 'URL', ar: 'رابط' }, column: 'string' },
  { type: 'address', label: { en: 'Address', ar: 'عنوان' }, column: 'memo' },
  { type: 'signature', label: { en: 'Signature', ar: 'توقيع' }, column: 'image' },
  { type: 'repeater', label: { en: 'Repeating group', ar: 'مجموعة متكررة' }, column: 'lookup' },
  { type: 'readOnlyInfo', label: { en: 'Info text', ar: 'نص معلومات' }, column: 'memo' },
];

export const paletteItem = (type: FieldType) => PALETTE.find((p) => p.type === type)!;

/** Returns `base`, or `base2`, `base3`… so the id is unique in `taken`. */
export function uniqueId(base: string, taken: Iterable<string>): string {
  const set = new Set(taken);
  if (!set.has(base)) return base;
  let i = 2;
  while (set.has(`${base}${i}`)) i++;
  return `${base}${i}`;
}

export const allFields = (form: Form): Field[] => form.sections.flatMap((s) => s.fields);

export function publisherPrefix(def: ServiceDefinition): string {
  return def.data?.publisherPrefix ?? 'vsd'; // same default as the API (Naming.Prefix)
}

/** Owned column name proposed for a field id, e.g. `vsd_renewalperiod`. */
export function ownedColumnName(def: ServiceDefinition, fieldId: string): string {
  return `${publisherPrefix(def)}_${fieldId.toLowerCase().replace(/[^a-z0-9]/g, '')}`;
}

export function newField(def: ServiceDefinition, form: Form, type: FieldType): Field {
  const p = paletteItem(type);
  const id = uniqueId(`new${type[0].toUpperCase()}${type.slice(1)}`, allFields(form).map((f) => f.id));
  const field: Field = {
    id,
    type,
    label: { en: `New ${p.label.en.toLowerCase()}`, ar: `${p.label.ar} جديد` },
  };
  if (type !== 'readOnlyInfo') {
    field.binding = { mode: 'owned', table: form.table, column: ownedColumnName(def, id) };
  }
  if (type === 'choice' || type === 'multiChoice') {
    field.options = [
      { value: 1, label: { en: 'Option 1', ar: 'الخيار 1' } },
      { value: 2, label: { en: 'Option 2', ar: 'الخيار 2' } },
    ];
  }
  if (type === 'file') field.file = { accept: ['.pdf', '.jpg', '.png'], maxSizeMb: 5, maxFiles: 1 };
  if (type === 'repeater') field.repeater = { fields: [], maxItems: 10 };
  return field;
}

export function newSection(form: Form): FormSection {
  const id = uniqueId('section', form.sections.map((s) => s.id));
  const n = form.sections.length + 1;
  return { id, label: { en: `Section ${n}`, ar: `القسم ${n}` }, columns: 2, fields: [] };
}

export function newFormForStep(def: ServiceDefinition, step: Step): Form {
  const caseTable = def.data?.tables?.find((t) => t.isCaseTable)?.logicalName;
  const id = uniqueId(`${step.id}Form`, (def.forms ?? []).map((f) => f.id));
  return {
    id,
    name: { ...step.name },
    channel: step.channel === 'backoffice' ? 'backoffice' : 'portal',
    table: caseTable,
    mode: step.type === 'start' ? 'create' : 'edit',
    wizard: step.channel !== 'backoffice',
    sections: [{ id: 'main', label: { en: 'Details', ar: 'التفاصيل' }, columns: 2, fields: [] }],
  };
}

// ---------- definition updaters ----------

export function createFormForStep(def: ServiceDefinition, stepId: string): ServiceDefinition {
  const step = def.journey.steps.find((s) => s.id === stepId);
  if (!step || formForStep(def, step)) return def;
  const form = newFormForStep(def, step);
  return {
    ...def,
    forms: [...(def.forms ?? []), form],
    journey: { ...def.journey, steps: def.journey.steps.map((s) => (s.id === stepId ? { ...s, formId: form.id } : s)) },
  };
}

export function updateForm(def: ServiceDefinition, formId: string, fn: (f: Form) => Form): ServiceDefinition {
  return { ...def, forms: (def.forms ?? []).map((f) => (f.id === formId ? fn(f) : f)) };
}

const mapSections = (form: Form, fn: (s: FormSection) => FormSection): Form => ({ ...form, sections: form.sections.map(fn) });

export function updateSection(form: Form, sectionId: string, patch: Partial<FormSection>): Form {
  return mapSections(form, (s) => (s.id === sectionId ? { ...s, ...patch } : s));
}

export function removeSection(form: Form, sectionId: string): Form {
  return { ...form, sections: form.sections.filter((s) => s.id !== sectionId) };
}

export function addSection(form: Form): Form {
  return { ...form, sections: [...form.sections, newSection(form)] };
}

export function moveSection(form: Form, from: number, to: number): Form {
  return { ...form, sections: arrayMove(form.sections, from, to) };
}

export function findField(form: Form, fieldId: string): { section: FormSection; index: number; field: Field } | undefined {
  for (const section of form.sections) {
    const index = section.fields.findIndex((f) => f.id === fieldId);
    if (index >= 0) return { section, index, field: section.fields[index] };
  }
  return undefined;
}

export function updateField(form: Form, fieldId: string, fn: (f: Field) => Field): Form {
  return mapSections(form, (s) =>
    s.fields.some((f) => f.id === fieldId) ? { ...s, fields: s.fields.map((f) => (f.id === fieldId ? fn(f) : f)) } : s,
  );
}

/** Renames a field id and rewrites `form.<old>` references in conditions on the same form. */
export function renameField(form: Form, oldId: string, newId: string): Form {
  if (!newId || oldId === newId || allFields(form).some((f) => f.id === newId)) return form;
  const json = JSON.stringify(updateField(form, oldId, (f) => ({ ...f, id: newId })));
  const re = new RegExp(`"form\\.${oldId}(?=[".])`, 'g');
  return JSON.parse(json.replace(re, `"form.${newId}`)) as Form;
}

export function removeField(form: Form, fieldId: string): Form {
  return mapSections(form, (s) => ({ ...s, fields: s.fields.filter((f) => f.id !== fieldId) }));
}

export function insertField(form: Form, sectionId: string, index: number, field: Field): Form {
  return mapSections(form, (s) => {
    if (s.id !== sectionId) return s;
    const fields = [...s.fields];
    fields.splice(Math.max(0, Math.min(index, fields.length)), 0, field);
    return { ...s, fields };
  });
}

/** Moves a field to `index` within `toSectionId` (same or another section). */
export function moveField(form: Form, fieldId: string, toSectionId: string, index: number): Form {
  const found = findField(form, fieldId);
  if (!found) return form;
  return insertField(removeField(form, fieldId), toSectionId, index, found.field);
}

export function setBindingMode(def: ServiceDefinition, form: Form, field: Field, mode: DataBindingMode): Field {
  if (mode === 'unbound') return { ...field, binding: { mode } };
  const prev: DataBinding = field.binding ?? { mode };
  if (mode === 'owned') {
    return { ...field, binding: { ...prev, mode, table: prev.table ?? form.table, column: prev.column ?? ownedColumnName(def, field.id) } };
  }
  return { ...field, binding: { ...prev, mode, table: prev.table ?? form.table } };
}

export function arrayMove<T>(list: T[], from: number, to: number): T[] {
  const copy = [...list];
  const [item] = copy.splice(from, 1);
  copy.splice(to, 0, item);
  return copy;
}

// ---------- design-time checks ----------

export interface FormIssue {
  severity: 'error' | 'warning';
  fieldId?: string;
  sectionId?: string;
  message: string;
}

/** Lightweight checks shown in the designer; the API's semantic validator remains the authority. */
export function checkForm(def: ServiceDefinition, form: Form): FormIssue[] {
  const issues: FormIssue[] = [];
  const ids = new Set<string>();
  const tables = def.data?.tables ?? [];
  for (const section of form.sections) {
    if (!section.label.ar) issues.push({ severity: 'warning', sectionId: section.id, message: `Section "${section.label.en}" has no Arabic label` });
    if (section.fields.length === 0) issues.push({ severity: 'warning', sectionId: section.id, message: `Section "${section.label.en}" is empty` });
    for (const f of section.fields) {
      if (ids.has(f.id)) issues.push({ severity: 'error', fieldId: f.id, message: `Duplicate field id "${f.id}"` });
      ids.add(f.id);
      if (!f.label.en) issues.push({ severity: 'error', fieldId: f.id, message: `Field "${f.id}" has no English label` });
      if (!f.label.ar) issues.push({ severity: 'warning', fieldId: f.id, message: `Field "${f.label.en || f.id}" has no Arabic label` });
      const b = f.binding;
      if (b && b.mode !== 'unbound') {
        if (!b.column && !b.path) issues.push({ severity: 'error', fieldId: f.id, message: `Field "${f.label.en}" is ${b.mode} but has no column` });
        if (b.mode === 'bound' && b.table && b.column) {
          const table = tables.find((t) => t.logicalName === b.table);
          if (table?.columns && !table.columns.some((c) => c.logicalName === b.column)) {
            issues.push({ severity: 'warning', fieldId: f.id, message: `Column ${b.table}.${b.column} is not in the data catalog` });
          }
        }
      }
      if ((f.type === 'choice' || f.type === 'multiChoice') && !f.optionSetRef && !f.options?.length) {
        issues.push({ severity: 'error', fieldId: f.id, message: `Choice "${f.label.en}" has no options` });
      }
      for (const v of f.validation ?? []) {
        if (v.type === 'pattern' && typeof v.value === 'string') {
          try {
            new RegExp(v.value);
          } catch {
            issues.push({ severity: 'error', fieldId: f.id, message: `Invalid pattern on "${f.label.en}"` });
          }
        }
      }
    }
  }
  const known = new Set(ids);
  const refs = JSON.stringify(form).match(/"form\.([A-Za-z0-9_]+)/g) ?? [];
  for (const r of refs) {
    const id = r.slice('"form.'.length);
    if (!known.has(id)) issues.push({ severity: 'warning', message: `A condition refers to form.${id}, which is not on this form` });
  }
  return issues;
}

// ---------- reuse fields across forms ----------

export interface ExistingField {
  /** `table|column`, unique per stored column. */
  key: string;
  field: Field;
  sourceForm: Form;
}

const columnKey = (b: DataBinding | undefined) =>
  b && b.mode !== 'unbound' && b.column ? `${(b.table ?? '').toLowerCase()}|${b.column.toLowerCase()}` : undefined;

/**
 * Stored fields (owned or bound to a column) defined on the service's other forms and not yet on `form`.
 * Lets a later step show or edit what an earlier step captured, e.g. the back office reviewing a portal submission.
 */
export function existingFields(def: ServiceDefinition, form: Form): ExistingField[] {
  const used = new Set(allFields(form).map((f) => columnKey(f.binding)).filter(Boolean));
  const seen = new Map<string, ExistingField>();
  for (const other of def.forms ?? []) {
    if (other.id === form.id) continue;
    for (const field of allFields(other)) {
      const key = columnKey(field.binding);
      if (!key || used.has(key) || seen.has(key)) continue;
      seen.set(key, { key, field, sourceForm: other });
    }
  }
  return [...seen.values()];
}

/** Copy of an existing field for `form`: same column, type, label and options; a fresh id. */
export function reuseField(form: Form, source: Field, readOnly: boolean): Field {
  const id = uniqueId(source.id, allFields(form).map((f) => f.id));
  const copy: Field = structuredClone(source);
  copy.id = id;
  if (readOnly) copy.readOnly = true;
  else delete copy.readOnly;
  // Conditions referenced the source form's fields; drop them rather than point at the wrong form.
  delete copy.visibleWhen;
  delete copy.requiredWhen;
  delete copy.readOnlyWhen;
  if (readOnly) delete copy.required;
  return copy;
}
