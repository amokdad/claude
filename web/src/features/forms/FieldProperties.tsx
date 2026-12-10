import { useId, type ReactNode } from 'react';
import {
  Badge,
  Button,
  Checkbox,
  Divider,
  Field as FluentField,
  Input,
  makeStyles,
  Radio,
  RadioGroup,
  Select,
  SpinButton,
  Text,
  tokens,
} from '@fluentui/react-components';
import { AddRegular, DeleteRegular, DismissRegular } from '@fluentui/react-icons';
import type {
  DataBindingMode,
  Field,
  FieldType,
  Form,
  FormSection,
  LocalizedText,
  ServiceDefinition,
  ValidationRule,
  ValidationType,
} from '@/generated/serviceDefinition';
import { PALETTE, allFields, setBindingMode } from './model';
import { ConditionEditor, formatLiteral, parseLiteral } from './ConditionEditor';

const useStyles = makeStyles({
  root: {
    display: 'flex',
    flexDirection: 'column',
    gap: tokens.spacingVerticalS,
    minWidth: 0,
    '& .fui-Input, & .fui-Select, & .fui-SpinButton': { minWidth: 0, width: '100%' },
  },
  pair: { display: 'grid', gridTemplateColumns: 'minmax(0, 1fr) minmax(0, 1fr)', gap: tokens.spacingHorizontalS },
  bindBox: { padding: tokens.spacingVerticalS, borderRadius: tokens.borderRadiusMedium, display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalXS },
  bound: { background: tokens.colorBrandBackground2 },
  owned: { background: tokens.colorPaletteGreenBackground1 },
  unbound: { background: tokens.colorNeutralBackground3 },
  rule: { border: `1px solid ${tokens.colorNeutralStroke2}`, borderRadius: tokens.borderRadiusMedium, padding: tokens.spacingVerticalXS, display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalXS },
  ruleHead: { display: 'grid', gridTemplateColumns: 'repeat(3, minmax(0, 1fr)) auto', gap: tokens.spacingHorizontalXS },
  option: { display: 'grid', gridTemplateColumns: '60px minmax(0, 1fr) minmax(0, 1fr) auto', gap: tokens.spacingHorizontalXS },
  arabic: { fontFamily: "'Noto Sans Arabic', 'Segoe UI', sans-serif" },
});

/** English + Arabic label inputs side by side; the Arabic one is always RTL. */
export function BilingualInput({ label, value, onChange, required }: { label: string; value: LocalizedText | undefined; onChange: (v: LocalizedText) => void; required?: boolean }) {
  const s = useStyles();
  const v = value ?? { en: '' };
  return (
    <div className={s.pair}>
      <FluentField label={`${label} (English)`} required={required}>
        <Input value={v.en} onChange={(_, d) => onChange({ ...v, en: d.value })} />
      </FluentField>
      <FluentField label={`${label} (Arabic)`}>
        <Input dir="rtl" className={s.arabic} value={v.ar ?? ''} onChange={(_, d) => onChange({ ...v, ar: d.value })} />
      </FluentField>
    </div>
  );
}

const VALIDATIONS: ValidationType[] = ['min', 'max', 'minLength', 'maxLength', 'pattern', 'dateRange', 'expression', 'unique', 'remote'];
const TEXT_TYPES: FieldType[] = ['text', 'multiline', 'email', 'phone', 'url', 'address'];

function Group({ title, children }: { title: string; children: ReactNode }) {
  return (
    <>
      <Divider />
      <Text weight="semibold" size={300}>
        {title}
      </Text>
      {children}
    </>
  );
}

export interface FieldPropertiesProps {
  definition: ServiceDefinition;
  form: Form;
  field: Field;
  onChange: (f: Field) => void;
  onRename: (newId: string) => void;
  onRemove: () => void;
}

export function FieldProperties({ definition, form, field, onChange, onRename, onRemove }: FieldPropertiesProps) {
  const s = useStyles();
  const colList = useId();
  const set = (patch: Partial<Field>) => onChange({ ...field, ...patch });
  const binding = field.binding ?? { mode: 'unbound' as DataBindingMode };
  const tables = definition.data?.tables ?? [];
  const table = tables.find((t) => t.logicalName === binding.table);
  const others = allFields(form).filter((f) => f.id !== field.id);
  const rules = field.validation ?? [];
  const setRule = (i: number, patch: Partial<ValidationRule>) => set({ validation: rules.map((r, j) => (j === i ? { ...r, ...patch } : r)) });

  return (
    <div className={s.root} aria-label="Field properties">
      <Text weight="semibold" size={400}>
        Field properties
      </Text>
      <BilingualInput label="Label" required value={field.label} onChange={(label) => set({ label })} />
      <div className={s.pair}>
        <FluentField label="Field id" hint="Used in conditions as form.<id>">
          <Input value={field.id} onChange={(_, d) => d.value && /^[A-Za-z][A-Za-z0-9_]*$/.test(d.value) && onRename(d.value)} />
        </FluentField>
        <FluentField label="Type">
          <Select value={field.type} onChange={(_, d) => set({ type: d.value as FieldType })}>
            {PALETTE.map((p) => (
              <option key={p.type} value={p.type}>
                {p.label.en}
              </option>
            ))}
          </Select>
        </FluentField>
      </div>
      <BilingualInput label="Help text" value={field.help} onChange={(help) => set({ help: help.en || help.ar ? help : undefined })} />
      {TEXT_TYPES.includes(field.type) && (
        <BilingualInput label="Placeholder" value={field.placeholder} onChange={(placeholder) => set({ placeholder: placeholder.en || placeholder.ar ? placeholder : undefined })} />
      )}

      <Group title="Data">
        <RadioGroup
          layout="horizontal"
          aria-label="Binding"
          value={binding.mode}
          onChange={(_, d) => onChange(setBindingMode(definition, form, field, d.value as DataBindingMode))}
        >
          <Radio value="bound" label="Bound" />
          <Radio value="owned" label="Owned" />
          <Radio value="unbound" label="Form only" />
        </RadioGroup>
        <div className={`${s.bindBox} ${s[binding.mode]}`}>
          <Badge appearance="filled" color={binding.mode === 'bound' ? 'brand' : binding.mode === 'owned' ? 'success' : 'informative'}>
            {binding.mode === 'bound' ? 'Bound · existing column' : binding.mode === 'owned' ? 'Owned · new column' : 'Form only · not stored'}
          </Badge>
          <Text size={200}>
            {binding.mode === 'bound'
              ? 'Read and written as is. Its schema is never changed by this service.'
              : binding.mode === 'owned'
                ? 'Created and managed by this service on deploy.'
                : 'Lives only in the form session (for example a confirmation checkbox).'}
          </Text>
          {binding.mode !== 'unbound' && (
            <>
              <div className={s.pair}>
                <FluentField label="Table">
                  <Select value={binding.table ?? ''} onChange={(_, d) => set({ binding: { ...binding, table: d.value || undefined } })}>
                    <option value="">(form table)</option>
                    {tables.map((t) => (
                      <option key={t.logicalName} value={t.logicalName}>
                        {t.logicalName} · {t.mode}
                      </option>
                    ))}
                    {binding.table && !table && <option value={binding.table}>{binding.table}</option>}
                  </Select>
                </FluentField>
                <FluentField label="Column">
                  <Input list={colList} value={binding.column ?? ''} onChange={(_, d) => set({ binding: { ...binding, column: d.value || undefined } })} />
                  <datalist id={colList}>
                    {(table?.columns ?? []).map((c) => (
                      <option key={c.logicalName} value={c.logicalName}>
                        {c.type}
                      </option>
                    ))}
                  </datalist>
                </FluentField>
              </div>
              <div className={s.pair}>
                <FluentField label="Related path" hint="e.g. applicant.contact.mobilephone">
                  <Input value={binding.path ?? ''} onChange={(_, d) => set({ binding: { ...binding, path: d.value || undefined } })} />
                </FluentField>
                <FluentField label="Direction">
                  <Select value={binding.direction ?? 'readWrite'} onChange={(_, d) => set({ binding: { ...binding, direction: d.value as 'read' | 'write' | 'readWrite' } })}>
                    <option value="readWrite">Read and write</option>
                    <option value="read">Read only (prefill)</option>
                    <option value="write">Write only</option>
                  </Select>
                </FluentField>
              </div>
            </>
          )}
        </div>
      </Group>

      <Group title="Behaviour">
        <div className={s.pair}>
          <Checkbox label="Required" checked={!!field.required} onChange={(_, d) => set({ required: d.checked ? true : undefined })} />
          <Checkbox label="Read only" checked={!!field.readOnly} onChange={(_, d) => set({ readOnly: d.checked ? true : undefined })} />
        </div>
        <FluentField label="Width (columns)">
          <SpinButton min={1} max={4} value={field.width ?? 1} onChange={(_, d) => set({ width: d.value && d.value > 1 ? d.value : undefined })} />
        </FluentField>
        <ConditionEditor label="Show when" value={field.visibleWhen} fields={others} onChange={(visibleWhen) => set({ visibleWhen })} />
        <ConditionEditor label="Required when" value={field.requiredWhen} fields={others} onChange={(requiredWhen) => set({ requiredWhen })} />
      </Group>

      {(field.type === 'choice' || field.type === 'multiChoice') && (
        <Group title="Options">
          <FluentField label="Dataverse choice" hint="Use a shared choice instead of inline options">
            <Select value={field.optionSetRef ?? ''} onChange={(_, d) => set({ optionSetRef: d.value || undefined })}>
              <option value="">(inline options)</option>
              {(definition.data?.choices ?? []).map((c) => (
                <option key={c.name} value={c.name}>
                  {c.name}
                </option>
              ))}
            </Select>
          </FluentField>
          {!field.optionSetRef && (
            <>
              {(field.options ?? []).map((o, i) => (
                <div key={i} className={s.option}>
                  <Input aria-label={`Option ${i + 1} value`} value={String(o.value)} onChange={(_, d) => set({ options: field.options!.map((x, j) => (j === i ? { ...x, value: d.value } : x)) })} />
                  <Input aria-label={`Option ${i + 1} English`} value={o.label.en} onChange={(_, d) => set({ options: field.options!.map((x, j) => (j === i ? { ...x, label: { ...x.label, en: d.value } } : x)) })} />
                  <Input aria-label={`Option ${i + 1} Arabic`} dir="rtl" value={o.label.ar ?? ''} onChange={(_, d) => set({ options: field.options!.map((x, j) => (j === i ? { ...x, label: { ...x.label, ar: d.value } } : x)) })} />
                  <Button appearance="subtle" icon={<DismissRegular />} aria-label={`Remove option ${i + 1}`} onClick={() => set({ options: field.options!.filter((_, j) => j !== i) })} />
                </div>
              ))}
              <Button
                size="small"
                appearance="subtle"
                icon={<AddRegular />}
                onClick={() => {
                  const n = (field.options?.length ?? 0) + 1;
                  set({ options: [...(field.options ?? []), { value: n, label: { en: `Option ${n}`, ar: `الخيار ${n}` } }] });
                }}
              >
                Add option
              </Button>
            </>
          )}
        </Group>
      )}

      {field.type === 'file' && (
        <Group title="Attachment">
          <div className={s.pair}>
            <FluentField label="Allowed types" hint="Comma separated, e.g. .pdf, .jpg">
              <Input
                value={(field.file?.accept ?? []).join(', ')}
                onChange={(_, d) => set({ file: { ...field.file, accept: d.value.split(',').map((x) => x.trim()).filter(Boolean) } })}
              />
            </FluentField>
            <FluentField label="Document type">
              <Input value={field.file?.documentType ?? ''} onChange={(_, d) => set({ file: { ...field.file, documentType: d.value || undefined } })} />
            </FluentField>
          </div>
          <div className={s.pair}>
            <FluentField label="Max size (MB)">
              <SpinButton min={1} max={100} value={field.file?.maxSizeMb ?? 5} onChange={(_, d) => set({ file: { ...field.file, maxSizeMb: d.value ?? undefined } })} />
            </FluentField>
            <FluentField label="Max files">
              <SpinButton min={1} max={50} value={field.file?.maxFiles ?? 1} onChange={(_, d) => set({ file: { ...field.file, maxFiles: d.value ?? undefined } })} />
            </FluentField>
          </div>
        </Group>
      )}

      <Group title="Validation">
        {rules.map((r, i) => (
          <div key={i} className={s.rule}>
            <div className={s.ruleHead}>
              <Select size="small" aria-label={`Rule ${i + 1} type`} value={r.type} onChange={(_, d) => setRule(i, { type: d.value as ValidationType })}>
                {VALIDATIONS.map((v) => (
                  <option key={v}>{v}</option>
                ))}
              </Select>
              {r.type === 'expression' ? (
                <Input size="small" aria-label={`Rule ${i + 1} expression`} value={r.expression ?? ''} onChange={(_, d) => setRule(i, { expression: d.value })} />
              ) : (
                <Input size="small" aria-label={`Rule ${i + 1} value`} value={formatLiteral(r.value)} onChange={(_, d) => setRule(i, { value: r.type === 'pattern' ? d.value : parseLiteral(d.value) })} />
              )}
              <Select size="small" aria-label={`Rule ${i + 1} runs on`} value={r.runOn ?? 'both'} onChange={(_, d) => setRule(i, { runOn: d.value as ValidationRule['runOn'] })}>
                <option value="both">client + server</option>
                <option value="client">client</option>
                <option value="server">server</option>
              </Select>
              <Button size="small" appearance="subtle" icon={<DismissRegular />} aria-label={`Remove rule ${i + 1}`} onClick={() => set({ validation: rules.filter((_, j) => j !== i) })} />
            </div>
            <BilingualInput label="Message" value={r.message} onChange={(message) => setRule(i, { message })} />
          </div>
        ))}
        <Button
          size="small"
          appearance="subtle"
          icon={<AddRegular />}
          onClick={() => set({ validation: [...rules, { type: TEXT_TYPES.includes(field.type) ? 'maxLength' : 'min', value: 1, message: { en: 'Invalid value', ar: 'قيمة غير صالحة' } }] })}
        >
          Add rule
        </Button>
      </Group>

      <Divider />
      <Button icon={<DeleteRegular />} onClick={onRemove}>
        Remove field
      </Button>
    </div>
  );
}

export function SectionProperties({ form, section, onChange, onRemove }: { form: Form; section: FormSection; onChange: (s: FormSection) => void; onRemove: () => void }) {
  const s = useStyles();
  return (
    <div className={s.root} aria-label="Section properties">
      <Text weight="semibold" size={400}>
        Section properties
      </Text>
      <BilingualInput label="Title" required value={section.label} onChange={(label) => onChange({ ...section, label })} />
      <FluentField label="Columns">
        <SpinButton min={1} max={4} value={section.columns ?? 2} onChange={(_, d) => onChange({ ...section, columns: d.value ?? 2 })} />
      </FluentField>
      <ConditionEditor label="Show section when" value={section.visibleWhen} fields={allFields(form)} onChange={(visibleWhen) => onChange({ ...section, visibleWhen })} />
      <Text size={200}>{form.wizard ? 'On the portal each section is one page of the multistep form.' : 'Shown as a section on the form.'}</Text>
      <Divider />
      <Button icon={<DeleteRegular />} onClick={onRemove} disabled={form.sections.length <= 1}>
        Remove section
      </Button>
    </div>
  );
}
