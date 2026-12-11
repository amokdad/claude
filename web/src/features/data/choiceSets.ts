import type { ChoiceSet, Field, Form, LocalizedText, ServiceDefinition } from '@/generated/serviceDefinition';

/**
 * Shared choice lists (data.choices): Dataverse choices that choice fields reuse through
 * field.optionSetRef instead of inline options. Renames and deletes keep the fields in step.
 */

/** Dataverse custom option values start at the publisher's prefix; 100000000 is the default. */
export const FIRST_OPTION_VALUE = 100000000;

const choicesOf = (def: ServiceDefinition) => def.data?.choices ?? [];
const withChoices = (def: ServiceDefinition, choices: ChoiceSet[]): ServiceDefinition => {
  const data: NonNullable<ServiceDefinition['data']> = { ...def.data, choices };
  if (!choices.length) delete data.choices;
  return { ...def, data };
};

export const isValidChoiceName = (name: string) => /^[a-zA-Z][a-zA-Z0-9_]*$/.test(name);

function mapFields(def: ServiceDefinition, fn: (f: Field) => Field): ServiceDefinition {
  const mapList = (fields: Field[]): Field[] => fields.map((f) => fn(f.repeater?.fields ? { ...f, repeater: { ...f.repeater, fields: mapList(f.repeater.fields) } } : f));
  if (!def.forms) return def;
  return { ...def, forms: def.forms.map((form: Form) => ({ ...form, sections: form.sections.map((s) => ({ ...s, fields: mapList(s.fields) })) })) };
}

function allFields(def: ServiceDefinition): { form: Form; field: Field }[] {
  const out: { form: Form; field: Field }[] = [];
  const walk = (form: Form, fields: Field[]) => {
    for (const f of fields) {
      out.push({ form, field: f });
      if (f.repeater?.fields) walk(form, f.repeater.fields);
    }
  };
  for (const form of def.forms ?? []) for (const s of form.sections) walk(form, s.fields);
  return out;
}

/** Form fields that use this choice list. */
export const choiceUsage = (def: ServiceDefinition, name: string) => allFields(def).filter((x) => x.field.optionSetRef === name);

export function addChoiceSet(def: ServiceDefinition): { definition: ServiceDefinition; name: string } {
  const taken = new Set(choicesOf(def).map((c) => c.name));
  let name = 'newChoice';
  for (let i = 2; taken.has(name); i++) name = `newChoice${i}`;
  const set: ChoiceSet = {
    name,
    mode: 'owned',
    options: [
      { value: FIRST_OPTION_VALUE, label: { en: 'Option 1', ar: 'خيار 1' } },
      { value: FIRST_OPTION_VALUE + 1, label: { en: 'Option 2', ar: 'خيار 2' } },
    ],
  };
  return { definition: withChoices(def, [...choicesOf(def), set]), name };
}

export function updateChoiceSet(def: ServiceDefinition, name: string, patch: Partial<Omit<ChoiceSet, 'name'>>): ServiceDefinition {
  return withChoices(
    def,
    choicesOf(def).map((c) => (c.name === name ? { ...c, ...patch } : c)),
  );
}

export function renameChoiceSet(def: ServiceDefinition, from: string, to: string): ServiceDefinition {
  if (from === to || !isValidChoiceName(to) || choicesOf(def).some((c) => c.name === to)) return def;
  const renamed = withChoices(
    def,
    choicesOf(def).map((c) => (c.name === from ? { ...c, name: to } : c)),
  );
  return mapFields(renamed, (f) => (f.optionSetRef === from ? { ...f, optionSetRef: to } : f));
}

/** Deletes the list; fields that used it get a copy of its options inline so they keep working. */
export function deleteChoiceSet(def: ServiceDefinition, name: string): ServiceDefinition {
  const set = choicesOf(def).find((c) => c.name === name);
  const next = withChoices(
    def,
    choicesOf(def).filter((c) => c.name !== name),
  );
  return mapFields(next, (f) => {
    if (f.optionSetRef !== name) return f;
    const copy: Field = { ...f, options: (set?.options ?? []).map((o) => ({ value: o.value, label: o.label })) };
    delete copy.optionSetRef;
    return copy;
  });
}

export function nextOptionValue(set: ChoiceSet): number {
  return set.options.length ? Math.max(...set.options.map((o) => o.value)) + 1 : FIRST_OPTION_VALUE;
}

export function addOption(def: ServiceDefinition, name: string, label: LocalizedText = { en: '' }): ServiceDefinition {
  const set = choicesOf(def).find((c) => c.name === name);
  if (!set) return def;
  return updateChoiceSet(def, name, { options: [...set.options, { value: nextOptionValue(set), label }] });
}

export function moveOption(def: ServiceDefinition, name: string, index: number, delta: number): ServiceDefinition {
  const set = choicesOf(def).find((c) => c.name === name);
  if (!set) return def;
  const to = index + delta;
  if (to < 0 || to >= set.options.length) return def;
  const options = [...set.options];
  const [o] = options.splice(index, 1);
  options.splice(to, 0, o);
  return updateChoiceSet(def, name, { options });
}
