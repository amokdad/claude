import { Badge, Button, Switch, Text } from '@fluentui/react-components';
import { DeleteRegular } from '@fluentui/react-icons';
import type { ServiceDefinition, Transition } from '@/generated/serviceDefinition';
import { t, type Lang } from '@/shared/i18n';
import { ActionsEditor } from './ActionsEditor';
import { ConditionBuilder } from './ConditionBuilder';
import { describeCondition, type FieldRef } from './conditions';
import { LocalizedInput, NumberField, PickField, Section, useInspectorStyles } from './controls';
import { IssueList } from './IssueList';
import { L } from './labels';
import { deleteTransitions, updateTransition } from './model';
import type { JourneyIssue } from './validate';

interface Props {
  def: ServiceDefinition;
  transition: Transition;
  update: (fn: (d: ServiceDefinition) => ServiceDefinition) => void;
  catalog: FieldRef[];
  lang: Lang;
  issues: JourneyIssue[];
  onSelectStep: (id: string) => void;
  onDeleted: () => void;
}

export function TransitionInspector({ def, transition: tr, update, catalog, lang, issues, onSelectStep, onDeleted }: Props) {
  const s = useInspectorStyles();
  const patch = (p: Partial<Transition>) => update((d) => updateTransition(d, tr.id, p));
  const from = def.journey.steps.find((x) => x.id === tr.from);
  const to = def.journey.steps.find((x) => x.id === tr.to);
  const isDecision = from?.type === 'decision';
  const stepOptions = def.journey.steps.map((x) => ({ value: x.id, label: t(x.name, lang) }));

  return (
    <div data-testid="transition-inspector">
      <div className={s.row}>
        <Text weight="semibold" size={400} className={s.grow}>
          {L('Transition', 'انتقال', lang)} {tr.id}
        </Text>
        {tr.isDefault && <Badge appearance="outline">{L('default', 'افتراضي', lang)}</Badge>}
        {tr.isLoopBack && <Badge appearance="outline" color="warning">↻ {L('loop', 'تكرار', lang)}</Badge>}
        <Button
          size="small"
          appearance="subtle"
          icon={<DeleteRegular />}
          aria-label={L('Delete transition', 'حذف الانتقال', lang)}
          onClick={() => {
            update((d) => deleteTransitions(d, [tr.id]));
            onDeleted();
          }}
        />
      </div>
      <div className={s.row}>
        <Button size="small" appearance="transparent" onClick={() => onSelectStep(tr.from)}>
          {t(from?.name, lang) || tr.from}
        </Button>
        <Text>→</Text>
        <Button size="small" appearance="transparent" onClick={() => onSelectStep(tr.to)}>
          {t(to?.name, lang) || tr.to}
        </Button>
      </div>
      <IssueList issues={issues} lang={lang} />

      <Section title={L('Routing', 'التوجيه', lang)}>
        <div className={s.row}>
          <PickField className={s.grow} label={L('From', 'من', lang)} value={tr.from} options={stepOptions} onChange={(v) => v && patch({ from: v, outcomeId: undefined })} />
          <PickField className={s.grow} label={L('To', 'إلى', lang)} value={tr.to} options={stepOptions} onChange={(v) => v && patch({ to: v })} />
        </div>
        <LocalizedInput label={L('Label', 'التسمية', lang)} value={tr.label} lang={lang} onChange={(v) => patch({ label: v })} />
        {!!from?.outcomes?.length && (
          <PickField
            label={L('Fires on outcome', 'ينفذ عند النتيجة', lang)}
            value={tr.outcomeId}
            emptyLabel={L('— any / condition only —', '— أي / الشرط فقط —', lang)}
            options={from.outcomes.map((o) => ({ value: o.id, label: t(o.label, lang) }))}
            onChange={(v) => patch({ outcomeId: v })}
          />
        )}
        <div className={s.row}>
          <Switch
            label={L('Default (else) path', 'المسار الافتراضي', lang)}
            checked={!!tr.isDefault}
            onChange={(_, d) => patch({ isDefault: d.checked || undefined, ...(d.checked ? { condition: undefined, priority: undefined } : {}) })}
          />
          <Switch label={L('Loop back', 'رجوع (تكرار)', lang)} checked={!!tr.isLoopBack} onChange={(_, d) => patch({ isLoopBack: d.checked || undefined })} />
        </div>
        {!tr.isDefault && (
          <NumberField label={L('Priority (lower first)', 'الأولوية (الأقل أولاً)', lang)} min={0} value={tr.priority} onChange={(v) => patch({ priority: v })} />
        )}
      </Section>

      {!tr.isDefault && (
        <Section title={isDecision ? L('Condition (required)', 'الشرط (مطلوب)', lang) : L('Condition (optional guard)', 'الشرط (اختياري)', lang)}>
          {tr.condition && (
            <Text size={200} className={s.hint} data-testid="condition-summary">
              {describeCondition(tr.condition, def, lang, catalog) || '—'}
            </Text>
          )}
          <ConditionBuilder value={tr.condition} onChange={(c) => patch({ condition: c })} catalog={catalog} lang={lang} removable />
        </Section>
      )}

      <Section title={L('Actions on this transition', 'إجراءات هذا الانتقال', lang)}>
        <ActionsEditor label={L('Add action', 'إضافة إجراء', lang)} value={tr.actions} onChange={(v) => patch({ actions: v })} actions={def.actions ?? []} catalog={catalog} lang={lang} />
      </Section>
    </div>
  );
}
