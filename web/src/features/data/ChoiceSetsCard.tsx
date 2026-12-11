import { useEffect, useState } from 'react';
import { Badge, Button, Card, Field, Input, makeStyles, Select, Switch, Text, tokens } from '@fluentui/react-components';
import { AddRegular, ArrowDownRegular, ArrowUpRegular, DeleteRegular, DismissRegular, TextBulletListSquareRegular } from '@fluentui/react-icons';
import type { BindingMode, ChoiceSet } from '@/generated/serviceDefinition';
import { t } from '@/shared/i18n';
import { EmptyState } from '@/shared/States';
import { useDefinition } from '@/state/DefinitionContext';
import { addChoiceSet, addOption, choiceUsage, deleteChoiceSet, isValidChoiceName, moveOption, renameChoiceSet, updateChoiceSet } from './choiceSets';

const useStyles = makeStyles({
  card: { flexShrink: 0, display: 'flex', flexDirection: 'column', gap: tokens.spacingVerticalM },
  head: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, flexWrap: 'wrap' },
  grow: { flexGrow: 1 },
  muted: { color: tokens.colorNeutralForeground3 },
  set: {
    display: 'flex',
    flexDirection: 'column',
    gap: tokens.spacingVerticalS,
    padding: tokens.spacingHorizontalM,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
    borderRadius: tokens.borderRadiusLarge,
  },
  row: { display: 'flex', alignItems: 'flex-end', gap: tokens.spacingHorizontalS, flexWrap: 'wrap' },
  option: { display: 'grid', gridTemplateColumns: '120px 1fr 1fr auto', gap: tokens.spacingHorizontalS, alignItems: 'center' },
  mono: { fontFamily: tokens.fontFamilyMonospace },
});

/**
 * Shared choice lists (data.choices) that choice fields reuse. Self-contained, so the Data page
 * and the guided wizard can both embed it.
 */
export function ChoiceSetsCard() {
  const s = useStyles();
  const { definition: def, update, lang } = useDefinition();
  const L = (en: string, ar: string) => (lang === 'ar' ? ar : en);
  const list = def.data?.choices ?? [];
  const add = () => update((d) => addChoiceSet(d).definition);

  return (
    <Card className={s.card} aria-label={L('Choice lists', 'قوائم الخيارات')}>
      <div className={s.head}>
        <Text as="h3" weight="semibold" className={s.grow}>
          {L('Choice lists', 'قوائم الخيارات')}
        </Text>
        <Button size="small" appearance="primary" icon={<AddRegular />} onClick={add}>
          {L('Add choice list', 'إضافة قائمة خيارات')}
        </Button>
      </div>
      <Text size={200} className={s.muted}>
        {L(
          'Lists of options that several choice fields share, such as emirates or license types. They become Dataverse choices; pick one in a field’s Options.',
          'قوائم خيارات تتشاركها عدة حقول اختيار، مثل الإمارات أو أنواع الرخص. تصبح خيارات في Dataverse؛ اخترها في خيارات الحقل.',
        )}
      </Text>
      {list.length === 0 ? (
        <EmptyState icon={<TextBulletListSquareRegular />} title={L('No choice lists yet', 'لا توجد قوائم خيارات بعد')}>
          <Button size="small" icon={<AddRegular />} onClick={add}>
            {L('Add choice list', 'إضافة قائمة خيارات')}
          </Button>
        </EmptyState>
      ) : (
        list.map((c) => <ChoiceSetEditor key={c.name} set={c} />)
      )}
    </Card>
  );
}

function ChoiceSetEditor({ set }: { set: ChoiceSet }) {
  const s = useStyles();
  const { definition: def, update, lang } = useDefinition();
  const L = (en: string, ar: string) => (lang === 'ar' ? ar : en);
  const [nameDraft, setNameDraft] = useState(set.name);
  const [confirm, setConfirm] = useState(false);
  useEffect(() => setNameDraft(set.name), [set.name]);
  const used = choiceUsage(def, set.name);
  const values = set.options.map((o) => o.value);
  const dupValues = values.filter((v, i) => values.indexOf(v) !== i);
  const taken = nameDraft !== set.name && (def.data?.choices ?? []).some((c) => c.name === nameDraft);
  const nameError = !isValidChoiceName(nameDraft)
    ? L('Start with a letter; letters, digits and _ only.', 'ابدأ بحرف؛ أحرف وأرقام و _ فقط.')
    : taken
      ? L('Another choice list already uses this name.', 'اسم مستخدم لقائمة أخرى.')
      : undefined;
  const setOptions = (options: ChoiceSet['options']) => update((d) => updateChoiceSet(d, set.name, { options }));

  return (
    <section className={s.set} aria-label={set.name} data-testid="choice-set">
      <div className={s.row}>
        <Field label={L('Name', 'الاسم')} validationState={nameError ? 'error' : 'none'} validationMessage={nameError}>
          <Input
            className={s.mono}
            value={nameDraft}
            onChange={(_, d) => setNameDraft(d.value.replace(/\s+/g, ''))}
            onBlur={() => {
              if (nameError || nameDraft === set.name) return setNameDraft(set.name);
              update((d) => renameChoiceSet(d, set.name, nameDraft));
            }}
          />
        </Field>
        <Field label={L('In Dataverse', 'في Dataverse')}>
          <Select value={set.mode ?? 'owned'} onChange={(_, d) => update((x) => updateChoiceSet(x, set.name, { mode: d.value as BindingMode }))}>
            <option value="owned">{L('New choice (owned)', 'خيار جديد (مملوك)')}</option>
            <option value="bound">{L('Existing choice (bound)', 'خيار موجود (مرتبط)')}</option>
          </Select>
        </Field>
        <Switch checked={!!set.isGlobal} label={L('Global choice', 'خيار عام')} onChange={(_, d) => update((x) => updateChoiceSet(x, set.name, { isGlobal: d.checked || undefined }))} />
        <span className={s.grow} />
        <Badge appearance="tint" color={used.length ? 'brand' : 'informative'}>
          {used.length ? `${used.length} ${L('fields', 'حقول')}` : L('not used yet', 'غير مستخدمة')}
        </Badge>
        {confirm ? (
          <>
            <Text size={200}>{used.length ? L('Delete? Fields keep a copy of the options.', 'حذف؟ تحتفظ الحقول بنسخة من الخيارات.') : L('Delete?', 'حذف؟')}</Text>
            <Button size="small" onClick={() => setConfirm(false)}>
              {L('Cancel', 'إلغاء')}
            </Button>
            <Button size="small" appearance="primary" icon={<DeleteRegular />} onClick={() => update((d) => deleteChoiceSet(d, set.name))}>
              {L('Delete', 'حذف')}
            </Button>
          </>
        ) : (
          <Button size="small" appearance="subtle" icon={<DeleteRegular />} aria-label={`${L('Delete', 'حذف')} ${set.name}`} onClick={() => setConfirm(true)} />
        )}
      </div>
      {used.length > 0 && (
        <Text size={200} className={s.muted}>
          {L('Used by:', 'تستخدمها:')} {used.map((u) => `${t(u.field.label, lang) || u.field.id} (${t(u.form.name, lang) || u.form.id})`).join(', ')}
        </Text>
      )}
      <div role="list" aria-label={L('Options', 'الخيارات')}>
        {set.options.map((o, i) => (
          <div key={i} role="listitem" className={s.option}>
            <Input
              type="number"
              aria-label={`${L('Value', 'القيمة')} ${i + 1}`}
              value={String(o.value)}
              onChange={(_, d) => setOptions(set.options.map((x, j) => (j === i ? { ...x, value: Math.trunc(Number(d.value) || 0) } : x)))}
            />
            <Input aria-label={`${L('Option', 'خيار')} ${i + 1} (EN)`} placeholder="English" value={o.label.en} onChange={(_, d) => setOptions(set.options.map((x, j) => (j === i ? { ...x, label: { ...x.label, en: d.value } } : x)))} />
            <Input
              aria-label={`${L('Option', 'خيار')} ${i + 1} (AR)`}
              placeholder="العربية"
              dir="rtl"
              lang="ar"
              value={o.label.ar ?? ''}
              onChange={(_, d) => setOptions(set.options.map((x, j) => (j === i ? { ...x, label: { ...x.label, ar: d.value || undefined } } : x)))}
            />
            <span>
              <Button size="small" appearance="subtle" icon={<ArrowUpRegular />} disabled={i === 0} aria-label={L('Move up', 'تحريك لأعلى')} onClick={() => update((d) => moveOption(d, set.name, i, -1))} />
              <Button
                size="small"
                appearance="subtle"
                icon={<ArrowDownRegular />}
                disabled={i === set.options.length - 1}
                aria-label={L('Move down', 'تحريك لأسفل')}
                onClick={() => update((d) => moveOption(d, set.name, i, 1))}
              />
              <Button size="small" appearance="subtle" icon={<DismissRegular />} aria-label={`${L('Remove option', 'إزالة الخيار')} ${i + 1}`} onClick={() => setOptions(set.options.filter((_, j) => j !== i))} />
            </span>
          </div>
        ))}
      </div>
      {dupValues.length > 0 && (
        <Text size={200} style={{ color: tokens.colorPaletteRedForeground1 }}>
          {L(`Values must be unique: ${[...new Set(dupValues)].join(', ')}`, `يجب أن تكون القيم فريدة: ${[...new Set(dupValues)].join('، ')}`)}
        </Text>
      )}
      <div>
        <Button size="small" icon={<AddRegular />} onClick={() => update((d) => addOption(d, set.name))}>
          {L('Add option', 'إضافة خيار')}
        </Button>
      </div>
    </section>
  );
}
