import { useEffect, useState } from 'react';
import { Badge, Button, Field, Input, makeStyles, Select, Text, tokens } from '@fluentui/react-components';
import { AddRegular, DeleteRegular, BracesVariableRegular } from '@fluentui/react-icons';
import type { DataBinding, Variable, VariableType } from '@/generated/serviceDefinition';
import { t } from '@/shared/i18n';
import { EmptyState } from '@/shared/States';
import { useDefinition } from '@/state/DefinitionContext';
import { LocalizedInput, Muted, Section, useUiStyles } from './ui';
import {
  addVariable,
  bindingModes,
  deleteVariable,
  formatDefault,
  isValidVariableId,
  parseDefault,
  renameVariable,
  updateVariable,
  variableUsage,
  VARIABLE_TYPES,
} from './variables';

const useStyles = makeStyles({
  head: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, flexWrap: 'wrap' },
  mono: { fontFamily: tokens.fontFamilyMonospace },
});

/**
 * Case variables editor (def.variables). Self-contained: reads and writes the open definition,
 * so the Rules page and the guided wizard can both embed it.
 */
export function VariablesPanel() {
  const { definition: def, update, lang } = useDefinition();
  const ui = useUiStyles();
  const s = useStyles();
  const L = (en: string, ar: string) => (lang === 'ar' ? ar : en);
  const list = def.variables ?? [];

  const add = () => update((d) => addVariable(d).definition);

  return (
    <>
      <div className={s.head}>
        <Muted>
          {L(
            'Variables hold values a case carries besides form fields, such as a computed total or a risk level. Use them as var.<id> in conditions, fees and assignment rules.',
            'تحمل المتغيرات قيماً يحملها الطلب إلى جانب حقول النموذج، مثل مجموع محسوب أو مستوى مخاطر. استخدمها بالشكل var.<id> في الشروط والرسوم وقواعد الإسناد.',
          )}
        </Muted>
        <span className={ui.grow} />
        <Button appearance="primary" icon={<AddRegular />} onClick={add}>
          {L('Add variable', 'إضافة متغير')}
        </Button>
      </div>
      {list.length === 0 ? (
        <EmptyState icon={<BracesVariableRegular />} title={L('No variables yet', 'لا توجد متغيرات بعد')}>
          <Button icon={<AddRegular />} onClick={add}>
            {L('Add variable', 'إضافة متغير')}
          </Button>
        </EmptyState>
      ) : (
        list.map((v) => <VariableCard key={v.id} v={v} />)
      )}
    </>
  );
}

function VariableCard({ v }: { v: Variable }) {
  const { definition: def, update, lang } = useDefinition();
  const ui = useUiStyles();
  const s = useStyles();
  const L = (en: string, ar: string) => (lang === 'ar' ? ar : en);
  const [idDraft, setIdDraft] = useState(v.id);
  const [defaultDraft, setDefaultDraft] = useState(formatDefault(v.defaultValue));
  const [confirm, setConfirm] = useState(false);
  useEffect(() => setIdDraft(v.id), [v.id]);
  useEffect(() => setDefaultDraft(formatDefault(v.defaultValue)), [v.defaultValue]);
  const used = variableUsage(def, v.id);
  const set = (patch: Partial<Omit<Variable, 'id'>>) => update((d) => updateVariable(d, v.id, patch));
  const setBinding = (patch: Partial<DataBinding> | undefined) =>
    set({ binding: patch === undefined ? undefined : ({ mode: 'owned', ...v.binding, ...patch } as DataBinding) });
  const taken = idDraft !== v.id && (def.variables ?? []).some((x) => x.id === idDraft);
  const idError = !isValidVariableId(idDraft)
    ? L('Start with a letter; letters, digits and _ only.', 'ابدأ بحرف؛ أحرف وأرقام و _ فقط.')
    : taken
      ? L('Another variable already uses this id.', 'معرف مستخدم لمتغير آخر.')
      : undefined;

  return (
    <Section
      title={t(v.label, lang) || v.id}
      actions={
        <>
          <Badge appearance="tint" color={used ? 'brand' : 'informative'}>
            {used ? `${used} ${L('uses', 'استخدام')}` : L('not used yet', 'غير مستخدم')}
          </Badge>
          {confirm ? (
            <>
              <Text size={200}>{used ? L(`Delete? ${used} reference(s) will break.`, `حذف؟ ستتعطل ${used} إشارة.`) : L('Delete?', 'حذف؟')}</Text>
              <Button size="small" onClick={() => setConfirm(false)}>
                {L('Cancel', 'إلغاء')}
              </Button>
              <Button size="small" appearance="primary" icon={<DeleteRegular />} onClick={() => update((d) => deleteVariable(d, v.id))}>
                {L('Delete', 'حذف')}
              </Button>
            </>
          ) : (
            <Button size="small" appearance="subtle" icon={<DeleteRegular />} aria-label={`${L('Delete', 'حذف')} ${v.id}`} onClick={() => setConfirm(true)} />
          )}
        </>
      }
    >
      <LocalizedInput label={L('Label', 'التسمية')} value={v.label} onChange={(label) => set({ label })} />
      <div className={ui.row}>
        <Field
          label="Id"
          className={ui.medium}
          validationState={idError ? 'error' : 'none'}
          validationMessage={idError}
          hint={idError ? undefined : <span className={s.mono}>var.{idDraft}</span>}
        >
          <Input
            value={idDraft}
            onChange={(_, d) => setIdDraft(d.value.replace(/\s+/g, ''))}
            onBlur={() => {
              if (idError || idDraft === v.id) return setIdDraft(v.id);
              update((d) => renameVariable(d, v.id, idDraft));
            }}
          />
        </Field>
        <Field label={L('Type', 'النوع')} className={ui.medium}>
          <Select value={v.type} onChange={(_, d) => set({ type: d.value as VariableType })}>
            {VARIABLE_TYPES.map((x) => (
              <option key={x.value} value={x.value}>
                {L(x.en, x.ar)}
              </option>
            ))}
          </Select>
        </Field>
        <Field label={L('Default value', 'القيمة الافتراضية')} className={ui.medium}>
          {v.type === 'boolean' ? (
            <Select value={formatDefault(v.defaultValue)} onChange={(_, d) => set({ defaultValue: parseDefault('boolean', d.value) })}>
              <option value="">—</option>
              <option value="true">{L('Yes', 'نعم')}</option>
              <option value="false">{L('No', 'لا')}</option>
            </Select>
          ) : (
            <Input
              type={v.type === 'date' ? 'date' : v.type === 'number' || v.type === 'money' ? 'number' : 'text'}
              value={defaultDraft}
              onChange={(_, d) => setDefaultDraft(d.value)}
              onBlur={() => set({ defaultValue: parseDefault(v.type, defaultDraft) })}
            />
          )}
        </Field>
      </div>
      <Field label={L('Computed from (optional)', 'محسوب من (اختياري)')} hint={L('Expression over form fields and other variables, e.g. form.period * 1500', 'تعبير على حقول النموذج والمتغيرات، مثل form.period * 1500')}>
        <Input className={s.mono} value={v.expression ?? ''} onChange={(_, d) => set({ expression: d.value || undefined })} />
      </Field>
      <div className={ui.row}>
        <Field label={L('Stored in Dataverse', 'التخزين في Dataverse')} className={ui.medium}>
          <Select value={v.binding?.mode ?? ''} onChange={(_, d) => setBinding(d.value ? { mode: d.value as DataBinding['mode'] } : undefined)}>
            <option value="">{L('Not stored (case memory only)', 'غير مخزن (ذاكرة الطلب فقط)')}</option>
            {bindingModes.map((m) => (
              <option key={m} value={m}>
                {m === 'owned' ? L('New column (owned)', 'عمود جديد (مملوك)') : m === 'bound' ? L('Existing column (bound)', 'عمود موجود (مرتبط)') : L('Unbound', 'غير مرتبط')}
              </option>
            ))}
          </Select>
        </Field>
        {v.binding && v.binding.mode !== 'unbound' && (
          <>
            <Field label={L('Table', 'الجدول')} className={ui.medium}>
              <Select value={v.binding.table ?? ''} onChange={(_, d) => setBinding({ table: d.value || undefined })}>
                <option value="">{L('Case table', 'جدول الطلب')}</option>
                {(def.data?.tables ?? []).map((tb) => (
                  <option key={tb.logicalName} value={tb.logicalName}>
                    {t(tb.displayName, lang) || tb.logicalName}
                  </option>
                ))}
              </Select>
            </Field>
            <Field label={L('Column', 'العمود')} className={ui.medium}>
              <Input className={s.mono} value={v.binding.column ?? ''} onChange={(_, d) => setBinding({ column: d.value || undefined })} />
            </Field>
          </>
        )}
      </div>
    </Section>
  );
}
